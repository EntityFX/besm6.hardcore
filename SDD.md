# Спецификация проектирования программного обеспечения (SDD)

# Минимальный эмулятор БЭСМ-6 — режим «Hardcore»

**Версия:** 1.1 (актуализировано под текущую реализацию)
**Дата:** 27 декабря 2026
**Статус:** Реализовано; единственный путь запуска `.dub` — нативная OS Dubna (supervisor CPU, гостевые векторы, устройства, карточный дек); hosted C#-слой удалён (§1.2, §1.3, §6.1, §7.2, §7.3, §8–§15)
**Кодовая база:** независимая, `hardcore/` (отдельная подпапка, без ссылок на проекты `src/Besm6.*`)

---

## 1. Введение

### 1.1 Назначение документа

Настоящий документ — полная спецификация проектирования программного обеспечения минимальной
реализации эмулятора ЭВМ БЭСМ-6. Документ описывает архитектуру, компоненты, интерфейсы,
модели данных, порядок исполнения, модель времени, supervisor-векторы гостевых экстракодов
и нативную загрузку `.dub`-деков. Спецификация достаточна для независимой реализации системы
одним агентом без обращения к основной кодовой базе.

### 1.2 Область применения

Реализация работает в **Hardware-модели с табличной временной моделью** (в кодовой базе
исторически называется «Hardware-режим»): инструкции атомарны, стоимость команды в наносекундах
берётся из `Besm6Timing` (совпадает с эталонной legacy-таблицей), а `HardwareTimeline` —
детерминированный наносекундный календарь, который в машинном цикле только сдвигается на
стоимость уже выполненной команды (`AdvanceTo(Now + cost)`). События в цикле не планируются;
потактового микросекувенсора, перекрытий стадий и банковых конфликтов нет.

Текстовый `.dub`-дек через `DubnaLoader` подаётся нативной **OS Dubna** как карточное задание.
Cold start (`NativeDubnaBoot`/`Pult`/`NativeOsBootSession`) загружает образы из
`media/os-dubna/` (канонические файлы из `besm6/os-dubna`), доходит до планировщика, ведёт
диалог оператора и запускает карточный дек (или останавливается на планировщике при
`--no-card`). Экстракоды на supervisor-процессоре уходят на гостевые векторы и обслуживаются
гостевой ОС; devices — через `SupervisorIoController`. Hosted C#-слой (`Extracodes/`) удалён.

### 1.3 Минимальный функционал (MVP)

| Компонент | Статус | Примечание |
|---|---|---|
| `HardwareTimeline` (наносекундный календарь) | ✅ входит | детерминированная очередь событий; в цикле используется как нс-таймер (`AdvanceTo` на табличную стоимость) |
| `Processor` + `Alu` в аппаратной модели | ✅ входит | общая семантика команд + табличный тайминг в нс |
| `MappedMemory` 128K supervisor | ✅ входит | RP-приписка, RZ-защита, панельные регистры 1–7, контрольные разряды, memory faults; плоский 32K-вариант для юнит-тестов; без БРЗ/БРС/БРЧ |
| Supervisor CPU и гостевые векторы | ✅ входит | экстракоды (`050–077`, `0200/0210`) → супервизорные векторы; обработка гостевой OS Dubna; `SupervisorIoController` (барабаны/диски, консоль, serial, АЦПУ, УПП, таймер, прерывания) |
| `DubnaLoader` / `NativeOsBootSession` | ✅ входит | `.dub` как карточный дек OS Dubna; `--no-card` до планировщика; медиа `media/os-dubna` |
| `--limit N`, `--no-card`, `--printer-out`, `--media-dir` | ✅ входит | лимит по умолчанию 300 000 000 (`0` = без лимита); `--native-os`/`--os` — совместимые синонимы |
| Functional simulation | ❌ исключено | нет табличного тик-времени |
| TUI / CLI-фреймворк | ❌ исключено | только минимальный хост `Program` |
| Графика / визуализация / плоттеры | ❌ исключено | плоттер/перфоратор — no-op/отказ | —

### 1.4 Термины

