using System.Text;
using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Devices;
using Besm6.Hardcore.Memory;
using Besm6.Hardcore.Machine;

namespace Besm6.Hardcore.Loading;

/// <summary>
/// Нативный холодный старт OS Dubna по эталонной хореографии:
/// reset → очистка страницы 0 через ТР1–ТР3 → программа 9 (барабан → страницы 0..31)
/// → ТР1–ТР7 → патч контрольной суммы → start dispatcher (PC=0x200) → пульт.
/// Гостевой supervisor CPU и реальные устройства.
/// </summary>
public sealed class NativeDubnaBoot
{
    public const uint DispatcherEntry = 0x200;
    public const uint DiscChecksumWord = 0x4AF;

    private readonly HardcoreMachine _machine;
    private readonly MappedMemory _memory;
    private readonly SupervisorIoController _io;
    private readonly bool _experimentalDrum25;
    private readonly List<byte> _serialOutput = new();
    private readonly List<byte> _consoleOutput = new();
    private readonly List<string> _printerLines = new();

    public NativeDubnaBoot(HardcoreMachine machine, bool experimentalDrum25 = false)
    {
        ArgumentNullException.ThrowIfNull(machine);
        if (machine.Cpu.Profile != ProcessorProfile.Supervisor ||
            machine.Memory is null || machine.NativeIo is null)
            throw new ArgumentException("Native OS boot requires the supervisor profile with native memory.", nameof(machine));
        _machine = machine;
        _memory = machine.Memory;
        _io = machine.NativeIo;
        _experimentalDrum25 = experimentalDrum25;
        Pult = new Pult(_memory);
        _io.SerialOutput += (unit, value) =>
        {
            if (unit == 1) _serialOutput.Add(value);
        };
        _io.ConsoleOutput += (unit, value) =>
        {
            if (unit == 0) _consoleOutput.Add(value);
        };
        _io.PrinterOutput += (unit, rows) =>
        {
            if (unit is < 0 or > 1) return;
            var text = new StringBuilder();
            foreach (byte[] row in rows)
            {
                foreach (byte value in row)
                    text.Append(value == 255 ? ' ' : NativeEncoding.GostToUnicode(value));
                text.AppendLine();
            }
            string rendered = text.ToString();
            if (Environment.GetEnvironmentVariable("BESM6_TRACE_FAULTS") is not null &&
                (rendered.Contains("ЧYЖOЙ") || rendered.Contains("ЧУЖОЙ") || rendered.Contains("НЕТ МЛ") ||
                 rendered.Contains("ЗАПР") || rendered.Contains("ЧУЖОЙ ЛИСТ") || rendered.Contains("PMP-")))
            {
                Console.Error.WriteLine($"[printer @ {_machine.InstructionsExecuted}] {rendered.Trim()}");
                _machine.DumpTrace();
            }
            _printerLines.Add(rendered);
        };
    }

    public HardcoreMachine Machine => _machine;
    public Pult Pult { get; }
    public IReadOnlyList<byte> SerialBytes => _serialOutput;
    public IReadOnlyList<byte> ConsoleBytes => _consoleOutput;
    public IReadOnlyList<string> PrinterLines => _printerLines;
    public string SerialText => DecodeKoi7(_serialOutput);
    public string ConsoleText => DecodeKoi7(_consoleOutput);

    public static string DecodeKoi7(IEnumerable<byte> bytes)
    {
        var text = new StringBuilder();
        foreach (byte value in bytes) text.Append(NativeEncoding.Koi7ToUnicode(value));
        return text.ToString();
    }

    public void AttachDefaultOsDubnaMedia(string mediaDirectory)
    {
        ArgumentNullException.ThrowIfNull(mediaDirectory);
        string drum1 = Path.Combine(mediaDirectory, "dubdrum1.bin");
        string drum2 = Path.Combine(mediaDirectory, "dubdrum2.bin");
        string disk9 = Path.Combine(mediaDirectory, "disk9.bin");
        string disk11 = Path.Combine(mediaDirectory, "disk11.bin");
        foreach (string path in new[] { drum1, drum2, disk9, disk11 })
            if (!File.Exists(path)) throw new FileNotFoundException($"OS Dubna media file not found: {path}", path);
        _io.AttachDrumImage(0, File.ReadAllBytes(drum1), readOnly: false, allowZeroParityClass: true);
        _io.AttachDrumImage(1, File.ReadAllBytes(drum2), readOnly: false, allowZeroParityClass: true);
        byte[] disk9Bytes = File.ReadAllBytes(disk9);
        _io.AttachDiskImage(0, disk9Bytes, readOnly: false, allowZeroParityClass: true);
        _io.AttachDiskImage(24, disk9Bytes, readOnly: false, allowZeroParityClass: true);
        _io.AttachDiskImage(4, File.ReadAllBytes(disk11), readOnly: false, allowZeroParityClass: true);
        string tapes = Path.Combine(mediaDirectory, "tapes");
        string bemPath = Path.Combine(tapes, "bemsh.739.tap");
        if (File.Exists(bemPath))
        {
            byte[] bemBytes = File.ReadAllBytes(bemPath);
            for (int u = 0; u < 8; u++) _io.AttachTapeImage(u, bemBytes, readOnly: false);
        }
    }

