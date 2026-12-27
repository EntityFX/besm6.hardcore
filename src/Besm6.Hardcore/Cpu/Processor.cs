using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Arithmetic;
using Besm6.Hardcore.Execution;

namespace Besm6.Hardcore.Cpu;

/// <summary>
/// Процессор БЭСМ-6: архитектурные регистры и исполнение полуслов команд.
/// </summary>
public sealed class Processor : IRegisters, IRegisterOps
{
    private readonly ProcessorState _state;
    private readonly IAlu _alu;
    private readonly InstructionExecutor _executor;

    public Processor(IMemory memory)
    {
        ArgumentNullException.ThrowIfNull(memory);
        Memory = memory;
        _state = new ProcessorState();
        _alu = new Alu(this);
        _executor = new InstructionExecutor(_state, memory, _alu);
        Reset();
    }

    public IMemory Memory { get; }

    public Word48 A
    {
        get => _state.A;
        set => _state.A = value;
    }

    public Word48 Y
    {
        get => _state.Y;
        set => _state.Y = value;
    }

    public uint R
    {
        get => _state.R;
        set => _state.R = value;
    }

    public uint C
    {
        get => _state.C;
        set => _state.C = value;
    }

    public bool CActive
    {
        get => _state.CActive;
        set => _state.CActive = value;
    }

    public uint K
    {
        get => _state.K;
        set => _state.K = value;
    }

    public ReadOnlySpan<uint> M => _state.M;

    public uint EffectiveAddress
    {
        get => _state.EffectiveAddress;
        set => _state.EffectiveAddress = value;
    }

    public int InterceptCount
    {
        get => _state.InterceptCount;
        set => _state.InterceptCount = value;
    }

    public uint InterceptAddress
    {
        get => _state.InterceptAddress;
        set => _state.InterceptAddress = value;
    }

    public Func<ExtracodeCall, bool>? ExtracodeDispatch
    {
        get => _executor.ExtracodeDispatch;
        set => _executor.ExtracodeDispatch = value;
    }

    public void Reset() => _state.Reset();

    public void StartAt(uint address)
    {
        _state.K = Constants.NormalizeAddress(address);
        _state.IsRightHalf = false;
    }

    /// <summary>
    /// Выполняет одну инструкцию (левую или правую половину слова).
    /// Возвращает true, когда процессор остановлен (команда СТОП).
    /// </summary>
    public bool Step() => _executor.Execute();

    /// <summary>
    /// Декодирует текущее полуслово без побочных эффектов.
    /// </summary>
    public Opcode PeekOpcode()
    {
        uint k = Constants.NormalizeAddress(_state.K);
        ulong word = Memory.Fetch(k);
        uint half = InstructionCodec.SelectHalf(word, _state.IsRightHalf);
        return InstructionCodec.DecodeHalf(half).Opcode;
    }

    public uint GetM(int index) => _state.M[index & Constants.IndexMask];

    public void SetM(int index, uint value) => _state.M[index & Constants.IndexMask] = value;

    public void SetA(ulong value) =>
        _state.A = Word48.FromInt48(value & Word48.Mask48);

    public void SetY(ulong value) =>
        _state.Y = Word48.FromInt48(value & Word48.Mask48);

    public void ArmDebugWatch(uint xfer, bool printInfo, uint mode, uint watch, uint cont)
    {
        _state.K = _state.Debug.Arm(xfer, printInfo, mode, watch, cont);
        _state.IsRightHalf = false;
    }

    public bool Intercept(string message)
    {
        if (_state.InterceptCount > 0 &&
            (message == "Arithmetic overflow" || message == "Division by zero"))
        {
            _state.InterceptCount--;
            _state.K = Constants.NormalizeAddress(_state.InterceptAddress);
            _state.IsRightHalf = false;
            _state.CActive = false;
            _state.C = 0;
            return true;
        }
        return false;
    }
}
