using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Besm6.Hardcore.Checks;

internal static class Program
{
    public static int Main(string[] args)
    {
        bool fast = false;
        foreach (string arg in args)
        {
            if (arg == "--fast")
            {
                fast = true;
            }
            else if (arg is "--help" or "-h")
            {
                PrintUsage();
                return 0;
            }
            else
            {
                Console.Error.WriteLine($"Unknown option: {arg}");
                PrintUsage();
                return 1;
            }
        }

        var runner = new CheckRunner();
        CoreChecks.Register(runner);
        OpcodeClassificationChecks.Register(runner);
        AnxRetryChecks.Register(runner);
        InterruptAdmissionChecks.Register(runner);
        IdleScopeChecks.Register(runner);
        BootFailureChecks.Register(runner);
        DrumPermissionChecks.Register(runner);
        FunctionalChecks.Register(runner);
        ResultChecks.Register(runner);
        SerialEncodingChecks.Register(runner);
        LimitZeroChecks.Register(runner);
        CliErrorChecks.Register(runner);
        DiskReleaseChecks.Register(runner);
        ReentrantRunChecks.Register(runner);
        LastFaultChecks.Register(runner);

        Console.WriteLine(fast
            ? "BESM-6 Hardcore checks (fast: slow native toolchain/Dhrystone deck checks skipped)"
            : "BESM-6 Hardcore checks");

        int failed = runner.Run(fast);
        return failed == 0 ? 0 : 1;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("Usage: Besm6.Hardcore.Checks [--fast]");
        Console.WriteLine("  --fast  skip slow native toolchain and Dhrystone deck checks");
    }
}

internal sealed class CheckFailedException : Exception
{
    public CheckFailedException(string message) : base(message) { }
}

internal sealed class CheckSkippedException : Exception
{
    public CheckSkippedException(string message) : base(message) { }
}

internal static class Check
{
    public static void True(bool condition, string message)
    {
        if (!condition)
            throw new CheckFailedException(message);
    }

    public static void Equal<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new CheckFailedException($"{message}: expected {Format(expected)}, got {Format(actual)}");
    }

    public static void Near(double expected, double actual, double tolerance, string message)
    {
        if (double.IsNaN(actual) || Math.Abs(expected - actual) > tolerance)
        {
            throw new CheckFailedException(
                $"{message}: expected {expected.ToString("R", CultureInfo.InvariantCulture)}, " +
                $"got {actual.ToString("R", CultureInfo.InvariantCulture)} (tolerance {tolerance.ToString("R", CultureInfo.InvariantCulture)})");
        }
    }

    public static TException Throws<TException>(Action action, string? messagePart, string message)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException ex)
        {
            if (messagePart != null && !ex.Message.Contains(messagePart, StringComparison.Ordinal))
            {
                throw new CheckFailedException(
                    $"{message}: expected message containing \"{messagePart}\", got \"{ex.Message}\"");
            }
            return ex;
        }
        catch (Exception ex)
        {
            throw new CheckFailedException(
                $"{message}: expected {typeof(TException).Name}, got {ex.GetType().Name}: {ex.Message}");
        }

        throw new CheckFailedException($"{message}: expected {typeof(TException).Name}, but no exception was thrown");
    }

    [DoesNotReturn]
    public static void Skip(string reason) => throw new CheckSkippedException(reason);

    private static string Format<T>(T value) => value switch
    {
        null => "null",
        string s => $"\"{s}\"",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture) ?? "",
        _ => value.ToString() ?? ""
    };
}

internal sealed class CheckRunner
{
    private readonly record struct Entry(string Name, Action Body, bool Slow);

    private readonly List<Entry> _entries = new();

    public void Add(string name, Action body, bool slow = false) =>
        _entries.Add(new Entry(name, body, slow));

    public int Run(bool fast)
    {
        int passed = 0;
        int failed = 0;
        int skipped = 0;
        var total = Stopwatch.StartNew();

        foreach (Entry entry in _entries)
        {
            if (fast && entry.Slow)
            {
                skipped++;
                Console.WriteLine($"[SKIP] {entry.Name} (--fast)");
                continue;
            }

            var sw = Stopwatch.StartNew();
            try
            {
                entry.Body();
                sw.Stop();
                passed++;
                Console.WriteLine($"[PASS] {entry.Name} ({sw.ElapsedMilliseconds} ms)");
            }
            catch (CheckSkippedException ex)
            {
                // Пропуск обязательной проверки — провал (GAP-002): отсутствие
                // медиа/примеров не должно превращать полный прогон в «успех».
                // Разрешены только пропуски slow-проверок по флагу --fast.
                sw.Stop();
                failed++;
                Console.WriteLine($"[FAIL] {entry.Name}: skipped: {ex.Message} ({sw.ElapsedMilliseconds} ms)");
            }
            catch (CheckFailedException ex)
            {
                sw.Stop();
                failed++;
                Console.WriteLine($"[FAIL] {entry.Name}: {ex.Message} ({sw.ElapsedMilliseconds} ms)");
            }
            catch (Exception ex)
            {
                sw.Stop();
                failed++;
                Console.WriteLine($"[FAIL] {entry.Name}: unexpected {ex.GetType().Name}: {ex.Message} ({sw.ElapsedMilliseconds} ms)");
                string stack = (ex.StackTrace ?? "").Replace("\r", "").Replace("\n", "\n    ");
                if (stack.Length > 0)
                    Console.WriteLine("    " + stack);
            }
        }

        total.Stop();
        string seconds = total.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture);
        Console.WriteLine($"Result: {passed} passed, {failed} failed, {skipped} skipped; total {seconds} s");
        return failed;
    }
}
