using System.Diagnostics;

namespace Besm6.Hardcore.Checks;

/// <summary>
/// Регрессионные проверки DEF-010 (независимое ревью second-pass):
/// отсутствующие входные файлы (позиционная колода и <c>--input</c>) дают
/// чистую ошибку в stderr и код возврата 1, а ошибки использования CLI
/// (опция без значения, нечисловой <c>--limit</c>, неизвестная опция) —
/// <c>Usage</c> в stderr и код возврата 2.
/// </summary>
internal static class CliErrorChecks
{
    public static void Register(CheckRunner runner)
    {
        runner.Add("DEF-010: missing deck exits 1 with a single stderr line and no stack trace", () =>
        {
            (int exitCode, string stdout, string stderr) = RunCli(MissingPath("missing.dub"));
            Check.Equal(1, exitCode, "missing deck exit code");
            AssertCleanError(stdout, stderr, "missing deck");
        });

        runner.Add("DEF-010: missing --input exits 1 without usage (with or without a deck)", () =>
        {
            foreach (string[] arguments in new[]
            {
                new[] { MissingPath("missing.dub"), "--input", MissingPath("missing.txt") },
                new[] { "--no-card", "--input", MissingPath("missing.txt") },
            })
            {
                (int exitCode, string stdout, string stderr) = RunCli(arguments);
                string label = string.Join(" ", arguments);
                Check.Equal(1, exitCode, $"missing --input exit code ({label})");
                AssertCleanError(stdout, stderr, $"missing --input ({label})");
                Check.True(!stderr.Contains("Usage:", StringComparison.Ordinal),
                    $"missing --input must not print usage ({label}): {stderr}");
            }
        });

        runner.Add("DEF-010: option without a value prints usage and exits 2", () =>
        {
            foreach (string option in new[] { "--limit", "--input", "--media-dir", "--printer-out" })
            {
                (int exitCode, string stdout, string stderr) = RunCli("--no-card", option);
                AssertUsageError(exitCode, stdout, stderr, $"missing value for {option}");
            }
        });

        runner.Add("DEF-010: malformed --limit and unknown options print usage and exits 2", () =>
        {
            foreach (string[] arguments in new[]
            {
                new[] { "--limit", "abc" },
                new[] { "--no-card", "--limit" },
                new[] { "--no-card", "--limit=abc" },
                new[] { "--no-card", "--limit=" },
                new[] { "--unknown" },
                new[] { MissingPath("missing.dub"), "--unknown" },
            })
            {
                (int exitCode, string stdout, string stderr) = RunCli(arguments);
                AssertUsageError(exitCode, stdout, stderr, string.Join(" ", arguments));
            }
        });

        runner.Add("DEF-010: valid --limit forms and OS aliases are parsed as options, not as decks", () =>
        {
            string deck = MissingPath("missing.dub");
            foreach (string[] arguments in new[]
            {
                new[] { deck, "--limit", "0" },
                new[] { deck, "--limit=0" },
                new[] { deck, "--limit", "100" },
                new[] { deck, "--os" },
                new[] { deck, "--native-os" },
            })
            {
                (int exitCode, string stdout, string stderr) = RunCli(arguments);
                string label = string.Join(" ", arguments);
                Check.Equal(1, exitCode, $"missing deck with valid options exit code ({label})");
                AssertCleanError(stdout, stderr, $"missing deck with valid options ({label})");
                Check.True(!stderr.Contains("Usage:", StringComparison.Ordinal),
                    $"valid options must not print usage ({label}): {stderr}");
            }
        });
    }

    private static string MissingPath(string fileName) =>
        Path.Combine(Path.GetTempPath(), $"besm6-def010-{Guid.NewGuid():N}-{fileName}");

    private static void AssertCleanError(string stdout, string stderr, string context)
    {
        Check.Equal("", stdout, $"{context} must not write to stdout");
        Check.True(!stderr.Contains("Unhandled exception", StringComparison.Ordinal),
            $"{context} must not crash with an unhandled exception: {stderr}");
        Check.True(!stderr.Contains("   at ", StringComparison.Ordinal),
            $"{context} must not print a stack trace: {stderr}");
        string normalized = stderr.Replace("\r\n", "\n").TrimEnd('\n');
        Check.True(normalized.Length > 0, $"{context} must print an error to stderr");
        Check.Equal(1, normalized.Split('\n').Length, $"{context} stderr must be a single line: {stderr}");
    }

    private static void AssertUsageError(int exitCode, string stdout, string stderr, string context)
    {
        Check.Equal(2, exitCode, $"{context} exit code");
        Check.True(stderr.Contains("Usage:", StringComparison.Ordinal),
            $"{context} must print usage to stderr: {stderr}");
        Check.True(!stderr.Contains("Unhandled exception", StringComparison.Ordinal),
            $"{context} must not crash with an unhandled exception: {stderr}");
        Check.Equal("", stdout, $"{context} must not write to stdout");
    }

    private static (int ExitCode, string Stdout, string Stderr) RunCli(params string[] args)
    {
        string dll = Path.Combine(AppContext.BaseDirectory, "Besm6.Hardcore.dll");
        Check.True(File.Exists(dll), $"Besm6.Hardcore.dll not found next to the checks assembly: {dll}");
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(dll);
        foreach (string arg in args)
            start.ArgumentList.Add(arg);
        using Process process = Process.Start(start) ??
            throw new CheckFailedException("failed to start dotnet for the CLI check");
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30_000))
        {
            process.Kill(entireProcessTree: true);
            throw new CheckFailedException("CLI process did not exit within 30 s");
        }
        return (process.ExitCode, stdoutTask.GetAwaiter().GetResult(), stderrTask.GetAwaiter().GetResult());
    }
}
