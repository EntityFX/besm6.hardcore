using System.Globalization;
using System.Text.RegularExpressions;

namespace Besm6.Hardcore.Checks;

/// <summary>
/// Проверки фактических записей результата (GAP-001, независимое ревью second-pass):
/// числовые поля, печатные строки и записи Dhrystone разбираются по формату, а не
/// поиском подстроки по всему выводу. Листинг компилятора содержит те же метки
/// (строки FORMAT), поэтому проверки привязаны к отдельным строкам вывода.
/// </summary>
internal static class ResultChecks
{
    /// <summary>Остаток строки после метки результата: "= &lt;число&gt;".</summary>
    private static readonly Regex ResultNumber = new(
        @"^\s*=\s*(?<value>[+-]?\d+)\s*$", RegexOptions.Compiled);

    /// <summary>Управляющая запись Dhrystone: "IGLOB:            5 (SHOULD BE 5)".</summary>
    private static readonly Regex ControlRecord = new(
        @"^\s*(?<label>[A-Z0-9][A-Z0-9./ ]*?):\s+(?<value>[^()\s]+)\s+\(SHOULD BE\s+(?<expected>[^()]*?)\)\s*$",
        RegexOptions.Compiled);

    private static readonly Regex DhrystoneSeconds = new(
        @"^\s*DHRYSTONE GUEST CPU SECONDS:\s*(?<value>[0-9]+\.[0-9]+)\s*$", RegexOptions.Compiled);

    private static readonly Regex DhrystoneDmips = new(
        @"^\s*DHRYSTONE GUEST DMIPS:\s*(?<value>[0-9]+\.[0-9]+)\s*$", RegexOptions.Compiled);

    // MISMATCHES:/PGLB.STR: ищем в начале строки результата: в листинге они
    // встречаются только внутри FORMAT(...) с номером строки впереди.
    private static readonly Regex DhrystoneMismatches = new(
        @"^\s*MISMATCHES:", RegexOptions.Compiled);

    private static readonly Regex DhrystoneStringDeviation = new(
        @"^\s*PGLB\.STR:", RegexOptions.Compiled);

    /// <summary>Успешный баннер дека dhrystone-os.dub (формат 1200).</summary>
    internal const string DhrystoneSuccessBanner = "ALL 18 CONTROL VALUES MATCH THE DHRYSTONE 2.1 SPEC";

    /// <summary>
    /// 16 управляющих записей, которые печатает дек dhrystone-os.dub (форматы 940–1090).
    /// Баннер «18» сам по себе не доказывает 18 независимых проверок: сверяются все записи.
    /// </summary>
    internal static readonly string[] DhrystoneControlLabels =
    {
        "IGLOB", "BLOB", "C1GLB", "C2GLB", "A1GLOB 8", "A2GLOB 8/7",
        "PGLB.DISCR", "PGLB.ENUM", "PGLB.INT",
        "NEXTP.DISCR", "NEXTP.ENUM", "NEXTP.INT",
        "I1LOC", "I2LOC", "I3LOC", "ELOC"
    };

    internal static string[] SplitLines(string output) =>
        output.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    /// <summary>
    /// Числовые значения записей результата вида "LABEL = &lt;число&gt;".
    /// Строки листинга FORMAT(' LABEL = ', ...) записями результата не считаются:
    /// после "=" там стоит не число.
    /// </summary>
    internal static IReadOnlyList<long> FindResultValues(string output, string label)
    {
        var values = new List<long>();
        foreach (string line in SplitLines(output))
        {
            int index = line.IndexOf(label, StringComparison.Ordinal);
            if (index < 0) continue;
            string rest = line.Substring(index + label.Length);
            Match match = ResultNumber.Match(rest);
            if (match.Success && long.TryParse(match.Groups["value"].Value, NumberStyles.AllowLeadingSign,
                    CultureInfo.InvariantCulture, out long value))
            {
                values.Add(value);
            }
        }
        return values;
    }

    /// <summary>
    /// Требует ровно одно значение результата для метки; отсутствие записи и
    /// противоречивые записи — провал.
    /// </summary>
    internal static void CheckSingleResult(string output, string label, long expected, string context)
    {
        IReadOnlyList<long> values = FindResultValues(output, label);
        if (values.Count == 0)
            throw new CheckFailedException($"{context}: no result record '{label} = <number>' in output");
        long[] distinct = values.Distinct().ToArray();
        if (distinct.Length != 1)
            throw new CheckFailedException(
                $"{context}: contradictory result records for '{label}': {string.Join(", ", values)}");
        if (distinct[0] != expected)
            throw new CheckFailedException($"{context}: result record '{label} = {distinct[0]}', expected {expected}");
    }

    /// <summary>Требует печатную строку результата, совпадающую целиком (без учёта пробелов по краям).</summary>
    internal static void CheckPrintedLine(string output, string expectedLine, string context)
    {
        string expected = NormalizeWhitespace(expectedLine);
        foreach (string line in SplitLines(output))
        {
            if (string.Equals(NormalizeWhitespace(line), expected, StringComparison.Ordinal))
                return;
        }
        throw new CheckFailedException($"{context}: no printed output line \"{expectedLine}\"");
    }

