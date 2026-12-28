using Besm6.Hardcore.Architecture;

namespace Besm6.Hardcore.Cpu;

/// <summary>
/// Минимальное supervisor-состояние по TO-8 §§3.55–3.60, 6.16, 6.35 и 7.5–7.21.
/// Асинхронные устройства, проверка watchpoint'ов и приписка/защита страниц
/// отложены до следующих этапов.
/// </summary>
public sealed class SupervisorControl : ISupervisorControl
{
    public const uint SavedFlagsMask = 0x73F;
    public const uint SavedRightHalf = 0x100;
    public const uint SavedNextInstruction = 0x200;
    public const uint SavedAddressModification = 0x10;
    public const uint ExtracodeStatus = 0x407;

    private readonly ProcessorState _state;
    private readonly ISupervisorMemory _memory;
    private readonly uint[] _special = new uint[32];
    private ControlUnitStatus _status;
    private SupervisorMode _mode;
    private int _instructionWatchDelay;
    private bool _instructionWatchActive;
    private bool _operandWatchActive;
    private bool _internalInterruptGuard;

    internal SupervisorControl(ProcessorState state, ISupervisorMemory memory)
    {
        _state = state;
        _memory = memory;
        ResetCpu();
    }

    public ISupervisorIo? Io { get; set; }
    public Action<string>? EntryTrace { get; set; }
    public ulong InternalInterrupts { get; private set; }
    public uint SavedFlags => _special[23];
    public bool IsSupervisor => Mode != SupervisorMode.Mathematical;
    public bool ArithmeticStopBlocked { get; private set; } = true;
    public bool AcceptsExternalInterrupt => !_internalInterruptGuard;
    public bool PanelStopEnabled { get; set; } = true;

    internal bool FastInstructionWatchActive => _instructionWatchActive;
    internal bool FastOperandWatchActive => _operandWatchActive;
    internal int FastInstructionWatchDelay => _instructionWatchDelay;

    public event Action<ulong, uint, uint>? InternalInterruptAccepted;

    /// <summary>Программный сброс CPU: память, RP/RZ и устройства сохраняются.</summary>
    public void ResetCpu()
    {
        Array.Clear(_special);
        InternalInterrupts = 0;
        ArithmeticStopBlocked = true;
        _internalInterruptGuard = false;
        _instructionWatchActive = _operandWatchActive = false;
        _instructionWatchDelay = 0;
        Status = new((ControlUnitFlags)0x40F);
        _special[23] = 0x407;
        Mode = SupervisorMode.Extracode;
        _memory.InvertLeftStoreControl = false;
        _memory.InvertRightStoreControl = false;
    }

    public ControlUnitStatus Status
    {
        get => _status;
        set
        {
            _status = value;
            _memory.ApplyControlStatus(value);
        }
    }

    public SupervisorMode Mode
    {
        get => _mode;
        set
        {
            if ((value & ~(SupervisorMode.Extracode | SupervisorMode.Interrupt)) != 0)
                throw new ArgumentOutOfRangeException(nameof(value));
            _mode = value;
            _memory.Supervisor = value != SupervisorMode.Mathematical;
        }
    }

    public uint ReadModifier(int register)
    {
        ValidateRegister(register);
        if (register < 16) return register == 0 ? 0 : _state.M[register];
        RequireSupervisor();
        if (register == 16) return _state.C;
        if (register is 17 or 28 or 29)
            throw new ProcessorException("Illegal instruction: special modifier is write-only (TO-8 §§7.8, 7.19, 7.21).");
        if (register is 23 or 26 or 27) return _special[register];
        throw Unsupported(register);
    }

    public void WriteModifier(int register, uint value)
    {
        ValidateRegister(register);
        value &= 0x7FFF;
        if (register < 16)
        {
            if (register != 0) _state.M[register] = value;
            return;
        }
        RequireSupervisor();
        switch (register)
        {
            case 16:
                _state.C = value;
                break;
            case 17:
                Status = new((ControlUnitFlags)(value & ControlUnitStatus.KnownMask));
                break;
            case 23:
                _special[23] = value & SavedFlagsMask;
                break;
            case 26:
            case 27:
                _special[register] = value;
                break;
            case 28:
            case 29:
                _special[register] = value | (Status.AssignmentBlocked ? 0x8000u : 0);
                if (register == 28)
                {
                    _instructionWatchActive = true;
                    _instructionWatchDelay = 5;
                }
                else
                {
                    _operandWatchActive = true;
                }
                break;
            default:
                throw Unsupported(register);
        }
    }

