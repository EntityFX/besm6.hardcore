# AGENTS.md

Guidance for AI coding agents working in this repository (BESM-6 «Hardcore»).

## Project

Minimal, self-contained C#/.NET 8 emulator of the Soviet **BESM-6** computer.

- **Hardware-only mode**: deterministic nanosecond event calendar (`HardwareTimeline`) and
  per-opcode timing table (`Besm6Timing`); no functional/tick simulation, no TUI/graphics.
- **Flat 32K mapped memory** with 50-bit control words; no БРЗ/БРС buffering or page assignment.
- **Loads `.dub` jobs**: raw words, `*assem` (Madlen + БЕМШ assembler) and toolchain jobs
  (`*execute`: Fortran, Algol, BEMSH, FOREX, Pascal) via MONSYS boot from `tapes/`.
- **Hosted extracodes E50–E76** (`Extracodes/`): math/parse/format, GOST print, KOI-7 terminal,
  COSY/tape/drum/disk storage, system services, E67 watchpoints.
- **Guest clock** (`--guest-clock`): CTIME/STIME quantized to 20 ms from `HardwareTimeline.Now`.
- **Independent codebase**: no `ProjectReference` or source dependency on `src/Besm6.*`,
  no external NuGet packages.

## Layout

| Path | Responsibility |
|---|---|
| `src/Besm6.Hardcore/Architecture/` | `Word48`, `MantissaExponent`, `MemoryWord50`, `Opcode`, `InstructionCodec`, contracts (`IMemory`, `IRegisters`, `IRegisterOps`, `IAlu`) |
| `src/Besm6.Hardcore/Arithmetic/` | ALU facade + additive/multiplicative/shift/normalization operations |
| `src/Besm6.Hardcore/Cpu/` | `Processor` facade, `ProcessorState`, `DebugWatch` (E67 watchpoints) |
| `src/Besm6.Hardcore/Execution/` | fetch/decode/dispatch/finalize, per-group instruction executors, `ExecutionFrame` |
| `src/Besm6.Hardcore/Memory/` | `MappedMemory` (flat 32K, control bits) |
| `src/Besm6.Hardcore/Timing/` | `HardwareTimeline`, `HardwareInstant`/`HardwareDuration`, `Besm6Timing` |
| `src/Besm6.Hardcore/Extracodes/` | hosted OS/device services E50–E76 (math, print, terminal, storage, system) |
| `src/Besm6.Hardcore/Loading/` | `JobParser`, `MinimalAssembler`, `DubnaLoader`, `MonsysBootstrapper`, `TapeMountService` |
| `src/Besm6.Hardcore/Storage/` | `TapeImage`, `CosyCodec` (COSY, KOI-7) |
| `src/Besm6.Hardcore/Machine/` | `HardcoreMachine` (composition + hardware run loop), `RunResult` |
| `src/Besm6.Hardcore/Program.cs` | minimal CLI host: `<job.dub> [--limit N] [--guest-clock]` |
| `examples/` | `.dub` samples (raw/`*assem` and toolchain) |
| `tapes/` | tape images required by toolchain jobs (`monsys.9`, `librar.12`, `librar.37`, `bemsh.739`, `b.7`) |

## Build and run (from repository root, so `tapes/` is found)

```bash
dotnet build Besm6.Hardcore.sln -c Release

dotnet run --project src/Besm6.Hardcore -c Release -- examples/hello.dub      # HELLO
dotnet run --project src/Besm6.Hardcore -c Release -- examples/sum.dub        # SUM10
dotnet run --project src/Besm6.Hardcore -c Release -- examples/fortran.dub    # HELLO, WORLD!
dotnet run --project src/Besm6.Hardcore -c Release -- examples/dhrystone.dub
dotnet run --project src/Besm6.Hardcore -c Release -- examples/dhrystone-dmips.dub --guest-clock
```

- `--limit N` — instruction limit (default 50 000 000; `0` = unlimited).
- Tape directory: `BESM6_PATH` env → upward search for `tapes/` from CWD/AppContext →
  fallback `tapes`. Run toolchain examples from the repository root.

