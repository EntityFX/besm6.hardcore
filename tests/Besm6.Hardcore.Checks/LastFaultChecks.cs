using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Cpu;
using Besm6.Hardcore.Machine;
using Besm6.Hardcore.Memory;

namespace Besm6.Hardcore.Checks;

/// <summary>
/// Регрессионные проверки DEF-005 (second-pass/FINDINGS.md:19, working/G.md:34):
/// спекулятивные чтения (PeekOpcode, idle-проба TryGetNativeIdleTarget, отладочный
/// лог) не должны публиковать LastFault; настоящие выборки команд публикуют как раньше.
/// </summary>
internal static class LastFaultChecks
{
    private const uint BadControlAddress = 0x3000;
    private const uint IdleProbePc = 0x1002;
    private const uint IdleProbeTarget = 0x1000;

    public static void Register(CheckRunner runner)
    {
        runner.Add("DEF-005: PeekOpcode failure does not publish LastFault", () =>
        {
            var memory = new MappedMemory(128 * 1024);
            PrepareBadInstructionWord(memory);
            var processor = new Processor(memory);
            processor.StartAt(BadControlAddress);

            Check.Throws<MemoryControlException>(() => processor.PeekOpcode(), null,
                "PeekOpcode surfaces invalid instruction control");
            Check.True(memory.LastFault is null, "PeekOpcode must not publish physical memory fault");

            memory.ResetAssignmentAndProtection();
            memory.Supervisor = false;
            processor.StartAt(BadControlAddress);

            Check.Throws<MemoryProtectionException>(() => processor.PeekOpcode(), null,
                "PeekOpcode surfaces closed page protection");
            Check.True(memory.LastFault is null, "PeekOpcode must not publish protection fault");
        });

        runner.Add("DEF-005: real Step faults still publish LastFault", () =>
        {
            var memory = new MappedMemory(128 * 1024);
            PrepareBadInstructionWord(memory);
            var processor = new Processor(memory);
            processor.StartAt(BadControlAddress);

            Check.Throws<MemoryControlException>(() => processor.Step(), null,
                "Step surfaces invalid instruction control");
            Check.True(memory.LastFault is
                { Source: MemoryFaultSource.PhysicalMemory, Access: MemoryAccessKind.InstructionLeft },
                "Step latches physical instruction fault");

            memory.ResetAssignmentAndProtection();
            memory.Supervisor = false;
            processor.StartAt(BadControlAddress);

            Check.Throws<MemoryProtectionException>(() => processor.Step(), null,
                "Step surfaces closed page protection");
            Check.True(memory.LastFault is
                { Source: MemoryFaultSource.Protection, Access: MemoryAccessKind.InstructionLeft },
                "Step latches instruction protection fault");
        });

        runner.Add("DEF-005: idle-cycle probe does not publish fault on bad jump target", () =>
        {
            HardcoreMachine machine = HardcoreMachine.CreateNativeOs();
            ISupervisorControl supervisor = machine.Cpu.Supervisor ??
                throw new CheckFailedException("supervisor control is missing");

            // Логическая U1A 0x1002 -> 0x1000, где лежит слово с неверным контрольным разрядом.
            machine.Memory.StoreCommand(IdleProbePc,
                new Word48(LeftHalfWord(Opcode.U1a, (ushort)IdleProbeTarget)));
            machine.Memory.PhysicalMemory.WriteRaw(IdleProbeTarget, new MemoryWord50(1UL << 24));
            machine.Memory.PhysicalMemory.WriteRaw(IdleProbeTarget + 1, new MemoryWord50(1UL << 24));

            // Контекст диспетчера: Interrupt, ArithmeticStopBlocked (по умолчанию), C не активен.
            supervisor.Mode = SupervisorMode.Interrupt;
            supervisor.Status = new ControlUnitStatus(
                ControlUnitFlags.AssignmentBlocked | ControlUnitFlags.ProtectionBlocked);
            machine.Cpu.CActive = false;
            machine.Cpu.StartAt(IdleProbePc);
            Check.True(machine.Memory.LastFault is null, "no fault before run");

            RunResult result = machine.Run(1);

            Check.Equal(RunExitCode.LimitExceeded, result.ExitCode, "Run(1) exit code");
            Check.Equal(1L, result.Instructions, "Run(1) instruction count");
            Check.Equal(IdleProbeTarget, machine.Cpu.K, "U1a step jumps to the probe target");
            Check.True(machine.Memory.LastFault is null, "speculative idle probe must not publish LastFault");
        });
    }

    private static void PrepareBadInstructionWord(MappedMemory memory)
    {
        memory.ResetAssignmentAndProtection();
        memory.AssignmentBlocked = false;
        memory.ProtectionBlocked = true;
        memory.SetPhysicalPage(3, 3);
        memory.PhysicalMemory.WriteRaw(BadControlAddress, new MemoryWord50(1UL << 24));
    }

    private static ulong LeftHalfWord(Opcode opcode, ushort address)
    {
        InstructionFormat format = (uint)opcode >= 0x80 ? InstructionFormat.Long : InstructionFormat.Short;
        uint half = InstructionCodec.EncodeHalf(
            new DecodedInstruction(0, opcode, address, format));
        return (ulong)half << 24;
    }
}
