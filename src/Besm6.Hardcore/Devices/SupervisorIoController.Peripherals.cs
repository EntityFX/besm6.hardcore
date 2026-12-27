using Besm6.Hardcore.Timing;

namespace Besm6.Hardcore.Devices;

public sealed partial class SupervisorIoController
{
    private const uint Vu1NotReady = 1U << 23;
    private const uint Vu1Feed = 1U << 22;
    private const uint Vu1MayStart = 1U << 21;
    private const uint Vu2NotReady = 1U << 19;
    private const uint Vu2Feed = 1U << 18;
    private const uint Vu2MayStart = 1U << 17;
    private const uint Vu1End = 1U << 21;
    private const uint Vu2End = 1U << 20;
    private const ulong Vu1Sync = 1UL << 43;
    private const ulong Vu2Sync = 1UL << 42;

    private readonly VuReader[] _vuReaders = [new(), new()];
    private ulong _cardColumnTicks = 5_000;

    /// <summary>Задержка между двухколоночными прерываниями ВУ (функциональные тики).</summary>
    public ulong CardColumnTicks
    {
        get => _cardColumnTicks;
        set { if (value == 0) throw new ArgumentOutOfRangeException(nameof(value)); _cardColumnTicks = value; }
    }

    /// <summary>Подключить текстовый дек (.dub) к читателю 0/1; строка = карта.</summary>
    public void AttachCardDeck(int reader, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (reader is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(reader));
        var state = _vuReaders[reader];
        Cancel(state.Pending);
        state.Pending = null;
        state.Cards = NativeEncoding.BuildDeck(text);
        state.Position = 0;
        state.Image = [];
        state.Column = 0;
        state.Register = 0;
        state.State = VuState.Idle;
        state.Next = VuState.Idle;
        state.Held = false;
        _ready2 &= ~(Vu1NotReady >> (reader * 4));
        _ready2 |= Vu1Feed >> (reader * 4);
        CardDeckAttached?.Invoke(reader, state.Cards.Count);
    }

    private void ControlCardReader(int reader, uint command)
    {
        var state = _vuReaders[reader];
        uint notReady = Vu1NotReady >> (reader * 4);
        if ((_ready2 & notReady) != 0) return;
        if ((command & 010) != 0)
        {
            state.Register = 0;
            command &= ~010u;
        }
        switch (command)
        {
            case 2:
                if (state.State == VuState.Column) state.Held = true;
                Cancel(state.Pending);
                state.Pending = null;
                state.State = VuState.Idle;
                _ready2 |= Vu1MayStart >> (reader * 4);
                break;
            case 4:
            case 1:
                state.State = VuState.Starting;
                state.Next = command == 1 ? VuState.Starting : VuState.Idle;
                _ready2 &= ~(Vu1MayStart >> (reader * 4));
                ScheduleCard(reader, _cardColumnTicks);
                break;
            case 0:
                break;
        }
    }

    private void ScheduleCard(int reader, ulong ticks)
    {
        var state = _vuReaders[reader];
        state.Pending = ScheduleTicks(ticks, () => CardEvent(reader));
    }

    private void CardEvent(int reader)
    {
        var state = _vuReaders[reader];
        state.Pending = null;
        ulong sync = reader == 0 ? Vu1Sync : Vu2Sync;
        uint end = reader == 0 ? Vu1End : Vu2End;
        uint feed = Vu1Feed >> (reader * 4);
        switch (state.State)
        {
            case VuState.Starting:
                if (!state.Held)
                {
                    if (state.Position >= state.Cards.Count)
                    {
                        DetachCardDeck(reader);
                        return;
                    }
                    state.Image = state.Cards[state.Position++];
                }
                state.Held = false;
                state.Register = 0;
                state.Column = 0;
                state.State = VuState.Column;
                CardColumn?.Invoke(reader, -1, 0);
                _interrupts |= sync;
                ScheduleCard(reader, _cardColumnTicks);
                break;
            case VuState.Column:
                int position = state.Column * 2;
                state.Register = (uint)((state.Image[position] << 12) | state.Image[position + 1]);
                state.Column++;
                if (state.Column >= NativeEncoding.CardColumns / 2) state.State = VuState.Tail;
                CardColumn?.Invoke(reader, state.Column, state.Register);
                _interrupts |= sync;
                ScheduleCard(reader, _cardColumnTicks);
                break;
            case VuState.Tail:
                _peripheral |= end;
                state.State = VuState.Tail2;
                ScheduleCard(reader, Math.Max(1, _cardColumnTicks / 20));
                break;
            case VuState.Tail2:
                _peripheral &= ~end;
                _ready2 |= feed;
                state.State = state.Next;
                if (state.Next == VuState.Starting) ScheduleCard(reader, _cardColumnTicks * 10);
                break;
        }
    }

    private void DetachCardDeck(int reader)
    {
        var state = _vuReaders[reader];
        Cancel(state.Pending);
        state.Pending = null;
        state.State = VuState.Idle;
        state.Cards = [];
        _ready2 |= Vu1NotReady >> (reader * 4);
        _ready2 &= ~(Vu1Feed >> (reader * 4));
    }

