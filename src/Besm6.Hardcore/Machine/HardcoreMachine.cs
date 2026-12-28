using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Cpu;
using Besm6.Hardcore.Devices;
using Besm6.Hardcore.Memory;
using Besm6.Hardcore.Timing;

namespace Besm6.Hardcore.Machine;

/// <summary>
/// Корень композиции машины: процессор, память, наносекундный календарь и
/// контроллер устройств. Штатный режим — supervisor-машина OS Dubna с 128K
/// памяти; экстракоды обрабатывает гостевая ОС через supervisor-векторы.
/// </summary>
public sealed class HardcoreMachine
{
    public Processor Cpu { get; }
    /// <summary>Адресное пространство машины.</summary>
    public IMemory AddressSpace { get; }
    /// <summary>Память машины: 32K flat или 128K supervisor-режима.</summary>
    public MappedMemory Memory => (MappedMemory)AddressSpace;
    public HardwareTimeline Timeline { get; }
    public bool Halted { get; private set; }
    public long InstructionsExecuted { get; private set; }

    /// <summary>Контроллер устройств supervisor-режима.</summary>
    public SupervisorIoController? NativeIo { get; }

    public ProcessorProfile Profile { get; }

    public HardcoreMachine(ProcessorProfile profile = ProcessorProfile.Supervisor, IMemory? memory = null)
    {
        if (!Enum.IsDefined(profile))
            throw new ArgumentOutOfRangeException(nameof(profile));
        Profile = profile;
        if (profile == ProcessorProfile.Supervisor)
        {
            if (memory is null) AddressSpace = new MappedMemory(128 * 1024);
            else if (memory is MappedMemory) AddressSpace = memory;
            else throw new ArgumentException("Supervisor profile requires MappedMemory.", nameof(memory));
        }
        else
        {
            AddressSpace = memory ?? new MappedMemory();
            if (AddressSpace is not MappedMemory)
                throw new ArgumentException("Machine memory must be MappedMemory.", nameof(memory));
        }
        Cpu = new Processor(AddressSpace, profile);
        Timeline = new HardwareTimeline();
        if (Profile == ProcessorProfile.Supervisor && Cpu.Supervisor is { } supervisor)
        {
            NativeIo = new SupervisorIoController(Memory, Timeline);
            supervisor.Io = NativeIo;
            if (Environment.GetEnvironmentVariable("BESM6_TRACE_FAULTS") is not null)
            {
                if (long.TryParse(Environment.GetEnvironmentVariable("BESM6_TRACE_FROM"), out long from)) _traceFrom = from;
                if (ulong.TryParse(Environment.GetEnvironmentVariable("BESM6_TRACE_RING"), System.Globalization.NumberStyles.HexNumber, null, out ulong ringSignal)) _ringSignal = ringSignal;
                ((SupervisorControl)supervisor).InternalInterruptAccepted += (signal, returnWord, flags) =>
                {
                    Console.Error.WriteLine($"[iint] signal={signal:X} rw={returnWord:X} flags={flags:X} instrs={InstructionsExecuted} PC={Cpu.K:X}");
                    if (_ringSignal is { } target && signal == target)
                    {
                        Console.Error.WriteLine($"[ring signal={signal:X}]");
                        for (int n = 0; n < _ringCount; n++)
                            Console.Error.WriteLine(_ring[(_ringNext - _ringCount + n + 4096) % 4096]);
                    }
                };
            }
        }
    }

    /// <summary>
    /// Машина нативного режима: supervisor CPU, 128K-память с припиской/панелью,
    /// гостевые экстракоды (supervisor-векторы) и контроллер устройств.
    /// </summary>
    public static HardcoreMachine CreateNativeOs() =>
        new(ProcessorProfile.Supervisor, new MappedMemory(128 * 1024));

    /// <summary>Сброс процессора с сохранением памяти, календаря и сервисов.</summary>
    public void Reset()
    {
        Halted = false;
        InstructionsExecuted = 0;
        Cpu.Reset();
    }

    private long _traceFrom = long.MaxValue;
    private bool _running;
    private int _dumpAtKCount;
    private bool _logKTriggered;
    private int _logLeft;
    private ulong? _ringSignal;
    private readonly string?[] _ring = new string?[4096];
    private int _ringCount;
    private int _ringNext;
    private void AddRing(string entry)
    {
        _ring[_ringNext] = entry;
        _ringNext = (_ringNext + 1) % 4096;
        if (_ringCount < 4096) _ringCount++;
    }

    public void DumpTrace()
    {
        Console.Error.WriteLine("[ring dump]");
        for (int n = 0; n < _ringCount; n++)
            Console.Error.WriteLine(_ring[(_ringNext - _ringCount + n + 4096) % 4096]);
    }

    private const uint DispatcherIdleAddress = 0x920;
    private const int DispatcherIdleCounter = 13;

