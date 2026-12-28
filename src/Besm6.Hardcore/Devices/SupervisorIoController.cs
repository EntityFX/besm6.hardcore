using System.Numerics;
using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Cpu;
using Besm6.Hardcore.Memory;
using Besm6.Hardcore.Timing;

namespace Besm6.Hardcore.Devices;

/// <summary>
/// Минимальный supervisor-контроллер устройств для нативной загрузки OS Dubna
/// и карточного задания. Порт эталонного SupervisorIoController (обмен барабанов/
/// дисков, консоль, serial, АЦПУ, ВУ-перфокарты, таймер, прерывания).
/// События планируются на HardwareTimeline в «функциональных тиках» эталона,
/// спроецированных на наносекундный календарь (1 тик = 250 нс), поскольку
/// Hardcore-машина не имеет потактовой функциональной модели.
/// Плоттер, перфоратор, бумажные ленты, АЦПУ ЕС, магнитные ленты, OSA и DKS
/// не реализованы (заглушки/отказ как в эталоне для отсутствующих устройств).
/// </summary>
public sealed partial class SupervisorIoController : ISupervisorIo
{
    public const int ZoneWords = 1032;
    public const int FormattedDiskZones = 1015;
    public const ulong Channel3Free = 1UL << 28;
    public const ulong Channel4Free = 1UL << 27;
    public const ulong PanelRequestInterrupt = 1UL << 31;
    public const ulong TimerInterrupt = 1UL << 39;
    public const ulong SlowClockInterrupt = 1UL << 9;
    public const ulong PeripheralInterrupt = 1UL << 36;
    public const ulong Drum1Free = 1UL << 45;
    public const ulong Drum2Free = 1UL << 44;
    public const ulong SerialInterrupt = 1UL << 18;
    public const ulong SerialInputStart = 1UL << 30;
    private const ulong WiredInterrupts = (3UL << 44) | (15UL << 32) | (31UL << 24);
    private const uint WiredPeripheral = (3U << 20) | (15U << 14);
    private const uint PageMode = 1U << 18;
    private const uint ReadOperation = 1U << 17;
    private const uint SystemDataOnly = 1U << 20;
    private const uint GoodStatus = 0x300100;
    private const uint EsStatusNotReady = 0x200;
    private const ulong ConsoleTypingTicks = 100_000;

    /// <summary>Цена одного функционального тика эталона на нашем календаре (нс).</summary>
    public const ulong FunctionalTickNs = 250;

    private readonly MappedMemory _memory;
    private readonly HardwareTimeline _timeline;
    private ulong _interrupts;
    private uint _peripheral;
    private uint _peripheralMask;
    private uint _panelTableau;
    private uint _ready = 3U << 18;
    private uint _ready2 = (1U << 23) | (1U << 19);
    private ulong _completionDelayTicks = 20;


    // Devices exposed by the controller (subset of the reference event surface).
    public event Action<int, byte>? ConsoleOutput;
    public event Action<int, byte>? SerialOutput;
    public event Action<int>? SerialFramingError;
    public event Action<int, byte[][]>? PrinterOutput;
    public event Action<int, int>? CardDeckAttached;
    public event Action<int, int, uint, bool>? DrumTransfer;
    public event Action<int, int, uint, bool>? DiskTransfer;
    public event Action<int, int, uint>? DrumCompleted;
    public event Action<int, int, uint>? CardColumn;

    public SupervisorIoController(MappedMemory memory, HardwareTimeline timeline)
    {
        _memory = memory ?? throw new ArgumentNullException(nameof(memory));
        _timeline = timeline ?? throw new ArgumentNullException(nameof(timeline));
    }

    public MappedMemory Memory => _memory;
    public bool UsesHardwareTiming => true;
    public int CompletedTransfers { get; private set; }
    public int CompletedHeaderReads { get; private set; }
    public int CompletedDrumTransfers { get; private set; }
    public ulong ExternalInterruptMask { get; private set; }