    public uint GetComparisonAddress(int register)
    {
        if (register is not (28 or 29)) throw new ArgumentOutOfRangeException(nameof(register));
        return _special[register];
    }

    public void CompletedInstruction()
    {
        _internalInterruptGuard = false;
        if (_instructionWatchDelay > 0) _instructionWatchDelay--;
    }

    public SupervisorSnapshot Snapshot()
    {
        var registers = _special.AsSpan(16, 16).ToArray();
        registers[0] = _state.C;
        registers[1] = Status.EncodedControls;
        return new(Status, Mode, InternalInterrupts, registers, ArithmeticStopBlocked,
            PanelStopEnabled, _instructionWatchActive, _operandWatchActive, _instructionWatchDelay);
    }

    public void EnterExtracode(uint opcode, uint effectiveAddress, uint returnWord)
    {
        TraceEntry("extracode", opcode);
        if (Environment.GetEnvironmentVariable("BESM6_TRACE_XC") is not null)
        {
            Console.Error.WriteLine($"[xc] {opcode:X2}");
            if (Environment.GetEnvironmentVariable("BESM6_TRACE_E57") is not null && opcode == 0x2F)
                Console.Error.WriteLine($"[e57] A={_state.A.Value:X} ea={effectiveAddress:X} rw={returnWord:X} M13={_state.M[13]:X} M15={_state.M[15]:X} K={_state.K:X}");
            if (Environment.GetEnvironmentVariable("BESM6_TRACE_E57") is not null && opcode == 0x38)
                Console.Error.WriteLine($"[e70] A={_state.A.Value:X} ea={effectiveAddress:X} M13={_state.M[13]:X} K={_state.K:X}");
        }
        uint vector = opcode switch
        {
            >= 0x28 and <= 0x3F => 0x140 + opcode,
            0x80 => 0x170,
            0x88 => 0x171,
            _ => throw new ArgumentOutOfRangeException(nameof(opcode))
        };
        _special[23] = CaptureStatusAndSupervisor();
        _special[26] = returnWord & 0x7FFF;
        _state.M[14] = effectiveAddress & 0x7FFF;
        Enter(vector, SupervisorMode.Extracode, haltOnEntry: true);
    }

    public void EnterExternal()
    {
        // Сводка периферийного запроса (бит 37) уже выставлена в главном регистре
        // до проверки допуска (TO-8 ч. IX §§6.24, 6.33), см. SupervisorIoController.
        TraceEntry("external", 0);
        _special[23] = CaptureStatusAndSupervisor() |
            (_state.CActive ? SavedAddressModification : 0);
        _special[27] = _state.K & 0x7FFF;
        Enter(0x141, SupervisorMode.Interrupt);
    }

    public void LatchInternalCause(ulong interruptFlags) =>
        InternalInterrupts |= interruptFlags & Word48.Mask48;

    public void AcceptInternalInterrupt(ulong signal, uint returnWord, uint savedFlags)
    {
        InternalInterruptAccepted?.Invoke(signal, returnWord, savedFlags);
        bool arithmetic = (signal & (3UL << 21)) != 0;
        bool control = (signal & ((1UL << 20) | (1UL << 14))) != 0;
        bool operandProtection = (signal & (1UL << 19)) != 0 && (signal & (1UL << 20)) == 0;
        ControlUnitFlags stop = arithmetic
            ? ControlUnitFlags.StopOnInternalInterrupt | ControlUnitFlags.StopOnControlInterrupt
            : control
                ? ControlUnitFlags.StopOnControlInterrupt
                : ControlUnitFlags.StopOnInternalInterrupt;
        if (!operandProtection && (!arithmetic || !ArithmeticStopBlocked) && (Status.Flags & stop) != 0)
            throw new SupervisorHaltException(signal);
        bool doubleInterrupt = _internalInterruptGuard;
        _internalInterruptGuard = true;
        EnterInternal(signal, returnWord, savedFlags);
        if (doubleInterrupt)
            throw new ProcessorException("Double interrupt");
    }

    public void EnterInternal(ulong interruptFlags, uint returnWord, uint savedFlags)
    {
        TraceEntry("internal", returnWord, interruptFlags);
        if (Environment.GetEnvironmentVariable("BESM6_TRACE_INT") is not null)
            Console.Error.WriteLine($"[enter-int] sig={interruptFlags:X} rw={returnWord:X} sf={savedFlags:X} mode={Mode} K={_state.K:X} right={_state.IsRightHalf}");
        LatchInternalCause(interruptFlags);
        _special[23] = (CaptureFlags() & ~(SavedRightHalf | SavedNextInstruction)) |
            (savedFlags & (SavedRightHalf | SavedNextInstruction | 0x30u));
        _special[27] = returnWord & 0x7FFF;
        Enter(0x140, SupervisorMode.Interrupt);
    }

