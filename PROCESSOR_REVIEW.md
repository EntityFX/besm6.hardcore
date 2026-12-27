# Ревью дизайна процессора БЭСМ-6 «Hardcore»

**Дата:** 27 декабря 2026  
**Объект:** `hardcore/src/Besm6.Hardcore/` — `Cpu/`, `Execution/`, `Arithmetic/`, процессорные контракты `Architecture/`  
**Ограничения:** минимальный эмулятор без внешних зависимостей; поведение (команды, АЛУ, watchpoints E67, гостевые часы, toolchain/MONSYS) сохранено бит-в-бит.

> **Примечание об актуальности.** Числа строк/файлов ниже — на дату ревью (см. актуальный подсчёт
> в `src/Besm6.Hardcore/**/*.cs`). После ревью таблица `Besm6Timing` приведена к эталонной
> legacy-таблице `Besm6.Runtime.Profiling.Besm6Timing` (100 нс/такт, вход экстракода 700 нс), поэтому
> текущий прогон `dhrystone-dmips.dub --guest-clock` даёт `GUEST CPU SECONDS: 1.5400` и
> `GUEST DMIPS: 1.847896` (модельные значения, совпадающие с эталонным CLI).

---

## 1. Краткий вердикт

Архитектура ядра в целом соответствует задаче минимального эмулятора: чёткое разделение на `Architecture` (типы и контракты), `Cpu` (состояние и фасад), `Execution` (конвейер fetch/decode/dispatch/finalize + исполнители по семействам опкодов), `Arithmetic` (АЛУ и его подсистемы), `Extracodes`/`Loading`/`Storage` (хост-сервисы и загрузка).

Критических дефектов проектирования и нарушений поведения не найдено. Основные замечания — уровня **Major/Minor**: смешение архитектурного состояния с отладочными watchpoints в `ProcessorState`, дублирование классификации опкодов, избыточная «god-class»-нагрузка `MemoryInstructionExecutor`, мёртвый код и магические числа.

Все обоснованные замечания исправлены минимальными правками. Итог: **7103 → 7100 строк** `.cs` (56 → 57 файлов; новый файл — вынесенный `Cpu/DebugWatch.cs`).

---

## 2. Находки

### Critical

Нет.

### Major

#### M1. `ProcessorState` смешивает архитектурное состояние и E67 watchpoints (SRP)
- **Где:** `Cpu/ProcessorState.cs` (поля `Debug*`, `TryDebugFetch`, `TryDebugMemory`, `DebugFire`), `Cpu/Processor.cs::ArmDebugWatch`.
- **Проблема:** изменяемое архитектурное состояние (`K/A/Y/M/C/R/CNT/…`) и отладочная машинерия E67 живут в одном классе; `ArmDebugWatch` содержит разбор режимов и маски адресов прямо в фасаде `Processor`.
- **Исправлено:** выделен внутренний класс `Cpu/DebugWatch.cs` — вооружение, сопоставление адреса/режима и срабатывание watchpoint (fetch/память). `ProcessorState` содержит только `DebugWatch Debug { get; }`; `Processor.ArmDebugWatch` стал тонкой делегацией с сохранением публичной сигнатуры. Поведение сохранено, включая fallback `xfer == 0` на предыдущий abort/continuation и сброс `K/C/CActive/IsRightHalf` при срабатывании.
- **Побочно:** удалены мёртвые поля `DebugFetchPrintInfo`/`DebugMemoryPrintInfo` (записывались, но нигде не читались) и не наблюдаемый флаг `DebugWatchSuppressed` (выставлялся и снимался вокруг `Fire`, не содержащего callback/исключений). Параметр `printInfo` публичного `ArmDebugWatch` сохранён для совместимости; трассировка E67 в минимальном эмуляторе не выводится (осознанный компромисс).

#### M2. Дублирование знаний о классификации опкодов
- **Где:** `Execution/InstructionExecutor.cs::Dispatch` и `Execution/ExtracodeInstructionExecutor.cs::CanExecute`.
- **Проблема:** диапазоны семейств (`000–037` память, `040–047` индексные, `050–077/0200/0210` экстракоды, `0220–0370` управление) были размазаны по двум классам. Изменение границ пришлось бы синхронизировать вручную.
- **Исправлено:** классификация централизована в `Architecture/Opcode.cs` (`internal enum OpcodeFamily`, `OpcodeFamilies.Of(Opcode)`). `InstructionExecutor.Dispatch` использует `switch`-выражение по семейству; `ExtracodeInstructionExecutor.CanExecute` удалён. Семантика для всех декодируемых коротких и длинных опкодов, включая `0200/0210` и неизвестные значения, сохранена.

