using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Machine;
using Besm6.Hardcore.Storage;

namespace Besm6.Hardcore.Loading;

/// <summary>
/// Загрузчик программ Dubna (.dub job-скрипты).
/// Оркестрирует: разбор скрипта, загрузку в память (raw-слова или секция *assem),
/// запись скрипта на барабан и запуск через MONSYS.
/// </summary>
public sealed class DubnaLoader
{
    public const int DefaultLoadBase = 512;

    private readonly HardcoreMachine _machine;

    public DubnaLoader(HardcoreMachine machine)
    {
        _machine = machine ?? throw new ArgumentNullException(nameof(machine));
    }

    /// <summary>Ограничение числа инструкций (0 = без лимита).</summary>
    public long InstructionLimit { get; set; }

    /// <summary>Включить гостевые часы CTIME/STIME (20 мс по наносекундному календарю).</summary>
    public bool GuestClockEnabled
    {
        get => _machine.GuestClockEnabled;
        set => _machine.GuestClockEnabled = value;
    }

    /// <summary>Загрузить и выполнить .dub-задание из файла.</summary>
    public LoadResult RunJob(string path)
    {
        var job = JobParser.ParseFile(path);
        return RunJob(job, File.ReadAllLines(path));
    }

    /// <summary>Записать job-скрипт на барабан #1 в формате COSY.</summary>
    public void WriteScriptToDrum(DubJob job, IEnumerable<string> rawLines)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(rawLines);

        var drum = _machine.Tapes.GetDrumByUnit(1)!;
        int offset = 0;
        foreach (var line in rawLines)
        {
            string trimmed = line.TrimEnd('\r', '\n');
            if (trimmed.Length == 0)
            {
                WriteCosyLine(drum, ref offset, "");
                continue;
            }
            if (trimmed[0] == '`')
            {
                long word = JobParser.ParseOctalWord(trimmed.Substring(1).Trim(), trimmed);
                drum.WriteWord(offset++, word);
            }
            else
            {
                WriteCosyLine(drum, ref offset, trimmed);
            }
        }
        WriteCosyLine(drum, ref offset, "*end file");
    }

    private static void WriteCosyLine(TapeImage drum, ref int offset, string text)
    {
        byte[] encoded = CosyCodec.EncodeCosy(CosyCodec.Utf8ToKoi7(text));
        for (int i = 0; i < encoded.Length; i += 6)
        {
            long word = 0;
            for (int b = 0; b < 6; b++)
            {
                byte byteVal = (i + b < encoded.Length) ? encoded[i + b] : (byte)0;
                word = (word << 8) | byteVal;
            }
            drum.WriteWord(offset++, word);
        }
    }

    /// <summary>Загрузить и выполнить разобранное .dub-задание.</summary>
    public LoadResult RunJob(DubJob job, IEnumerable<string> rawLines)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(rawLines);

        _machine.Reset();

        if (job.RawWords.Count > 0)
        {
            _machine.Tapes.MountRequestedTapes(job);
            int baseAddr = job.TransMain ?? DefaultLoadBase;
            for (int i = 0; i < job.RawWords.Count; i++)
            {
                uint addr = (uint)((baseAddr + i) & 0x7FFF);
                _machine.Memory.Write(addr, new Word48((ulong)job.RawWords[i]));
            }
            _machine.Cpu.StartAt((uint)baseAddr);
            var run = _machine.Run(InstructionLimit);
            _machine.Extracodes.FinishOutput();
            return new LoadResult(run.ExitCode, run.Instructions, run.FinalK, baseAddr, run.Error);
        }

        if (job.Execute == null && job.AssemProgram.Count > 0)
        {
            _machine.Tapes.MountRequestedTapes(job);
            int baseAddr = job.TransMain ?? DefaultLoadBase;

            var textLines = new List<string>();
            var rawValues = new List<(int Index, long Value)>();
            int wordIdx = 0;
            foreach (var w in job.AssemProgram)
            {
                if (w.IsRaw)
                    rawValues.Add((wordIdx, w.Value));
                else if (!string.IsNullOrWhiteSpace(w.Text))
                    textLines.Add(w.Text!);
                wordIdx++;
            }

            var asm = MinimalAssembler.AssembleProgram(textLines, baseAddr);
            for (int i = 0; i < asm.Words.Count; i++)
            {
                uint addr = (uint)((baseAddr + i) & 0x7FFF);
                _machine.Memory.Write(addr, new Word48(asm.Words[i]));
            }

            foreach (var (idx, val) in rawValues)
            {
                uint addr = (uint)((baseAddr + idx) & 0x7FFF);
                _machine.Memory.Write(addr, new Word48((ulong)val));
            }

            _machine.Cpu.StartAt((uint)baseAddr);
            var run = _machine.Run(InstructionLimit);
            _machine.Extracodes.FinishOutput();
            return new LoadResult(run.ExitCode, run.Instructions, run.FinalK, baseAddr, run.Error);
        }

        // MONSYS/toolchain-путь (в т.ч. пустые задания).
        WriteScriptToDrum(job, rawLines);
        _machine.Tapes.MountScriptTapes(job);
        MonsysBootstrapper.Boot(_machine);
        var toolRun = _machine.Run(InstructionLimit);
        _machine.Extracodes.FinishOutput();
        return new LoadResult(toolRun.ExitCode, toolRun.Instructions, toolRun.FinalK, 0, toolRun.Error);
    }
}
