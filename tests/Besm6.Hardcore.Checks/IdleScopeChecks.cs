using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Devices;
using Besm6.Hardcore.Machine;
using Besm6.Hardcore.Memory;
using Besm6.Hardcore.Timing;

namespace Besm6.Hardcore.Checks;

/// <summary>
/// Регрессионные проверки ARCH-001 (независимое ревью second-pass, TEST-03, working/G.md:19-23):
/// обобщённый idle-шаблон диспетчера (U1a/XTA/ARX/ATX/AEX) не ускоряет пользовательский
/// конечный цикл в математическом режиме — каждая инструкция стоит 250 ns, а обработчик
/// получает сохранённый PC 0x403 и счётчик 2. В контексте диспетчера OS Dubna (режим
/// прерываний, ArithmeticStopBlocked, C не активен) ускорение к ближайшему событию остаётся.
/// </summary>
internal static class IdleScopeChecks
{
    private const uint LoopStart = 0x400;
    private const uint AfterLoop = 0x403;
    private const uint HandlerVector = 0x141;
    private const uint IncrementAddress = 0x1EF;
    private const uint CounterAddress = 0x200;
    private const uint XorAddress = 0x201;
    private const uint AlternateCounterAddress = 0x500;
    private const uint AlternateXorAddress = 0x501;
    private const int MarkerRegister = 7;
    private const uint HandlerMarker = 0x55;
    private const uint MainMaskRegister = 30;
    private const uint SavedLinkRegister = 27;
    private const ulong TickNs = SupervisorIoController.FunctionalTickNs;
    private const ulong TimerTicks = 10;
    private const ulong TimerDeadlineNs = TimerTicks * TickNs;
    private const uint SavedPcOnHandlerEntry = AfterLoop;

    public static void Register(CheckRunner runner)
    {
        runner.Add("ARCH-001: mathematical finite loop keeps 250 ns per instruction (saved PC 0x403, counter 2)", () =>
        {
            HardcoreMachine machine = CreateMathematicalLoop(CounterAddress, XorAddress);
            CheckMathematicalControl(machine, CounterAddress, instruction => RunTo(machine, instruction));
        });

        runner.Add("ARCH-001: equivalent finite loop at another operand address is not accelerated", () =>
        {
            HardcoreMachine machine = CreateMathematicalLoop(AlternateCounterAddress, AlternateXorAddress);
            CheckMathematicalControl(machine, AlternateCounterAddress, instruction => RunTo(machine, instruction));
        });

        runner.Add("ARCH-001: finite loop with fixed ticks matches the non-accelerated control", () =>
        {
            HardcoreMachine machine = CreateMathematicalLoop(CounterAddress, XorAddress);
            long stepped = 0;
            CheckMathematicalControl(machine, CounterAddress, instruction =>
            {
                // Cpu.Step() не увеличивает InstructionsExecuted (это делает только Run).
                while (stepped < instruction)
                {
                    StepFixedTick(machine);
                    stepped++;
                }
            });
        });

        runner.Add("ARCH-001: finite loop without timer or events falls through at 250 ns per instruction", () =>
        {
            HardcoreMachine machine = CreateMathematicalLoop(CounterAddress, XorAddress, timer: false);
            RunTo(machine, 11);

            Check.Equal(11UL * TickNs, machine.Timeline.Now.Nanoseconds, "loop exit time without events");
            Check.Equal(AfterLoop, machine.Cpu.K, "loop exits to UJ 0x403");
            Check.True(!machine.Cpu.RightInstruction, "loop exit is left half");
            Check.Equal(2UL, MappedWord(machine, CounterAddress), "counter X after loop exit");
            Check.Equal(0UL, machine.NativeIo!.PendingExternalInterrupts, "no interrupt without devices");
            Check.True(machine.NativeIo.NextScheduledNanoseconds is null, "no scheduled device events");
        });

        runner.Add("ARCH-001: dispatcher Interrupt-mode idle loop still jumps to the next device event", () =>
        {
            // Положительный контроль: тот же цикл в проверяемом контексте диспетчера
            // (Interrupt, ArithmeticStopBlocked, C не активен) по-прежнему прыгает к событию.
            HardcoreMachine machine = HardcoreMachine.CreateNativeOs();
            SupervisorIoController io = machine.NativeIo!;
            ISupervisorControl supervisor = RequireSupervisor(machine);
            StoreLoop(machine, CounterAddress, XorAddress);
            machine.Memory.Write(CounterAddress, Word48.Zero);
            machine.Memory.Write(IncrementAddress, new Word48(1));
            machine.Memory.Write(XorAddress, new Word48(2));
            supervisor.Mode = SupervisorMode.Interrupt;
            supervisor.Status = new ControlUnitStatus(
                ControlUnitFlags.AssignmentBlocked | ControlUnitFlags.ProtectionBlocked);
            machine.Cpu.CActive = false;
            machine.Cpu.StartAt(LoopStart);
            io.WriteRegister(MainMaskRegister, new Word48(SupervisorIoController.TimerInterrupt));
            io.StartTimer(TimerTicks);
            Check.True(supervisor.ArithmeticStopBlocked, "dispatcher context precondition: arithmetic stop blocked");

            RunTo(machine, 5);

            Check.Equal(TimerDeadlineNs, machine.Timeline.Now.Nanoseconds,
                "dispatcher idle jumps to the next scheduled event");
            Check.Equal(LoopStart, machine.Cpu.K, "after 5 steps K");
            Check.True(!machine.Cpu.RightInstruction, "after 5 steps left half");
            Check.Equal(1UL, MappedWord(machine, CounterAddress), "counter X after idle jump");
            Check.True(io.PendingExternalInterrupts != 0, "timer raised at the deadline");
        });
    }