## Required verification after any change

1. `dotnet build Besm6.Hardcore.sln -c Release` — **0 errors, 0 warnings**.
2. `examples/hello.dub` → `HELLO`; `sum.dub` → `SUM10`; `max.dub` → `MAX7`; `raw.dub` → `RAW`.
3. Toolchain: `examples/fortran.dub` contains `HELLO, WORLD!`; `algol.dub`, `assem.dub`,
   `bemsh.dub` exit 0.
4. Dhrystone:
   - `dhrystone.dub` → exit 0, `TR1LOC:`;
   - `dhrystone-forex.dub` → exit 0, `ALL 18 CONTROL VALUES MATCH`, `ALL 4 STRING VALUES MATCH: YES`;
   - `dhrystone-dmips.dub --guest-clock` → `ALL 18 CONTROL VALUES MATCH`, `GUEST DMIPS:` (> 0);
   - same without `--guest-clock` → `ALL 18 CONTROL VALUES MATCH`, `DMIPS UNAVAILABLE`.
5. When changing instruction/ALU semantics, verify against the reference emulator (sibling
   `besm6.net`/`dubna` if available) or state the expected deviation in the PR/commit.

## Architecture rules

- **Keep it minimal.** No bloat, new dependencies, projects, or unnecessary abstractions.
  Prefer small, local fixes; preserve existing public contracts used by `Program`,
  `DubnaLoader`, `HardcoreMachine`, `ExtracodeHandler`, `TapeImage`, `TapeMountService`.
- **Single source of truth for semantics.** Instruction semantics live in `Cpu/` + `Execution/`
  and `Arithmetic/` only. `Timing/` and `Machine/` contain no instruction semantics.
  `Extracodes/` is the hosted OS/host side and must not duplicate ALU math.
- **Opcode classification** is centralized in `Architecture/Opcode.cs` (`OpcodeFamilies.Of`);
  use `Constants` masks/index constants instead of magic numbers.
- **Memory address 0**: instruction load/store treat it as zero operand and fetch throws
  `Jump to zero`, but `MappedMemory` stores word 0 for DMA/E70 (MONSYS needs it). Do not
  "fix" this without checking the reference.
- **Time**: per-opcode costs come from `Besm6Timing.CostNs`; guest CTIME/STIME is
  `(HardwareTimeline.Now.Nanoseconds / 20_000_000) * 0.02` when `GuestClockEnabled`.
  Host wall clock is not used for guest time; date word is fixed (04.07.2024 23:45:56)
  to match reference listings.
- **Loader paths**: raw words and `*assem` use the minimal assembler; everything else
  (`*execute` or no program image) writes a COSY script to drum #1, mounts `tapes/`, boots
  MONSYS and runs. Toolchain support requires `tapes/` present.
- **Encoding**: Cyrillic comments and docs are normal. Keep `net8.0`, `Nullable enable`,
  `ImplicitUsings enable`, no new packages.

## Known limitations / roadmap

- Extracodes are currently served by the hosted C# layer `Extracodes/`. The intended target
  (not yet implemented) is having the **guest OS handle extracodes** via supervisor vectors
  and a minimal device controller, then removing the hosted layer.
- Canonical native OS media (`media/os-dubna/*.bin`) are not in this repository; toolchain
  works from bundled `tapes/` via MONSYS.
- `E70`/`E57` storage is hosted/minimal (no full Dubna filesystem); plotter/puncher are
  no-op; `E67` watchpoints are implemented for MONSYS/toolchain compatibility.
- DMIPS values differ slightly from the reference emulator because timing is a per-opcode
  table, not the reference cycle model.
- Documentation: `README.md` (current), `SDD.md` + `ARCHITECTURE.md` (design, partly
  historical), `REVIEW.md` (historical review snapshot), `PROCESSOR_REVIEW.md` (processor
  design review and applied fixes). Keep `README.md` current when behavior changes.