    /// <summary>
    /// Главный регистр запросов с периферийной сводкой (TO-8 ч. IX §§6.24, 6.33;
    /// SIMH besm6_cpu.c: <c>if (PRP &amp; MPRP) GRP |= GRP_SLAVE</c>): включённый
    /// периферийный запрос (PRP &amp; MPRP != 0) сразу выставляет бит 37 главного
    /// регистра и виден в регистре 31. Главная маска (регистр 30) управляет только
    /// доставкой, поэтому снятие или маскирование источника убирает бит.
    /// </summary>
    private ulong InterruptRegister => (_peripheral & _peripheralMask) != 0
        ? _interrupts | PeripheralInterrupt
        : _interrupts;

    public ulong PendingExternalInterrupts => InterruptRegister & ExternalInterruptMask;
    public uint PeripheralInterrupts => _peripheral;
    public uint PeripheralInterruptMask => _peripheralMask;
    public bool PendingPeripheralInterrupt => (_peripheral & _peripheralMask) != 0;
    public bool Ext32Enabled => true;
    public ulong CompletionDelayTicks
    {
        get => _completionDelayTicks;
        set { if (value == 0) throw new ArgumentOutOfRangeException(nameof(value)); _completionDelayTicks = value; }
    }

    public void Reset()
    {
        _interrupts = 0;
        ExternalInterruptMask = 0;
        CancelPendingOperations();
    }

    /// <summary>
    /// Отменяет все отложенные callback'и, запланированные этим контроллером на
    /// общем <see cref="HardwareTimeline"/> (барабаны, диски, консоль, serial, АЦПУ,
    /// ВУ-перфокарты, MG, таймер и часы), и очищает связанное состояние ожидания.
    /// События других владельцев календаря не затрагиваются.
    /// </summary>
    public void CancelPendingOperations()
    {
        Cancel(_timer);
        _timer = null;
        _timerPeriod = 0;
        _includeSlowClock = false;
        _timerPulses = 0;
        Cancel(_serialClock);
        _serialClock = null;
        _serialPeriod = 0;
        for (int index = 0; index < 2; index++)
        {
            Cancel(_consolePending[index]);
            _consolePending[index] = null;
            Cancel(_consoleTyping[index]);
            _consoleTyping[index] = null;
            _consoleInputQueue[index].Clear();
            Cancel(_drumPending[index]);
            _drumPending[index] = null;
            Cancel(_diskReleasePending[index]);
            _diskReleasePending[index] = null;
            Cancel(_channels[index].Pending);
            _channels[index].Pending = null;
            Cancel(_vuReaders[index].Pending);
            _vuReaders[index].Pending = null;
            Cancel(_printers[index].Pending);
            _printers[index].Pending = null;
        }
        for (int unit = 0; unit < _mgUnits.Length; unit++)
        {
            Cancel(_mgUnits[unit].Pending);
            _mgUnits[unit].Pending = null;
        }
    }

    public Word48 ReadRegister(uint register) => register is 31 or 159
        ? new(InterruptRegister)
        : throw new NotSupportedException($"Unsupported supervisor register read: {register}.");

    public void WriteRegister(uint register, Word48 value)
    {
        switch (register)
        {
            case 29: break; // plotter output (absent)
            case 30: ExternalInterruptMask = value.Value; break;
            case 31: _interrupts &= value.Value | WiredInterrupts; break;
            default: throw new NotSupportedException($"Unsupported supervisor register write: {register}.");
        }
    }

    public void RaiseInterrupts(ulong bits) => _interrupts |= bits & Word48.Mask48;