    public void ReturnFromInterrupt(uint instructionRegister)
    {
        if (!IsSupervisor) throw new ProcessorException("Return from interrupt requires supervisor mode.");
        uint saved = _special[23];
        Status = new((ControlUnitFlags)((Status.EncodedControls & (uint)ControlUnitFlags.MatchWriteAddress) |
            (saved & ControlUnitStatus.AddressControlMask)));
        Mode = (SupervisorMode)((saved >> 2) & 3);
        _state.K = _special[24 + ((int)instructionRegister & 3)];
        _state.IsRightHalf = (saved & SavedRightHalf) != 0;
        _state.CActive = (saved & SavedAddressModification) != 0 && _state.C != 0;
        if (Environment.GetEnvironmentVariable("BESM6_TRACE_INT") is not null)
            Console.Error.WriteLine($"[iret] reg={instructionRegister & 3} saved={saved:X} -> K={_state.K:X} right={_state.IsRightHalf} mode={Mode} C={_state.C:X} Cact={( _state.CActive ? 1 : 0)}");
    }

    public Word48 ReadRegister(uint address)
    {
        RequireSupervisor();
        uint register = address & 0x7F;
        if (register < 8)
            return _memory.ReadOperandBufferRegister((int)register).Data;
        if (register == 0x1F)
            return new(InternalInterrupts | (Io?.ReadRegister(register).Value ?? 0));
        return _state.A;
    }

    public void WriteRegister(uint address, Word48 value)
    {
        RequireSupervisor();
        uint register = address & 0x7F;
        if (register < 8)
        {
            _memory.WriteOperandBufferRegister((int)register, value);
            return;
        }
        if (register is >= 0x10 and <= 0x17)
        {
            _memory.ValidateImportAssignmentGroup(register & 7, value);
            _memory.GuestAssignmentChanging();
            _memory.ImportAssignmentGroup(register & 7, value);
            return;
        }
        if (register is >= 0x18 and <= 0x1B)
        {
            _memory.ImportProtectionGroup(register & 3, value);
            return;
        }
        if (register is >= 0x40 and <= 0x5F)
        {
            ArithmeticStopBlocked = (register & 1) != 0;
            _memory.InvertRightStoreControl = (register & 2) != 0;
            _memory.InvertLeftStoreControl = (register & 4) != 0;
            return;
        }
        if (register == 0x1F)
        {
            InternalInterrupts &= value.Value;
            Io?.WriteRegister(register, value);
            return;
        }
        if (register is 0x1D or 0x1E)
        {
            Io?.WriteRegister(register, value);
            return;
        }
    }

    private uint CaptureStatusAndSupervisor() =>
        (Status.EncodedControls & ControlUnitStatus.AddressControlMask) | ((uint)Mode << 2);

    private uint CaptureFlags() => CaptureStatusAndSupervisor() |
        (_state.CActive ? SavedAddressModification : 0) |
        (_state.IsRightHalf ? SavedRightHalf : 0);

    private void TraceEntry(string kind, uint tag, ulong signal = 0) => EntryTrace?.Invoke(
        $"{kind} tag=0o{Convert.ToString(tag, 8)} sig=0o{Convert.ToString((long)signal, 8)} " +
        $"K=0o{Convert.ToString(_state.K, 8)} H={(_state.IsRightHalf ? 1 : 0)} " +
        $"PSW=0o{Convert.ToString(Status.EncodedControls, 8)} SPSW=0o{Convert.ToString(_special[23], 8)} " +
        $"mode={Mode} CA={(_state.CActive ? 1 : 0)}");

    private void Enter(uint vector, SupervisorMode mode, bool haltOnEntry = false)
    {
        Status = haltOnEntry
            ? new((ControlUnitFlags)ExtracodeStatus)
            : new((ControlUnitFlags)(Status.EncodedControls | ControlUnitStatus.AddressControlMask));
        Mode = mode;
        _state.K = vector;
        _state.IsRightHalf = false;
        _state.CActive = false;
    }

    private void RequireSupervisor()
    {
        if (!IsSupervisor) throw new ProcessorException("Illegal instruction: register access requires supervisor mode.");
    }

    private static NotSupportedException Unsupported(int register) =>
        new($"Special modifier {register} is not implemented.");

    private static void ValidateRegister(int register)
    {
        if (register is < 0 or > 31) throw new ArgumentOutOfRangeException(nameof(register));
    }
}