    /// <summary>
    /// Проверяет вывод dhrystone-os.dub: все управляющие записи (значение против
    /// напечатанного ожидания), отсутствие MISMATCHES/PGLB.STR-отклонений, баннер
    /// и числовые поля времени/DMIPS.
    /// </summary>
    internal static void CheckDhrystone(string output)
    {
        var records = new Dictionary<string, (string Value, string Expected)>(StringComparer.Ordinal);
        decimal? seconds = null;
        decimal? dmips = null;
        bool banner = false;

        foreach (string line in SplitLines(output))
        {
            if (line.Trim().Length == 0) continue;

            if (string.Equals(NormalizeWhitespace(line), DhrystoneSuccessBanner, StringComparison.Ordinal))
            {
                banner = true;
                continue;
            }
            if (DhrystoneMismatches.IsMatch(line))
                throw new CheckFailedException($"dhrystone: mismatch record found: \"{line.Trim()}\"");
            if (DhrystoneStringDeviation.IsMatch(line))
                throw new CheckFailedException($"dhrystone: string loop deviation found: \"{line.Trim()}\"");

            Match control = ControlRecord.Match(line);
            if (control.Success)
            {
                string label = NormalizeWhitespace(control.Groups["label"].Value);
                if (!records.TryAdd(label, (control.Groups["value"].Value, control.Groups["expected"].Value)))
                    throw new CheckFailedException($"dhrystone: duplicate control record \"{label}\"");
                continue;
            }

            Match s = DhrystoneSeconds.Match(line);
            if (s.Success)
            {
                seconds = decimal.Parse(s.Groups["value"].Value, CultureInfo.InvariantCulture);
                continue;
            }
            Match d = DhrystoneDmips.Match(line);
            if (d.Success)
                dmips = decimal.Parse(d.Groups["value"].Value, CultureInfo.InvariantCulture);
        }

        foreach (string label in DhrystoneControlLabels)
        {
            if (!records.TryGetValue(label, out (string Value, string Expected) record))
                throw new CheckFailedException($"dhrystone: control record \"{label}\" is missing from output");
            CheckControlValue(label, record.Value, record.Expected);
        }
        foreach (KeyValuePair<string, (string Value, string Expected)> pair in records)
        {
            if (Array.IndexOf(DhrystoneControlLabels, pair.Key) < 0)
                CheckControlValue(pair.Key, pair.Value.Value, pair.Value.Expected);
        }

        if (!banner)
            throw new CheckFailedException("dhrystone: success banner is missing from output");
        if (seconds is null)
            throw new CheckFailedException("dhrystone: guest CPU seconds record is missing from output");
        if (dmips is null)
            throw new CheckFailedException("dhrystone: guest DMIPS record is missing from output");
        Check.Equal(1.5000m, seconds.Value, "dhrystone: guest CPU seconds");
        Check.Equal(1.897173m, dmips.Value, "dhrystone: guest DMIPS");
    }