| Термин | Определение |
|---|---|
| БЭСМ-6 | Большая Электронная Счётная Машина модели 6, мэйнфрейм 1960-х |
| Дубна | Программная система и язык «Дубна» для БЭСМ-6 |
| Слово | 48-битное машинное слово (данные или две команды по 24 бита) |
| Полуслово / команда | 24-битная одноадресная команда; в слове две: левая и правая |
| K | Счётчик команд (15 бит) + признак половины (H) |
| A, Y, R, C | Аккумулятор, младшие разряды, режим АУ, регистр изменения адреса |
| M0–M15 | Индексные регистры (15 бит); M0 — логический нуль, M15 — указатель магазина |
| Экстракод | Команда с кодом 050–077 (восьм.), системный вызов; обслуживается гостевой OS Dubna через supervisor-вектор |
| Hosted-экстракод | Исторический подход (C#-обработчик в хосте); удалён, не используется |
| Hardware-режим | Hardware-модель с табличной временной моделью и детерминированным нс-календарём; инструкции атомарны, без микросекувенсора/перекрытий/планирования событий в цикле |
| `.dub` | Задание системы «Дубна»: карты управления + тело программы |
| БРЗ / БРС / БРЧ | Буферы записи / команд / операндов аппаратного тракта (в MVP **исключены**) |

### 1.5 Источники требований

1. ТО-8, система команд БЭСМ-6 (архитектура, формат команд, регистры, тайминги).
2. Материалы книги проекта (`book/03-instruction-set.md`, `book/02-architecture.md`).
3. Порт семантики опорной реализации: `src/Besm6.Processor`, `src/Besm6.Architecture`,
   `src/Besm6.Runtime` — используется как **источник требований**, а не как зависимость.

---

## 2. Архитектурное описание

### 2.1 Слои и зависимости

Строгая ациклическая иерархия в пределах одного проекта (папки = пространства имён):

```
Architecture (слова, команды, константы, интерфейсы supervisor/памяти)
    → Cpu (состояние процессора, supervisor, семантика команд, АЛУ, исполнение)
    → Memory (MappedMemory 128K supervisor; плоский 32K тестовый)
    → Timing (наносекундный календарь, таблица таймингов)
    → Devices (SupervisorIoController, NativeEncoding)
    → Loading (NativeDubnaBoot, Pult, NativeOsBootSession, DubnaLoader, MinimalAssembler)
    → Machine (композиция и детерминированный исполнительный цикл)
    → Host (минимальный Program: подача .dub-дека нативной OS Dubna)
```

### 2.2 Диаграмма компонентов

```mermaid
flowchart TB
    Host["Host / Program"] --> Loader["DubnaLoader / NativeOsBootSession"]
    Loader --> Boot["NativeDubnaBoot / Pult / MinimalAssembler"]
    Loader --> Machine["HardcoreMachine"]
    Machine --> Cpu["Processor + SupervisorControl + Alu"]
    Machine --> Mem["MappedMemory (128K)"]
    Machine --> Dev["SupervisorIoController + NativeEncoding"]
    Machine --> Timeline["HardwareTimeline"]
    Cpu --> Mem
    Cpu --> Architecture["Architecture: Word48, Opcode, Codec"]
    Dev --> Mem
```

### 2.3 Принципы

1. **Одна семантика команд** — декодирование, адресная модификация и АЛУ реализованы один раз;
   нативный режим привязывает инструкции к функциональному тику и событиям устройств.
2. **Гостевые экстракоды** — в supervisor-режиме экстракод сохраняет контекст и переходит на
   supervisor-вектор; обработку выполняет гостевая OS Dubna, а не C#-хост.
3. **Без буферизации памяти** — прямая запись в память, без БРЗ/БРС/БРЧ; RP/RZ/панель/faults
   реализованы в 128K supervisor-памяти.
4. **Детерминированный календарь** — события одного времени доставляются в порядке регистрации;
   календарь не ждёт часы хоста.
5. **Сброс процессора сохраняет память и календарь** — холодный старт выполняет `NativeDubnaBoot`.

---

## 3. Модель данных

### 3.1 Слово 48 бит (`Word48`)

Структура-значение, хранит `ulong` в диапазоне `[0, 2^48 − 1]`. Скрытой единицы, NaN и
бесконечностей IEEE-754 нет.

Операции:
- `ulong Value` — сырые 48 бит.
- `long ToInt48()` — знаковое 48-битное целое (дополнительный код).
- `double ToDouble()` / `static Word48 FromDouble(double)` — преобразование IEEE ↔ БЭСМ-6.
- `string ToOctal()` (16 цифр) / `static Word48 FromOctal(string)`.
- `==, !=, <, >, <=, >=`, `CompareTo`.

**Формат числа с плавающей точкой** (канонический, bias=64):

```
бит 47..41  — порядок (7 бит, смещение 64)
бит 40..0   — мантисса: знак в бите 40, 41 бит в дополнительном коде
value = mantissa / 2^40 × 2^(exponent − 64),  mantissa — знаковое 41-битное целое
```

**`ToDouble`** (точный алгоритм):

```
shifted  = (long)(word << 23)          // знак мантиссы (бит 40) → знак 64-битного целого
mantissa = (double)shifted
exponent = (int)(word >> 41)
return Math.ScaleB(mantissa, exponent − 64 − 63)
```

**`FromDouble`** (точный алгоритм):

```
если NaN/∞ → 0;  если 0.0 → 0
exponent = ILogB(value) + 1
m = ScaleB(value, −exponent);  m = ScaleB(m, 40)
если m > 0:
    word = (ulong)m;  если (m − word) ≥ 0.5 → word += 1;
    если word == 1<<40 → word >>= 1; exponent += 1
    если exponent > 63 → 0xFEFFFFFFFFFFL   // 07757 7777 7777 7777 (переполнение +)
иначе:
    если m == −(1<<39): если exponent == −64 → 0x0BFFFFFFFFFFL; m += m; exponent −= 1
    m += 1<<40;  word = (ulong)m
    если (m − word) > 0.5 → word += 1;  если word == 1<<40 → word >>= 1; exponent += 1
    если exponent > 63 → 0xFF0000000000L  // 07760 0000 0000 0000 (переполнение −)
    word |= 1<<40
если exponent < −64 → 0
word |= (ulong)(exponent + 64) << 41
```

### 3.2 Мантисса и порядок (`MantissaExponent`)

Вспомогательная структура для точной эмуляции АЛУ.

```
uint Exponent;
long Mantissa;   // знаковое расширение из бита 40
```

- Конструктор из `Word48`: `Exponent = (word >> 41) & 0x7F`;
  `Mantissa = (long)(word & Bits41)` с знаковым расширением бита 40 (сдвиг влево на 23, затем
  арифметический вправо на 23).
- `void Negate()` — `Mantissa = −Mantissa`.
- `bool IsNegative()` — проверка бита 42 (`Mantissa & Bit42 != 0`), а не бита 40.
- `bool IsDenormal()` — биты 42 и 41 не совпадают: `((Mantissa >> 40) ^ (Mantissa >> 41)) & 1`.
- `void NormalizeToTheRight()` — `Mantissa >>= 1` (арифметически), `Exponent++`.
- `long Multiply(long x)` — знаковое 41×41-битное умножение мантисс; возвращает младшие 40 бит
  произведения, в `Mantissa` оставляет старшие 41 бит. Реализация — разбиением на старшую/младшую
  20-битную части (без 128-битного умножения), с учётом знака.
- `static int HighestBit(long)` — индекс старшего установленного бита (0–63), −1 для нуля.

### 3.3 Слово памяти 50 бит (`MemoryWord50`)

48 бит данных + 2 контрольных разряда (TO-8 §4.5–4.8):

```
бит 50 (1<<49) — контроль левой команды (LeftControlBit)
бит 49 (1<<48) — контроль правой команды (RightControlBit)
```

- `MemoryWord50(ulong raw)` — требует `raw ≤ (1<<50)−1`.
- `static MemoryWord50 Form(Word48 data, bool invertLeft, bool invertRight)` — формирует
  контрольные разряды по чётности полуслов (PKL/PKP).
- `bool HasValidInstructionControl(bool rightHalf)` — контроль команды.
- `bool HasValidOperandControl` — контроль операнда (чётность всех 48 бит).

В MVP контрольные разряды используются для валидации чтения операндов и выборки команд, но
**без** БРЗ/БРС и приписки страниц.

### 3.4 Декодированная команда (`DecodedInstruction`)

```csharp
readonly record struct DecodedInstruction(byte Register, Opcode Opcode, ushort Address, InstructionFormat Format);
```

- `Register` — номер индексного регистра (0–15).
- `Opcode` — код операции без битов расширения адреса.
- `Address` — нормализованный 15-битный исходный адрес.
- `Format` — `Short` / `Long`.

### 3.5 Формат команды (24 бита)

Нумерация битов: **историческая** — бит 1 младший; в скобках дана 0-базовая позиция для кода.

| Поле | Короткий (бит 20 = 0) | Длинный (бит 20 = 1) |
|---|---|---|
| i (номер M-регистра) | биты 24–21 (0-базовые 23–20) | то же |
| Признак формата | бит 20 = 0 | бит 20 = 1 (0-базовый 19) |
| КоП | биты 18–13, 6 бит (0-базовые 17–12) | биты 19–16, 4 бита (0-базовые 18–15) |
| X (расширение адреса) | бит 19 (0-базовый 18) | — |
| Адрес | биты 12–1, 12 бит (0-базовые 11–0) | биты 15–1, 15 бит (0-базовые 14–0) |

**Декодирование** (0-базовые биты `half` = 24 бита):

```
register = (half >> 20) & 0xF
isLong   = (half >> 19) & 1
короткий: opcode = (half >> 12) & 0x3F;  address = half & 0xFFF;
          если бит 18 установлен → address |= 0x7000
длинный:  opcode = (half >> 12) & 0xF8;  address = half & 0x7FFF
```

**Кодирование** (`EncodeHalf`):

```
короткий: (reg << 20) | (ext << 18) | (opcode << 12) | (address & 0xFFF)
          ext = address ≥ 0x7000 ? 1 : 0
длинный:  (reg << 20) | (opcode << 12) | address,  opcode ∈ {0x80 | (i << 3), i ∈ 0..15}
```

Кодирование 48-битного слова: `EncodeWord(left, right) = (EncodeHalf(left) << 24) | EncodeHalf(right)`.

### 3.6 Коды операций (`Opcode`)

Короткий формат (значения восьмеричные; в коде — байт 0..63):

| Код | Мнемоника БЕМШ | Madlen | Операция |
|---|---|---|---|
| 000 | зп | atx | запись аккумулятора |
| 001 | зпм | stx | запись + извлечение из магазина |
| 002 | рег | mod | привилегированный доступ (в MVP — исключение) |
| 003 | счм | xts | укладка в магазин + чтение |
| 004 | сл | a+x | сложение |
| 005 | вч | a-x | вычитание |
| 006 | вчоб | x-a | обратное вычитание |
| 007 | вчаб | amx | вычитание модулей |
| 010 | сч | xta | чтение в аккумулятор |
| 011 | и | aax | логическое И |
| 012 | нтж | aex | исключающее ИЛИ |
| 013 | слц | arx | циклическое сложение |
| 014 | знак | avx | изменение знака |
| 015 | или | aox | логическое ИЛИ |
| 016 | дел | a/x | деление |
| 017 | умн | a*x | умножение |
| 020 | сбр | apx | сборка разрядов (pack) |
| 021 | рзб | aux | разборка разрядов (unpack) |
| 022 | чед | acx | число единиц (popcount) |
| 023 | нед | anx | номер старшей единицы |
| 024 | слп | e+x | сложение порядков |
| 025 | вчп | e-x | вычитание порядков |
| 026 | сд | asx | сдвиг по коду операнда |
| 027 | рж | xtr | установка режима по коду |
| 030 | счрж | rte | чтение режима |
| 031 | счмр | yta | чтение младших разрядов |
| 032 | э32/зпп | ext | ввод-вывод (в MVP — исключение) |
| 033 | увв/счп | *33 | ввод-вывод (в MVP — исключение) |
| 034 | слпа | e+n | сложение порядка с адресом |
| 035 | вчпа | e-n | вычитание порядка из адреса |
| 036 | сда | asn | сдвиг по адресу |
| 037 | ржа | ntr | установка режима по адресу |
| 040 | уи | ati | аккумулятор → индексный регистр |
| 041 | уим | sti | аккумулятор → регистр + извлечение |
| 042 | счи | ita | индексный регистр → аккумулятор |
| 043 | счим | its | укладка + индексный регистр → аккумулятор |
| 044 | уии | mtj | пересылка индексного регистра |
| 045 | сли | j+m | сложение индексных регистров |
| 046 | э46 | *46 | недопустимо (исключение) |
| 047 | э47 | *47 | недопустимо (исключение) |
| 050–077 | эк N | *N | экстракоды (диспетчеризация на хост) |

Длинный формат (значения `0x80 | (i << 3)`):

| Код | Мнемоника БЕМШ | Madlen | Операция |
|---|---|---|---|
| 0200 | э20 | *20 | no-op экстракод |
| 0210 | э21 | *21 | no-op (семафоры) |
| 0220 | мода | utc | установка C-регистра адресом |
| 0230 | мод | wtc | установка C-регистра из памяти |
| 0240 | уиа | vtm | установка индексного регистра адресом |
| 0250 | слиа | utm | сложение индексного регистра с адресом |
| 0260 | по | uza | переход по нулю |
| 0270 | пе | u1a | переход по единице |
| 0300 | пб | uj | безусловный переход |
| 0310 | пв | vjm | переход с возвратом |
| 0320 | выпр | ij | возврат из прерывания (в MVP — исключение) |
| 0330 | стоп | stop | останов процессора |
| 0340 | пио | vzm | переход, если регистр == 0 |
| 0350 | пино | v1m | переход, если регистр != 0 |
| 0360 | э36 | *36 | недокументированный вариант пио |
| 0370 | цикл | vlm | организация цикла |

### 3.7 Экстракоды (`Extracode`)

| Код (восьм.) | Десятичный | Назначение |
|---|---|---|
| 050 | 40 | математика и сервисы ОС (подкоманда в M14) |
| 051 | 41 | sin (подкоманда 1 — cos) |
| 052 | 42 | cos |
| 053 | 43 | atan |
| 054 | 44 | asin |
| 055 | 45 | ln |
| 056 | 46 | exp |
| 057 | 47 | монтаж лент / storage |
| 061 | 49 | терминал/плоттер |
| 063 | 51 | ОС Дубна (запросы) |
| 064 | 52 | вывод текста |
| 065 | 53 | выключатели пульта |
| 067 | 55 | отладка (jump) |
| 070 | 56 | диск/барабан I/O |
| 071 | 57 | терминал/перфокарты |
| 072 | 58 | страницы памяти |
| 073 | 59 | ITM/ASS (no-op) |
| 074 | 60 | завершение задания |
| 075 | 61 | запись A в память |
| 076 | 62 | рутины ядра |
| 0200 | 128 | E20 (no-op) |
| 0210 | 136 | E21 (no-op) |

**Диапазон диспетчеризации**: опкод `0x28..0x3F` (40–63) либо `0x80`, `0x88`.

### 3.8 Константы и флаги

`Constants` (бит 1 — младший): `Bit40=1L<<39`, `Bit41=1L<<40`, `Bit42=1L<<41`, `Bit48=1L<<47`,
`Bits40/41/42/48`, `AddrMask=0x7FFF`, `IndexRegCount=16`, `StackReg=15`, `ExchangeReg=14`,
`ExponentStartBit=41`, `ExponentBias=64`, `WordCount=32768`, `NormalizeAddress(a)=a&0x7FFF`.

`RFlags` (регистр режима R): `NormDisable=1`, `RoundDisable=2`, `Log=4`, `Mult=8`, `Add=16`,
`OvfDisable=32`, `Mode=Log|Mult|Add`.

---

## 4. Процессор

### 4.1 Регистры

| Регистр | Разрядность | Назначение |
|---|---|---|
| K | 15 бит | адрес текущего командного слова |
| H (`IsRightHalf`) | 1 бит | левая/правая команда в слове; хранится отдельно от K |
| A | 48 бит | аккумулятор |
| Y | 48 бит | регистр младших разрядов |
| R | 6 бит | регистр режима АУ (RFlags) |
| C | 15 бит | одноразовая модификация адреса; применяется по `CActive` |
| M0–M15 | 15 бит × 16 | индексные регистры; M0 = 0, M15 = указатель магазина |

Внутренние: `EffectiveAddress`, `InterceptCount`, `InterceptAddress`, `StackCorrection`,
`RawInstruction`.

### 4.2 Состояние (`ProcessorState`)

```csharp
uint K;                 // 15 бит
bool IsRightHalf;
Word48 A, Y;
uint R;                 // маска 0x3F
uint C;                 // 15 бит
uint[] M = new uint[16];
bool CActive;
int InterceptCount;
uint InterceptAddress = 16;
int StackCorrection;
uint RawInstruction;
uint EffectiveAddress;
```

Режимы: `IsAdditive` = `(R & Add) != 0`; `IsMultiplicative` = `(R & (Add|Mult)) == Mult`;
`IsLogical` = `(R & Mode) == Log`. Предикаты не покрывают все комбинации: при `R & Mode == 0`
(в том числе после сброса, `R=0`) арифметическая группа не выбрана — для `по`/`пе` это означает
провал/ветвление соответственно (§4.6). Сброс: `K=1`, A/Y=0, M=0, C=0, R=0, флаги сняты.

### 4.3 Цикл исполнения

```
FetchInstruction:
    StackCorrection = 0;  K = NormalizeAddress(K)
    rawWord = Fetch(K)                       // полное 48-битное слово
    rawInstruction = IsRightHalf ? (uint)rawWord : (uint)(rawWord >> 24);  // 24 бита
    instruction = InstructionCodec.DecodeHalf(rawInstruction)

ExecuteFetchedInstruction:
    frame = { Instruction, Address=instruction.Address, A=state.A, Y=state.Y, ... }
    AdvanceInstructionHalf()                 // H: правое → K+1,H=0; левое → H=1
    frame.Address = CActive ? NormalizeAddress(frame.Address + C) : frame.Address
    outcome = Dispatch(frame)                // по диапазону опкода
    FinalizeInstruction(frame, updateRegistersAndModification: true)

FinalizeInstruction:
    если frame.UpdateModificationRegister:
        если frame.NextC != 0 → C = NextC, CActive = true
        иначе → CActive = false
    если !frame.RegistersInState → A = frame.A, Y = frame.Y
```

`AdvanceInstructionHalf`: при правом полуслове `K = NormalizeAddress(K + 1)`, `H = false`;
при левом `H = true`.

### 4.4 Адресная модификация

`ModifiedInstructionAddress(address) = CActive ? NormalizeAddress(address + C) : address`.

C-регистр выставляют `мода` (Utc) и `мод` (Wtc); он применяется к **следующей** команде и
сбрасывается (значение 0 снимает `CActive`, не трогая сам регистр C).

### 4.5 Диспетчеризация

```
opcode ≤ Ntr (0x1F)            → MemoryInstructionExecutor  (000–037)
opcode ∈ [Ati..Op47] (0x20..0x27) → IndexInstructionExecutor (040–047)
opcode ≥ Utc (0x90)            → ControlInstructionExecutor (0220–0370)
иначе экстракод (0x28..0x3F, 0x80, 0x88) → ExtracodeInstructionExecutor
иначе → ProcessorException("Unknown instruction")
```

### 4.6 Семантика команд (полная)

Обозначения: `ea` — исполнительный адрес; `m[i]` — индексный регистр; `A`,`Y`,`R`,`C`,`K`,`H` —
регистры; `M[addr]` — операнд из памяти.

**Память/данные:**
- **зп (Atx)**: `ea = addr + m[reg]; M[ea] = A`; при `addr==0 && reg==15` → `m[15] += 1`.
- **зпм (Stx)**: `ea = addr + m[reg]; M[ea] = A; A = M[pop()]`, где `pop(): m[15] -= 1`.
- **счм (Xts)**: `M[m[15]] = A; m[15] += 1; ea = addr + m[reg]; A = M[ea]`.
- **сч (Xta)**: `ea = addr + m[reg]`; при `addr==0 && reg==15` → `m[15] -= 1`; `A = M[ea]`.

**Аддитивные (сл/вч/вчоб/вчаб):** `ea = addr + m[reg]` (со стековой коррекцией);
`A = Add(A, M[ea], negateA, negateOperand)`; флаги `negateA/negateOperand`:
сл=(0,0), вч=(0,1), вчоб=(1,0), вчаб=(1,1). Результат по алгоритму §6.1, режим аддитивный.

**Логические:** `ea = addr + m[reg]` (со стековой коррекцией).
- **и (Aax)**: `A = A & X; Y = 0; R=логический`.
- **нтж (Aex)**: `A = A ^ X; Y = A_prev; R=логический`.
- **или (Aox)**: `A = A | X; Y = 0; R=логический`.
- **сбр (Apx)**: `A = Pack(A, X); Y = 0; R=логический` (операнд `X` — маска; выбранные биты `A`
  собираются в **старшие** разряды результата, см. §5.6).
- **рзб (Aux)**: `A = Unpack(A, X); Y = 0; R=логический`.

**Циклические/подсчёт:**
- **слц (Arx)**: `A = CyclicAdd(A, M[ea]); Y = 0; R=мультипликативный`.
- **чед (Acx)**: `A = CyclicAdd(PopCount(A), M[ea]); Y = 0; R=логический`.
- **нед (Anx)**: если `A != 0`: `bit = HighestBit(A); A = CyclicAdd(bit, M[ea]); Y = сдвинутый A`;
  иначе `Y = 0`; `R=логический`.

**Умножение/деление:** `ea = addr + m[reg]` (со стековой коррекцией).
- **умн (AMulX)**: `A = Multiply(A, M[ea])`; режим мультипликативный.
- **дел (ADivX)**: `A = Divide(A, M[ea])`; режим мультипликативный; деление на ноль —
  `ProcessorException("Division by zero")`.

**Знак/порядок:**
- **знак (Avx)**: `A = ChangeSign(A, (M[ea] >> 40) & 1 != 0)`; режим аддитивный.
- **слп (EPlusX)**: `A = AddExponent(A, (M[ea] >> 41) − 64)`.
- **вчп (EMinusX)**: `A = AddExponent(A, 64 − (M[ea] >> 41))`.
- **слпа (EPlusN)**: `ea = addr + m[reg]; A = AddExponent(A, (ea & 0x7F) − 64)`.
- **вчпа (EMinusN)**: `ea = addr + m[reg]; A = AddExponent(A, 64 − (ea & 0x7F))`.

**Сдвиги:**
- **сд (Asx)**: `ea = addr + m[reg]; Shift((M[ea] >> 41) − 64); R=логический`.
- **сда (Asn)**: `ea = addr + m[reg]; Shift((ea & 0x7F) − 64); R=логический`.

**Режим:**
- **рж (Xtr)**: `ea = addr + m[reg]; R = (M[ea] >> 41) & 0x3F`.
- **ржа (Ntr)**: `ea = addr + m[reg]; R = ea & 0x3F`.
- **счрж (Rte)**: `ea = addr + m[reg]; A = ((R & ea & 0x7F) << 41); R=логический`.
- **счмр (Yta)**: `ea = addr + m[reg]`; если логический режим → `A = Y`; иначе
  `A = (A & ~Bits41) | (Y & Bits40)` с коррекцией порядка `AddExponent((ea & 0x7F) − 64)`.

**Индексные:**
- **уи (Ati)**: `ea = addr + m[reg]; m[ea & 0xF] = Addr((uint)A); m[0] = 0`.
- **уим (Sti)**: `ea = addr + m[reg]; target = ea & 0xF`;
  `src = target != 15 ? (m[15] -= 1; m[15]) : Addr((uint)A); word = M[src]`
  (перед чтением слова M15 уменьшается при `target != 15`);
  `m[target] = Addr((uint)A); A = word; m[0] = 0; R=логический`
  (в `m[target]` пишется **старое** значение A, затем A заменяется прочитанным словом).
- **счи (Ita)**: `ea = addr + m[reg]; A = m[ea & 0xF]; R=логический`.
- **счим (Its)**: `M[m[15]] = A; m[15] += 1; ea = addr + m[reg]; A = m[ea & 0xF]; m[0] = 0; R=логический`.
- **уии (Mtj)**: `dest = frame.Address & 0xF` (адрес команды с учётом C, без m[reg]);
  `m[dest] = m[reg]; m[0] = 0`.
- **сли (JPlusM)**: `dest = frame.Address & 0xF; m[dest] = Addr(m[dest] + m[reg]); m[0] = 0`.

**Управление (длинный формат):**
- **мода (Utc)**: `ea = addr + m[reg]; C = ea` (NextC = ea).
- **мод (Wtc)**: `ea = addr + m[reg]; C = M[ea]` (NextC = (uint)M[ea]).
- **уиа (Vtm)**: `m[reg] = addr; m[0] = 0`.
- **слиа (Utm)**: `m[reg] = addr + m[reg]; m[0] = 0`.
- **пб (Uj)**: `ea = addr + m[reg]; Branch(ea)`.
- **пв (Vjm)**: `m[reg] = K + (IsRightHalf ? 1 : 0); m[0] = 0; Branch(addr)`.
- **по (Uza)**: `ea = addr + m[reg]; Y = A`; переход если (аддитивный и `A & Bit41 == 0`) или
  (мультипликативный и `A & Bit48 != 0`) или (логический и `A == 0`). Если арифметическая группа
  не выбрана (`R & Mode == 0`, см. §4.2) — перехода нет (провал).
- **пе (U1a)**: `ea = addr + m[reg]; Y = A`; переход если (аддитивный и `A & Bit41 != 0`) или
  (мультипликативный и `A & Bit48 == 0`) или (логический и `A != 0`). Если арифметическая группа
  не выбрана (`R & Mode == 0`) — переход выполняется (безусловное ветвление; ТО IX §§3.21–3.22).
- **пио (Vzm)**: если `m[reg] == 0` → `Branch(addr)`.
- **пино (V1m)**: если `m[reg] != 0` → `Branch(addr)`.
- **э36 (Op36)**: как пио.
- **цикл (Vlm)**: если `m[reg] != 0`: `m[reg] += 1; Branch(addr)`.
- **стоп (Stop)**: останов (исход `Stop`).
- **выпр (Ij)**: `ProcessorException("Illegal instruction 320 выпр/iret")`.
- **рег (Mod)**: `ProcessorException("Illegal instruction 002 рег/mod")`.
- **э32/увв/э46/э47**: `ProcessorException(...)`.

`Branch(address)`: `K = address; H = false`.
`CyclicAdd(a, b) = (a + b)`; если бит 48 установлен → `(result + 1) & Bits48`.

### 4.7 Обработка экстракода

В supervisor-профиле экстракод не вызывает C#-обработчик: `EnterExtracode` сохраняет
контекст, пишет `M[14] = ea` и `M[26] = returnWord`, выбирает вектор `0x140 + opcode`
(`0o500 + код`; для опкодов `0o50–0o77` это `0x168..0x17F` = `0o550..0o577`), `0x170` (`0o560`,
опкод `0o200`) или `0x171` (`0o561`, опкод `0o210`) и переходит на него
в режиме `SupervisorMode.Extracode`. Гостевая OS Dubna исполняет обработчик с вектора.

В профиле `ProcessorProfile.Dubna` (плоская 32K-память, юнит-тесты) тот же путь ведёт себя
как незакрытая операция: `M[14] = ea`, `ea` устанавливается как исполнительный адрес,
и бросается `ProcessorException("Extracode N not implemented")`. Типизированный
`ExtracodeCall` и hosted-диспетчер удалены.

---

## 5. Арифметико-логическое устройство (АЛУ)

Фасад `Alu` делегирует подсистемам; результат публикуется через нормализацию/округление.

### 5.1 Аддитивные операции (`Add`)

Сложение/вычитание с выравниванием порядков (порт опорной реализации):

```
a = MantissaExponent(A); word = MantissaExponent(X)
применить знаки согласно negateA/negateVal (Negate)
diff = |a.Exponent − word.Exponent|
выравнять: меньший по модулю сдвигается вправо; младшие вытесняемые биты → y, roundFlag
a.Exponent = max(exponent);  a.Mantissa = m1 + m2
если денормализован → NormalizeToTheRight() с учётом roundFlag
sink.Normalize(a, y, roundFlag)
```

### 5.2 Мультипликативные операции

**Multiply:** если `A == 0 || X == 0` → нуль. Иначе
`y = a.Multiply(word.Mantissa); a.Exponent += word.Exponent − 64`;
при денормализации `NormalizeToTheRight`; `Normalize(a, y, y != 0)`.

**Divide:** признак нуля делителя: `((X ^ (X << 1)) & Bit41) == 0` → `ProcessorException("Division by zero")`.
Далее 42-битное деление мантисс (битовый алгоритм `AuDivide`, см. §5.5), коррекция
нормализации частного, `Normalize(quotient, 0, false)`.

### 5.3 Сдвиги (`Shift`)

Сдвиг пары A/Y на `nbits` (положительное — вправо, логический в старшей части):

```
Y = 0
nbits > 0: если nbits < 48 → Y = (A << (48 − nbits)) & Bits48; A = A >> nbits
           иначе Y = A >> (nbits − 48); A = 0
nbits < 0: n = −nbits; симметрично влево
```

### 5.4 Нормализация и округление

`NormalizeAndRound(a, y, roundFlag)` — публикует A/Y и генерирует переполнение:

1. Если `R & NormDisable` → пропустить нормализацию.
2. По старшим битам мантиссы (`(a.Mantissa >> 39) & 3`) выбрать ветвь (0 — нормализация
   положительной, 3 — отрицательной), вычислить сдвиг `cnt` через `HighestBit`, скорректировать
   мантиссу/порядок и перенести биты из `y`.
3. Проверить переполнение порядка (`a.Exponent & 0x8000`) → нуль.
4. Округление: `roundOnOutput = (R & RoundDisable) == 0 && roundFlag`; при округлении
   `a.Mantissa |= 1`.
5. Результат: `A = (exp & 0x7F) << 41 | (mantissa & Bits41)`, `Y = (prevY & ~Bits40) | (y & Bits40)`,
   флаг переполнения `(exp & 0x80) != 0 && (R & OvfDisable) == 0`.

При переполнении и разрешённом прерывании публикация бросает
`ProcessorException("Arithmetic overflow")`. Нормализация и округление должны соответствовать
порту опорной реализации **побитово**.

### 5.5 Битовое деление (`AuDivide`)

42-итерационный массив с восстановлением/без восстановления (TO-3 part IV, §4.16). Входы и
выход — 42-битные мантиссы в дополнительном коде. Алгоритм — точный порт: таблица выбора
действий (`+`, `−`, `s`), накопление `pos/neg`, итоговая коррекция
`(pos + (~neg & Bits42) + dpr + r1) & Bits42`. Реализация обязана давать побитово те же
результаты, что и опорный `MultiplicativeOperations.AuDivide`.

### 5.6 Битовые операции

- `Pack(val, mask)`: единичные биты маски выбирают биты значения (от младшего к старшему);
  выбранные N бит упаковываются в **старшие** разряды результата (ТО IX §3.34): младший
  выбранный бит попадает в разряд 49−N, старший — в разряд 48; остальные разряды — нули.
- `Unpack(val, mask)`: единичные биты маски указывают позиции вставки битов значения (слева направо).
- `CountOnes(word)`: `BitOperations.PopCount`.
- `HighestBit(val)`: `val == 0 ? 48 : LeadingZeroCount(val) − 15` (нумерация БЭСМ-6).

---

## 6. Память

### 6.1 `MappedMemory` (128K supervisor и плоский 32K тестовый)

Штатная память — `new MappedMemory(128 * 1024)`: 128 физических страниц по 1024 слова,
математический адрес (15 бит) транслируется через таблицу приписки RP (`ImportAssignmentGroup`),
проверяется защита операндов RZ (`ImportProtectionGroup`), адреса 1–7 в supervisor-режиме
обращаются к панельным регистрам, контрольные разряды проверяются при выборке команд и
чтении операндов с защёлкой `LastFault` и исключениями `MemoryProtectionException` /
`MemoryControlException`. Конструктор `new MappedMemory()` сохраняет плоскую 32K-модель без
приписки/защиты для юнит-тестов `Processor`/`Alu`. Буферы БРЗ/БРС/БРЧ не реализованы.

**Адрес 0.** `MappedMemory` хранит слово 0 и допускает его чтение/запись (нужно DMA/загрузке).
Исполнители команд трактуют эффективный адрес 0 как нулевой операнд: чтение даёт 0, запись
игнорируется. Выборка команды по адресу 0 запрещена (`Jump to zero`).

### 6.2 Интерфейс `IMemory`

```csharp
public interface IMemory
{
    int Size { get; }
    Word48 Read(uint address);
    void Write(uint address, Word48 word);
    ulong Fetch(uint address);
}
```

### 6.3 Границы MVP (исключено)

- БРЗ (8 регистров записи), БРС (4 слова команд), БРЧ (4 регистра операндов).
- Банковые конфликты и задержки МОЗУ как отдельная модель.

---

## 7. Аппаратное время

### 7.1 `HardwareTimeline` (наносекундный календарь)

```csharp
public readonly record struct HardwareInstant(ulong Nanoseconds);
public readonly record struct HardwareDuration(ulong Nanoseconds);
public readonly record struct HardwareEventToken { /* владелец + id */ }

public sealed class HardwareTimeline
{
    public HardwareInstant Now { get; }
    public HardwareEventToken Schedule(HardwareDuration delay, Action callback);
    public HardwareEventToken ScheduleAt(HardwareInstant time, Action callback);
    public bool Cancel(HardwareEventToken token);
    public void AdvanceTo(HardwareInstant time);
}
```

Контракт:
- Событие планируется не в прошлом (`time.Nanoseconds >= Now.Nanoseconds`), иначе исключение.
- События одного времени доставляются в порядке регистрации.
- `AdvanceTo` двигает `Now`, доставляя все события `<= time`; запрещены вложенное продвижение
  и движение времени назад.
- Ошибка callback превращается в исключение календаря с сохранением причины, но не в гостевой авост.
- Идентификаторы событий уникальны и не переиспользуются; отменённые id накапливаются и
  удаляются по достижении головы очереди.

### 7.2 Таблица таймингов (`Besm6Timing`)

Стоимость команды в наносекундах (такт = 100 нс); таблица совпадает с эталонной legacy-таблицей
`Besm6.Runtime.Profiling.Besm6Timing` (книга §3.4/§3.7 и ТО-IX для отсутствующих в книге команд):

| Класс команд | Такты | нс |
|---|---|---|
| 1 такт: знак `Avx`; `Aax/Aex/Aox`; `Ati/Sti/Ita/Its/Mtj/JPlusM`; `Xtr/Rte/Yta/Ntr`; `Utc/Wtc/Vtm/Utm` | 1 | 100 |
| Загрузка/запись `Atx/Stx/Xts/Xta`; сложение/вычитание `APlusX/AMinusX/XMinusA/Amx`; `Apx/Aux/Asx/Asn`; `Mod`; `Op46/Op47`; переходы `Uza/U1a/Uj/Vjm/Ij/Vzm/V1m/Vlm` | 2 | 200 |
| `Ext`/`Op33` (032/033) | 3 | 300 |
| Порядки `EPlusX/EMinusX/EPlusN/EMinusN`; `Arx/Acx/Anx` | 4 | 400 |
| Умножение `AMulX`; `Stop`; `Op36`; вход экстракода (`050–077`, `0200/0210`) | 7 | 700 |
| Деление `ADivX` | 12 | 1200 |
| Прочие/неизвестные (default) | 2 | 200 |

Интерфейс: `static ulong CostNs(Opcode opcode)`; константы `CycleNs = 100`,
`DefaultCostNs = 200`, `ExtracodeCostNs = 700` (7 тактов входа экстракода по ТО-IX §3.55).
Значения `002/032/033/036/046/047/Stop` соответствуют ТО-IX и эталонной legacy-таблице.

### 7.3 Детерминированный исполнительный цикл

```
while (!stopped && within limit):
    stop = cpu.Step()                        // атомарная семантика + supervisor
    instructions++
    cost = NativeIo != null ? FunctionalTickNs : Besm6Timing.CostNs(opcode)
    // в native-режиме на распознанных idle-циклах диспетчера —
    // прыжок к ближайшему событию устройства
    timeline.AdvanceTo(timeline.Now + cost)
```

> **Граница модели времени (документировано).** Нативный режим использует функциональный тик
> 250 нс на инструкцию и события устройств на `HardwareTimeline`; Dubna-профиль — таблицу
> `Besm6Timing` (§7.2). Полный потактовый микросеквенсор АУ (12-стадийное деление, банковый
> цикл МОЗУ, перекрытие стадий) — за рамками MVP. Тайминги детерминированы и не зависят от
> часов хоста; `GUEST DMIPS` в `dhrystone-os.dub` — модельная величина на этой шкале и
> гостевых часах OS Dubna, а не историческое измерение БЭСМ-6.

---

## 8. Гостевые экстракоды и нативная OS Dubna

### 8.1 Принцип

Hosted-слой C# (`Extracodes/`, `ExtracodeHandler`, `ExtracodeCall`, `ExtracodeRouting`,
`ExtracodeDispatch`) удалён. В штатном supervisor-профиле экстракод не вызывает код хоста:

