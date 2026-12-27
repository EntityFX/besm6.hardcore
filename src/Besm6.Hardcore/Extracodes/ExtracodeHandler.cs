using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Cpu;
using Besm6.Hardcore.Storage;

namespace Besm6.Hardcore.Extracodes;

/// <summary>
/// Диспетчер hosted-экстракодов E50–E76.
/// </summary>
public sealed class ExtracodeHandler
{
    private readonly HostedMathService _math;
    private readonly HostedPrintService _print;
    private readonly HostedTerminalService _terminal;
    private readonly HostedStorageService _storage;
    private readonly HostedSystemService _system;

    public ExtracodeHandler(IRegisterOps cpu, IMemory memory, Action<string> output, Func<string, string> input)
        : this(cpu, memory, output, input, null, null)
    {
    }

    public ExtracodeHandler(
        IRegisterOps cpu,
        IMemory memory,
        Action<string> output,
        Func<string, string> input,
        HostedStorageBindings? tapes,
        Func<double>? guestTimeSeconds = null)
    {
        _math = new HostedMathService(cpu, memory, guestTimeSeconds);
        _print = new HostedPrintService(cpu, memory, output);
        _terminal = new HostedTerminalService(cpu, memory, output, input, _print.FinishOutput);
        HostedStorageBindings bindings = tapes ?? new HostedStorageBindings(
            _ => null,
            _ => null,
            (_, _) => false,
            null,
            _ => 0,
            _ => { },
            (_, _, _) => 0,
            (_, _, _, _) => 8,
            (_, _) => { });
        _storage = new HostedStorageService(cpu, memory, bindings);
        _system = new HostedSystemService(cpu, memory);
    }

    public void MapDrumToDisk(int drum, int diskUnit, TapeImage disk) =>
        _storage.MapDrumToDisk(drum, disk);

    public bool Handle(ExtracodeCall call)
    {
        Extracode code = call.Code;
        switch (code)
        {
            case Extracode.E50:
                _math.E50();
                return true;
            case Extracode.E51:
                _math.E51();
                return true;
            case Extracode.E52:
                _math.E52();
                return true;
            case Extracode.E53:
                _math.E53();
                return true;
            case Extracode.E54:
                _math.E54();
                return true;
            case Extracode.E55:
                _math.E55();
                return true;
            case Extracode.E56:
                _math.E56();
                return true;
            case Extracode.E57:
                _storage.E57();
                return true;
            case Extracode.E61:
                _terminal.E61();
                return true;
            case Extracode.E63:
                _system.E63();
                return true;
            case Extracode.E64:
                _print.E64();
                return true;
            case Extracode.E65:
                _system.E65();
                return true;
            case Extracode.E67:
                _system.E67();
                return true;
            case Extracode.E70:
                _storage.E70();
                return true;
            case Extracode.E71:
                _terminal.E71();
                return true;
            case Extracode.E72:
                _system.E72();
                return true;
            case Extracode.E73:
                return true;
            case Extracode.E74:
                throw new ProcessorException("");
            case Extracode.E75:
                _system.E75();
                return true;
            case Extracode.E76:
                _system.E76();
                return true;
            case Extracode.E20:
                return true;
            case Extracode.E21:
                return true;
            default:
                return false;
        }
    }

    public void FinishOutput() => _print.FinishOutput();
}