    private static void CheckControlValue(string label, string value, string expected)
    {
        string expectedTrim = expected.Trim();
        if (string.Equals(value, "T", StringComparison.Ordinal) || string.Equals(value, "F", StringComparison.Ordinal))
        {
            string asText = value == "T" ? "TRUE" : "FALSE";
            if (!string.Equals(asText, expectedTrim, StringComparison.Ordinal))
                throw new CheckFailedException($"dhrystone: {label} = {value}, expected {expectedTrim}");
            return;
        }

        if (!long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long actual))
            throw new CheckFailedException($"dhrystone: {label} has non-numeric value \"{value}\"");
        string expectedNumber = expectedTrim.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        if (!long.TryParse(expectedNumber, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture,
                out long expectedValue))
        {
            throw new CheckFailedException($"dhrystone: {label} has non-numeric expectation \"{expectedTrim}\"");
        }
        if (actual != expectedValue)
            throw new CheckFailedException($"dhrystone: {label} = {actual}, expected {expectedTrim}");
    }

    private static string NormalizeWhitespace(string line) =>
        string.Join(' ', line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Юнит-тесты самих парсеров (синтетические тексты, без запуска эмулятора).</summary>
    internal static void Register(CheckRunner runner)
    {
        runner.Add("checks: SUM10/MAX7 parser ignores listing and rejects contradictions", () =>
        {
            Check.Equal(0, FindResultValues(" 1000   FORMAT(' SUM10 = ', I6)", "SUM10").Count,
                "listing FORMAT line must not be a result record");
            IReadOnlyList<long> single = FindResultValues(" SUM10 =     10", "SUM10");
            Check.Equal(1, single.Count, "single result record count");
            Check.Equal(10L, single[0], "single result record value");
            IReadOnlyList<long> contradictory = FindResultValues(" SUM10 =     10\n SUM10 =     11", "SUM10");
            Check.Equal(2, contradictory.Count, "two records parsed");

            CheckSingleResult(" SUM10 =     10", "SUM10", 10, "synthetic ok");
            Check.Throws<CheckFailedException>(
                () => CheckSingleResult(" SUM10 =     11", "SUM10", 10, "synthetic wrong"),
                "expected 10", "wrong result record must fail");
            Check.Throws<CheckFailedException>(
                () => CheckSingleResult(" SUM10 =     10\n SUM10 =     11", "SUM10", 10, "synthetic"),
                "contradictory", "contradictory result records must fail");
            Check.Throws<CheckFailedException>(
                () => CheckSingleResult(" 1000   FORMAT(' SUM10 = ', I6)", "SUM10", 10, "synthetic"),
                "no result record", "listing-only output must fail");
            Check.Throws<CheckFailedException>(
                () => CheckSingleResult(" SUM10 =     \n", "SUM10", 10, "synthetic"),
                "no result record", "empty result field must fail");

            CheckPrintedLine(" HELLO\n", "HELLO", "synthetic line");
            CheckPrintedLine(" HELLO FROM OS DUBNA\n", "HELLO FROM OS DUBNA", "synthetic full line");
            Check.Throws<CheckFailedException>(
                () => CheckPrintedLine("  1000   FORMAT(' HELLO')", "HELLO", "synthetic listing only"),
                "no printed output line", "listing FORMAT line must not match printed line");
            Check.Throws<CheckFailedException>(
                () => CheckPrintedLine(" HELLO FROM OS DUBNA", "HELLO", "synthetic extra text"),
                "no printed output line", "line with extra text must not match shorter result line");
        });

        runner.Add("checks: Dhrystone parser validates every record and rejects contradictions", () =>
        {
            const string listing =
                "            940 FORMAT ('IGLOB:       ', I6, ' (SHOULD BE 5)')\n" +
                "           1110 FORMAT ('PGLB.STR:  ', I6)\n" +
                "           1210 FORMAT ('MISMATCHES: ', I6, ' - PORT FAILED VERIFICATION')\n";
            string good = listing +
                "IGLOB:            5 (SHOULD BE 5)\n" +
                "BLOB:           T (SHOULD BE TRUE)\n" +
                "C1GLB:           65 (SHOULD BE 65 = A)\n" +
                "C2GLB:           66 (SHOULD BE 66 = B)\n" +
                "A1GLOB 8:         7 (SHOULD BE 7)\n" +
                "A2GLOB 8/7:    5010 (SHOULD BE   5010)\n" +
                "PGLB.DISCR:      0 (SHOULD BE 0)\n" +
                "PGLB.ENUM:       2 (SHOULD BE 2)\n" +
                "PGLB.INT:       17 (SHOULD BE 17)\n" +
                "NEXTP.DISCR:        0 (SHOULD BE 0)\n" +
                "NEXTP.ENUM:         1 (SHOULD BE 1)\n" +
                "NEXTP.INT:         18 (SHOULD BE 18)\n" +
                "I1LOC:            5 (SHOULD BE 5)\n" +
                "I2LOC:           13 (SHOULD BE 13)\n" +
                "I3LOC:            7 (SHOULD BE 7)\n" +
                "ELOC:            1 (SHOULD BE 1)\n" +
                DhrystoneSuccessBanner + "\n" +
                "DHRYSTONE GUEST CPU SECONDS:       1.5000\n" +
                "DHRYSTONE GUEST DMIPS:     1.897173\n";
            CheckDhrystone(good);

            Check.Throws<CheckFailedException>(() => CheckDhrystone(good.Replace("I1LOC:            5", "I1LOC:            6")),
                "I1LOC", "deviating control record must fail");
            Check.Throws<CheckFailedException>(() => CheckDhrystone(good.Replace("BLOB:           T", "BLOB:           F")),
                "BLOB", "deviating logical record must fail");
            Check.Throws<CheckFailedException>(() => CheckDhrystone(good.Replace("ELOC:            1 (SHOULD BE 1)\n", "")),
                "ELOC", "missing control record must fail");
            Check.Throws<CheckFailedException>(() => CheckDhrystone(good + "MISMATCHES:      1 - PORT FAILED VERIFICATION\n"),
                "mismatch record", "MISMATCHES result record must fail");
            Check.Throws<CheckFailedException>(() => CheckDhrystone(good + "MISMATCHES: 1\n"),
                "mismatch record", "bare MISMATCHES: 1 record must fail");
            Check.Throws<CheckFailedException>(() => CheckDhrystone(good + "PGLB.STR:  65\n"),
                "string loop deviation", "PGLB.STR result record must fail");
            Check.Throws<CheckFailedException>(() => CheckDhrystone(good.Replace("A1GLOB 8:         7", "A1GLOB 8:         9")),
                "A1GLOB 8", "deviating labeled record with space must fail");
            Check.Throws<CheckFailedException>(() => CheckDhrystone(good.Replace(DhrystoneSuccessBanner + "\n", "")),
                "banner", "missing success banner must fail");
            Check.Throws<CheckFailedException>(() => CheckDhrystone(good.Replace("1.5000", "1.6000")),
                "guest CPU seconds", "deviating guest CPU seconds must fail");
            Check.Throws<CheckFailedException>(() => CheckDhrystone(good.Replace("1.897173", "1.900000")),
                "guest DMIPS", "deviating guest DMIPS must fail");
        });
    }
}