```
ea = NormalizeAddress(addr + M[reg])
M[14] = ea
vector = opcode in 0o50..0o77 ? 0x140 + opcode (= 0o500 + opcode)
       : opcode == 0o200 ? 0x170 (= 0o560) : 0x171 (= 0o561)
сохранить флаги/режим и адрес возврата (M[26]), перейти на vector (Mode = Extracode)
```

Обработку экстракода выполняет **гостевая OS Dubna**: математика E50–E56, печать E64,
терминал E61/E71, диски/барабаны/карточные устройства и остальные сервисы — гостевым кодом
ОС через supervisor-векторы и `SupervisorIoController`. В профиле `ProcessorProfile.Dubna`
(плоская 32K-память, используется для юнит-тестов `Processor`/`Alu`) экстракод вне
supervisor-режима диагностируется как `ProcessorException("Extracode N not implemented")`.

### 8.2 Supervisor-режим

- `SupervisorControl` хранит режим (математический / экстракод / прерывание), флаги,
  специальные регистры и адреса возврата; `Status` управляет припиской/защитой памяти.
- Внешние прерывания доставляются на вектор `0x141` (`0o501`); внутренние (fault памяти,
  деление на ноль, переполнение, запрещённая команда) — на `0x140` (`0o500`). В `M[27]` при входе
  сохраняется адрес возврата (`K`, в `EnterInternal` — `returnWord`), а не причина прерывания:
  причина защёлкивается в `InternalInterrupts` и читается через регистр 31 (`0x1F`,
  `InternalInterrupts | Io.ReadRegister(31)`), флаги и режим сохраняются в `M[23]`.