    public void PowerOn()
    {
        _machine.Reset();
        _memory.ResetAssignmentAndProtection();
        LoadSwitches();
        Pult.SelectProgram(0);
    }

    private void LoadSwitches()
    {
        if (_experimentalDrum25) Pult.LoadDrum25SwitchDefaults();
        else Pult.LoadBootSwitchDefaults();
    }

    public LoadResult ClearPageZero(long instructionLimit = 200_000)
    {
        Word48[] program = Pult.ClearPageZeroProgram();
        Pult.SelectProgram(0);
        Pult.SetSwitch(1, program[0].Value);
        Pult.SetSwitch(2, program[1].Value);
        Pult.SetSwitch(3, program[2].Value);
        _machine.Cpu.StartAt(1);
        LoadResult result = Run(instructionLimit);
        LoadSwitches();
        Pult.SelectProgram(0);
        return result;
    }

    public LoadResult RunProgram9(long instructionLimit = 2_000_000, ulong? drumKus = null)
    {
        Pult.SetSwitch(7, drumKus ?? (_experimentalDrum25 ? Pult.ExperimentalDrum25Kus : Pult.CanonicalDrum0Kus));
        Pult.SelectProgram(9);
        _machine.Cpu.StartAt(1);
        LoadResult result = Run(instructionLimit);
        Pult.SelectProgram(0);
        return result;
    }

    public void LoadSwitchRegisters()
    {
        LoadSwitches();
        Pult.SetSwitch(3, 0);
        Pult.SelectProgram(0);
        ConfigureMsMapping();
    }

    private void ConfigureMsMapping()
    {
        if (_experimentalDrum25)
        {
            _io.EnableMsDrumsFromDrum(0);
            return;
        }
        const ulong msBits = (1UL << 40) | (1UL << 41);
        if ((Pult.GetSwitch(2) & msBits) != 0) _io.EnableMsDrumsFromDisk(0, 4);
        else _io.DisableMsDrumsFromDisk();
    }

    public void PatchDiscChecksum()
    {
        _memory.PhysicalMemory.WriteRaw(DiscChecksumWord, MemoryWord50.Form(new(Word48.Mask48), false, false));
    }

    public void StartDispatcher()
    {
        _machine.Reset();
        _io.Reset();
        _memory.ResetAssignmentAndProtection();
        LoadSwitches();
        Pult.SelectProgram(0);
        ConfigureMsMapping();
        _machine.Cpu.StartAt(DispatcherEntry);
    }

    public void ConfigureConsole(ulong serialPeriodTicks = 26_664, ulong timerPeriodTicks = 32_000,
        bool parallelConsole = true)
    {
        _io.ConfigureSerialTerminal(1);
        if (parallelConsole) _io.ConfigureConsole(0);
        _io.StartSerialClock(serialPeriodTicks);
        _io.StartTimer(timerPeriodTicks, includeSlowClock: true);
    }

    /// <summary>
    /// Кодирует строку для последовательной линии в KOI-7 и добавляет терминатор <c>0x0D</c>.
    /// Символы <c>0x00–0x7F</c> передаются как есть (ASCII-совместимая часть KOI-7),
    /// остальные переводятся через <c>NativeEncoding.UnicodeToKoi7</c>; непредставимые
    /// символы заменяются на <c>'?'</c> (<c>0x3F</c>).
    /// </summary>
    public static byte[] EncodeSerialLine(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var bytes = new byte[text.Length + 1];
        for (int i = 0; i < text.Length; i++)
        {
            int value = text[i];
            int encoded = value <= 0x7F ? value : NativeEncoding.UnicodeToKoi7(value);
            bytes[i] = encoded < 0 ? (byte)0x3F : (byte)encoded;
        }
        bytes[^1] = 0x0D;
        return bytes;
    }

    public void TypeLine(string text)
    {
        _io.ReceiveSerial(1, EncodeSerialLine(text));
    }

    public void TypeConsoleLine(string text, int channel = 0, ulong charTicks = 100_000)
    {
        _io.TypeConsoleText(channel, text + "\r", charTicks);
    }

    public void ConfigurePrinter(int printer = 0) => _io.ConfigurePrinter(printer);

    public void SetPlannerSwitches()
    {
        Pult.SetSwitch(3, 0xFFFFFF000000UL);
        Pult.SetSwitch(6, 0xF0FFFF800070UL);
    }

    public LoadResult Run(long instructionLimit)
    {
        long before = _machine.InstructionsExecuted;
        long target = instructionLimit > 0 ? checked(before + instructionLimit) : 0;
        var run = _machine.Run(target);
        long executed = run.Instructions - before;
        return new LoadResult(run.ExitCode, executed, run.FinalK, 0, run.Error);
    }
}
