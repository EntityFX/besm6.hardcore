# БЭСМ-6 «Hardcore» — минимальная реализация

Независимая кодовая база минимального эмулятора БЭСМ-6: только Hardware-режим (наносекундный
календарь), загрузка `.dub`-заданий (raw, `*assem` и toolchain `*execute` через MONSYS),
hosted-экстракоды. Архитектура — минимальная, но достаточная для запуска `.dub`-программ.

> **Статус:** сборка проходит (0 ошибок, 0 предупреждений). Raw/`*assem`-примеры и
> toolchain-`.dub` (`fortran`, `algol`, `assem`, `bemsh`, `dhrystone`, `dhrystone-forex`)
> исполняются; вывод toolchain-заданий совпадает с эталонным эмулятором.

## Состав репозитория

| Путь | Назначение |
|---|---|
| `src/Besm6.Hardcore/` | Исходный код (C#/.NET 8, без внешних зависимостей): `Architecture/`, `Arithmetic/`, `Cpu/`, `Execution/`, `Memory/`, `Timing/`, `Extracodes/`, `Loading/`, `Storage/`, `Machine/`, `Program.cs` |
| `tapes/` | Образы лент (MONSYS, библиотеки, BEMSH, B); нужны для toolchain-`.dub` |
| `examples/` | Примеры: `hello`, `sum`, `max`, `raw` (raw/`*assem`); `fortran`, `algol`, `assem`, `bemsh`, `dhrystone`, `dhrystone-forex` (toolchain через MONSYS) |
| [SDD.md](SDD.md) | Спецификация проектирования: типы, команды, АЛУ, память, календарь, экстракоды, формат `.dub`, API |
| [ARCHITECTURE.md](ARCHITECTURE.md) | Архитектурное описание: слои, границы, последовательности, модель времени |
| [REVIEW.md](REVIEW.md) | Архитектурный ревью (исторический срез): соответствие, проверки, ограничения, объём кода |

## Сборка и запуск

```bash
dotnet build Besm6.Hardcore.sln -c Release

# raw / *assem
dotnet run --project src/Besm6.Hardcore -c Release -- examples/hello.dub      # HELLO
dotnet run --project src/Besm6.Hardcore -c Release -- examples/sum.dub        # SUM10

# toolchain через MONSYS (ленты ищутся в ./tapes или задаются BESM6_PATH)
dotnet run --project src/Besm6.Hardcore -c Release -- examples/fortran.dub    # HELLO, WORLD!
dotnet run --project src/Besm6.Hardcore -c Release -- examples/dhrystone.dub  # Dhrystone 2.1, 5000 проходов
```

Опция `--limit N` ограничивает число инструкций (по умолчанию 20 000 000; `0` — без лимита).

## Проверка

- Сборка: 0 ошибок, 0 предупреждений.
- Ядро (АЛУ, команды, память, календарь) сверено дифференциально с эталонным эмулятором.
- Toolchain-задания (`assem`, `fortran`, `algol`, `bemsh`, `forex`, `ftn`, `madlen`, `pascal`)
  дают вывод, совпадающий с эталоном.
- Dhrystone: `dhrystone.dub` (Pascal) и `dhrystone-forex.dub` печатают
  `ALL 18 CONTROL VALUES MATCH...`; `dhrystone-dmips.dub` — то же, но без рейтинга DMIPS
  (гостевые часы CTIME в минимальной машине не включены).