- `InstructionExecutor.Supervisor` проверяет прерывания, исполняет общее ядро команд,
  обрабатывает привилегированные команды (`MOD`, `EXT`, `033`, `IJ`, `ATI..JPlusM`,
  supervisor-адресацию `VTM/UTM`) и передаёт экстракоды на гостевой вектор.

### 8.3 Устройства (`SupervisorIoController`)

Реализованы обмен барабанов и дисков (зоны/сектора, MS-диски), консоль, serial-терминал,
АЦПУ, ВУ-перфокарты (УПП), таймер и внешние/периферийные прерывания. События привязаны к
`HardwareTimeline` в функциональных тиках (250 нс). Плоттер, перфоратор, магнитные ленты,
OSA и DKS — заглушки/отказ.

### 8.4 Кодировки (`NativeEncoding`)

ГОСТ 10859 для УПП-перфокарт и вывода АЦПУ, KOI-7 для консоли/serial. Таблицы соответствуют
эталонной кодировке; кириллица и служебные символы поддерживаются.

### 8.5 Медиа OS Dubna

Канонические образы: `media/os-dubna/disk9.bin`, `disk11.bin`, `dubdrum1.bin`,
`dubdrum2.bin` (из `besm6/os-dubna`). Поиск каталога: `--media-dir DIR` →
`BESM6_OSDUBNA_IMAGES` → поиск `media/os-dubna` вверх от CWD/каталога сборки. Без образов
нативный запуск завершается явной ошибкой.

