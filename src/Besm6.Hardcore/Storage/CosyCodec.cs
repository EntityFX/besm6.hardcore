using System.Text;

namespace Besm6.Hardcore.Storage;

/// <summary>
/// Кодировка COSY и таблицы KOI-7 (порт эталона).
/// </summary>
public static class CosyCodec
{
    private static readonly ushort[] Koi7ToUnicodeTable =
    {
        0x0000,0x0001,0x0002,0x0003,0x0004,0x042a,0x0006,0x00d7,
        0x0008,0x0009,0x000a,0x000b,0x000c,0x000d,0x2a7d,0x2a7e,
        0x2018,0x0011,0x0012,0x0013,0x0014,0x2015,0x2191,0x23e8,
        0x2260,0x00b0,0x00f7,0x2019,0x2283,0x2261,0x2228,0x00ac,
        0x0020,0x0021,0x0022,0x0023,0x0024,0x0025,0x0026,0x0027,
        0x0028,0x0029,0x002a,0x002b,0x002c,0x002d,0x002e,0x002f,
        0x0030,0x0031,0x0032,0x0033,0x0034,0x0035,0x0036,0x0037,
        0x0038,0x0039,0x003a,0x003b,0x003c,0x003d,0x003e,0x003f,
        0x0040,0x0041,0x0042,0x0043,0x0044,0x0045,0x0046,0x0047,
        0x0048,0x0049,0x004a,0x004b,0x004c,0x004d,0x004e,0x004f,
        0x0050,0x0051,0x0052,0x0053,0x0054,0x0055,0x0056,0x0057,
        0x0058,0x0059,0x005a,0x005b,0x203e,0x005d,0x007c,0x005f,
        0x042e,0x0410,0x0411,0x0426,0x0414,0x0415,0x0424,0x0413,
        0x0425,0x0418,0x0419,0x041a,0x041b,0x041c,0x041d,0x041e,
        0x041f,0x042f,0x0420,0x0421,0x0422,0x0423,0x0416,0x0412,
        0x042c,0x042b,0x0417,0x0428,0x042d,0x0429,0x0427,0x007f,
    };

    private static readonly byte[] Tab0 = BuildTab0();

    private static byte[] BuildTab0()
    {
        byte[] t = new byte[256];
        for (int i = 0; i < 256; i++) t[i] = (byte)i;
        t[0x5C] = 0x1D;
        t[0x5E] = 0x5C;
        t[0x5F] = 0x5F;
        t[0x60] = 0;
        t[0x7B] = 0x0E;
        t[0x7C] = 0x5E;
        t[0x7D] = 0x0F;
        t[0x7E] = 0x1F;
        t[0x7F] = 0;
        for (int i = 0; i < 26; i++)
            t[0x61 + i] = (byte)(0x41 + i);
        return t;
    }

    public static char Koi7ToUnicode(byte ch)
    {
        if (ch >= Koi7ToUnicodeTable.Length) return (char)ch;
        return (char)Koi7ToUnicodeTable[ch];
    }

    public static string Utf8ToKoi7(string input, int maxLen = int.MaxValue)
    {
        var sb = new StringBuilder();
        foreach (char c in input)
        {
            if (sb.Length >= maxLen) break;
            byte ch = UnicodeToKoi7(c);
            if (ch == 0) continue;
            sb.Append((char)ch);
        }
        return sb.ToString();
    }

    private static byte UnicodeToKoi7(uint val)
    {
        switch (val >> 8)
        {
            case 0x00:
                if (val < 0x80) return Tab0[val];
                switch (val)
                {
                    case 0x0a: return 0x0a;
                    case 0x0e: return 0x0e;
                    case 0x0f: return 0x0f;
                    case 0x1f: return 0x1f;
                    case 0x19: return 0x19;
                }
                return 0;
            case 0x04:
                return CyrillicToKoi7((byte)val);
            case 0x20:
                switch (val)
                {
                    case 0x2015: return 0x25;
                    case 0x2018: return 0x20;
                    case 0x2019: return 0x33;
                    case 0x2228: return 0x0a;
                    case 0x2032: return 0x32;
                    case 0x203e: return 0x5c;
                }
                return 0;
            case 0x22:
                switch (val)
                {
                    case 0x2227: return 0x27;
                    case 0x2228: return 0x36;
                    case 0x2260: return 0x30;
                    case 0x2261: return 0x35;
                    case 0x2a7d: return 0x16;
                    case 0x2a7e: return 0x17;
                    case 0x2283: return 0x34;
                }
                return 0;
            case 0x21:
                if (val == 0x2191) return 0x26;
                return 0;
            case 0x23:
                if (val == 0x23e8) return 0x27;
                return 0;
            default:
                break;
        }
        if (val == 0x00b0) return 0x31;
        if (val == 0x00d7) return 0x06;
        if (val == 0x00f7) return 0x3a;
        if (val == 0x2260) return 0x30;
        if (val == 0x25c7) return 0x37;
        return 0;
    }