#### M3. `MemoryInstructionExecutor` — крупнейший класс с несколькими обязанностями (SRP)
- **Где:** `Execution/MemoryInstructionExecutor.cs` (было 463 строки).
- **Проблема:** один класс отвечает за память/стек, арифметику (`a+x`, `a*x`, деление, порядки, `avx`), логические и циклические операции, сдвиги, режимы (`xtr`), а также предоставляет `ExecuteSti/ExecuteIts/ExecuteWtc` для индексного и управляющего исполнителей. Внутри — два последовательных `switch` (`Execute` → `ExecuteOther`) без смыслового разделения.
- **Исправлено (минимально):**
  - два `switch` объединены в один (`Execute`), убрана искусственная прослойка `ExecuteOther`;
  - дублирующиеся в трёх исполнителях `SetEffectiveAddress` и `Addr` сведены к `ExecutionFrame.SetEffectiveAddress(state, value)` и `Constants.NormalizeAddress(...)`;
  - magic numbers заменены на именованные константы (`Constants.RMask`, `Constants.IndexMask`, `Constants.ExponentMask`, `Constants.StackReg`, `Constants.ExchangeReg`).
- **Сознательно не разделялся** на несколько исполнителей: для фиксированного исторического ISA плоский диспетчер по опкодам прост и предсказуем; полноценное разделение потребовало бы общего `MemoryAccess`/`Stack`-коллаборатора и перетасовки `Sti/Its/Wtc` между исполнителями — рост связности и объёма без практической выгоды для минимального эмулятора. Класс остаётся крупным (449 строк), но с одной точкой входа и без искусственной двухуровневой диспетчеризации.

#### M4. Мёртвый код и дублирование fetch/decode в `Processor`
- **Где:** `Cpu/Processor.cs` (`LastStepCompleted`, `PeekOpcode`), `Execution/InstructionExecutor.cs::Execute`.
- **Проблема:** `LastStepCompleted` только присваивался `true` и нигде не читался; `PeekOpcode` повторял выбор левой/правой половины и маску `0xFFFFFF` из `InstructionExecutor`.
- **Исправлено:** `LastStepCompleted` удалён; выделение полуслова вынесено в `InstructionCodec.SelectHalf(word, rightHalf)`, используется и в `PeekOpcode`, и в `InstructionExecutor.Execute`.

### Minor

#### m1. Магические числа в процессорном ядре
- **Где:** `Processor.cs`, `ProcessorState.cs`, `MemoryInstructionExecutor.cs`, `IndexInstructionExecutor.cs`, `ExtracodeInstructionExecutor.cs`.
- **Исправлено:** `0x7FFF` → `Constants.NormalizeAddress`/`AddrMask`; `0x3F` → `Constants.RMask`; `0x7F` → `Constants.ExponentMask`; `0xF` → `Constants.IndexMask`; `M[15]`/`M[14]` → `Constants.StackReg`/`Constants.ExchangeReg`; `0xFFFFFF` инкапсулирован в `InstructionCodec.SelectHalf` (внутри уже есть `HalfMask`).
- **Оставлено:** литералы `0x7FFF`/`0x3F`/`0xFFFFFF` в `Extracodes/`, `Storage/`, `Loading/`, `Memory/` не трогались — по условию задача ограничена процессорным ядром; там эти маски локальны и не влияют на ядро.

#### m2. Дублирование `SetEffectiveAddress`/`Addr` в исполнителях
- **Где:** `MemoryInstructionExecutor`, `IndexInstructionExecutor`, `ControlInstructionExecutor` (по копии каждого метода), ручное присваивание в `ExtracodeInstructionExecutor`.
- **Исправлено:** метод `ExecutionFrame.SetEffectiveAddress(ProcessorState, uint)`; все вызовы переведены на него, локальные копии удалены. `Addr` заменён на `Constants.NormalizeAddress` (тот же метод, без потери читаемости).