---

## 9. Загрузчик нативной ОС

### 9.1 Холодный старт (`NativeDubnaBoot`, `Pult`)

1. Сброс процессора; загрузка тумблеров ТР1–ТР7 пульта (`Pult`).
2. Очистка страницы 0 программой из трёх команд (ассемблируется `MinimalAssembler`).
3. Программа 9 читает 32 зоны с барабана в физические страницы 0..31.
4. Загрузка тумблеров, патч контрольной суммы диска, старт диспетчера с `PC = 0x200` (`0o1000`;
   `NativeDubnaBoot.DispatcherEntry`, точка входа `STARTDD` в OS Dubna),
   конфигурация консольного терминала, таймера и АЦПУ.
5. Если передан дек, он прикрепляется к ВУ-перфокарт; `NativeEncoding.BuildDeck` кодирует
   строки в 80 колонок × 12 рядов и добавляет конечную карту.

### 9.2 Диалог оператора (`NativeOsBootSession`)

`Prepare()` выполняет холодный старт. `RunOperator()` исполняет ОС чанками до приглашения
`W23`, вводит пустую строку, дату (`040489D`), строку `T` и ждёт `ПЛАНИРОВЩИК`. При наличии
дека и отсутствии `--no-card` вводит `A1P`, затем `01В` и ждёт завершения карточного задания
(маркер `ЗАДАЧИ` в выводе АЦПУ и `КШ01` в консоли). При `--no-card` сеанс завершается на
планировщике (`Phase = Planner`, `CardJobCompleted = false`).