    private enum VuState { Idle, Starting, Column, Tail, Tail2 }

    private sealed class VuReader
    {
        public List<ushort[]> Cards = [];
        public int Position;
        public ushort[] Image = [];
        public int Column;
        public uint Register;
        public VuState State;
        public VuState Next;
        public bool Held;
        public HardwareEventToken? Pending;
    }

    // ─── АЦПУ-128 ────────────────────────────────────────────────────────
    private readonly Printer[] _printers = [new(), new()];
    private ulong? _printerPulseTicks;
    private ulong? _printerZeroTicks;
    private ulong _printerSlowStartTicks = 100_000;
    private ulong _printerFastStartTicks = 1_000;

    public ulong PrinterPulseTicks
    {
        get => _printerPulseTicks ?? 1_400;
        set { if (value == 0) throw new ArgumentOutOfRangeException(nameof(value)); _printerPulseTicks = value; }
    }

    public ulong PrinterZeroTicks
    {
        get => _printerZeroTicks ?? 1_000;
        set { if (value == 0) throw new ArgumentOutOfRangeException(nameof(value)); _printerZeroTicks = value; }
    }

    public ulong PrinterSlowStartTicks
    {
        get => _printerSlowStartTicks;
        set => _printerSlowStartTicks = value;
    }

    public ulong PrinterFastStartTicks
    {
        get => _printerFastStartTicks;
        set => _printerFastStartTicks = value;
    }

    public void ConfigurePrinter(int printer, bool connected = true, bool es = false)
    {
        if (printer is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(printer));
        var state = _printers[printer];
        Cancel(state.Pending);
        state.Pending = null;
        state.Connected = connected;
        state.Es = es;
        state.Running = false;
        state.Character = state.Feed = state.Length = state.Overprints = 0;
        state.Rampup = _printerSlowStartTicks;
        state.RampupSlow = true;
        Array.Clear(state.Strikes);
        if (connected) _ready &= ~(1U << (19 - printer));
        else _ready |= 1U << (19 - printer);
    }

    private void ControlPrinter(int printer, uint command)
    {
        var state = _printers[printer];
        if (!state.Connected || state.Es) return;
        switch (command)
        {
            case 1:
                var line = new byte[state.Overprints][];
                for (int overprint = 0; overprint < line.Length; overprint++)
                {
                    line[overprint] = new byte[state.Length];
                    for (int position = 0; position < state.Length; position++)
                        line[overprint][position] = (byte)(state.Strikes[position, overprint] - 1);
                }
                PrinterOutput?.Invoke(printer, line);
                Array.Clear(state.Strikes);
                state.Length = state.Overprints = 0;
                _ready &= ~(1U << (23 - printer));
                state.Feed = 1;
                break;
            case 4:
                state.Running = true;
                _ready &= ~(1U << (23 - printer));
                state.Feed = 1;
                if (state.Pending is null)
                {
                    ulong ticks = state.Rampup != 0 ? state.Rampup : PrinterPulseTicks;
                    state.Pending = ScheduleTicks(ticks, () => PulsePrinter(printer));
                }
                state.Rampup = 0;
                break;
            case 2:
                state.Rampup = _printerFastStartTicks;
                state.RampupSlow = false;
                state.Running = false;
                Cancel(state.Pending);
                state.Pending = null;
                break;
            case 8:
            case 10:
                state.Rampup = _printerSlowStartTicks;
                state.RampupSlow = true;
                state.Running = false;
                Cancel(state.Pending);
                state.Pending = null;
                break;
            default: throw Unsupported("printer control", command);
        }
    }

    private void PulsePrinter(int printer)
    {
        var state = _printers[printer];
        state.Pending = null;
        bool characterPulse = state.Character < 96;
        if (characterPulse)
        {
            state.Character++;
            _interrupts |= 1UL << (47 - printer);
            if (state.Feed != 0 && --state.Feed == 0) _ready |= 1U << (23 - printer);
        }
        else
        {
            state.Character = 0;
            _interrupts |= 1UL << (38 - printer);
        }
        if (state.Connected && state.Running)
            state.Pending = ScheduleTicks(characterPulse ? PrinterPulseTicks : PrinterZeroTicks,
                () => PulsePrinter(printer));
    }

    private void StrikePrinter(int printer, int position, uint mask)
    {
        var state = _printers[printer];
        if (!state.Connected) return;
        while (mask != 0)
        {
            if ((mask & 1) != 0)
            {
                int overprint = 0;
                while (overprint < 10 && state.Strikes[position, overprint] != 0) overprint++;
                if (overprint < 10)
                {
                    state.Strikes[position, overprint] = (byte)state.Character;
                    state.Length = Math.Max(state.Length, position + 1);
                    state.Overprints = Math.Max(state.Overprints, overprint + 1);
                }
            }
            mask >>= 1;
            position += 8;
        }
    }

    private sealed class Printer
    {
        public bool Connected;
        public bool Es;
        public bool Running;
        public int Character;
        public int Feed;
        public ulong Rampup;
        public bool RampupSlow;
        public int Length;
        public int Overprints;
        public byte[,] Strikes { get; } = new byte[128, 10];
        public HardwareEventToken? Pending;
    }
}