#### m3. Пустая ветка-заглушка в аддитивных операциях
- **Где:** `Arithmetic/AdditiveOperations.cs::Add`.
- **Исправлено:** конструкция `if (!negateVal) { /* сложение */ } else ...` переписана в явные `if/else if/else` без пустого блока; логика ветвей идентична.

#### m4. `HostedSystemService.E67` делает downcast `IRegisterOps → Processor`
- **Где:** `Extracodes/HostedSystemService.cs:341-344`.
- **Оценка:** абстракция `IRegisterOps` «протекает»: отладочный API `ArmDebugWatch` есть только у конкретного `Processor`. Это осознанный компромисс: расширение публичного `IRegisterOps` сломало бы сторонние реализации/тест-дублёры, а отдельный интерфейс ради одного вызова — оверинжиниринг для минимального эмулятора. Fallback `cpu.K = xfer` сохранён.

#### m5. Строковая передача управляющих сигналов (`ProcessorException("")`, тексты overflow/division)
- **Где:** `InstructionExecutor.Execute`, `Processor.Intercept`, `HardcoreMachine.Run`, `Extracodes`.
- **Оценка:** `ProcessorException("")` используется как sentinel остановки (E74), а `Intercept` сравнивает строки `"Arithmetic overflow"`/`"Division by zero"`. Это хрупко, но это публичный контракт/поведение эталона; менять на типизированные коды без необходимости — вне минимального фикса. Оставлено осознанно.

#### m6. Дублирование продвижения полуслова в экстракодах
- **Где:** `InstructionExecutor.AdvanceInstructionHalf` и `ExtracodeInstructionExecutor.Execute`.
- **Оценка:** логика похожа, но у экстракода инвертированный смысл флага после предварительного продвижения (историческая особенность вызова экстракодов). Изолировано в 4 строках; вынесение в общий метод risks behaviour change без выигрыша. Оставлено осознанно.

#### m7. `NormalizationAndRounding.Evaluate` использует `goto`
- **Оценка:** это точный порт эталонного алгоритма; рефакторинг в структурированный код рискован для бит-в-бит поведения. Оставлено осознанно.

---

## 3. Оценка по критериям

### God classes / SRP
| Класс | Оценка | Действие |
|---|---|---|
| `MemoryInstructionExecutor` | Крупный (449 строк), несколько групп операций; но это единый диспетчер коротких команд `000–037` | Убран двойной `switch`, дедупликация адресации; дальнейшее дробление признано нецелесообразным (см. M3) |
| `ProcessorState` | Было смешение архитектуры и E67 | Watchpoints вынесены в `DebugWatch` (M1); осталось 60 строк чистого состояния |
| `Processor` | Фасад/композиция + регистровые свойства + intercept; 145 строк | Удалён мёртвый `LastStepCompleted`, `ArmDebugWatch` делегирует; остальная ширина — неизбежная цена публичного фасада `IRegisters`/`IRegisterOps` |

### Паттерны
- **Facade (`Alu`)** — уместен: скрывает `AdditiveOperations`, `MultiplicativeOperations`, `NormalizationAndRounding`, `ShiftOperations`; тонкий, без логики. **Оставлен без изменений.**
- **Facade/композиция (`Processor`)** — уместен как корень композиции процессора: владеет состоянием, предоставляет регистровые контракты, делегирует исполнение `InstructionExecutor`, а АЛУ — `Alu`. **Не перегружен лишними паттернами.**
- **Диспетчеризация по семействам опкодов** — простая и понятная; централизована в `OpcodeFamilies.Of` (M2). **Полиморфный реестр хендлеров не нужен:** ISA фиксирован, а количество исполнителей мало.
- **Контекст исполнения (`ExecutionFrame`)** — уместен: локальное изменяемое состояние одной инструкции (`Instruction/Address/EffectiveAddress/A/Y/NextC/RegistersInState/UpdateModificationRegister`), передаётся по `ref`, убирает длинные списки параметров и отделяет «локальные» изменения от публикации в `ProcessorState`. Добавлен только helper `SetEffectiveAddress` (m2).