### 9.3 `DubnaLoader`

```csharp
LoadResult RunNativeOs(string? deckPath, bool noCard = false,
    long instructionLimit = 0, string? mediaDirectory = null, ...);
NativeOsBootSession? NativeSession { get; }
```

`.dub` всегда читается как текст и подаётся нативной ОС как карточный дек; разбор
`JobParser`, raw-загрузка, `*assem`-загрузка, COSY-скрипты, MONSYS и `tapes/` удалены.
Бюджет по умолчанию — `NativeOsBootSession.DefaultInstructionBudget` (300 000 000).

### 9.4 `MinimalAssembler`

Оставлен для `Pult.ClearPageZeroProgram()` (программа очистки страницы 0) и юнит-тестов:
`AssembleWord` и `AssembleProgram` (двухпроходный ассемблер Madlen/БЕМШ, слово = 48 бит).

---

## 10. Композиция машины (`HardcoreMachine`)

```csharp
public sealed class HardcoreMachine
{
    public Processor Cpu { get; }
    public MappedMemory Memory { get; }
    public HardwareTimeline Timeline { get; }
    public SupervisorIoController? NativeIo { get; }
    public ProcessorProfile Profile { get; }

    public HardcoreMachine(ProcessorProfile profile = ProcessorProfile.Supervisor,
        IMemory? memory = null);
    public static HardcoreMachine CreateNativeOs(); // supervisor + 128K MappedMemory
    public void Reset();                             // сброс CPU, сохранение памяти/календаря
    public RunResult Run(long instructionLimit = 0);
    public bool Halted { get; }
    public long InstructionsExecuted { get; }
}
```