    /// <summary>
    /// Распознавание двух idle-циклов диспетчера OS Dubna (эталон set cpu idle=2): точный
    /// диспетчерский VLM 04440(15) и обобщённый U1a/xta/arx/atx/aex цикл.
    /// Нужно, чтобы вызвать check_initial_setup и прыгнуть к ближайшему событию.
    /// Обобщённый шаблон ускоряется только в проверяемом контексте диспетчера (ARCH-001):
    /// в математическом режиме пользовательский конечный цикл не должен получать прыжок
    /// по времени (250 ns на инструкцию, как у обычного исполнения).
    /// </summary>
    private bool TryGetNativeIdleTarget(out uint target, out ulong counter)
    {
        target = 0;
        counter = 0;
        if (NativeIo is null || Profile != ProcessorProfile.Supervisor || Cpu.Supervisor is not { } supervisor)
            return false;
        if (supervisor.Mode == SupervisorMode.Extracode && supervisor.ArithmeticStopBlocked &&
            !Cpu.RightInstruction && !Cpu.CActive && Cpu.K == DispatcherIdleAddress)
        {
            target = DispatcherIdleAddress;
            counter = Cpu.GetM(DispatcherIdleCounter);
            return true;
        }
        // Обобщённый цикл диспетчера OS Dubna (media/os-dubna: 0x747A/0x747C) исполняется
        // в режиме прерываний, с заблокированным остановом по арифметике и неактивным C;
        // в математическом режиме и режиме экстракодов шаблон не ускоряется (ARCH-001).
        if (supervisor.Mode != SupervisorMode.Interrupt ||
            !supervisor.ArithmeticStopBlocked || Cpu.CActive) return false;
        if (Cpu.RightInstruction) return false;
        uint pc = Cpu.K;
        if (!TryPeekCommandWord(pc, out ulong word)) return false;
        DecodedInstruction branch = InstructionCodec.DecodeHalf((uint)(word >> 24));
        if (branch.Opcode != Opcode.U1a) return false;
        uint candidate = Constants.NormalizeAddress(branch.Address + Cpu.GetM(branch.Register & 0xF));
        if (pc != Constants.NormalizeAddress(candidate + 2)) return false;
        if (!TryPeekCommandWord(candidate, out ulong w1) ||
            !TryPeekCommandWord(Constants.NormalizeAddress(candidate + 1), out ulong w2)) return false;
        DecodedInstruction a = InstructionCodec.DecodeHalf((uint)(w1 >> 24));
        DecodedInstruction b = InstructionCodec.DecodeHalf((uint)w1);
        DecodedInstruction c = InstructionCodec.DecodeHalf((uint)(w2 >> 24));
        DecodedInstruction d = InstructionCodec.DecodeHalf((uint)w2);
        if (a.Opcode != Opcode.Xta || b.Opcode != Opcode.Arx ||
            c.Opcode != Opcode.Atx || d.Opcode != Opcode.Aex) return false;
        if (b.Address != 0x1EF || a.Address != c.Address ||
            (a.Register | b.Register | c.Register | d.Register) != 0) return false;
        target = candidate;
        return true;
    }

    /// <summary>
    /// Спекулятивное чтение слова команды для эвристик и отладочного логирования:
    /// не публикует <see cref="MappedMemory.LastFault"/> и не бросает при отказе доступа.
    /// </summary>
    private bool TryPeekCommandWord(uint address, out ulong word)
    {
        try
        {
            word = Memory.PeekFetch(address);
            return true;
        }
        catch (Exception e) when (e is ProcessorException or MemoryProtectionException or MemoryControlException)
        {
            word = 0;
            return false;
        }
    }

    /// <summary>
    /// Выполняет инструкции до остановки, ошибки или лимита <paramref name="instructionLimit"/>
    /// (0 — без лимита по счётчику).
    /// </summary>
    /// <remarks>
    /// Контракт реентерабельности и потокобезопасности (RISK-002): машина не потокобезопасна
    /// и <see cref="Run"/> не реентерабелен. Вызывать его можно только из внешнего кода, но не
    /// из синхронных callback'ов устройств, <see cref="Timeline"/> или наблюдателей: вложенный
    /// вызов отклоняется с <see cref="InvalidOperationException"/> до изменения состояния
    /// CPU/машины (флаг выполнения сбрасывается при любом выходе из внешнего <see cref="Run"/>).
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// Предыдущий вызов <see cref="Run"/> ещё не завершён (вложенный вызов из callback'а).
    /// </exception>
    public RunResult Run(long instructionLimit = 0)
    {
        if (_running)
            throw new InvalidOperationException(
                "HardcoreMachine.Run is not reentrant; do not call Run from a device/timeline callback.");
        _running = true;
        try
        {
            return RunCore(instructionLimit);
        }
        finally
        {
            _running = false;
        }
    }