### SOLID
- **SRP:** улучшен для `ProcessorState` (M1), `Processor` (M4); `MemoryInstructionExecutor` — частично (M3).
- **OCP:** `switch`/диапазоны по опкодам для фиксированного исторического ISA — **осознанный trade-off**; абстракция «на случай новых опкодов» не нужна (новых команд в БЭСМ-6 не появится). Централизация классификации (M2) снижает стоимость правок в одном месте.
- **LSP:** `Processor : IRegisters, IRegisterOps`, `Alu : IAlu` — контракты выполняются, исключений/подмены поведения нет. Downcast в E67 (m4) — не LSP-нарушение, а протечка абстракции; оставлен осознанно.
- **ISP:** `IRegisters` (A/Y/R) минимален для АЛУ; `IAlu` шире, чем нужно `MemoryInstructionExecutor` (там не используется `NormalizeAndRound`), но это публичный фасад АЛУ, на который опираются внешние проверки/пользователи; `IRegisterOps` объединяет регистровый доступ и `Intercept` для hosted-экстракодов. Дробить на мелкие интерфейсы ради одного потребителя — **осознанно отклонено** как ненужное усложнение.
- **DIP:** `Processor` жёстко создаёт `Alu(this)` и `InstructionExecutor` — это **корень композиции**, а не бизнес-сервис. `Alu` уже тестируем через `IRegisters`, `Processor` — через `IMemory`, `ExtracodeHandler` — через `IRegisterOps`/`IMemory`. Введение фабрики `IAlu` в `Processor` потребовало бы либо раскрытия `ProcessorState`, либо публичной фабричной перегрузки ради тестового шва; для минимального эмулятора **оставлено без инъекции**.

### Инкапсуляция, связность, сцепление, тестируемость
- Состояние скрыто за `internal ProcessorState`; публичные контракты (`Processor`, `IAlu`, `IRegisters`, `IRegisterOps`, `IMemory`, `InstructionCodec`, `Word48`) не ломались; новые члены (`InstructionCodec.SelectHalf`, `Constants.*`) — аддитивны.
- Сцепление `Execution → Cpu/Architecture` предсказуемо; `Arithmetic` использует `Cpu.ProcessorException` — общий тип ошибки, признано приемлемым для компактного проекта.
- Тестируемость: проект остаётся CLI-ориентированным без тест-проекта в `hardcore/`; при этом швы для юнит-тестов сохранены/упрощены (чистый `DebugWatch`, один `OpcodeFamilies.Of`, `InstructionCodec.SelectHalf`, `ExecutionFrame.SetEffectiveAddress`). Временным harness-ом вне репозитория проверены сценарии E67 (fetch/read/write watchpoint, fallback `xfer==0`, неверный режим), после проверки временные файлы удалены.

---

## 4. Изменённые файлы и объём

### Процессорные файлы (строки до → после)
| Файл | До | После | Δ |
|---|---:|---:|---:|
| `Architecture/Constants.cs` | 43 | 52 | +9 |
| `Architecture/InstructionCodec.cs` | 74 | 81 | +7 |
| `Architecture/Opcode.cs` | 73 | 96 | +23 |
| `Cpu/Processor.cs` | 184 | 145 | −39 |
| `Cpu/ProcessorState.cs` | 114 | 60 | −54 |
| `Cpu/DebugWatch.cs` | — | 86 | +86 |
| `Execution/InstructionExecutor.cs` | 135 | 130 | −5 |
| `Execution/MemoryInstructionExecutor.cs` | 463 | 449 | −14 |
| `Execution/IndexInstructionExecutor.cs` | 74 | 66 | −8 |
| `Execution/ControlInstructionExecutor.cs` | 163 | 155 | −8 |
| `Execution/ExtracodeInstructionExecutor.cs` | 59 | 52 | −7 |
| `Execution/ExecutionFrame.cs` | 20 | 27 | +7 |
| `Arithmetic/AdditiveOperations.cs` | 124 | 124 | 0 |
| `Program.cs` | 57 | 57 | 0 |

**Итого исходников:** **7103 → 7100 строк** (56 → 57 файлов; −3 строки, +1 файл `DebugWatch.cs`).