`RunResult`: `ExitCode` (`Stopped` / `LimitExceeded` / `Error`), число инструкций, итоговое `K`.
Для `ProcessorProfile.Supervisor` создаётся `SupervisorIoController`; в цикле стоимость
инструкции — `FunctionalTickNs` (250 нс), а в распознанных idle-циклах диспетчера календарь
прыгает к ближайшему событию устройства. `Program` принимает
`<deck.dub> [--limit N] [--no-card] [--printer-out FILE] [--media-dir DIR]`; `--native-os` и
`--os` — совместимые синонимы (нативный путь включён по умолчанию). `--limit` по умолчанию
300 000 000 (`0` = без лимита). `--printer-out` пишет вывод АЦПУ в файл, иначе он идёт в
stdout вместе с консолью; диагностика `[native-os] ...` — в stderr. Код возврата 0 — только
для `Stopped` (успешный сеанс/завершённое карточное задание или планировщик).

---

## 11. Обработка ошибок

| Исключение | Условие | Трактовка |
|---|---|---|
| `ProcessorException("Division by zero")` | деление на ноль | прерывание supervisor / перехват |
| `ProcessorException("Arithmetic overflow")` | переполнение порядка | прерывание supervisor / перехват |
| `ProcessorException("Illegal instruction ...")` | запрещённая/привилегированная команда | гостевой авост/сигнал |
| `ProcessorException("Unknown instruction N")` | неизвестный опкод | гостевой авост/сигнал |
| `MemoryProtectionException` / `MemoryControlException` | RP/RZ/контрольные разряды | memory fault с защёлкой `LastFault` |
| `Extracode N not implemented` | экстракод в Dubna-профиле вне supervisor | ошибка тестового профиля |