    private RunResult RunCore(long instructionLimit)
    {
        Halted = false;
        while (true)
        {
            if (instructionLimit > 0 && InstructionsExecuted >= instructionLimit)
                return new(RunExitCode.LimitExceeded, InstructionsExecuted, Cpu.K);

            uint stepK = Cpu.K;
            bool stepRight = Cpu.RightInstruction;
            uint stepM15 = Cpu.GetM(Constants.StackReg);
            if (!_logKTriggered && Environment.GetEnvironmentVariable("BESM6_LOG_AT_K") is { } logK &&
                stepK == Convert.ToUInt32(logK, 16))
            {
                _logKTriggered = true;
                _logLeft = int.TryParse(Environment.GetEnvironmentVariable("BESM6_LOG_COUNT"), out int lc) ? lc : 400;
                if (Environment.GetEnvironmentVariable("BESM6_MEM_RANGE") is { } range)
                {
                    string[] parts = range.Split('-');
                    uint from = Convert.ToUInt32(parts[0], 16), to = Convert.ToUInt32(parts[1], 16);
                    for (uint a = from; a < to; a++)
                        Console.Error.WriteLine($"[mem {a:X4}] {Memory.PhysicalMemory.ReadRaw(a).Data.Value:X12} {Memory.PhysicalMemory.ReadRaw(a + 1).Data.Value:X12}");
                }
            }
            if (_logLeft > 0)
            {
                string raw = "?";
                try
                {
                    ulong w = Memory.PeekFetch(stepK);
                    uint half = InstructionCodec.SelectHalf(w, stepRight);
                    raw = half.ToString("X6");
                }
                catch { }
                Console.Error.WriteLine($"[log] {InstructionsExecuted} K={stepK:X} {(stepRight ? "R" : "L")} raw={raw} A={Cpu.A.Value:X12} C={Cpu.C:X} M13={Cpu.GetM(13):X} M14={Cpu.GetM(14):X} M15={stepM15:X}");
                _logLeft--;
            }
            if (InstructionsExecuted >= _traceFrom)
            {
                string raw = "?";
                string op = "?";
                try
                {
                    ulong w = Memory.PeekFetch(stepK);
                    uint half = InstructionCodec.SelectHalf(w, stepRight);
                    raw = half.ToString("X6");
                    op = ((uint)InstructionCodec.DecodeHalf(half).Opcode).ToString("X2");
                }
                catch { }
                AddRing($"{InstructionsExecuted} K={stepK:X} {(stepRight ? "R" : "L")} raw={raw} op={op} C={Cpu.C:X} Cact={(Cpu.CActive ? 1 : 0)} M2={Cpu.GetM(2):X} M15={stepM15:X} A={Cpu.A.Value:X12}");
            }
            try
            {
                // 1 инструкция = 1 функциональный тик эталонной модели
                // (события устройств и таймеры привязаны к счётчику инструкций).
                ulong cost = NativeIo is not null
                    ? SupervisorIoController.FunctionalTickNs
                    : Besm6Timing.CostNs(Cpu.PeekOpcode());
                bool idleCandidate = TryGetNativeIdleTarget(out uint idleTarget, out ulong idleCounter);
                bool stop = Cpu.Step();
                InstructionsExecuted++;
                bool idle = idleCandidate && !Cpu.RightInstruction && Cpu.K == idleTarget &&
                    (idleTarget != DispatcherIdleAddress ||
                     Cpu.GetM(DispatcherIdleCounter) == ((idleCounter + 1) & Constants.AddrMask));
                if (idle && NativeIo is { } nativeIo)
                {
                    nativeIo.CheckInitialSetup();
                    if (nativeIo.NextScheduledNanoseconds is ulong next &&
                        next > Timeline.Now.Nanoseconds)
                        Timeline.AdvanceTo(new HardwareInstant(next));
                    else
                        Timeline.AdvanceTo(Timeline.Now + new HardwareDuration(cost));
                }
                else
                {
                    Timeline.AdvanceTo(Timeline.Now + new HardwareDuration(cost));
                }
                if (Environment.GetEnvironmentVariable("BESM6_DUMP_AT_K") is { } dumpK &&
                    Cpu.K == Convert.ToUInt32(dumpK, 16) &&
                    (long.TryParse(Environment.GetEnvironmentVariable("BESM6_DUMP_K_AFTER"), out long afterDump) ? InstructionsExecuted >= afterDump : true))
                {
                    int want = int.TryParse(Environment.GetEnvironmentVariable("BESM6_DUMP_AT_K_HIT"), out int h) ? h : 1;
                    _dumpAtKCount++;
                    if (_dumpAtKCount == want)
                    {
                        DumpTrace();
                    }
                }
                if (stop)
                {
                    Halted = true;
                    return new(RunExitCode.Stopped, InstructionsExecuted, Cpu.K);
                }
            }
            catch (ProcessorException ex)
            {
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
                string message = ex is HardwareCallbackException { InnerException: { } inner }
                    ? $"{inner.GetType().Name}: {inner.Message}"
                    : ex.Message;
                return new(RunExitCode.Error, InstructionsExecuted, Cpu.K, message);
            }
        }
    }
}