    /// <summary>
    /// Явно защёлкивает сводку периферийного запроса в главном регистре. В модели
    /// SIMH (<c>if (PRP &amp; MPRP) GRP |= GRP_SLAVE</c>) сводка включённого запроса уже
    /// видна через <see cref="InterruptRegister"/>, поэтому метод идемпотентен и
    /// сохраняется для контракта <see cref="ISupervisorIo"/>.
    /// </summary>
    public void LatchPeripheralInterrupt()
    {
        if ((_peripheral & _peripheralMask) != 0) _interrupts |= PeripheralInterrupt;
    }

    private readonly HashSet<uint>? _seenRead = Environment.GetEnvironmentVariable("BESM6_TRACE_DEV") is not null ? new() : null;
    private readonly HashSet<uint>? _seenWrite = Environment.GetEnvironmentVariable("BESM6_TRACE_DEV") is not null ? new() : null;

    public Word48 ReadDevice(uint address)
    {
        uint port = address & 0x8FF;
        if (_seenRead is not null && _seenRead.Add(port)) Console.Error.WriteLine($"[devr] {port}");
        if (Environment.GetEnvironmentVariable("BESM6_TRACE_MG") is not null && port is (>= 2115 and <= 2118))
            Console.Error.WriteLine($"[mg-read] port={port} val={MgState((int)(port - 2115)):X}");
        return port switch
        {
            2048 => new(0),
            2051 or 2052 => new(_channels[port - 2051].Status),
            2058 => new((ulong)(uint)EsCountRegister()), // ES-5017 words read by last exchange
            2060 or 2061 => new(0), // paper tape readers absent
            2072 => new(_peripheral & 0xFFF000),
            2073 => new(_ready),
            2076 => new((_peripheral & 0xFFF) | 0x1F),
            2077 => new(_diskErrors | _drumErrors | _mgFail),
            2071 => new(0), // ES printer ДРП
            2104 or 2105 => new(EsStatusNotReady), // АЦПУ ЕС not attached
            2112 => new(_serialIn),
            2114 => new(_ready2),
            2115 or 2116 or 2117 or 2118 => new(MgState((int)(port - 2115))), // MG controllers
            2119 => new(0),
            2125 => new((ulong)(uint)EsStatusRegister()),
            2127 => new((ulong)(uint)EsErrorsRegister()),
            2147 => new(0),
            2152 => ReadVuRegister(0),
            2155 => new(1UL << 19), // clc_status: plotter absent
            2156 => ReadVuRegister(1),
            >= 2160 and <= 2167 => new(0xFFFFF), // card punch absent
            2168 or 2169 or 2170 or 2171 => new(0),
            >= 2176 and <= 2207 => new(0), // OSA disabled
            2172 or 2173 => ReadConsoleInput((int)(port - 2172)),
            2175 => ReadPanelTableau(),
            2054 or 2055 => throw UnimplementedDevice(address),
            >= 2144 and <= 2159 => throw UnimplementedDevice(address),
            _ => throw Unsupported("device read", address)
        };
    }