    /// <summary>
    /// Проверяет контрольный сценарий TEST-03 по шагам: n=5 (1250 ns), n=8 (2000 ns),
    /// n=10 (таймер 2500 ns), n=11 (UJ 0x403), n=12 (вход в обработчик: M27=0x403, X=2).
    /// </summary>
    private static void CheckMathematicalControl(HardcoreMachine machine, uint counterAddress,
        Action<long> advanceTo)
    {
        advanceTo(5);
        Check.Equal(5UL * TickNs, machine.Timeline.Now.Nanoseconds, "after 5 steps time is 5 x 250 ns");
        Check.Equal(LoopStart, machine.Cpu.K, "after 5 steps K");
        Check.True(!machine.Cpu.RightInstruction, "after 5 steps left half");
        Check.Equal(1UL, MappedWord(machine, counterAddress), "counter X after 5 steps");
        Check.Equal(3UL, machine.Cpu.A.Value, "A after 5 steps");
        Check.Equal(0UL, machine.NativeIo!.PendingExternalInterrupts, "no timer before its deadline");

        advanceTo(8);
        Check.Equal(8UL * TickNs, machine.Timeline.Now.Nanoseconds, "after 8 steps time");
        Check.Equal(0x401u, machine.Cpu.K, "after 8 steps K");
        Check.True(machine.Cpu.RightInstruction, "after 8 steps right half");
        Check.Equal(2UL, MappedWord(machine, counterAddress), "counter X after 8 steps");
        Check.Equal(2UL, machine.Cpu.A.Value, "A after 8 steps");

        advanceTo(10);
        Check.Equal(TimerDeadlineNs, machine.Timeline.Now.Nanoseconds, "timer deadline time");
        Check.True(machine.NativeIo.PendingExternalInterrupts != 0, "timer pending at its deadline");
        Check.Equal(0x402u, machine.Cpu.K, "after 10 steps K");
        Check.True(machine.Cpu.RightInstruction, "after 10 steps right half (U1a falls through)");
        Check.Equal(0UL, machine.Cpu.A.Value, "A after 10 steps");

        advanceTo(11);
        Check.Equal(11UL * TickNs, machine.Timeline.Now.Nanoseconds, "after 11 steps time");
        Check.Equal(AfterLoop, machine.Cpu.K, "after 11 steps K");
        Check.True(!machine.Cpu.RightInstruction, "after 11 steps left half");

        advanceTo(12);
        Check.Equal(12UL * TickNs, machine.Timeline.Now.Nanoseconds, "handler entry time");
        Check.Equal(HandlerVector, machine.Cpu.K, "handler entry K");
        ISupervisorControl supervisor = RequireSupervisor(machine);
        Check.Equal(SupervisorMode.Interrupt, supervisor.Mode, "handler entry mode");
        Check.Equal(SavedPcOnHandlerEntry, supervisor.ReadModifier((int)SavedLinkRegister),
            "saved PC (M27) at handler entry");
        Check.Equal(2UL, MappedWord(machine, counterAddress), "counter X at handler entry");
        Check.Equal(HandlerMarker, machine.Cpu.GetM(MarkerRegister), "handler marker M7");
    }

