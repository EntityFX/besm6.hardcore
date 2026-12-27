using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Cpu;
using Besm6.Hardcore.Extracodes;
using Besm6.Hardcore.Loading;
using Besm6.Hardcore.Memory;
using Besm6.Hardcore.Timing;

namespace Besm6.Hardcore.Machine;

/// <summary>
/// Корень композиции машины: процессор, плоская память, наносекундный календарь
/// и hosted-экстракоды. Владелец аппаратного исполнительного цикла.
/// </summary>
public sealed class HardcoreMachine
{
    public Processor Cpu { get; }
    public MappedMemory Memory { get; }
    public HardwareTimeline Timeline { get; }
    public ExtracodeHandler Extracodes { get; }
    public TapeMountService Tapes { get; }
    public bool Halted { get; private set; }
    public long InstructionsExecuted { get; private set; }

    /// <summary>Гостевые часы CTIME/STIME: модельное время квантуется до 20 мс.</summary>
    public bool GuestClockEnabled { get; set; }

    public HardcoreMachine(Action<string>? output = null, Func<string, string>? input = null, string? tapesDir = null)
    {
        Memory = new MappedMemory();
        Cpu = new Processor(Memory);
        Timeline = new HardwareTimeline();
        Tapes = new TapeMountService(tapesDir);
        var bindings = new HostedStorageBindings(
            u => Tapes.GetDiskByUnit(u),
            u => Tapes.GetDrumByUnit(u),
            (tapeId, unit) => Tapes.MountTape(unit, tapeId),
            (tapeId, unit, writePermit) => Tapes.MountTape(unit, tapeId, writePermit),
            tapeId => Tapes.FindUnitForTapeId(tapeId),
            mask => Tapes.ReleaseTapes(mask),
            (disc, file, writeMode) => Tapes.FileSearch(disc, file, writeMode),
            (unit, index, writeMode, fileOffset) => Tapes.FileMount(unit, index, writeMode, fileOffset),
            (unit, zones) => Tapes.ScratchMount(unit, zones));
        Extracodes = new ExtracodeHandler(
            Cpu,
            Memory,
            output ?? (s => Console.Write(s)),
            input ?? (p => { Console.Write(p); return Console.ReadLine() ?? ""; }),
            bindings,
            () => GuestClockEnabled ? (Timeline.Now.Nanoseconds / 20_000_000UL) * 0.02 : 0);
        Cpu.ExtracodeDispatch = Extracodes.Handle;
    }

    /// <summary>Сброс процессора с сохранением памяти, календаря и сервисов.</summary>
    public void Reset()
    {
        Halted = false;
        InstructionsExecuted = 0;
        Cpu.Reset();
    }

    public RunResult Run(long instructionLimit = 0)
    {
        Halted = false;
        while (true)
        {
            if (instructionLimit > 0 && InstructionsExecuted >= instructionLimit)
            {
                Extracodes.FinishOutput();
                return new(RunExitCode.LimitExceeded, InstructionsExecuted, Cpu.K);
            }

            try
            {
                Opcode op = Cpu.PeekOpcode();
                ulong cost = Besm6Timing.CostNs(op);
                bool stop = Cpu.Step();
                InstructionsExecuted++;
                Timeline.AdvanceTo(Timeline.Now + new HardwareDuration(cost));
                if (stop)
                {
                    Halted = true;
                    Extracodes.FinishOutput();
                    return new(RunExitCode.Stopped, InstructionsExecuted, Cpu.K);
                }
            }
            catch (ProcessorException ex)
            {
                Extracodes.FinishOutput();
                if (string.IsNullOrEmpty(ex.Message))
                {
                    Halted = true;
                    return new(RunExitCode.Stopped, InstructionsExecuted, Cpu.K);
                }
                if (Cpu.Intercept(ex.Message))
                    continue;
                Halted = true;
                return new(RunExitCode.Error, InstructionsExecuted, Cpu.K, ex.Message);
            }
            catch (Exception ex)
            {
                Halted = true;
                Extracodes.FinishOutput();
                return new(RunExitCode.Error, InstructionsExecuted, Cpu.K, ex.Message);
            }
        }
    }
}
