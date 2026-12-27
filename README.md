# БЭСМ-6 «Hardcore» — минимальная реализация

Независимая кодовая база минимального эмулятора БЭСМ-6: только Hardware-режим (наносекундный
календарь), загрузка `.dub`-заданий (raw, `*assem` и toolchain `*execute` через MONSYS),
hosted-экстракоды, гостевые часы CTIME/STIME. Архитектура — минимальная, но достаточная для
запуска `.dub`-программ.

> **Статус:** сборка проходит (0 ошибок, 0 предупреждений). Raw/`*assem`-примеры и
> toolchain-`.dub` (`fortran`, `algol`, `assem`, `bemsh`, `dhrystone`, `dhrystone-forex`)
> исполняются; вывод toolchain-заданий совпадает с эталонным эмулятором.

## Состав репозитория

| Путь | Назначение |
|---|---|
| `src/Besm6.Hardcore/` | Исходный код (C#/.NET 8, без внешних зависимостей), 7100 строк в 57 файлах: `Architecture/`, `Arithmetic/`, `Cpu/`, `Execution/`, `Memory/`, `Timing/`, `Extracodes/`, `Loading/`, `Storage/`, `Machine/`, `Program.cs` |
| `tapes/` | Образы лент (MONSYS, библиотеки, BEMSH, B); нужны для toolchain-`.dub` |
| `examples/` | Примеры: `hello`, `sum`, `max`, `raw` (raw/`*assem`); `fortran`, `algol`, `assem`, `bemsh`, `dhrystone`, `dhrystone-forex`, `dhrystone-dmips`, `dhrystone-baseline-ftn` (toolchain через MONSYS) |
| [SDD.md](SDD.md) | Спецификация проектирования: типы, команды, АЛУ, память, календарь, экстракоды, формат `.dub`, API |
| [ARCHITECTURE.md](ARCHITECTURE.md) | Архитектурное описание: слои, границы, последовательности исполнения, модель времени |
| [REVIEW.md](REVIEW.md) | Архитектурный ревью (исторический срез): соответствие, проверки, ограничения, объём кода |
| [PROCESSOR_REVIEW.md](PROCESSOR_REVIEW.md) | Оценка дизайна процессора (god classes, паттерны, SOLID) и применённые исправления |
| [RESEARCH_REVIEW.md](RESEARCH_REVIEW.md) | Независимый обзор научного исследователя: вердикт и обоснование |

## Сборка и запуск

```bash
dotnet build Besm6.Hardcore.sln -c Release

# raw / *assem
dotnet run --project src/Besm6.Hardcore -c Release -- examples/hello.dub      # HELLO
dotnet run --project src/Besm6.Hardcore -c Release -- examples/sum.dub        # SUM10

# toolchain через MONSYS (ленты ищутся в ./tapes или задаются BESM6_PATH)
dotnet run --project src/Besm6.Hardcore -c Release -- examples/fortran.dub    # HELLO, WORLD!
dotnet run --project src/Besm6.Hardcore -c Release -- examples/dhrystone.dub  # Dhrystone 2.1, 5000 проходов

# гостевые часы CTIME/STIME (квантование 20 мс по наносекундному календарю)
dotnet run --project src/Besm6.Hardcore -c Release -- examples/dhrystone-dmips.dub --guest-clock --limit 200000000
```

Опция `--limit N` ограничивает число инструкций (по умолчанию 50 000 000; `0` — без лимита).

## Проверка

- Сборка: 0 ошибок, 0 предупреждений.
- Ядро (АЛУ, команды, память, календарь) сверено дифференциально с эталонным эмулятором.
- Toolchain-задания (`assem`, `fortran`, `algol`, `bemsh`, `forex`, `ftn`, `madlen`, `pascal`)
  дают вывод, совпадающий с эталоном.
- Dhrystone: `dhrystone.dub` (Pascal) и `dhrystone-forex.dub` печатают
  `ALL 18 CONTROL VALUES MATCH...`; `dhrystone-dmips.dub --guest-clock` печатает
  `GUEST CPU SECONDS: 1.6800` и `GUEST DMIPS: 1.693905`.
- Архитектурная чистка и ревью процессора: 7195 → 7100 строк C# (57 файлов), мёртвый код и
  дубли удалены, watchpoints вынесены из `ProcessorState`, классификация опкодов централизована;
  см. [PROCESSOR_REVIEW.md](PROCESSOR_REVIEW.md).