    public void WriteDevice(uint address, Word48 value)
    {
        uint port = address & 0x8FF;
        if (_seenWrite is not null && _seenWrite.Add(port)) Console.Error.WriteLine($"[devw] {port}");
        uint command = (uint)value.Value;
        switch (port)
        {
            case 0: break; // momentary printer solenoid release
            case 1: case 2: TransferDrum((int)port - 1, command); break;
            case 3: case 4: SetupDisk((int)port - 3, command); break;
            case 5: case 6: MgIo((int)port - 3, command); break;
            case 8: case 9: break; // paper tape reader absent
            case 12: case 13: ControlPrinter((int)port - 12, command & 15); break;
            case 104: case 105: ControlCardReader((int)port - 104, command & 0x1F); break;
            case 19: case 20: ControlDisk((int)port - 19, command); break;
            case 22: break; // ES printer mask
            case 24: _peripheral &= (command & 0xFFFFFF) | WiredPeripheral; break;
            case 25: RaiseInterrupts((ulong)(command & 0xFFFFFF) << 24); break;
            case 28: _peripheralMask = command & 0xFFFFFF; break;
            case 56: case 57: break; // АЦПУ ЕС absent
            case 96: _serialOut = command & 0xFFFFFF; break;
            case 98: _peripheral |= command & 0xFFFFFF; break;
            case 103: break;
            case 106: break; // plotter pen move (absent)
            case 107: ClearMuxInterface(); break;
            case 124: case 125: PrintConsole((int)port - 124, (byte)command); break;
            case 127: _panelTableau = command & 0xFFFFFF; break;
            case 97: MgFormat(command); break; // MG format
            case 99: break; // mux_send
            case 108: case 109: break; // card punch absent
            case >= 112 and <= 119: break; // card punch write absent
            case 120: case 121: break; // paper tape punch absent
            case 122: case 123: break;
            case 126: break;
            default:
                if (port is >= 32 and <= 47)
                {
                    StrikePrinter(port >= 40 ? 1 : 0, (int)(port & 7), command & 65535);
                    break;
                }
                if (port is >= 64 and <= 95) { MgCtl((int)port - 64, command); break; }
                if (port is >= 128 and <= 159) break; // OSA write disabled
                if (port is >= 2176 and <= 2207) break;
                throw Unsupported("device write", address);
        }
    }

    private static ProcessorException UnimplementedDevice(uint address) =>
        new($"Unimplemented supervisor device address: octal {Convert.ToString(address, 8)}.");

    private Word48 ReadPanelTableau() => new(_panelTableau);

    private Word48 ReadVuRegister(int reader)
    {
        uint value = _vuReaders[reader].Register;
        return new(value);
    }

    private Word48 ReadConsoleInput(int channel) => new(_consoleInput[channel]);

    private static NotSupportedException Unsupported(string operation, uint address) =>
        new($"Unsupported supervisor {operation}: octal {Convert.ToString(address, 8)}.");

    private readonly Dictionary<HardwareEventToken, long> _eventIds = new();
    private readonly Dictionary<long, ulong> _eventTimes = new();
    private long _nextEventId;

    private HardwareEventToken ScheduleTicks(ulong ticks, Action callback)
    {
        if (ticks == 0) ticks = 1;
        long id = ++_nextEventId;
        ulong time = checked(_timeline.Now.Nanoseconds + ticks * FunctionalTickNs);
        HardwareEventToken token = default;
        token = _timeline.ScheduleAt(new HardwareInstant(time), () =>
        {
            _eventTimes.Remove(id);
            _eventIds.Remove(token);
            callback();
        });
        _eventIds[token] = id;
        _eventTimes[id] = time;
        return token;
    }

    /// <summary>Ближайший запланированный момент событий устройств (для idle-skip).</summary>
    public ulong? NextScheduledNanoseconds =>
        _eventTimes.Count == 0 ? null : _eventTimes.Values.Min();

    private void Cancel(HardwareEventToken? token)
    {
        if (token is not { } value) return;
        _timeline.Cancel(value);
        if (_eventIds.Remove(value, out long id)) _eventTimes.Remove(id);
    }

