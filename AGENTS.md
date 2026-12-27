# AGENTS.md

Guidance for AI coding agents working in this repository (BESM-6 «Hardcore»).

## Project

Minimal, self-contained C#/.NET 8 emulator of the Soviet **BESM-6** computer.

- **Native OS Dubna is the only `.dub` execution path** (default; `--native-os`/`--os` are
  compatibility aliases). A text `.dub` deck is fed as a card job to guest OS Dubna on a
  supervisor CPU. Extracodes are handled by the guest OS through supervisor vectors
  (`0x140 + opcode`, `0x170/0x171`); there is no hosted C# extracode layer (`Extracodes/` was
  removed, `ExtracodeDispatch`/`ExtracodeRouting` are gone).
- **Hardware model with deterministic timeline**: instructions are atomic; in native mode
  1 instruction = 1 functional tick (`SupervisorIoController.FunctionalTickNs`, 250 ns) with
  device events on `HardwareTimeline`. `Besm6Timing.CostNs` (100 ns/cycle, 7-cycle extracode
  entry) is kept for the `ProcessorProfile.Dubna` test profile. No per-cycle microsequencer,
  stage overlap or bank-conflict model; no TUI/graphics.
- **128K supervisor memory**: `MappedMemory` supports RP page assignment, RZ operand protection,
  panel registers 1–7, 50-bit control words and memory faults. The flat 32K constructor is kept
  for `Processor`/ALU unit tests.
- **Devices**: `Devices/SupervisorIoController` (drums/disks, console, serial terminal, printer,
  card reader, timer, interrupts) and `NativeEncoding` (GOST cards/printer, KOI-7). Plotter,
  puncher, tape/OSA/DKS devices are stubs/refusals.
- **Loader**: `DubnaLoader.RunNativeOs` boots OS Dubna (`NativeDubnaBoot`/`Pult`,
  `NativeOsBootSession`), reaches the planner, runs the dialogue and attaches the card deck.
  `MinimalAssembler` is kept for `Pult` (page-zero clearing program) and unit tests.
- **Media**: canonical OS Dubna images live in `media/os-dubna/` (`disk9.bin`, `disk11.bin`,
  `dubdrum1.bin`, `dubdrum2.bin`, copied from `besm6/os-dubna`). Search order:
  `--media-dir DIR` → `BESM6_OSDUBNA_IMAGES` → upward `media/os-dubna` from CWD/AppContext.
- **Independent codebase**: no `ProjectReference` or source dependency on `src/Besm6.*`,
  no external NuGet packages. Local snapshot is self-contained (`LICENSE`, `.gitignore`,
  `media/os-dubna/`, `examples/`).

## Layout

| Path | Responsibility |
|---|---|
| `src/Besm6.Hardcore/Architecture/` | `Word48`, `MantissaExponent`, `MemoryWord50`, `Opcode`, `InstructionCodec`, supervisor contracts/state |
| `src/Besm6.Hardcore/Arithmetic/` | ALU facade + additive/multiplicative/shift/normalization operations |
| `src/Besm6.Hardcore/Cpu/` | `Processor` facade, `ProcessorState`, `SupervisorControl` |
| `src/Besm6.Hardcore/Execution/` | fetch/decode/dispatch/finalize, per-group instruction executors, supervisor dispatch |
| `src/Besm6.Hardcore/Memory/` | `MappedMemory` (128K supervisor / flat 32K), `PhysicalMemory` |
| `src/Besm6.Hardcore/Timing/` | `HardwareTimeline`, `HardwareInstant`/`HardwareDuration`, `Besm6Timing` |
| `src/Besm6.Hardcore/Devices/` | `SupervisorIoController`, `NativeEncoding` |
| `src/Besm6.Hardcore/Loading/` | `DubnaLoader`, `NativeOsBootSession`, `NativeDubnaBoot`, `Pult`, `MinimalAssembler` |
| `src/Besm6.Hardcore/Machine/` | `HardcoreMachine` (composition + run loop), `RunResult` |
| `src/Besm6.Hardcore/Program.cs` | minimal CLI host: `<deck.dub> [--limit N] [--no-card] [--printer-out FILE] [--media-dir DIR]` |
| `examples/` | Native card decks: `hello` (`HELLO`), `sum` (`SUM10`), `max` (`MAX7`), `raw` (`RAW`), `fortran`/`algol`/`assem`/`decks/hello`, `dhrystone-os` |
| `media/os-dubna/` | Canonical OS Dubna disk/drum images |

## Build and run (from `hardcore/` or repository root)