    /// <summary>
    /// Синтетический supervisor-CPU из TEST-03: математический режим, status=0, чистая
    /// память, RP[0]=2, RP[1]=1, без RZ, C не активен; цикл 0x400–0x402 (U1a/XTA/ARX/ATX/AEX)
    /// и UJ 0x403; прямой обработчик 0x141; маска — только таймер (рег. 30), StartTimer(10).
    /// </summary>
    private static HardcoreMachine CreateMathematicalLoop(uint counterAddress, uint xorAddress, bool timer = true)
    {
        HardcoreMachine machine = HardcoreMachine.CreateNativeOs();
        SupervisorIoController io = machine.NativeIo!;
        ISupervisorControl supervisor = RequireSupervisor(machine);

        // Код и обработчик пишутся в supervisor-режиме напрямую (физические 0x400–0x403 и 0x141);
        // RP[1]=1 ниже отображает логическую страницу 1 на ту же физическую страницу.
        StoreLoop(machine, counterAddress, xorAddress);

        machine.Memory.ResetAssignmentAndProtection();
        machine.Memory.ImportAssignmentGroup(0, new Word48(2UL | (1UL << 5))); // RP[0]=2, RP[1]=1
        machine.Memory.ImportProtectionGroup(0, Word48.Zero); // RZ не используется
        supervisor.Mode = SupervisorMode.Mathematical;
        supervisor.Status = new ControlUnitStatus(ControlUnitFlags.None);
        machine.Memory.Write(counterAddress, Word48.Zero);
        machine.Memory.Write(IncrementAddress, new Word48(1));
        machine.Memory.Write(xorAddress, new Word48(2));
        machine.Cpu.CActive = false;
        machine.Cpu.StartAt(LoopStart);
        if (timer)
        {
            io.WriteRegister(MainMaskRegister, new Word48(SupervisorIoController.TimerInterrupt));
            io.StartTimer(TimerTicks);
        }
        return machine;
    }

    private static void StoreLoop(HardcoreMachine machine, uint counterAddress, uint xorAddress)
    {
        Code(machine, 0x400, Op(Opcode.Xta, (ushort)counterAddress), Op(Opcode.Arx, (ushort)IncrementAddress));
        Code(machine, 0x401, Op(Opcode.Atx, (ushort)counterAddress), Op(Opcode.Aex, (ushort)xorAddress));
        Code(machine, 0x402, Op(Opcode.U1a, (ushort)LoopStart), Op(Opcode.Uj, (ushort)AfterLoop));
        Code(machine, AfterLoop, Op(Opcode.Xta, 0), Op(Opcode.Xta, 0));
        Code(machine, HandlerVector, Op(Opcode.Vtm, (ushort)HandlerMarker, (byte)MarkerRegister),
            Op(Opcode.Ij, 0, 3));
    }

    private static void RunTo(HardcoreMachine machine, long instructionLimit)
    {
        RunResult result = machine.Run(instructionLimit);
        Check.Equal(RunExitCode.LimitExceeded, result.ExitCode, $"Run({instructionLimit}) exit code");
        Check.Equal(instructionLimit, result.Instructions, $"Run({instructionLimit}) instructions");
    }

    /// <summary>Обычное исполнение без idle-ускорения: шаг CPU и 250 ns на инструкцию.</summary>
    private static void StepFixedTick(HardcoreMachine machine)
    {
        if (machine.Cpu.Step())
            throw new CheckFailedException($"unexpected STOP at K={machine.Cpu.K:X}");
        machine.Timeline.AdvanceTo(machine.Timeline.Now + new HardwareDuration(TickNs));
    }

    /// <summary>Слово по логическому адресу через текущую приписку RP (без учёта режима CPU).</summary>
    private static ulong MappedWord(HardcoreMachine machine, uint address)
    {
        MappedMemory memory = machine.Memory;
        uint physical = memory.GetPhysicalPage(address >> 10) * MappedMemory.PageSize + (address & 0x3FF);
        return memory.PhysicalMemory.ReadRaw(physical).Data.Value;
    }

    private static DecodedInstruction Op(Opcode opcode, ushort address = 0, byte register = 0) =>
        new(register, opcode, address,
            (uint)opcode >= 0x80 ? InstructionFormat.Long : InstructionFormat.Short);

    private static void Code(HardcoreMachine machine, uint address,
        DecodedInstruction left, DecodedInstruction right) =>
        machine.Memory.StoreCommand(address, new Word48(InstructionCodec.EncodeWord(left, right)));

    private static ISupervisorControl RequireSupervisor(HardcoreMachine machine) =>
        machine.Cpu.Supervisor ?? throw new CheckFailedException("supervisor control is missing");
}