    /// <summary>
    /// Эталонный ответ на запрос настройки пульта от OS Dubna (check_initial_setup):
    /// выставляет смену оператора в ТР4–ТР6 и поднимает GRP_PANEL_REQ (бит 32),
    /// когда диспетчер уже ждёт панельный запрос. Вызывается только из idle-цикла.
    /// </summary>
    public void CheckInitialSetup()
    {
        ulong taken = _memory.PhysicalMemory.ReadRaw(0x122).Data.Value; // 0442
        if ((taken & (1UL << 46)) == 0 || (taken & (1UL << 6)) != 0) return;
        if ((ExternalInterruptMask & PanelRequestInterrupt) == 0) return;
        ulong mgrpCopy = _memory.PhysicalMemory.ReadRaw(0x32D).Data.Value; // 01455
        if (((mgrpCopy >> 21) & 3) == 0)
        {
            _memory.SetPanel(6, MemoryWord50.Form(new(8), false, false));
            _memory.SetPanel(4, MemoryWord50.Form(new(1), false, false));
            _memory.SetPanel(5, MemoryWord50.Form(new(1UL << 21), false, false));
        }
        else
        {
            DateTime now = DateTime.Now;
            ulong low = _memory.PhysicalMemory.ReadRaw(0x91).Data.Value & 7; // 0221
            ulong date = (ulong)(now.Day / 10) << 33 |
                (ulong)(now.Day % 10) << 29 |
                (ulong)(now.Month / 10) << 28 |
                (ulong)(now.Month % 10) << 24 |
                (ulong)(now.Year % 10) << 20 |
                (ulong)((now.Year / 10) % 10) << 16 | low;
            _memory.PhysicalMemory.WriteRaw(0x91, MemoryWord50.Form(new(date), false, false));
            _memory.SetPanel(6, MemoryWord50.Form(new(14), false, false));
            _memory.SetPanel(4, MemoryWord50.Form(new(0), false, false));
            ulong time = ((ulong)(uint)(now.Hour / 10) << 12) |
                ((ulong)(uint)(now.Hour % 10) << 8) |
                ((ulong)(uint)(now.Minute / 10) << 4) |
                (ulong)(uint)(now.Minute % 10);
            _memory.SetPanel(5, MemoryWord50.Form(new(time), false, false));
        }
        RaiseInterrupts(PanelRequestInterrupt);
    }

    // ─── Timer ───────────────────────────────────────────────────────────
    private HardwareEventToken? _timer;
    private ulong _timerPeriod;
    private bool _includeSlowClock;
    private uint _timerPulses;

    public ulong TimerPeriodTicks { get; set; } = 32_000;

    public void StartTimer(ulong periodTicks, bool includeSlowClock = false)
    {
        if (periodTicks == 0) throw new ArgumentOutOfRangeException(nameof(periodTicks));
        StopTimer();
        _timerPeriod = periodTicks;
        TimerPeriodTicks = periodTicks;
        _includeSlowClock = includeSlowClock;
        _timer = ScheduleTicks(periodTicks, TimerElapsed);
    }

    public void StopTimer()
    {
        Cancel(_timer);
        _timer = null;
        _timerPeriod = 0;
        _includeSlowClock = false;
        _timerPulses = 0;
    }

    private void TimerElapsed()
    {
        _timer = null;
        ulong signals = TimerInterrupt;
        if (_includeSlowClock && (++_timerPulses & 3) == 0) signals |= SlowClockInterrupt;
        if (_timerPeriod != 0) _timer = ScheduleTicks(_timerPeriod, TimerElapsed);
        RaiseInterrupts(signals);
    }

    // ─── Parallel Consul (Vidi) ──────────────────────────────────────────
    private readonly byte[] _consoleInput = new byte[2];
    private readonly bool[] _consoleConnected = new bool[2];
    private readonly HardwareEventToken?[] _consolePending = new HardwareEventToken?[2];
    private readonly Queue<byte>[] _consoleInputQueue = [new(), new()];
    private readonly HardwareEventToken?[] _consoleTyping = new HardwareEventToken?[2];
    private readonly ulong[] _consoleTypeTicks = [ConsoleTypingTicks, ConsoleTypingTicks];

    public bool IsConsoleInputIdle
    {
        get
        {
            for (int channel = 0; channel < 2; channel++)
            {
                if (_consoleInputQueue[channel].Count != 0 || _consoleTyping[channel] is not null) return false;
                if ((_peripheral & (1U << (11 - channel))) != 0) return false;
            }
            return true;
        }
    }