```bash
dotnet build hardcore/Besm6.Hardcore.sln -c Release

dotnet run --project hardcore/src/Besm6.Hardcore -c Release -- hardcore/examples/hello.dub
dotnet run --project hardcore/src/Besm6.Hardcore -c Release -- hardcore/examples/sum.dub
dotnet run --project hardcore/src/Besm6.Hardcore -c Release -- hardcore/examples/fortran.dub
dotnet run --project hardcore/src/Besm6.Hardcore -c Release -- hardcore/examples/decks/hello.dub
dotnet run --project hardcore/src/Besm6.Hardcore -c Release -- hardcore/examples/dhrystone-os.dub --printer-out out.txt
dotnet run --project hardcore/src/Besm6.Hardcore -c Release -- --no-card
```

From `hardcore/` itself use `examples/...` paths. Native path is default; `--native-os`/`--os`
are accepted aliases. Flags: `--limit N` (default 300 000 000; `0` = unlimited), `--no-card`
(stop at planner prompt), `--printer-out FILE`, `--media-dir DIR`. `BESM6_OSDUBNA_IMAGES`
overrides media location. `--guest-clock`, hosted MONSYS/toolchain and `tapes/` are gone.

## Required verification after any change

0. From `hardcore/`: `./verify.ps1` (or `./verify.sh`; `--fast` skips slow native toolchain/
   Dhrystone decks) runs the `tests/Besm6.Hardcore.Checks` suite; CI runs the same checks.
1. `dotnet build hardcore/Besm6.Hardcore.sln -c Release` (or from `hardcore/`) — **0 errors,
   0 warnings**.
2. `examples/hello.dub` → `HELLO`; `sum.dub` → `SUM10`; `max.dub` → `MAX7`; `raw.dub` → `RAW`
   (all exit 0, native default without extra flags).
3. `examples/decks/hello.dub` → `HELLO FROM OS DUBNA`; `fortran.dub`, `algol.dub`,
   `assem.dub` → `HELLO, WORLD!`; exit 0.
4. `examples/dhrystone-os.dub` → exit 0, `ALL 18 CONTROL VALUES MATCH`,
   `DHRYSTONE GUEST CPU SECONDS: 1.5000`, `DHRYSTONE GUEST DMIPS: 1.897173`.
5. `--no-card` reaches `ПЛАНИРОВЩИК` (phase=Planner, card-job=False). Spot-check 2–3 decks
   against reference `besm6 os --job ... --printer-out` (output/instruction counts).
6. When changing instruction/ALU semantics, verify against the reference emulator (sibling
   `besm6.net`/`dubna` if available) or state the expected deviation in the PR/commit.

## Architecture rules

- **Keep it minimal.** No bloat, new dependencies, projects, or unnecessary abstractions.
  Preserve public contracts used by `Program`, `DubnaLoader`, `HardcoreMachine`, `Processor`,
  `MappedMemory`, `SupervisorIoController`, `NativeOsBootSession`.
- **Single source of truth for semantics.** Instruction semantics live in `Cpu/` + `Execution/`
  and `Arithmetic/` only. `Timing/`, `Devices/` and `Machine/` contain no instruction semantics.
- **No hosted extracodes.** Do not add C# handlers for E50–E76; guest OS Dubna handles them
  through supervisor vectors and devices.
- **Opcode classification** is centralized in `Architecture/Opcode.cs` (`OpcodeFamilies.Of`);
  use `Constants` masks/index constants instead of magic numbers.
- **Memory address 0**: instruction load/store treat it as zero operand and fetch throws
  `Jump to zero`, but `MappedMemory` stores word 0 for DMA/load. Do not "fix" this without
  checking the reference.
- **Time**: native loop advances `HardwareTimeline` by `FunctionalTickNs` (250 ns) per
  instruction and jumps to the next scheduled device event in recognized idle cycles.
  `Besm6Timing.CostNs` is for the Dubna test profile. Host wall clock is not used for guest time.
- **Loader**: `.dub` is always a card deck for native OS Dubna; raw/`*assem`/toolchain
  parsing in C# is gone. `--no-card` only boots to the planner.
- **Encoding**: Cyrillic comments and docs are normal. Keep `net8.0`, `Nullable enable`,
  `ImplicitUsings enable`, no new packages.

## Known limitations / roadmap

- Native card OS cannot run hosted-oriented decks (`bemsh.dub`, Pascal `dhrystone.dub`,
  `dhrystone-forex.dub`); use native decks (`dhrystone-os.dub`, `decks/hello.dub`, etc.).
- `GUEST DMIPS` is a deterministic model value derived from the functional tick and guest OS
  timer, not a historical measurement.
- Plotter, puncher, magnetic tapes/OSA/DKS are stubs/refusals. BRZ/BRS/BRC buffers and
  per-cycle ALU microsequencer are out of scope.
- Documentation: `README.md` (current), `SDD.md` + `ARCHITECTURE.md` (design updated to native
  path with explicit MVP boundaries), `REVIEW.md` + `RESEARCH_REVIEW.md` (historical snapshots
  dated 27 Dec 2026), `PROCESSOR_REVIEW.md` (processor design review). Keep `README.md` current
  when behavior changes.