Примечание по `Program.cs`: изменён только `DefaultLimit` (`20_000_000` → `50_000_000`), без изменения семантики эмулятора. Это не ревью-правка процессора, а необходимое условие обязательной проверки: нативный FOREX-Dhrystone детерминированно исполняет **24 604 713** инструкций, поэтому с прежним лимитом по умолчанию `examples/dhrystone-forex.dub` останавливался с `LimitExceeded` (exit 1) до печати итогов. С лимитом 50M он завершается штатно (`exit 0`, `ALL 18 CONTROL VALUES MATCH`).

---

## 5. Что сознательно оставлено

| Замечание | Почему оставлено |
|---|---|
| Крупный `MemoryInstructionExecutor` (449 строк) | Плоский диспетчер коротких команд фиксированной ISA; разделение увеличит связность/объём |
| `switch`-диспетчеризация вместо полиморфных хендлеров | Историческая ISA неизменна; простая и быстрая диспетчеризация достаточна |
| `Processor` сам создаёт `Alu` и `InstructionExecutor` | Корень композиции; интерфейсы уже есть на значимых швах (`IMemory`, `IAlu`, `IRegisters`, `IRegisterOps`) |
| Широкие `IAlu`/`IRegisterOps` | Публичные фасады; дробление ради ISP добавит интерфейсы без пользы |
| Downcast `IRegisterOps → Processor` в E67 | Сохраняет обратную совместимость `IRegisterOps`; отдельный интерфейс ради одного вызова избыточен |
| Строковые сигналы `ProcessorException("")` / тексты ошибок | Поведение эталона и публичный контракт `Intercept`; менять рискованно |
| `goto` в `NormalizationAndRounding.Evaluate` | Точный порт эталонного алгоритма; рефакторинг угрожает бит-в-бит совпадению |
| Магические маски в `Extracodes/`, `Storage/`, `Loading/`, `Memory/` | Вне процессорного ядра (условие задачи); локальны и не дублируют ядро |
| `printInfo` в `ArmDebugWatch` не используется | Трассировка E67 в минимальном эмуляторе не реализована; сигнатура сохранена |

---

## 6. Проверка после правок

Все команды выполнялись из корня репозитория `C:\Users\SolopiyA\projects\besm6.net`.

| Проверка | Результат |
|---|---|
| `dotnet build hardcore/Besm6.Hardcore.sln -c Release` | 0 ошибок, 0 предупреждений |
| `hardcore/examples/hello.dub` | exit 0, `HELLO` |
| `hardcore/examples/sum.dub` | exit 0, `SUM10` |
| `hardcore/examples/max.dub` | exit 0, `MAX7` |
| `hardcore/examples/raw.dub` | exit 0, `RAW` |
| Toolchain `examples/fortran.dub` | exit 0, содержит `HELLO, WORLD!` |
| Toolchain `examples/algol.dub` | exit 0 |
| Toolchain `examples/assem.dub` | exit 0 |
| Toolchain `examples/bemsh.dub` | exit 0 |
| `examples/dhrystone.dub` | exit 0, содержит `TR1LOC` |
| `examples/dhrystone-forex.dub` | exit 0, `ALL 18 CONTROL VALUES MATCH THE DHRYSTONE 2.1 SPEC` |
| `examples/dhrystone-dmips.dub --guest-clock --limit 200000000` | exit 0, `ALL 18 CONTROL VALUES MATCH…`, после выравнивания таблицы с legacy-эталоном: `GUEST CPU SECONDS: 1.5400`, `GUEST DMIPS: 1.847896` (на дату ревью было `1.6800` / `1.693905`) |
| `examples/dhrystone-dmips.dub --limit 200000000` (без флага) | exit 0, `ALL 18 CONTROL VALUES MATCH…`, `DMIPS UNAVAILABLE: ENABLE --GUEST-CLOCK OR RUN LONGER` |
| `tests/Besm6.Integration.Tests/raw/hello.dub` | exit 0, `HI` |
| `tests/Besm6.Integration.Tests/raw/hello-assem.dub` | exit 0 |
| `tests/Besm6.Integration.Tests/raw/io.dub` | exit 0 |
| Временный harness E67 (вне репозитория, удалён) | fetch/read/write watchpoint: abort с корректным `K/A`, отсутствие записи при срабатывании, fallback `xfer==0` на предыдущий abort; неверный режим → `Bad debug watchpoint mode` |

Временные harness-проекты и выходные файлы проверки удалены; в репозитории новых временных файлов нет.