    public void TypeConsoleText(int channel, string text, ulong charTicks = ConsoleTypingTicks)
    {
        if (channel is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(channel));
        ArgumentNullException.ThrowIfNull(text);
        if (charTicks == 0) throw new ArgumentOutOfRangeException(nameof(charTicks));
        foreach (char character in text)
        {
            int code = ToConsoleByte(character);
            if (code >= 0) _consoleInputQueue[channel].Enqueue((byte)code);
        }
        _consoleTypeTicks[channel] = charTicks;
        ScheduleConsoleTyping(channel);
    }

    private static int ToConsoleByte(char character)
    {
        int value = character;
        if (value <= 0x5F) return value;
        if (value >= 'a' && value <= 'z') return value + 'Z' - 'z';
        return NativeEncoding.UnicodeToKoi7(value);
    }

    private void ScheduleConsoleTyping(int channel)
    {
        if (_consoleTyping[channel] is not null || _consoleInputQueue[channel].Count == 0) return;
        _consoleTyping[channel] = ScheduleTicks(_consoleTypeTicks[channel], () =>
        {
            _consoleTyping[channel] = null;
            if (_consoleInputQueue[channel].Count == 0) return;
            uint pending = 1U << (11 - channel);
            if ((_peripheral & pending) != 0)
            {
                ScheduleConsoleTyping(channel);
                return;
            }
            ReceiveConsole(channel, _consoleInputQueue[channel].Dequeue());
            if (_consoleInputQueue[channel].Count != 0) ScheduleConsoleTyping(channel);
        });
    }

    public void ReceiveConsole(int channel, byte sevenBitCode)
    {
        if (channel is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(channel));
        if (sevenBitCode > 127) throw new ArgumentOutOfRangeException(nameof(sevenBitCode));
        if (!_consoleConnected[channel]) throw new InvalidOperationException("Parallel console is disconnected.");
        int code = sevenBitCode switch
        {
            13 or 10 => 0x03,
            0x7F => 0x08,
            _ => sevenBitCode,
        };
        bool odd = (BitOperations.PopCount((uint)code) & 1) != 0;
        _consoleInput[channel] = (byte)(odd ? code | 0x80 : code);
        _peripheral |= 1U << (11 - channel);
    }

    private void PrintConsole(int channel, byte value)
    {
        if (!_consoleConnected[channel]) return;
        if (_consolePending[channel] is not null)
            throw new InvalidOperationException("Parallel console output is already pending.");
        ConsoleOutput?.Invoke(channel, (byte)(value & 127));
        _consolePending[channel] = ScheduleTicks(_completionDelayTicks, () =>
        {
            _consolePending[channel] = null;
            _peripheral |= 1U << (9 - channel);
        });
    }

    public void ConfigureConsole(int channel, bool connected = true)
    {
        if (channel is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(channel));
        Cancel(_consolePending[channel]);
        _consolePending[channel] = null;
        _consoleConnected[channel] = connected;
        _consoleInput[channel] = 0;
        uint consoleReady = 1U << (7 - channel * 2);
        if (connected) _ready2 |= (1U << 7) | (1U << 5);
        else _ready2 &= ~consoleReady;
        _peripheral &= ~((1U << (9 - channel)) | (1U << (11 - channel)));
        if (connected) _peripheral |= (1U << 9) | (1U << 8);
    }

    // ─── Serial multiplexer (line 1 is the operator tty in OS Dubna) ─────
    private HardwareEventToken? _serialClock;
    private ulong _serialPeriod;
    private readonly SerialLine[] _serialLines = Enumerable.Range(0, 24).Select(_ => new SerialLine()).ToArray();
    private uint _serialOut;
    private uint _serialIn;
    private const uint MuxInput = 1U << 6;
    private const uint MuxDone = 1U << 5;

    public ulong SerialPeriodTicks { get; set; } = 26_664;

    public void ConfigureSerialTerminal(int line, bool connected = true)
    {
        if (line is < 1 or > 24) throw new ArgumentOutOfRangeException(nameof(line));
        var state = _serialLines[line - 1];
        state.Connected = connected;
        state.OutputStage = state.InputStage = 0;
        state.Output = 0;
        state.Input.Clear();
        _serialIn &= ~(1U << (24 - line));
    }