**Перехват (`Intercept`)**: при `InterceptCount > 0` и сообщении «Arithmetic overflow» /
«Division by zero» → `InterceptCount--`, `K = InterceptAddress & 0x7FFF`, `H = false`,
`CActive = false`, `C = 0`; ошибка не пробрасывается.

---

## 12. Порядок исполнения (последовательность)

```mermaid
sequenceDiagram
    participant H as Program
    participant L as DubnaLoader
    participant S as NativeOsBootSession
    participant M as HardcoreMachine
    participant I as SupervisorIoController
    participant C as Processor
    H->>L: RunNativeOs(deck, noCard, limit, mediaDir)
    L->>S: Create + Prepare (NativeDubnaBoot)
    S->>M: PowerOn / ClearPageZero / Program9 / StartDispatcher
    L->>S: RunOperator(budget)
    loop чанки до планировщика/завершения
        S->>M: Run(before + chunk)
        M->>C: Step() (supervisor CPU)
        M->>I: события/устройства на HardwareTimeline
        C->>C: экстракод -> гостевой supervisor-вектор
        S->>I: консоль/перфокарты по состоянию диалога
    end
    S-->>L: Phase, PrinterText, инструкции
    L-->>H: LoadResult + NativeSession
```

---

## 13. Стратегия тестирования

1. **Конверсии**: `Word48.ToDouble/FromDouble`, `ToOctal/FromOctal`, переполнение.
2. **Декодирование**: `InstructionCodec` — короткий/длинный формат, X-расширение, границы.
3. **АЛУ**: аддитивные/мультипликативные операции, нормализация/округление/переполнение,
   деление на ноль.
4. **Память**: плоский 32K-вариант (адрес 0, контрольные разряды); 128K supervisor —
   RP-трансляция, закрытая страница 0, RZ-защита, панельные регистры, memory fault.
5. **Supervisor/экстракоды**: переход экстракода на гостевой вектор, `M[14]`, режим.
6. **Календарь**: порядок событий, отмена, запрет движения назад.
7. **Машина**: native supervisor 128K, функциональный тик, Run limit/Stop/Reset; Dubna-профиль
   с табличным таймингом; `MinimalAssembler`.
8. **Сквозные нативные прогоны**: `examples/{hello,sum,max,raw}.dub` →
   `HELLO/SUM10/MAX7/RAW`; `decks/hello.dub` → `HELLO FROM OS DUBNA`;
   `fortran/algol/assem.dub` → `HELLO, WORLD!`; `dhrystone-os.dub` → `ALL 18 CONTROL VALUES
   MATCH`, `DHRYSTONE GUEST CPU SECONDS: 1.5000`, `DHRYSTONE GUEST DMIPS: 1.897173`;
   `--no-card` → планировщик.
9. **Регрессия/CI**: `tests/Besm6.Hardcore.Checks` (`verify.ps1`/`verify.sh`, `--fast`
   пропускает тяжёлые нативные деки), `.github/workflows/ci.yml`; ручные проверки — в
   [AGENTS.md](AGENTS.md).

---

## 14. За рамками MVP (план развития)

| Функция | Примечание |
|---|---|
| БРЗ/БРС/БРЧ, банковый цикл МОЗУ | без буферов и банковых конфликтов |
| Потактовый микросекувенсор АУ | детерминированный функциональный тик/таблица вместо стадий |
| Плоттер, перфоратор, магнитные ленты, OSA, DKS | заглушки/отказ |
| Полная периферия OS Dubna | минимальный `SupervisorIoController` покрывает диски/барабаны, консоль, АЦПУ, УПП, таймер |
| Собственная компиляция Fortran/Algol на хосте | выполняется гостевыми компиляторами внутри OS Dubna |
| Hosted-деки (`bemsh`, Pascal Dhrystone, FOREX) | не предназначены для нативной карточной ОС; в `hardcore/examples/` не входят |

---

## 15. Трассируемость требований

| Требование MVP | Раздел SDD |
|---|---|
| HardwareTimeline (нс-календарь) и детерминированное время | §7.1–§7.3, §12 |
| Processor + Alu | §4, §5, §7.3 |
| MappedMemory 128K supervisor (RP/RZ/панель/faults) | §6 |
| Supervisor CPU и гостевые векторы экстракодов; OS Dubna | §8, §9 |
| DubnaLoader: `.dub` как карточный дек; `--no-card` | §9 |
| `--limit`, `--printer-out`, `--media-dir`, `media/os-dubna` | §7.3, §9, §10 |
| Исключено: hosted-экстракоды, функциональная симуляция, TUI, графика | §1.3, §14 |
