# БЭСМ-6 «Hardcore» — минимальная реализация

Независимая кодовая база минимального эмулятора БЭСМ-6 (C#/.NET 8): нативный запуск
гостевой **OS Dubna** на supervisor-процессоре с 128K-памятью, реальным контроллером
устройств и обработкой экстракодов через supervisor-векторы. Текстовый `.dub`-дек
подаётся ОС как карточное задание. Hosted C#-слой экстракодов (`Extracodes/`) удалён.

**Модель времени.** Инструкции атомарны; `HardwareTimeline` — детерминированный
наносекундный календарь. В нативном режиме 1 инструкция = 1 функциональный тик
эталонной модели (250 нс), к которому привязаны таймеры и события устройств.
`Besm6Timing` (100 нс/такт) сохранён для Dubna-профиля `Processor`/ALU-тестов.
Потактового микросекувенсора, перекрытий стадий и банковых конфликтов нет.

> **Статус:** сборка `-c Release` проходит с 0 ошибок / 0 предупреждений;
> `verify.ps1` / `verify.sh` — все проверки зелёные. Приёмочные деки
> `examples/{hello,sum,max,raw}.dub` печатают `HELLO`, `SUM10`, `MAX7`, `RAW`;
> `examples/{fortran,algol,assem}.dub` и `examples/decks/hello.dub` печатают
> `HELLO, WORLD!` / `HELLO FROM OS DUBNA`; `examples/dhrystone-os.dub` —
> `ALL 18 CONTROL VALUES MATCH`, `DHRYSTONE GUEST CPU SECONDS: 1.5000`,
> `DHRYSTONE GUEST DMIPS: 1.897173`.

## Документы

| Файл | Назначение |
|---|---|
| [SDD.md](SDD.md) | Спецификация проектирования: семантика команд, АЛУ, память, supervisor, нативная OS Dubna, загрузчик, тестирование, границы. |
| [ARCHITECTURE.md](ARCHITECTURE.md) | Архитектурное описание: слои, границы ответственности, последовательности исполнения, модель времени. |
| [REVIEW.md](REVIEW.md) | **Исторический снимок** архитектурного ревью на 27 декабря 2026 (не текущее состояние). |
| [RESEARCH_REVIEW.md](RESEARCH_REVIEW.md) | **Исторический снимок** независимого научного обзора на 27 декабря 2026 и его замечаний. |
| [PROCESSOR_REVIEW.md](PROCESSOR_REVIEW.md) | Оценка дизайна процессора и применённые исправления. |
| [AGENTS.md](AGENTS.md) | Практические правила и обязательные проверки для агентов-разработчиков. |
| [examples/](examples/) | Нативные карточные деки: `hello`, `sum`, `max`, `raw`, `fortran`, `algol`, `assem`, `decks/hello`, `dhrystone-os`. |
| [media/os-dubna/](media/os-dubna/) | Канонические образы OS Dubna (`disk9.bin`, `disk11.bin`, `dubdrum1.bin`, `dubdrum2.bin`) из `besm6/os-dubna`. |
| [LICENSE](LICENSE) | MIT. |

## Состав

Входит:
- `HardwareTimeline` — детерминированный наносекундный календарь событий;
- `Processor` + `Alu` — семантика команд БЭСМ-6, адресная модификация, режимы, перехват;
- `SupervisorControl` — supervisor-режим (математический/экстракод/прерывание),
  supervisor-векторы экстракодов `0x140 + код` (`0o500 + код`, опкоды `0o50–0o77`) и
  `0x170`/`0x171` (`0o560`/`0o561`, опкоды `0o200`/`0o210`);
- `MappedMemory` — 128K supervisor-память с припиской страниц (RP), защитой операндов (RZ),
  панельными регистрами 1–7, контрольными разрядами и memory faults; плоский 32K-вариант
  сохранён для юнит-тестов `Processor`/`Alu`;
- `SupervisorIoController` — минимальный контроллер устройств: барабаны, диски, консоль,
  serial-терминал, АЦПУ, ВУ-перфокарты, таймер, прерывания;
- `NativeDubnaBoot` / `NativeOsBootSession` / `Pult` — холодный старт OS Dubna по эталонной
  хореографии (очистка страницы 0, программа 9, ТР1–ТР7, патч контрольной суммы,
  диспетчер), диалог оператора, подача карточного дека;
- `DubnaLoader` — запуск `.dub`-дека как карточного задания OS Dubna (или только до
  планировщика при `--no-card`);
- `MinimalAssembler` — минимальный ассемблер для программы 9 пульта (`Pult`) и юнит-тестов;
- `Program` — минимальный CLI: `<deck.dub> [--limit N] [--no-card] [--printer-out FILE] [--media-dir DIR]`.

**Экстракоды.** Отдельного hosted-обработчика в C# нет: экстракод на supervisor-процессоре
сохраняет контекст и переходит на гостевой вектор, а обработку выполняет гостевая OS Dubna
(математика, печать, консоль, диски/барабаны, карточные задания). В DUBNА-профиле
`Processor` экстракод вне supervisor-режима диагностируется как нереализованный.

**Медиа.** Для нативного запуска нужны образы из `media/os-dubna/`:
`disk9.bin`, `disk11.bin`, `dubdrum1.bin`, `dubdrum2.bin`. Поиск: `--media-dir DIR` →
`BESM6_OSDUBNA_IMAGES` → поиск `media/os-dubna` вверх от CWD/каталога сборки.

**О `GUEST DMIPS`.** Нативный `dhrystone-os.dub` измеряет время по гостевым часам OS Dubna
на детерминированной модели таймера (1 инструкция = 1 функциональный тик 250 нс). Это
модельная величина, а не измерение реальной БЭСМ-6.

Не входит / текущие ограничения:
- функциональная симуляция (тик-время), TUI, CLI-фреймворк, графика/визуализация;
- потактовый микросекувенсор АЛУ, банковый цикл МОЗУ, БРЗ/БРС/БРЧ;
- плоттер, перфоратор, магнитные ленты/OSA/DKS — заглушки/отказ;
- собственная компиляция Fortran/Algol/Pascal на хосте: её выполняют гостевые
  компиляторы внутри OS Dubna при карточном задании;
- hosted-деки (`bemsh.dub`, Pascal `dhrystone.dub`, `dhrystone-forex.dub`) не
  предназначены для нативной карточной ОС и в `hardcore/examples/` не входят.

## Сборка и запуск

Из каталога `hardcore/` (медиа лежит в `hardcore/media/os-dubna/`):

```bash
cd hardcore
dotnet build Besm6.Hardcore.sln -c Release
dotnet run --project src/Besm6.Hardcore -c Release -- examples/hello.dub
dotnet run --project src/Besm6.Hardcore -c Release -- examples/sum.dub
dotnet run --project src/Besm6.Hardcore -c Release -- examples/decks/hello.dub
dotnet run --project src/Besm6.Hardcore -c Release -- examples/dhrystone-os.dub --printer-out out.txt
dotnet run --project src/Besm6.Hardcore -c Release -- --no-card
```

Из корня репозитория:

```bash
dotnet build hardcore/Besm6.Hardcore.sln -c Release
dotnet run --project hardcore/src/Besm6.Hardcore -c Release -- hardcore/examples/hello.dub
dotnet run --project hardcore/src/Besm6.Hardcore -c Release -- hardcore/examples/fortran.dub
```

Нативный путь включён по умолчанию; `--native-os` / `--os` оставлены совместимыми
синонимами. `--limit N` задаёт бюджет инструкций (по умолчанию 300 000 000; `0` = без
лимита), `--no-card` доводит загрузку только до планировщика, `--printer-out FILE`
пишет вывод АЦПУ в файл, `--media-dir DIR` задаёт каталог образов OS Dubna.

## Проверка

- Сборка: 0 ошибок, 0 предупреждений.
- `examples/{hello,sum,max,raw}.dub` → `HELLO`, `SUM10`, `MAX7`, `RAW`; выходят с кодом 0.
- `examples/decks/hello.dub` → `HELLO FROM OS DUBNA`; `examples/fortran.dub`,
  `examples/algol.dub`, `examples/assem.dub` → `HELLO, WORLD!`; код 0.
- `examples/dhrystone-os.dub` → `ALL 18 CONTROL VALUES MATCH`,
  `DHRYSTONE GUEST CPU SECONDS: 1.5000`, `DHRYSTONE GUEST DMIPS: 1.897173`; код 0.
- `--no-card` доходит до `ПЛАНИРОВЩИК`, карточное задание не запускается.
- `verify.ps1` / `verify.sh` (`--fast` пропускает тяжёлые нативные деки) запускает
  `tests/Besm6.Hardcore.Checks`: Word48/InstructionCodec/Alu/HardwareTimeline,
  supervisor-векторы, 128K-память RP/RZ/панель/faults, MinimalAssembler, нативные
  загрузки OS Dubna и Dhrystone. CI: `.github/workflows/ci.yml`.
- Актуальный объём кода — см. подсчёт файлов `src/Besm6.Hardcore/**/*.cs` (число строк
  здесь намеренно не фиксируется).

## Трассируемость требований

| Требование | Раздел SDD |
|---|---|
| Hardware-модель: HardwareTimeline + функциональный тик/тайминги | §7.1–§7.3, §12 |
| Processor + Alu | §4, §5, §7.3 |
| MappedMemory: 128K supervisor (RP/RZ/панель/faults) | §6 |
| Supervisor CPU, гостевые векторы экстракодов, OS Dubna | §8 |
| DubnaLoader: `.dub` как карточный дек, `--no-card` | §9 |
| `--limit`, `--printer-out`, `--media-dir`, `media/os-dubna` | §7.3, §9, §10 |
| Исключено: hosted-экстракоды, функциональная симуляция, TUI, графика | §1.3, §14 |
