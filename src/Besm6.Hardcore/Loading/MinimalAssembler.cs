using Besm6.Hardcore.Architecture;

namespace Besm6.Hardcore.Loading;

/// <summary>
/// Результат ассемблирования программы: базовый адрес, слова и таблица лейблов.
/// </summary>
public sealed class AssemblyResult
{
    /// <summary>Базовый адрес, с которого размещается программа.</summary>
    public int BaseAddr { get; set; }

    /// <summary>Ассемблированные 48-битные слова программы.</summary>
    public List<ulong> Words { get; set; } = new();

    /// <summary>Таблица лейблов: имя → адрес.</summary>
    public Dictionary<string, int> Labels { get; set; } = new(MinimalAssembler.LabelNameComparer);
}

/// <summary>
/// Минимальный ассемблер БЭСМ-6 (диалекты MADLEN и БЭМШ одновременно).
/// Порт логики <c>Lexer</c> / <c>Parser</c> / <c>SymbolTable</c> / <c>AssemblyEngine</c>.
/// Каждая строка программы — одно 48-битное слово: [метка:] поле1 [, поле2].
/// </summary>
public static class MinimalAssembler
{
    private const uint HalfMask = 0xFFFFFF;

    /// <summary>MADLEN-мнемоники коротких команд (опкод 0..63).</summary>
    private static readonly string[] ShortMadlen =
    {
        "atx",  "stx",  "mod",  "xts",  "a+x",  "a-x",  "x-a",  "amx",
        "xta",  "aax",  "aex",  "arx",  "avx",  "aox",  "a/x",  "a*x",
        "apx",  "aux",  "acx",  "anx",  "e+x",  "e-x",  "asx",  "xtr",
        "rte",  "yta",  "ext",  "*33",  "e+n",  "e-n",  "asn",  "ntr",
        "ati",  "sti",  "ita",  "its",  "mtj",  "j+m",  "*46",  "*47",
        "*50",  "*51",  "*52",  "*53",  "*54",  "*55",  "*56",  "*57",
        "*60",  "*61",  "*62",  "*63",  "*64",  "*65",  "*66",  "*67",
        "*70",  "*71",  "*72",  "*73",  "*74",  "*75",  "*76",  "*77",
    };

    /// <summary>MADLEN-мнемоники длинных команд (опкод 0200..0370).</summary>
    private static readonly string[] LongMadlen =
    {
        "*20", "*21", "utc", "wtc",  "vtm", "utm", "uza", "u1a",
        "uj",  "vjm", "ij",  "stop", "vzm", "v1m", "*36", "vlm",
    };

    /// <summary>БЭМШ-мнемоники коротких команд (опкод 0..63).</summary>
    private static readonly string[] ShortBemsh =
    {
        "зп",  "зпм", "рег", "счм", "сл",  "вч",  "вчоб","вчаб",
        "сч",  "и",   "нтж", "слц", "знак","или", "дел", "умн",
        "сбр", "рзб", "чед", "нед", "слп", "вчп", "сд",  "рж",
        "счрж","счмр","э32", "увв", "слпа","вчпа","сда", "ржа",
        "уи",  "уим", "счи", "счим","уии", "сли", "э46", "э47",
        "э50", "э51", "э52", "э53", "э54", "э55", "э56", "э57",
        "э60", "э61", "э62", "э63", "э64", "э65", "э66", "э67",
        "э70", "э71", "э72", "э73", "э74", "э75", "э76", "э77",
    };

    /// <summary>БЭМШ-мнемоники длинных команд (опкод 0200..0370).</summary>
    private static readonly string[] LongBemsh =
    {
        "э20", "э21", "мода", "мод",  "уиа", "слиа", "по",    "пе",
        "пб",  "пв",  "выпр", "стоп", "пио", "пино", "э36", "цикл",
    };

    private static readonly Dictionary<string, int> OpcodeByMnemonic = BuildOpcodeTable();

    /// <summary>Регистронезависимый компаратор имён меток (латиница и кириллица).</summary>
    internal static readonly IEqualityComparer<string> LabelNameComparer = new LabelComparer();

    private static Dictionary<string, int> BuildOpcodeTable()
    {
        var table = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < 64; i++)
        {
            table[NormalizeName(ShortMadlen[i])] = i;
            table[NormalizeName(ShortBemsh[i])] = i;
        }
        for (int i = 0; i < 16; i++)
        {
            int opcode = 0x80 | (i << 3);
            table[NormalizeName(LongMadlen[i])] = opcode;
            table[NormalizeName(LongBemsh[i])] = opcode;
        }

