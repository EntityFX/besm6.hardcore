using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Devices;
using Besm6.Hardcore.Machine;
using Besm6.Hardcore.Timing;

namespace Besm6.Hardcore.Checks;

/// <summary>
/// Регрессионные проверки RISK-002 (второй проход независимого ревью,
/// second-pass\REPORT.md:133, FINDINGS.md:31, EXPERIMENTS.md TEST-06): <c>HardcoreMachine.Run</c>
/// не реентерабелен. Вложенный вызов из синхронного callback'а календаря отклоняется
/// <see cref="InvalidOperationException"/> до изменения состояния CPU/машины; внешний <c>Run</c>
/// либо продолжается (callback сам поймал исключение), либо завершается <see cref="RunExitCode.Error"/>
/// через существующий путь <c>catch (Exception)</c> с исходной причиной; флаг выполнения
/// сбрасывается при любом выходе из <c>Run</c>.
/// </summary>
internal static class ReentrantRunChecks
{
    private const uint LoopAddress = 0x100;
    private const ulong TickNs = SupervisorIoController.FunctionalTickNs;

    public static void Register(CheckRunner runner)
    {
        runner.Add("RISK-002: nested Run from a timeline callback is rejected before CPU state changes", () =>
        {
            HardcoreMachine machine = CreateLoopMachine();
            bool callbackRan = false;
            long instructionsBefore = -1;
            uint kBefore = 0;
            bool haltedBefore = true;
            HardwareInstant nowBefore = default;
            Word48 aBefore = Word48.Zero;
            uint m15Before = 0;
            InvalidOperationException? nestedError = null;

            // Событие на 3-м функциональном тике срабатывает внутри Timeline.AdvanceTo
            // внешнего Run — ровно как синхронный наблюдатель/устройство.
            machine.Timeline.ScheduleAt(new HardwareInstant(3 * TickNs), () =>
            {
                callbackRan = true;
                instructionsBefore = machine.InstructionsExecuted;
                kBefore = machine.Cpu.K;
                haltedBefore = machine.Halted;
                nowBefore = machine.Timeline.Now;
                aBefore = machine.Cpu.A;
                m15Before = machine.Cpu.GetM(Constants.StackReg);

                nestedError = Check.Throws<InvalidOperationException>(
                    () => machine.Run(1), "not reentrant", "nested Run must be rejected");

                Check.Equal(instructionsBefore, machine.InstructionsExecuted,
                    "nested Run must not execute instructions");
                Check.Equal(kBefore, machine.Cpu.K, "nested Run must not change K");
                Check.Equal(haltedBefore, machine.Halted, "nested Run must not change Halted");
                Check.Equal(nowBefore, machine.Timeline.Now, "nested Run must not advance Timeline.Now");
                Check.Equal(aBefore, machine.Cpu.A, "nested Run must not change A");
                Check.Equal(m15Before, machine.Cpu.GetM(Constants.StackReg), "nested Run must not change M15");
            });

            RunResult result = machine.Run(10);
            Check.True(callbackRan, "timeline callback must have run inside the outer Run");
            Check.True(nestedError is not null, "nested Run must have thrown InvalidOperationException");
            Check.Equal(3L, instructionsBefore, "callback fires during the third instruction");
            Check.Equal(new HardwareInstant(3 * TickNs), nowBefore, "callback time");
            Check.Equal(LoopAddress, kBefore, "callback K");
            Check.True(!haltedBefore, "callback runs before the outer Run halts");

            Check.Equal(RunExitCode.LimitExceeded, result.ExitCode,
                "outer Run exit code" + (result.Error == null ? "" : $" (error: {result.Error})"));
            Check.True(result.Error == null, $"outer Run must not fail when callback handles the rejection: {result.Error}");
            Check.Equal(10L, result.Instructions, "nested Run must not add instructions to the outer limit");
            Check.Equal(10L, machine.InstructionsExecuted, "machine instruction counter");
            Check.True(!machine.Halted, "outer Run reached its limit without halting");
            Check.Equal(10 * TickNs, machine.Timeline.Now.Nanoseconds, "outer Run timeline");

            // Флаг выполнения сброшен при обычном возврате из Run.
            RunResult next = machine.Run(1);
            Check.Equal(RunExitCode.LimitExceeded, next.ExitCode, "subsequent Run must be accepted");
            Check.Equal(10L, next.Instructions, "subsequent Run keeps the instruction counter");
        });

        runner.Add("RISK-002: uncaught nested Run surfaces as Run error and leaves the machine reusable", () =>
        {
            HardcoreMachine machine = CreateLoopMachine();
            bool callbackRan = false;
            machine.Timeline.ScheduleAt(new HardwareInstant(2 * TickNs), () =>
            {
                callbackRan = true;
                machine.Run(1);
            });

            RunResult result = machine.Run(5);
            Check.True(callbackRan, "timeline callback must have run inside the outer Run");
            Check.Equal(RunExitCode.Error, result.ExitCode, "outer Run exit code");
            Check.True(result.Error is not null && result.Error.Contains("reentrant", StringComparison.Ordinal),
                $"outer Run error must mention non-reentrancy, got \"{result.Error}\"");
            Check.True(result.Error is not null && result.Error.Contains("InvalidOperationException", StringComparison.Ordinal),
                $"outer Run error must keep the original exception type, got \"{result.Error}\"");
            Check.Equal(2L, result.Instructions, "outer Run stops at the instruction that ran the callback");
            Check.Equal(2L, machine.InstructionsExecuted, "nested Run executed no instruction");
            Check.True(machine.Halted, "Run error halts the machine as before");
            Check.Equal(2 * TickNs, machine.Timeline.Now.Nanoseconds, "nested Run did not advance hardware time");
            Check.Equal(LoopAddress, machine.Cpu.K, "nested Run did not change K");

            // Флаг выполнения сброшен при выходе через исключение/ошибку.
            machine.Reset();
            machine.Cpu.StartAt(LoopAddress);
            RunResult again = machine.Run(1);
            Check.Equal(RunExitCode.LimitExceeded, again.ExitCode,
                "Run after error exit code" + (again.Error == null ? "" : $" (error: {again.Error})"));
            Check.Equal(1L, again.Instructions, "Run after error executes one instruction");
            Check.Equal(1L, machine.InstructionsExecuted, "Run after error instruction counter");
            Check.True(!machine.Halted, "Run after error is not halted");
        });
    }

    /// <summary>Нативная машина с бесконечным циклом UJ на <see cref="LoopAddress"/>.</summary>
    private static HardcoreMachine CreateLoopMachine()
    {
        HardcoreMachine machine = HardcoreMachine.CreateNativeOs();
        machine.Memory.StoreCommand(LoopAddress, new Word48(LeftHalfWord(Opcode.Uj, (ushort)LoopAddress)));
        machine.Cpu.StartAt(LoopAddress);
        return machine;
    }

    private static ulong LeftHalfWord(Opcode opcode, ushort address = 0, byte register = 0)
    {
        InstructionFormat format = (uint)opcode >= 0x80 ? InstructionFormat.Long : InstructionFormat.Short;
        uint half = InstructionCodec.EncodeHalf(new DecodedInstruction(register, opcode, address, format));
        return (ulong)half << 24;
    }
}