    public void ReceiveSerial(int line, ReadOnlySpan<byte> sevenBitCodes)
    {
        if (line is < 1 or > 24) throw new ArgumentOutOfRangeException(nameof(line));
        var state = _serialLines[line - 1];
        if (!state.Connected) throw new InvalidOperationException("Serial terminal is disconnected.");
        foreach (byte value in sevenBitCodes)
            if (value > 127) throw new ArgumentOutOfRangeException(nameof(sevenBitCodes));
        foreach (byte value in sevenBitCodes) state.Input.Enqueue(value);
    }

    public void StartSerialClock(ulong periodTicks)
    {
        if (periodTicks == 0) throw new ArgumentOutOfRangeException(nameof(periodTicks));
        StopSerialClock();
        _serialPeriod = periodTicks;
        SerialPeriodTicks = periodTicks;
        _serialClock = ScheduleTicks(periodTicks, SerialClockElapsed);
    }

    public void StopSerialClock()
    {
        Cancel(_serialClock);
        _serialClock = null;
        _serialPeriod = 0;
    }

    private void SerialClockElapsed()
    {
        _serialClock = null;
        if (_serialPeriod != 0) _serialClock = ScheduleTicks(_serialPeriod, SerialClockElapsed);
        PulseSerialClock();
    }

    public void PulseSerialClock()
    {
        _serialIn = 0;
        for (int index = 0; index < _serialLines.Length; index++)
        {
            var line = _serialLines[index];
            if (!line.Connected) continue;
            uint mask = 1U << (23 - index);
            bool bit = (_serialOut & mask) != 0;
            if (line.OutputStage == 0)
            {
                if (bit) line.OutputStage = 1;
            }
            else if (line.OutputStage == 9)
            {
                if (bit) SerialFramingError?.Invoke(index + 1);
                else
                {
                    SerialOutput?.Invoke(index + 1, (byte)(~line.Output & 127));
                    line.OutputStage = 0;
                    line.Output = 0;
                }
            }
            else
            {
                if (bit) line.Output |= (byte)(1 << (line.OutputStage - 1));
                line.OutputStage++;
            }
            if (line.InputStage == 0)
            {
                if (line.Input.TryDequeue(out byte value))
                {
                    line.InputByte = value;
                    line.InputStage = 1;
                    _serialIn |= mask;
                    _interrupts |= SerialInputStart;
                    ExternalInterruptMask |= SerialInterrupt;
                }
            }
            else if (line.InputStage <= 7)
            {
                if ((line.InputByte & (1 << (line.InputStage - 1))) == 0) _serialIn |= mask;
                line.InputStage++;
            }
            else if (line.InputStage == 8)
            {
                if ((BitOperations.PopCount((uint)line.InputByte) & 1) == 0) _serialIn |= mask;
                line.InputStage++;
            }
            else if (line.InputStage == 12) line.InputStage = 0;
            else line.InputStage++;
        }
        _interrupts |= ExternalInterruptMask & SerialInterrupt;
    }

    public bool IsSerialIdle
    {
        get
        {
            for (int index = 0; index < _serialLines.Length; index++)
            {
                var line = _serialLines[index];
                if (line.Connected && (line.OutputStage != 0 || line.InputStage != 0 ||
                    line.Input.Count != 0 || (_serialOut & (1U << (23 - index))) != 0)) return false;
            }
            return true;
        }
    }

    public void ClearMuxInterface()
    {
        _peripheral &= ~MuxInput;
        _peripheral |= MuxDone;
    }

    private sealed class SerialLine
    {
        public bool Connected;
        public int OutputStage;
        public byte Output;
        public int InputStage;
        public byte InputByte;
        public Queue<byte> Input { get; } = new();
    }
}