        // Совместимые псевдонимы прежней таблицы (как в эталонном OpcodeTable).
        table[NormalizeName("*32")] = (int)Opcode.Ext;
        table[NormalizeName("зпп")] = 0x1A;
        table[NormalizeName("счп")] = 0x1B;
        table[NormalizeName("соп")] = 0x26;
        table[NormalizeName("втбрз")] = 0x80 | (14 << 3);
        return table;
    }

    /// <summary>
    /// Приводит имя (мнемонику/метку) к нижнему регистру для латиницы и кириллицы.
    /// Детерминированно работает и в режиме InvariantGlobalization.
    /// </summary>
    private static string NormalizeName(string s)
    {
        char[]? chars = null;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            char lower = c;
            if (c >= 'A' && c <= 'Z') lower = (char)(c + 32);
            else if (c >= '\u0410' && c <= '\u042F') lower = (char)(c + 32); // А-Я → а-я
            else if (c == '\u0401') lower = '\u0451'; // Ё → ё
            if (lower != c)
            {
                chars ??= s.ToCharArray();
                chars[i] = lower;
            }
        }
        return chars == null ? s : new string(chars);
    }

    private sealed class LabelComparer : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y)
        {
            if (ReferenceEquals(x, y)) return true;
            if (x is null || y is null) return false;
            return string.Equals(NormalizeName(x), NormalizeName(y), StringComparison.Ordinal);
        }

        public int GetHashCode(string obj) => NormalizeName(obj).GetHashCode(StringComparison.Ordinal);
    }

    private sealed class LexedLine
    {
        public string? Label { get; init; }
        public string? Left { get; init; }
        public string? Right { get; init; }
        public bool IsEmpty { get; init; }
        public bool IsEndDirective { get; init; }
    }

    private sealed class SymbolTable
    {
        private readonly Dictionary<string, int> _labels = new(LabelNameComparer);

        public SymbolTable(int baseAddress)
        {
            BaseAddress = baseAddress;
        }

        public int BaseAddress { get; }

        public Dictionary<string, int> Labels => _labels;

        public void CollectLabels(IEnumerable<string> lines)
        {
            // Pass 1 uses the same emission rule as pass 2 (AssembleProgram): a line that
            // produces no word (empty line, label-only line, END directive) does not advance
            // the address, so a label always points at the next emitted word.
            int addr = BaseAddress;
            foreach (var raw in lines)
            {
                var lexed = Tokenize(raw);
                if (lexed.Label is { Length: > 0 })
                    _labels[lexed.Label] = addr;

                if (!lexed.IsEmpty && !lexed.IsEndDirective)
                    addr++;
            }
        }
    }

    /// <summary>
    /// Ассемблирует одну строку в 48-битное слово (без таблицы меток).
    /// </summary>
    public static ulong AssembleWord(string source)
    {
        var lexed = Tokenize(source);
        if (lexed.IsEmpty) return 0;

        var emptyLabels = new Dictionary<string, int>(LabelNameComparer);
        ulong left = (ulong)AssembleField(lexed.Left ?? "", emptyLabels) & HalfMask;

        // Одиночное поле (без запятой) → возвращается как есть (24 бита).
        if (lexed.Right is not { Length: > 0 })
            return left;

        ulong right = (ulong)AssembleField(lexed.Right, emptyLabels) & HalfMask;
        return (left << 24) | right;
    }

    /// <summary>
    /// Ассемблирует программу: каждая строка → одно 48-битное слово.
    /// </summary>
    public static AssemblyResult AssembleProgram(IEnumerable<string> lines, int baseAddress)
    {
        var input = lines.ToList();
        var symbols = new SymbolTable(baseAddress);

        // Пропуск директив выбора диалекта (*madlen, *bemsh, *assem).
        var codeLines = input.Where(l => !IsDialectDirective(l)).ToList();

        // Pass 1: адреса меток.
        symbols.CollectLabels(codeLines);

        // Pass 2: ассемблирование.
        var words = new List<ulong>();
        foreach (var raw in codeLines)
        {
            var lexed = Tokenize(raw);
            if (lexed.IsEmpty || lexed.IsEndDirective) continue;

            var labels = symbols.Labels;
            ulong left = (ulong)AssembleField(lexed.Left ?? "", labels) & HalfMask;

            // Одиночное поле (без запятой) → возвращается как есть (24 бита).
            if (lexed.Right is not { Length: > 0 })
            {
                words.Add(left);
                continue;
            }

            ulong right = (ulong)AssembleField(lexed.Right, labels) & HalfMask;
            words.Add((left << 24) | right);
        }

        return new AssemblyResult { BaseAddr = baseAddress, Words = words, Labels = symbols.Labels };
    }

    // ─── Лексер (порт Lexer.cs) ────────────────────────────────────────────

    private static LexedLine Tokenize(string line)
    {
        line = line.Trim();
        if (line.Length == 0)
            return new LexedLine { IsEmpty = true };

        string? label = null;
        string body = line;

        int colonIdx = line.IndexOf(':');
        if (colonIdx > 0)
        {
            label = line.Substring(0, colonIdx).Trim();
            body = line.Substring(colonIdx + 1).Trim();
        }
        else
        {
            string first = FirstToken(line);
            if (first.Length > 0 && !IsMnemonicStart(first) && !IsOctal(first) &&
                !IsBemshDirective(first) && !first.EndsWith("$$$", StringComparison.Ordinal) &&
                first != "0-0" && first != "блмак" && first != "бтмалф")
            {
                label = first;
                body = line.Substring(first.Length).Trim();
            }
        }

        if (body.Length == 0)
            return new LexedLine { Label = label, IsEmpty = true };

        string firstToken = FirstToken(body);
        if (IsEndDirective(firstToken))
            return new LexedLine { Label = label, IsEndDirective = true };

        // Разделение на левое/правое полуслово.
        int commaIdx = FindSeparatorComma(body);
        if (commaIdx > 0)
        {
            string left = body.Substring(0, commaIdx).Trim();
            string right = commaIdx + 1 < body.Length ? body.Substring(commaIdx + 1).Trim() : "";
            return new LexedLine { Label = label, Left = left, Right = right };
        }

        return new LexedLine { Label = label, Left = body };
    }

    private static string FirstToken(string s)
    {
        int i = 0;
        while (i < s.Length && s[i] != ' ' && s[i] != '\t' && s[i] != ',' && s[i] != '(') i++;
        return s.Substring(0, i);
    }

    private static int FindSeparatorComma(string body)
    {
        int depth = 0;
        for (int i = 0; i < body.Length; i++)
        {
            char c = body[i];
            if (c == '\'') depth ^= 1;
            else if (c == ',' && depth == 0)
                return i;
        }
        return body.IndexOf(',');
    }

    private static bool IsOctal(string s)
    {
        if (s.Length == 0) return false;
        foreach (char c in s)
            if (c < '0' || c > '7') return false;
        return true;
    }

    private static bool IsMnemonicStart(string s)
    {
        if (s.Length == 0) return false;
        char c = s[0];
        return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
               c == '*' || (c >= 0x400 && c <= 0x4FF) || c >= 0x80;
    }

    private static bool IsBemshDirective(string s)
    {
        string l = NormalizeName(s);
        return l == "старт" || l == "финиш" || l == "конк" || l == "конд" ||
               l == "текст" || l == "мода" || l == "end";
    }

    private static bool IsEndDirective(string first)
    {
        string l = NormalizeName(first);
        return l == "end" || l == "финиш" || l == "старт";
    }

    private static bool IsDialectDirective(string line)
    {
        string trimmed = line.Trim();
        int i = 0;
        while (i < trimmed.Length && trimmed[i] != ' ' && trimmed[i] != '\t' && trimmed[i] != ',') i++;
        string first = NormalizeName(trimmed.Substring(0, i));
        return first is "*madlen" or "*bemsh" or "*assem";
    }

    // ─── Парсер поля (порт Parser.cs) ──────────────────────────────────────

    private static uint AssembleField(string s, Dictionary<string, int> labels)
    {
        s = s.Trim();
        if (s.Length == 0) return 0;

        while (s.Length > 0 && s[0] == ',') s = s.Substring(1).Trim();
        while (s.Length > 0 && s[s.Length - 1] == ',') s = s.Substring(0, s.Length - 1).Trim();
        if (s.Length == 0) return 0;

        // Восьмеричное представление: reg [2|3]opcode addr.
        if (s[0] >= '0' && s[0] <= '7' && s.Contains(' '))
        {
            var parts = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3)
            {
                int reg = (int)ParseOctalSafe(parts[0]);
                int opcode;
                string opPart = parts[1];
                if (opPart[0] == '2' || opPart[0] == '3')
                {
                    opcode = (int)ParseOctalSafe(opPart) << 3;
                }
                else
                {
                    opcode = (int)ParseOctalSafe(opPart);
                }
                int addr = (int)ParseOctalSafe(parts[2]);
                uint encoded = ((uint)reg << 20) | ((uint)opcode << 12) | (uint)addr;
                return encoded & 0xFFFFFF;
            }
        }

        // Восьмеричное число → данные.
        if (IsOctal(s))
            return (uint)(ParseOctalSafe(s) & 0xFFFFFF);

        // Ссылка на метку → адрес.
        if (labels.TryGetValue(s, out int labelAddr))
            return (uint)((long)labelAddr & 0xFFFFF);

        // Мнемоника.
        if (IsMnemonicStart(s))
        {
            string mnemonic = FirstToken(s);
            string rest = s.Length > mnemonic.Length ? s.Substring(mnemonic.Length).Trim() : "";

            if (TryGetOpcode(mnemonic, out int opcode))
            {
                long a = 0;
                int reg = 0;

                if (rest.Length > 0)
                {
                    // Адрес — часть перед '(' (если есть), иначе до пробела/запятой.
                    int parenIdx = rest.IndexOf('(');
                    string addrPart = parenIdx >= 0 ? rest.Substring(0, parenIdx) : rest;
                    string addrTok = addrPart.Trim();
                    if (addrTok.Length > 0)
                    {
                        if (labels.TryGetValue(addrTok, out int la))
                            a = la;
                        else if (IsOctal(addrTok))
                            a = ParseOctalSafe(addrTok);
                        else if (IsNegativeAddress(addrTok))
                            a = -(long)ParseOctalSafe(addrTok.Substring(1)) & Constants.AddrMask;
                    }
                }

                int pIdx = rest.IndexOf('(');
                if (pIdx >= 0)
                {
                    int cIdx = rest.IndexOf(')', pIdx);
                    if (cIdx > pIdx)
                    {
                        string rStr = rest.Substring(pIdx + 1, cIdx - pIdx - 1).Trim();
                        if (IsOctal(rStr)) reg = (int)ParseOctalSafe(rStr);
                    }
                }

                var instruction = new DecodedInstruction(
                    checked((byte)reg),
                    (Opcode)opcode,
                    checked((ushort)a),
                    (opcode & 0x80) != 0 ? InstructionFormat.Long : InstructionFormat.Short);
                return InstructionCodec.EncodeHalf(instruction);
            }
        }

        // БЭМШ директивы данных.
        string low = NormalizeName(s);
        if (low == "конк")
        {
            string arg = ExtractArg(s, "конк");
            arg = StripQuoted(arg);
            return (uint)(ParseOctalSafe(arg) & 0xFFFFF);
        }
        if (low == "конд")
        {
            string arg = ExtractArg(s, "конд");
            return (uint)(ParseMaskedOctal(arg) & 0xFFFFF);
        }
        if (IsDataModeMarker(low))
            return 0;

        // Fallback: текст → первые байты.
        long result = 0;
        for (int i = 0; i < s.Length && i < 3; i++)
            result |= (long)s[i] << (i * 8);
        return (uint)(result & 0xFFFFF);
    }

    private static bool TryGetOpcode(string opname, out int opcode)
        => OpcodeByMnemonic.TryGetValue(NormalizeName(opname), out opcode);

    private static bool IsNegativeAddress(string s)
        => s.Length > 1 && s[0] == '-' && IsOctal(s.Substring(1));

    private static bool IsDataModeMarker(string lower)
        => lower == "мода" || lower == "текст" || lower == "text" ||
           lower == "gost" || lower == "hex";

    private static long ParseOctalSafe(string s)
    {
        s = s.Trim();
        long r = 0;
        foreach (char c in s)
            if (c >= '0' && c <= '7') r = (r << 3) | (uint)(c - '0');
        return r;
    }

    private static string ExtractArg(string body, string directive)
    {
        string normBody = NormalizeName(body);
        string normDirective = NormalizeName(directive);
        int idx = normBody.IndexOf(normDirective, StringComparison.Ordinal);
        if (idx < 0) return "";
        return body.Substring(idx + directive.Length).Trim();
    }

    private static string StripQuoted(string s)
    {
        s = s.Trim();
        if (s.Length > 2 && (s[0] == 'к' || s[0] == 'п' || s[0] == 'К' || s[0] == 'П') && s[1] == '\'')
        {
            int end = s.IndexOf('\'', 2);
            if (end > 1) return s.Substring(2, end - 2);
        }
        if (s.Length >= 2 && s[0] == '\'' && s[s.Length - 1] == '\'')
            return s.Substring(1, s.Length - 2);
        return s;
    }

    private static long ParseMaskedOctal(string s)
    {
        s = s.Trim();
        int bIdx = s.IndexOf('b');
        string valPart = bIdx >= 0 ? s.Substring(bIdx + 1) : s;
        valPart = StripQuoted(valPart);
        return ParseOctalSafe(valPart);
    }
}
