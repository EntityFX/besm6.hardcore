using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Arithmetic;
using Besm6.Hardcore.Cpu;
using Besm6.Hardcore.Devices;
using Besm6.Hardcore.Loading;
using Besm6.Hardcore.Machine;
using Besm6.Hardcore.Memory;
using Besm6.Hardcore.Timing;

namespace Besm6.Hardcore.Checks;

internal static class CoreChecks
{
    private sealed class TestRegisters : IRegisters
    {
        public Word48 A { get; set; }
        public Word48 Y { get; set; }
        public uint R { get; set; }
    }

    public static void Register(CheckRunner runner)
    {
        runner.Add("Word48: FromDouble/ToDouble and overflow saturation", () =>
        {
            foreach (double value in new[] { 0.0, 1.0, -1.0, 2.0, -2.0, 3.0, -3.0, 5.0, -5.0, 0.5, 0.25 })
            {
                Word48 word = Word48.FromDouble(value);
                Check.Near(value, word.ToDouble(), 1e-12, $"FromDouble/ToDouble {value}");
            }

            Check.Equal("0000000000000000", Word48.FromDouble(0.0).ToOctal(), "zero encoding");
            Check.Equal("4050000000000000", Word48.FromDouble(1.0).ToOctal(), "one encoding");
            Check.Equal("4110000000000000", Word48.FromDouble(2.0).ToOctal(), "two encoding");
            Check.Equal("4114000000000000", Word48.FromDouble(3.0).ToOctal(), "three encoding");
            Check.Equal("4152000000000000", Word48.FromDouble(5.0).ToOctal(), "five encoding");

            Check.Equal(0UL, Word48.FromDouble(double.NaN).Value, "NaN maps to zero");
            Check.Equal(0UL, Word48.FromDouble(double.PositiveInfinity).Value, "Infinity maps to zero");
            Check.Equal("7757777777777777", Word48.FromDouble(double.MaxValue).ToOctal(), "positive overflow saturates");
            Check.Equal("7760000000000000", Word48.FromDouble(double.MinValue).ToOctal(), "negative overflow saturates");
        });

        runner.Add("Word48: octal and int48 conversion", () =>
        {
            const string octal = "1234567012345670";
            Word48 word = Word48.FromOctal(octal);
            Check.Equal(octal, word.ToOctal(), "octal round-trip");
            Check.Equal(16, word.ToOctal().Length, "octal width is 16 digits");
            Check.Equal("0000000000000000", Word48.Zero.ToOctal(), "zero octal");
            Check.Equal(Convert.ToUInt64("123", 8), Word48.FromOctal("123").Value, "short octal parsed");
            Check.Equal(octal, Word48.FromOctal("7777" + octal).ToOctal(), "extra leading octal digits truncated");

            Check.Equal(1L, Word48.FromOctal("0000000000000001").ToInt48(), "ToInt48 1");
            Check.Equal(-1L, Word48.FromOctal("7777777777777777").ToInt48(), "ToInt48 -1");
            Check.Equal(-(1L << 47), Word48.FromOctal("4000000000000000").ToInt48(), "ToInt48 minimum");
            Check.Equal((1L << 47) - 1, Word48.FromOctal("3777777777777777").ToInt48(), "ToInt48 maximum");
            Check.Equal(-1L, Word48.FromInt48(ulong.MaxValue).ToInt48(), "FromInt48 masks to 48 bits");
            Check.Equal(Word48.Mask48, new Word48(ulong.MaxValue).Value, "constructor masks to 48 bits");
        });

        runner.Add("InstructionCodec: short/long, X-extension, word round-trip", () =>
        {
            var shortInsn = new DecodedInstruction(5, Opcode.APlusX, 0x123, InstructionFormat.Short);
            uint shortHalf = InstructionCodec.EncodeHalf(shortInsn);
            Check.Equal((5u << 20) | ((uint)Opcode.APlusX << 12) | 0x123u, shortHalf, "short encoding");
            Check.Equal(shortInsn, InstructionCodec.DecodeHalf(shortHalf), "short round-trip");

            var extendedInsn = new DecodedInstruction(2, Opcode.Atx, 0x7ABC, InstructionFormat.Short);
            uint extendedHalf = InstructionCodec.EncodeHalf(extendedInsn);
            Check.True((extendedHalf & (1u << 18)) != 0, "short X-extension sets bit 18");
            Check.Equal(extendedInsn, InstructionCodec.DecodeHalf(extendedHalf), "X-extension round-trip");
            Check.Equal(0x7ABCu, (uint)InstructionCodec.DecodeHalf(extendedHalf).Address, "X-extension address");
            Check.Equal((ushort)0x123, InstructionCodec.DecodeHalf(shortHalf).Address, "plain short address");

            var longInsn = new DecodedInstruction(1, Opcode.Vlm, 0x1ABC, InstructionFormat.Long);
            uint longHalf = InstructionCodec.EncodeHalf(longInsn);
            Check.True((longHalf & (1u << 19)) != 0, "long format sets bit 19");
            Check.Equal((1u << 20) | (1u << 19) | ((uint)Opcode.Vlm << 12) | 0x1ABCu, longHalf, "long encoding");
            Check.Equal(longInsn, InstructionCodec.DecodeHalf(longHalf), "long round-trip");

            ulong word = InstructionCodec.EncodeWord(shortInsn, longInsn);
            var (left, right) = InstructionCodec.DecodeWord(word);
            Check.Equal(shortInsn, left, "word left half");
            Check.Equal(longInsn, right, "word right half");
            Check.Equal(shortHalf, InstructionCodec.SelectHalf(word, false), "SelectHalf left");
            Check.Equal(longHalf, InstructionCodec.SelectHalf(word, true), "SelectHalf right");
            Check.Equal(word, InstructionCodec.EncodeWord(left, right), "word round-trip");

            Check.Throws<ArgumentOutOfRangeException>(
                () => InstructionCodec.EncodeHalf(shortInsn with { Register = 16 }), null, "register 16 rejected");
            Check.Throws<ArgumentOutOfRangeException>(
                () => InstructionCodec.EncodeHalf(shortInsn with { Format = InstructionFormat.Long }), null, "short opcode in long format rejected");
            Check.Throws<ArgumentOutOfRangeException>(
                () => InstructionCodec.EncodeHalf(shortInsn with { Address = 0x1000 }), null, "short address 010000 rejected");
        });

        runner.Add("Alu: add, subtract, multiply, divide", () =>
        {
            var regs = new TestRegisters { A = Word48.FromDouble(2.0) };
            var alu = new Alu(regs);

            alu.Add(Word48.FromDouble(3.0), negateA: false, negateVal: false);
            Check.Near(5.0, regs.A.ToDouble(), 1e-9, "2 + 3");
            alu.Add(Word48.FromDouble(4.0), negateA: false, negateVal: true);
            Check.Near(1.0, regs.A.ToDouble(), 1e-9, "5 - 4");

            regs.A = Word48.FromDouble(2.0);
            alu.Multiply(Word48.FromDouble(3.0));
            Check.Near(6.0, regs.A.ToDouble(), 1e-9, "2 * 3");
            regs.A = Word48.FromDouble(-2.0);
            alu.Multiply(Word48.FromDouble(3.0));
            Check.Near(-6.0, regs.A.ToDouble(), 1e-9, "-2 * 3");

            regs.A = Word48.FromDouble(6.0);
            alu.Divide(Word48.FromDouble(3.0));
            Check.Near(2.0, regs.A.ToDouble(), 1e-9, "6 / 3");
            regs.A = Word48.FromDouble(1.0);
            alu.Divide(Word48.FromDouble(4.0));
            Check.Near(0.25, regs.A.ToDouble(), 1e-9, "1 / 4");
        });

        runner.Add("Alu: division by zero, overflow, normalization", () =>
        {
            var regs = new TestRegisters { A = Word48.FromDouble(1.0) };
            var alu = new Alu(regs);
            Check.Throws<ProcessorException>(() => alu.Divide(Word48.Zero), "Division by zero", "divide by zero");

            regs.A = Word48.FromOctal("7750000000000000"); // 2^62
            Check.Throws<ProcessorException>(() => alu.Add(regs.A, false, false), "Arithmetic overflow", "overflow");

            // Ненормализованное слово: порядок 65, мантисса 0.125 => 0.25 после нормализации.
            regs = new TestRegisters { A = new Word48(((ulong)65 << 41) | (1UL << 37)) };
            alu = new Alu(regs);
            alu.Add(Word48.Zero, false, false);
            Check.Near(0.25, regs.A.ToDouble(), 1e-12, "normalization of denormal operand");
        });

        runner.Add("MappedMemory: address 0, write/read, control bits", () =>
        {
            var memory = new MappedMemory();
            Check.Equal(32768, memory.Size, "memory size");
            Check.Equal(Word48.Zero, memory.Read(0), "initial address 0 reads zero");
            Check.Throws<ProcessorException>(() => memory.Fetch(0), "Jump to zero", "Fetch(0)");

            Word48 five = Word48.FromOctal("4152000000000000");
            memory.Write(0, five);
            Check.Equal(five, memory.Read(0), "write/read address 0");
            Check.Throws<ProcessorException>(() => memory.Fetch(0), "Jump to zero", "Fetch(0) after write");

            Word48 payload = Word48.FromOctal("1234567012345670");
            memory.Write(1, payload);
            Check.Equal(payload.Value, memory.Fetch(1), "Fetch(1) returns written data");
            memory.Write(0x8001, Word48.FromOctal("0000000000000007"));
            Check.Equal(7UL, memory.Read(1).Value, "write address wraps to 15 bits");

            MemoryWord50 formed = MemoryWord50.Form(five, false, false);
            Check.True(formed.HasValidOperandControl, "Form control bits are valid operand");
            Check.True(formed.HasValidInstructionControl(false), "left instruction control valid");
            Check.True(formed.HasValidInstructionControl(true), "right instruction control valid");
            Check.True(!new MemoryWord50(0).HasValidOperandControl, "raw zero word has invalid operand control");
            Check.True(!MemoryWord50.Form(Word48.Zero, invertLeft: true, invertRight: false).HasValidOperandControl,
                "mixed control bits are invalid operand");
        });

        runner.Add("HardwareTimeline: ordering, cancellation, no backwards", () =>
        {
            var timeline = new HardwareTimeline();
            var log = new List<string>();
            timeline.ScheduleAt(new HardwareInstant(20), () => log.Add("t20"));
            timeline.ScheduleAt(new HardwareInstant(10), () => log.Add("t10-a"));
            timeline.ScheduleAt(new HardwareInstant(10), () => log.Add("t10-b"));
            timeline.AdvanceTo(new HardwareInstant(30));
            Check.Equal("t10-a,t10-b,t20", string.Join(",", log), "events ordered by time then registration");
            Check.Equal(30UL, timeline.Now.Nanoseconds, "Now is target time");

            var cancelledTimeline = new HardwareTimeline();
            var fired = new List<int>();
            HardwareEventToken cancelled = cancelledTimeline.ScheduleAt(new HardwareInstant(5), () => fired.Add(1));
            HardwareEventToken active = cancelledTimeline.ScheduleAt(new HardwareInstant(10), () => fired.Add(2));
            Check.True(cancelledTimeline.Cancel(cancelled), "cancel active event");
            Check.True(!cancelledTimeline.Cancel(cancelled), "cancel twice returns false");
            cancelledTimeline.AdvanceTo(new HardwareInstant(20));
            Check.Equal("2", string.Join(",", fired), "cancelled event is not fired");
            Check.True(!cancelledTimeline.Cancel(active), "cancel fired event returns false");

            var foreignTimeline = new HardwareTimeline();
            HardwareEventToken foreign = foreignTimeline.ScheduleAt(new HardwareInstant(1), () => { });
            Check.True(!cancelledTimeline.Cancel(foreign), "foreign token rejected");

            var monotonic = new HardwareTimeline(new HardwareInstant(100));
            Check.Throws<ArgumentOutOfRangeException>(
                () => monotonic.AdvanceTo(new HardwareInstant(99)), null, "time cannot move backward");
            Check.Throws<ArgumentOutOfRangeException>(
                () => monotonic.ScheduleAt(new HardwareInstant(99), () => { }), null, "cannot schedule in the past");
            monotonic.ScheduleAt(new HardwareInstant(100), () => { });
            monotonic.AdvanceTo(new HardwareInstant(100));
            Check.Equal(100UL, monotonic.Now.Nanoseconds, "same-time advance allowed");
        });

        runner.Add("HardcoreMachine: native supervisor 128K, Run limit, Stop, Reset", () =>
        {
            var machine = HardcoreMachine.CreateNativeOs();
            Check.Equal(ProcessorProfile.Supervisor, machine.Profile, "native profile");
            Check.Equal(128 * 1024, machine.Memory.Size, "128K memory");
            Check.Equal(128u, machine.Memory.PhysicalPageCount, "128 physical pages");
            Check.True(machine.NativeIo != null, "native device controller");
            machine.Memory.StoreCommand(0x100, new Word48(LeftHalfWord(Opcode.Uj, 0x100)));
            machine.Cpu.StartAt(0x100);
            RunResult limited = machine.Run(5);
            Check.Equal(RunExitCode.LimitExceeded, limited.ExitCode, "Run(limit) exit code");
            Check.Equal(5L, limited.Instructions, "Run(limit) instruction count");
            Check.Equal(5L, machine.InstructionsExecuted, "machine instruction counter");
            Check.True(!machine.Halted, "limit does not halt machine");
            Check.Equal(5UL * SupervisorIoController.FunctionalTickNs, machine.Timeline.Now.Nanoseconds,
                "native timeline advances by functional tick");

            var stoppedMachine = HardcoreMachine.CreateNativeOs();
            stoppedMachine.Memory.StoreCommand(0x100, new Word48(LeftHalfWord(Opcode.Stop)));
            Word48 payload = Word48.FromOctal("4152000000000000");
            stoppedMachine.Memory.StoreCommand(0x200, payload);
            stoppedMachine.Cpu.StartAt(0x100);
            RunResult stopped = stoppedMachine.Run(100);
            Check.Equal(RunExitCode.Stopped, stopped.ExitCode, "Stop exit code");
            Check.Equal(1L, stopped.Instructions, "Stop instruction count");
            Check.True(stoppedMachine.Halted, "Stop sets Halted");
            Check.Equal(1L, stoppedMachine.InstructionsExecuted, "stopped instruction counter");
            Check.Equal(SupervisorIoController.FunctionalTickNs, stoppedMachine.Timeline.Now.Nanoseconds, "Stop timeline cost");

            HardwareInstant beforeReset = stoppedMachine.Timeline.Now;
            stoppedMachine.Reset();
            Check.True(!stoppedMachine.Halted, "Reset clears Halted");
            Check.Equal(0L, stoppedMachine.InstructionsExecuted, "Reset clears instruction counter");
            Check.Equal(Word48.Zero, stoppedMachine.Cpu.A, "Reset clears accumulator");
            Check.Equal(payload, stoppedMachine.Memory.Read(0x200), "Reset preserves memory");
            Check.Equal(beforeReset, stoppedMachine.Timeline.Now, "Reset preserves timeline");
        });

        runner.Add("HardcoreMachine: Dubna profile keeps per-opcode timing", () =>
        {
            var machine = new HardcoreMachine(ProcessorProfile.Dubna);
            Check.Equal(ProcessorProfile.Dubna, machine.Profile, "Dubna profile");
            Check.True(machine.NativeIo == null, "Dubna profile has no native device controller");
            machine.Memory.Write(0x100, new Word48(LeftHalfWord(Opcode.Uj, 0x100)));
            machine.Cpu.StartAt(0x100);
            RunResult limited = machine.Run(3);
            Check.Equal(RunExitCode.LimitExceeded, limited.ExitCode, "Run(limit) exit code");
            Check.Equal(3L, limited.Instructions, "Run(limit) instruction count");
            Check.Equal(3UL * Besm6Timing.CostNs(Opcode.Uj), machine.Timeline.Now.Nanoseconds,
                "timeline advances by per-opcode cost");
        });

        runner.Add("Processor: Supervisor profile routes extracode to guest vector", () =>
        {
            var machine = HardcoreMachine.CreateNativeOs();
            machine.Memory.StoreCommand(0x100, new Word48(LeftHalfWord((Opcode)0x2F, 0x10)));
            machine.Cpu.StartAt(0x100);
            machine.Cpu.Step();
            Check.Equal(SupervisorMode.Extracode, machine.Cpu.Supervisor!.Mode, "extracode mode");
            Check.Equal(0x16Fu, machine.Cpu.K, "guest vector 0x140 + 0x2F");
            Check.Equal(0x10u, machine.Cpu.GetM(Constants.ExchangeReg), "M14 exchange address");
            Check.True(!machine.Cpu.RightInstruction, "vector entered on left half");
        });

        runner.Add("MappedMemory 128K: RP/RZ/panel registers and faults", () =>
        {
            var memory = new MappedMemory(128 * 1024);
            Check.Equal(131072, memory.Size, "128K size");
            Check.Equal(128u, memory.PhysicalPageCount, "128 physical pages");

            memory.ResetAssignmentAndProtection();
            memory.ImportAssignmentGroup(0, new Word48(5UL | (6UL << 5) | (7UL << 10) | (8UL << 15)));
            Check.Equal(5u, memory.GetPhysicalPage(0), "RP page 0");
            Check.Equal(6u, memory.GetPhysicalPage(1), "RP page 1");
            Check.Equal(7u, memory.GetPhysicalPage(2), "RP page 2");
            Check.Equal(8u, memory.GetPhysicalPage(3), "RP page 3");
            ResolvedMemoryAddress translated = memory.ResolveInstruction(1024 + 3, supervisor: false, rightHalf: false);
            Check.Equal(MemoryAddressKind.PhysicalMemory, translated.Kind, "RP instruction address kind");
            Check.Equal(6u * 1024 + 3, translated.Address, "RP translated instruction address");
            memory.SetPhysicalPage(2, 0);
            Check.Throws<MemoryProtectionException>(
                () => memory.ResolveInstruction(2048, supervisor: false, rightHalf: false), null,
                "page with zero assignment is closed for instructions");

            memory.ResetAssignmentAndProtection();
            memory.AssignmentBlocked = false;
            memory.ProtectionBlocked = false;
            memory.SetPhysicalPage(1, 1);
            memory.SetPhysicalPage(2, 2);
            Word48 operand = Word48.FromOctal("4152000000000000");
            memory.StoreCommand(1024, operand);
            memory.ImportProtectionGroup(0, new Word48(1UL << 22));
            Check.Equal(1u, (memory.OperandProtectionMask >> 2) & 1u, "RZ bit for page 2");
            Check.Equal(operand, memory.ReadOperand(1024), "unprotected page read");
            Check.Throws<MemoryProtectionException>(() => memory.ReadOperand(2048), null,
                "RZ-protected page read fault");

            memory.ResetAssignmentAndProtection();
            Word48 panelWord = Word48.FromOctal("1234567012345670");
            memory.SetPanel(1, MemoryWord50.Form(panelWord, false, false));
            Check.Equal(panelWord, memory.GetPanel(1).Data, "panel set/get");
            ResolvedMemoryAddress panel = memory.ResolveOperand(1, write: false,
                assignmentBlocked: true, protectionBlocked: true, supervisor: true);
            Check.Equal(MemoryAddressKind.PanelRegister, panel.Kind, "panel lookup");
            Check.Equal(panelWord, memory.Read(1), "panel read");

            memory.ResetAssignmentAndProtection();
            memory.AssignmentBlocked = false;
            memory.ProtectionBlocked = true;
            memory.SetPhysicalPage(3, 3);
            memory.PhysicalMemory.WriteRaw(0x3000, new MemoryWord50(1UL << 24));
            Check.Throws<MemoryControlException>(
                () => memory.FetchInstruction(0x3000, rightHalf: false), null,
                "zero control word fault");
            Check.True(memory.LastFault is { Source: MemoryFaultSource.PhysicalMemory, Access: MemoryAccessKind.InstructionLeft },
                "latched physical memory fault");
        });

        runner.Add("MinimalAssembler: program words, labels and right half", () =>
        {
            AssemblyResult asm = MinimalAssembler.AssembleProgram(new[]
            {
                "        xta FIRST, stop",
                "FIRST:  40500000, 00000000"
            }, 512);

            Check.Equal(512, asm.BaseAddr, "base address");
            Check.Equal(2, asm.Words.Count, "word count");
            Check.Equal(513, asm.Labels["FIRST"], "label FIRST address");
            DecodedInstruction first = InstructionCodec.DecodeHalf((uint)(asm.Words[0] >> 24));
            Check.Equal(Opcode.Xta, first.Opcode, "first instruction opcode");
            Check.Equal((ushort)513, first.Address, "first instruction target");
            Check.Equal(Opcode.Stop, InstructionCodec.DecodeHalf((uint)asm.Words[0]).Opcode, "right instruction opcode");
        });

        runner.Add("MinimalAssembler: blank line does not shift label addresses", () =>
        {
            AssemblyResult asm = MinimalAssembler.AssembleProgram(new[]
            {
                "        xta FIRST, stop",
                "",
                "FIRST:  40500000, 00000000"
            }, 512);

            Check.Equal(2, asm.Words.Count, "word count");
            Check.Equal(513, asm.Labels["FIRST"], "label FIRST address");
            DecodedInstruction first = InstructionCodec.DecodeHalf((uint)(asm.Words[0] >> 24));
            Check.Equal(Opcode.Xta, first.Opcode, "first instruction opcode");
            Check.Equal((ushort)513, first.Address, "first instruction target");
        });

        runner.Add("MinimalAssembler: label-only line points at next emitted word", () =>
        {
            AssemblyResult asm = MinimalAssembler.AssembleProgram(new[]
            {
                "LBL:",
                "        xta LBL, stop",
                "        stop"
            }, 512);

            Check.Equal(2, asm.Words.Count, "word count");
            Check.Equal(512, asm.Labels["LBL"], "label-only line address");
            DecodedInstruction first = InstructionCodec.DecodeHalf((uint)(asm.Words[0] >> 24));
            Check.Equal(Opcode.Xta, first.Opcode, "first instruction opcode");
            Check.Equal((ushort)512, first.Address, "first instruction target");
            Check.Equal(Opcode.Stop, InstructionCodec.DecodeHalf((uint)asm.Words[0]).Opcode, "first word right opcode");
            Check.Equal(Opcode.Stop, InstructionCodec.DecodeHalf((uint)asm.Words[1]).Opcode, "second word at 513");
        });

        runner.Add("MinimalAssembler: instruction round-trip", () =>
        {
            ulong word = MinimalAssembler.AssembleWord("a+x 0123(5), vlm 0123");
            var (left, right) = InstructionCodec.DecodeWord(word);
            ushort address = Convert.ToUInt16("123", 8);
            Check.Equal((byte)5, left.Register, "left register");
            Check.Equal(Opcode.APlusX, left.Opcode, "left opcode");
            Check.Equal(address, left.Address, "left address");
            Check.Equal(InstructionFormat.Short, left.Format, "left format");
            Check.Equal(Opcode.Vlm, right.Opcode, "right opcode");
            Check.Equal(address, right.Address, "right address");
            Check.Equal(InstructionFormat.Long, right.Format, "right format");
            Check.Equal(word, InstructionCodec.EncodeWord(left, right), "assemble/decode/encode round-trip");
        });

    }

    private static ulong LeftHalfWord(Opcode opcode, ushort address = 0, byte register = 0)
    {
        InstructionFormat format = (uint)opcode >= 0x80 ? InstructionFormat.Long : InstructionFormat.Short;
        uint half = InstructionCodec.EncodeHalf(new DecodedInstruction(register, opcode, address, format));
        return (ulong)half << 24;
    }
}
