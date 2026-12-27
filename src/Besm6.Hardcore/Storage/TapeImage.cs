using Besm6.Hardcore.Architecture;

namespace Besm6.Hardcore.Storage;

/// <summary>
/// Образ ленты/диска: 6 байт на слово (big-endian, 48 бит).
/// </summary>
public sealed class TapeImage
{
    public const int PageNWords = 1024;
    public const int PageNbytes = PageNWords * 6;
    public const int DrumNWords = 32 * 1024;

    public const long TapeMonsys = 0xB6FBB3E73009;   // MONSYS, номер 9
    public const long TapeLibrar12 = 0xB298B2872012; // LIBRAR, номер 12
    public const long TapeLibrar37 = 0xB298B2872037; // LIBRAR, номер 37
    public const long TapeBemsh = 0x929CF08636D9;    // DISPAC, 739
    public const long TapeB = 0x880000000007;        // B, номер 7

    public long VolumeId { get; }
    public byte[] Data { get; }
    public bool ReadOnly { get; }
    public int NumWords => Data.Length / 6;
    public int NumZones => Data.Length / PageNbytes;

    public TapeImage(long volumeId, byte[] data, bool readOnly = true)
    {
        VolumeId = volumeId;
        Data = data;
        ReadOnly = readOnly;
    }

    public static TapeImage LoadFromFile(long volumeId, string path, bool readOnly = true)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Tape image not found: {path}");
        byte[] data = File.ReadAllBytes(path);
        if (data.Length % 6 != 0)
            throw new InvalidDataException($"Tape image '{path}' has invalid size (not multiple of 6 bytes).");
        return new TapeImage(volumeId, data, readOnly);
    }

    /// <summary>Чтение зоны/сектора с диска в память (1 сектор = 256 слов).</summary>
    public void ReadToMemory(IMemory memory, uint zone, uint sector, int addr, int nwords)
    {
        uint offsetWords = (uint)PageNWords * zone + (uint)(256 * sector);
        int offsetBytes = (int)offsetWords * 6;
        for (int i = 0; i < nwords; i++)
        {
            int bytePos = offsetBytes + i * 6;
            long w = 0;
            for (int b = 0; b < 6; b++)
            {
                byte byteVal = (bytePos + b < Data.Length) ? Data[bytePos + b] : (byte)0;
                w = (w << 8) | byteVal;
            }
            memory.Write(((uint)(addr + i)) & 0x7FFFu, new Word48((ulong)w));
        }
    }

    /// <summary>Запись из памяти в образ диска.</summary>
    public void WriteFromMemory(IMemory memory, uint zone, uint sector, int addr, int nwords)
    {
        if (ReadOnly) return;
        uint offsetWords = (uint)PageNWords * zone + (uint)(256 * sector);
        int offsetBytes = (int)offsetWords * 6;
        for (int i = 0; i < nwords; i++)
        {
            ulong w = memory.Read(((uint)(addr + i)) & 0x7FFFu).Value;
            if (offsetBytes + i * 6 + 6 <= Data.Length)
            {
                Data[offsetBytes + i * 6 + 0] = (byte)(w >> 40);
                Data[offsetBytes + i * 6 + 1] = (byte)(w >> 32);
                Data[offsetBytes + i * 6 + 2] = (byte)(w >> 24);
                Data[offsetBytes + i * 6 + 3] = (byte)(w >> 16);
                Data[offsetBytes + i * 6 + 4] = (byte)(w >> 8);
                Data[offsetBytes + i * 6 + 5] = (byte)w;
            }
        }
    }

    public void WriteWord(int wordIndex, long value)
    {
        if (ReadOnly)
            throw new InvalidOperationException("Cannot write to read-only disk image");
        int bytePos = wordIndex * 6;
        if (bytePos + 6 > Data.Length)
            throw new IndexOutOfRangeException($"Word index {wordIndex} out of tape image range");
        value &= 0xFFFFFFFFFFFFL;
        Data[bytePos + 0] = (byte)(value >> 40);
        Data[bytePos + 1] = (byte)(value >> 32);
        Data[bytePos + 2] = (byte)(value >> 24);
        Data[bytePos + 3] = (byte)(value >> 16);
        Data[bytePos + 4] = (byte)(value >> 8);
        Data[bytePos + 5] = (byte)value;
    }

    public long ReadWord(int wordIndex)
    {
        int bytePos = wordIndex * 6;
        long w = 0;
        for (int b = 0; b < 6; b++)
        {
            byte byteVal = (bytePos + b < Data.Length) ? Data[bytePos + b] : (byte)0;
            w = (w << 8) | byteVal;
        }
        return w & 0xFFFFFFFFFFFFL;
    }

    public static long TapeIdByName(string name)
    {
        string n = (name ?? "").ToLowerInvariant().Trim();
        if (n.Contains("monsys") || n == "9") return TapeMonsys;
        if (n.Contains("librar"))
            return n.Contains("12") ? TapeLibrar12 : TapeLibrar37;
        if (n.Contains("bemsh") || n.Contains("dispac")) return TapeBemsh;
        if (n == "b" || n.StartsWith("b/")) return TapeB;
        return 0;
    }

    /// <summary>Выбрать tape-id по карте '*tape:канал/имя,Z': приоритет — восьмеричный канал.</summary>
    public static long TapeIdByName(string name, int channel)
    {
        switch (channel)
        {
            case 9: return TapeMonsys;   // 011 oct
            case 10: return TapeLibrar12; // 012 oct
            case 31: return TapeLibrar37; // 037 oct
            case 7: return TapeB;        // 007 oct
            case 217: return TapeBemsh;  // 0331 oct
            default: return TapeIdByName(name);
        }
    }

    public static string? FindImagePath(long tapeId, string? tapesDir = null)
    {
        string dir = tapesDir ?? DefaultTapesDir();
        string? fileName = tapeId switch
        {
            TapeMonsys => "monsys.9",
            TapeLibrar12 => "librar.12",
            TapeLibrar37 => "librar.37",
            TapeBemsh => "bemsh.739",
            TapeB => "b.7",
            _ => null
        };
        if (fileName == null) return null;
        string path = Path.Combine(dir, fileName);
        return File.Exists(path) ? path : null;
    }

    /// <summary>Каталог лент: BESM6_PATH → поиск tapes вверх от CWD/каталога сборки → "tapes".</summary>
    public static string DefaultTapesDir()
    {
        string? env = Environment.GetEnvironmentVariable("BESM6_PATH");
        if (!string.IsNullOrWhiteSpace(env))
            return env!;
        string? found = FindTapesDirUpFrom(Environment.CurrentDirectory);
        if (found == null)
            found = FindTapesDirUpFrom(AppContext.BaseDirectory);
        return found ?? "tapes";
    }

    private static string? FindTapesDirUpFrom(string? dir)
    {
        int depth = 0;
        while (dir != null && depth < 12)
        {
            string candidate = Path.Combine(dir, "tapes");
            if (Directory.Exists(candidate))
                return candidate;
            string refCandidate = Path.Combine(dir, "ref", "tapes");
            if (Directory.Exists(refCandidate))
                return refCandidate;
            dir = Path.GetDirectoryName(dir);
            depth++;
        }
        return null;
    }
}
