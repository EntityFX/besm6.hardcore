// Besm6.Hardcore — минимальная «Hardcore»-реализация эмулятора БЭСМ-6.
// Минимальный хост: нативный запуск OS Dubna (supervisor CPU, гостевые
// экстракоды через supervisor-векторы, устройства; .dub подаётся как
// карточный дек). Подробности см. в SDD.md, раздел 12.

using System.Collections.Concurrent;
using Besm6.Hardcore.Loading;
using Besm6.Hardcore.Machine;

try { Console.OutputEncoding = new System.Text.UTF8Encoding(false); } catch (IOException) { }

const string UsageLine = "Usage: Besm6.Hardcore <deck.dub> [--limit N] [--input FILE|-] [--no-card] [--printer-out FILE] [--media-dir DIR]";

int FailUsage(string message)
{
    Console.Error.WriteLine(message);
    Console.Error.WriteLine(UsageLine);
    return 2;
}

string? jobPath = null;
long? parsedLimit = null;
bool noCard = false;
string? printerOut = null;
string? mediaDir = null;
string? inputFile = null;
for (int i = 0; i < args.Length; i++)
{
    string a = args[i];
    if (a == "--native-os" || a == "--os")
    {
        // Совместимый синоним: нативный путь — единственный и используется по умолчанию.
    }
    else if (a == "--no-card")
    {
        noCard = true;
    }
    else if (a is "--printer-out" or "--media-dir" or "--input" or "--limit")
    {
        // Опция без значения — ошибка использования, а не позиционная колода.
        if (i + 1 >= args.Length)
            return FailUsage($"Missing value for {a}.");

        string value = args[++i];
        if (a == "--printer-out")
            printerOut = value;
        else if (a == "--media-dir")
            mediaDir = value;
        else if (a == "--input")
            inputFile = value;
        else if (long.TryParse(value, out long parsedLimitValue))
            parsedLimit = parsedLimitValue;
        else
            return FailUsage($"Invalid --limit value: {value} (must be an integer >= 0; 0 means unlimited).");
    }
    else if (a.StartsWith("--limit=", StringComparison.Ordinal))
    {
        string value = a.Substring("--limit=".Length);
        if (!long.TryParse(value, out long parsedLimitValue))
            return FailUsage($"Invalid --limit value: {value} (must be an integer >= 0; 0 means unlimited).");
        parsedLimit = parsedLimitValue;
    }
    else if (a.StartsWith("-", StringComparison.Ordinal))
    {
        return FailUsage($"Unknown option: {a}.");
    }
    else if (jobPath == null)
    {
        jobPath = a;
    }
}

if (parsedLimit < 0)
{
    Console.Error.WriteLine($"Invalid --limit value: {parsedLimit} (must be >= 0; 0 means unlimited).");
    Console.Error.WriteLine(UsageLine);
    return 2;
}

if (jobPath == null && !noCard)
{
    Console.Error.WriteLine(UsageLine);
    return 2;
}

try
{
    Func<string?>? readInput = null;
    if (inputFile == "-")
    {
        var stdinLines = new ConcurrentQueue<string>();
        var reader = new Thread(() =>
        {
            string? line;
            while ((line = Console.In.ReadLine()) != null) stdinLines.Enqueue(line);
        }) { IsBackground = true };
        reader.Start();
        readInput = () => stdinLines.TryDequeue(out string? line) ? line : null;
    }
    else if (!string.IsNullOrWhiteSpace(inputFile))
    {
        // Чтение --input внутри общего try: отсутствующий файл — чистая ошибка (stderr, код 1).
        var queue = new Queue<string>(File.ReadAllLines(inputFile));
        readInput = () => queue.Count > 0 ? queue.Dequeue() : null;
    }

    var machine = HardcoreMachine.CreateNativeOs();
    var loader = new DubnaLoader(machine);
    var result = loader.RunNativeOs(jobPath, noCard, parsedLimit, mediaDir, readInputLine: readInput);
    var session = loader.NativeSession;
    if (session is not null)
    {
        string console = session.ConsoleText;
        if (console.Length > 0)
        {
            Console.Write(console);
            if (!console.EndsWith('\n')) Console.WriteLine();
        }
        if (printerOut is not null)
            File.WriteAllText(printerOut, session.PrinterText);
        else
            Console.Write(session.PrinterText);
        Console.Error.WriteLine(
            $"[native-os] phase={session.Phase} planner={session.PlannerReached} " +
            $"card-job={session.CardJobCompleted} instructions={session.Instructions} " +
            $"job-start={session.JobStartInstruction} job-end={session.JobEndInstruction} " +
            $"model-ms={session.ModelNanoseconds / 1_000_000.0:F1}");
    }
    if (result.Error != null)
        Console.Error.WriteLine(result.Error);
    return result.ExitCode == RunExitCode.Stopped ? 0 : 1;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
