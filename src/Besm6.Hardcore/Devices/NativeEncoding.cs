using System.Numerics;

namespace Besm6.Hardcore.Devices;

/// <summary>
/// Минимальные кодировки нативного пути: УПП-перфокарты (ГОСТ 10859),
/// вывод АЦПУ и KOI-7 для пульта/консоли. Порт таблиц эталона.
/// </summary>
internal static class NativeEncoding
{
    public static readonly ushort[] GostToUnicodeLat =
    [
        0x0030, 0x0031, 0x0032, 0x0033, 0x0034, 0x0035, 0x0036, 0x0037, // 000-007
        0x0038, 0x0039, 0x002b, 0x002d, 0x002f, 0x002c, 0x002e, 0x0020, // 010-017
        0x23e8, 0x2191, 0x0028, 0x0029, 0x00d7, 0x003d, 0x003b, 0x005b, // 020-027
        0x005d, 0x002a, 0x2018, 0x2019, 0x2260, 0x003c, 0x003e, 0x003a, // 030-037
        0x0041, 0x0411, 0x0042, 0x0413, 0x0414, 0x0045, 0x0416, 0x0417, // 040-047
        0x0418, 0x0419, 0x004b, 0x041b, 0x004d, 0x0048, 0x004f, 0x041f, // 050-057
        0x0050, 0x0043, 0x0054, 0x0059, 0x0424, 0x0058, 0x0426, 0x0427, // 060-067
        0x0428, 0x0429, 0x042b, 0x042c, 0x042d, 0x042e, 0x042f, 0x0044, // 070-077
        0x0046, 0x0047, 0x0049, 0x004a, 0x004c, 0x004e, 0x0051, 0x0052, // 100-107
        0x0053, 0x0055, 0x0056, 0x0057, 0x005a, 0x203e, 0x2a7d, 0x2a7e, // 110-117
        0x2228, 0x2227, 0x2283, 0x00ac, 0x00f7, 0x2261, 0x0025, 0x25c7, // 120-127
        0x007c, 0x2015, 0x005f, 0x0021, 0x0022, 0x042a, 0x00b0, 0x2032, // 130-137
    ];

    public static char GostToUnicode(int code)
    {
        if ((uint)code >= 0x60) return (char)0;
        if ((uint)code >= GostToUnicodeLat.Length) return (char)0;
        return (char)GostToUnicodeLat[code];
    }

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

    public static char Koi7ToUnicode(int value)
    {
        int code = value & 0x7F;
        return (char)Koi7ToUnicodeTable[code];
    }

    public static int UnicodeToKoi7(int value) => value switch
    {
        0x007F => 0x7F,
        0x0410 or 0x0430 => 0x61,
        0x0411 or 0x0431 => 0x62,
        0x0412 or 0x0432 => 0x77,
        0x0413 or 0x0433 => 0x67,
        0x0414 or 0x0434 => 0x64,
        0x0415 or 0x0435 => 0x65,
        0x0416 or 0x0436 => 0x76,
        0x0417 or 0x0437 => 0x7A,
        0x0418 or 0x0438 => 0x69,
        0x0419 or 0x0439 => 0x6A,
        0x041A or 0x043A => 0x6B,
        0x041B or 0x043B => 0x6C,
        0x041C or 0x043C => 0x6D,
        0x041D or 0x043D => 0x6E,
        0x041E or 0x043E => 0x6F,
        0x041F or 0x043F => 0x70,
        0x0420 or 0x0440 => 0x72,
        0x0421 or 0x0441 => 0x73,
        0x0422 or 0x0442 => 0x74,
        0x0423 or 0x0443 => 0x75,
        0x0424 or 0x0444 => 0x66,
        0x0425 or 0x0445 => 0x68,
        0x0426 or 0x0446 => 0x63,
        0x0427 or 0x0447 => 0x7E,
        0x0428 or 0x0448 => 0x7B,
        0x0429 or 0x0449 => 0x7D,
        0x042B or 0x044B => 0x79,
        0x042C or 0x044C => 0x78,
        0x042D or 0x044D => 0x7C,
        0x042E or 0x044E => 0x60,
        0x042F or 0x044F => 0x71,
        _ => -1,
    };

    public static string NormalizeCardLine(string line)
    {
        var builder = new System.Text.StringBuilder(line.Length);
        foreach (char value in line)
        {
            builder.Append(value switch
            {
                '\t' => ' ',
                '?' => '!',
                '&' => '+',
                '@' => 'A',
                '$' => 'S',
                '{' => '(',
                '}' => ')',
                '#' => 'N',
                '^' => '↑',
                '`' => '\u2019',
                '\\' => '/',
                '~' => '―',
                _ => value,
            });
        }
        return builder.ToString();
    }

    public const int CardColumns = 80;
    public const int CardRows = 12;
    private const string EndOfDeck = "``````";

    public static ushort[] EndCard()
    {
        var image = new ushort[CardColumns];
        image[0] = image[40] = 0xFFF;
        return image;
    }

    /// <summary>Строка УПП (до 120 символов) → 80 колонок × 12 рядов.</summary>
    public static ushort[] BuildCard(string line)
    {
        string text = line.Length > 120 ? line[..120] : line;
        text = NormalizeCardLine(text).Replace('\'', '\u2019');
        var image = new ushort[CardColumns];
        for (int i = 0; i < text.Length; i++)
        {
            char ch = char.ToUpperInvariant(text[i]);
            ch = ch switch
            {
                'А' => 'A', 'В' => 'B', 'С' => 'C', 'Е' => 'E', 'Н' => 'H',
                'К' => 'K', 'М' => 'M', 'О' => 'O', 'Р' => 'P', 'Т' => 'T',
                'Х' => 'X', 'У' => 'Y', _ => ch
            };
            ch = ch switch
            {
                '≤' => '⩽', '≥' => '⩾', '⑩' => '⏨', '␣' => ' ', '◊' => '◇', _ => ch
            };
            int code = -1;
            for (int c = 0; c < 0x60; c++)
                if (GostToUnicodeLat[c] == ch) { code = c; break; }
            if (code < 0)
                throw new ArgumentException(
                    $"Unsupported character U+{(int)text[i]:X4} at position {i + 1}.", "text");
            if ((BitOperations.PopCount((uint)code) & 1) == 0) code |= 0x80;
            int row = i / 10;
            for (int bit = 0; bit < 8; bit++)
                if ((code & (0x80 >> bit)) != 0)
                    image[(i % 10) * 8 + bit] |= (ushort)(1 << row);
        }
        return image;
    }

    public static List<ushort[]> BuildDeck(string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').ToList();
        if (lines.Count != 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        bool end = false;
        var cards = new List<ushort[]>(lines.Count + 1);
        foreach (string line in lines)
        {
            if (line.Trim() == EndOfDeck) { cards.Add(EndCard()); end = true; break; }
            cards.Add(BuildCard(line));
        }
        if (!end) cards.Add(EndCard());
        return cards;
    }
}
