using Besm6.Hardcore.Loading;

namespace Besm6.Hardcore.Checks;

internal static class SerialEncodingChecks
{
    public static void Register(CheckRunner runner)
    {
        runner.Add("KOI-7: Cyrillic В maps to 0x77 and back (UnicodeToKoi7/Koi7ToUnicode)", () =>
        {
            byte[] encoded = NativeDubnaBoot.EncodeSerialLine("В");
            Check.Equal(2, encoded.Length, "encoded length (char + terminator)");
            Check.Equal((byte)0x77, encoded[0], "UnicodeToKoi7('В')");
            Check.Equal((byte)0x0D, encoded[1], "line terminator");
            Check.Equal("В", NativeDubnaBoot.DecodeKoi7(new[] { (byte)0x77 }), "Koi7ToUnicode(0x77)");
        });

        runner.Add("Serial line: EncodeSerialLine(\"01В\") encodes KOI-7 bytes", () =>
        {
            byte[] bytes = NativeDubnaBoot.EncodeSerialLine("01В");
            Check.Equal(4, bytes.Length, "encoded length");
            Check.Equal((byte)0x30, bytes[0], "'0' is ASCII-compatible");
            Check.Equal((byte)0x31, bytes[1], "'1' is ASCII-compatible");
            Check.Equal((byte)0x77, bytes[2], "'В' is KOI-7 0x77");
            Check.Equal((byte)0x0D, bytes[3], "line terminator");
        });

        runner.Add("Serial line: ASCII string encodes byte-for-byte as before", () =>
        {
            const string text = "040489D";
            byte[] bytes = NativeDubnaBoot.EncodeSerialLine(text);
            byte[] expected = [.. System.Text.Encoding.ASCII.GetBytes(text), 0x0D];
            Check.Equal(expected.Length, bytes.Length, "encoded length");
            for (int i = 0; i < expected.Length; i++)
                Check.Equal(expected[i], bytes[i], $"byte at position {i}");
        });

        runner.Add("Serial line: unrepresentable characters become '?' without throwing", () =>
        {
            byte[] yo = NativeDubnaBoot.EncodeSerialLine("Ё");
            Check.Equal(2, yo.Length, "Ё encoded length");
            Check.Equal((byte)0x3F, yo[0], "Ё is not in KOI-7, replaced with '?'");
            Check.Equal((byte)0x0D, yo[1], "line terminator");

            byte[] emoji = NativeDubnaBoot.EncodeSerialLine("😀");
            Check.Equal(3, emoji.Length, "emoji (two UTF-16 units) encoded length");
            Check.Equal((byte)0x3F, emoji[0], "emoji high surrogate replaced with '?'");
            Check.Equal((byte)0x3F, emoji[1], "emoji low surrogate replaced with '?'");
            Check.Equal((byte)0x0D, emoji[2], "line terminator");

            byte[] empty = NativeDubnaBoot.EncodeSerialLine("");
            Check.Equal(1, empty.Length, "empty string encoded length");
            Check.Equal((byte)0x0D, empty[0], "empty string is just the terminator");
        });
    }
}