    private static byte CyrillicToKoi7(byte b)
    {
        switch (b)
        {
            case 0x01: return (byte)'E';
            case 0x04: return (byte)'E';
            case 0x06: return (byte)'I';
            case 0x07: return (byte)'I';
            case 0x10: return (byte)'A';
            case 0x11: return 0x62;
            case 0x12: return (byte)'B';
            case 0x13: return 0x67;
            case 0x14: return 0x64;
            case 0x15: return (byte)'E';
            case 0x16: return 0x76;
            case 0x17: return 0x7a;
            case 0x18: return 0x69;
            case 0x19: return 0x6a;
            case 0x1a: return (byte)'K';
            case 0x1b: return 0x6c;
            case 0x1c: return (byte)'M';
            case 0x1d: return (byte)'H';
            case 0x1e: return (byte)'O';
            case 0x1f: return 0x70;
            case 0x20: return (byte)'P';
            case 0x21: return (byte)'C';
            case 0x22: return (byte)'T';
            case 0x23: return (byte)'Y';
            case 0x24: return 0x66;
            case 0x25: return (byte)'X';
            case 0x26: return 0x63;
            case 0x27: return 0x7e;
            case 0x28: return 0x7b;
            case 0x29: return 0x7d;
            case 0x2a: return 0x05;
            case 0x2b: return 0x79;
            case 0x2c: return 0x78;
            case 0x2d: return 0x7c;
            case 0x2e: return 0x60;
            case 0x2f: return 0x71;
            case 0x30: return (byte)'A';
            case 0x31: return 0x62;
            case 0x32: return (byte)'B';
            case 0x33: return 0x67;
            case 0x34: return 0x64;
            case 0x35: return (byte)'E';
            case 0x36: return 0x76;
            case 0x37: return 0x7a;
            case 0x38: return 0x69;
            case 0x39: return 0x6a;
            case 0x3a: return (byte)'K';
            case 0x3b: return 0x6c;
            case 0x3c: return (byte)'M';
            case 0x3d: return (byte)'H';
            case 0x3e: return (byte)'O';
            case 0x3f: return 0x70;
            case 0x40: return (byte)'P';
            case 0x41: return (byte)'C';
            case 0x42: return (byte)'T';
            case 0x43: return (byte)'Y';
            case 0x44: return 0x66;
            case 0x45: return (byte)'X';
            case 0x46: return 0x63;
            case 0x47: return 0x7e;
            case 0x48: return 0x7b;
            case 0x49: return 0x7d;
            case 0x4a: return 0x05;
            case 0x4b: return 0x79;
            case 0x4c: return 0x78;
            case 0x4d: return 0x7c;
            case 0x4e: return 0x60;
            case 0x4f: return 0x71;
            case 0x51: return (byte)'E';
            case 0x54: return (byte)'E';
            case 0x56: return (byte)'I';
            case 0x57: return (byte)'I';
            default: return 0;
        }
    }

    /// <summary>Кодирование строки KOI-7 в COSY (упаковка пробелов + выравнивание до 6 байт).</summary>
    public static byte[] EncodeCosy(string koi7Line)
    {
        var line = new List<byte>();
        int n = koi7Line.Length;
        int pad = 83 - n;
        for (int i = 0; i < n; i++) line.Add((byte)koi7Line[i]);
        for (int i = 0; i < pad; i++) line.Add((byte)' ');
        line.Add((byte)'\n');

        int numSpaces = 0;
        int firstSpaceIndex = 0;
        int idx = 0;
        while (idx < line.Count)
        {
            if (line[idx] == (byte)' ')
            {
                if (numSpaces == 0) firstSpaceIndex = idx;
                numSpaces++;
                idx++;
            }
            else
            {
                if (numSpaces > 0)
                {
                    line[firstSpaceIndex] = (byte)(0x80 + numSpaces);
                    if (numSpaces > 1)
                    {
                        line.RemoveRange(firstSpaceIndex + 1, numSpaces - 1);
                        idx = firstSpaceIndex + 1;
                    }
                    numSpaces = 0;
                    firstSpaceIndex = 0;
                }
                idx++;
            }
        }

        int rem = line.Count % 6;
        switch (rem)
        {
            case 1: line.AddRange(new byte[] { (byte)' ', (byte)' ', (byte)' ', (byte)' ', (byte)'\n' }); break;
            case 2: line.AddRange(new byte[] { (byte)' ', (byte)' ', (byte)' ', (byte)'\n' }); break;
            case 3: line.AddRange(new byte[] { (byte)' ', (byte)' ', (byte)'\n' }); break;
            case 4: line.AddRange(new byte[] { (byte)' ', (byte)'\n' }); break;
            case 5: line.Add((byte)'\n'); break;
        }
        return line.ToArray();
    }

    /// <summary>Декодирование строки COSY в Unicode; null при ошибке.</summary>
    public static string? DecodeCosy(byte[] line)
    {
        var result = new StringBuilder();
        foreach (byte ch in line)
        {
            if (ch == (byte)'\n') break;
            if (ch >= 0x81 && ch <= 0xD3)
            {
                int cnt = ch - 0x80;
                while (cnt-- > 0) result.Append(' ');
                continue;
            }
            if (ch < 0x20 || ch > 0x7F) return null;
            result.Append(Koi7ToUnicode(ch));
        }
        return result.ToString().TrimEnd(' ');
    }
}
