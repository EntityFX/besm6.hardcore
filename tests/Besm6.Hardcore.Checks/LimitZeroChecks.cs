using System.Diagnostics;
using Besm6.Hardcore.Loading;
using Besm6.Hardcore.Machine;

namespace Besm6.Hardcore.Checks;

/// <summary>
/// Регрессионные проверки DEF-003 (независимое ревью second-pass):
/// <c>--limit 0</c> означает «без лимита» насквозь до сессии и не подменяется
/// на 300 000 000 инструкций; при неограниченном бюджете таймауты остаются
/// ненулевыми (дефолтными), а отрицательный <c>--limit</c> отвергается.
/// </summary>
internal static class LimitZeroChecks
{
    public static void Register(CheckRunner runner)
    {
        runner.Add("DEF-003: ResolveInstructionBudget maps null/0/N and rejects negatives", () =>
        {
            Check.Equal(300_000_000L, NativeOsBootSession.DefaultInstructionBudget,
                "default instruction budget constant");
            Check.Equal(NativeOsBootSession.DefaultInstructionBudget,
                DubnaLoader.ResolveInstructionBudget(null), "null selects the default budget");
            Check.Equal(0L, DubnaLoader.ResolveInstructionBudget(0), "0 means unlimited");
            Check.Equal(123L, DubnaLoader.ResolveInstructionBudget(123), "positive limit is kept");
            Check.Throws<ArgumentOutOfRangeException>(
                () => DubnaLoader.ResolveInstructionBudget(-1), "non-negative",
                "negative limit must be rejected");
        });

        runner.Add("DEF-003: unlimited options keep card-job, planner and response timeouts positive", () =>
        {
            NativeOsOptions options = DubnaLoader.CreateNativeOsOptions(0);
            Check.Equal(0L, options.InstructionBudget, "unlimited session budget");
            Check.Equal(NativeOsOptions.DefaultCardJobTimeoutInstructions, options.CardJobTimeoutInstructions,
                "card job timeout stays the default (not 0)");
            Check.True(options.CardJobTimeoutInstructions > 0, "card job timeout must be positive");
            Check.True(options.PlannerTimeoutInstructions > 0, "planner timeout must be positive");
            Check.True(options.ResponseTimeoutInstructions > 0, "response timeout must be positive");

            var direct = new NativeOsOptions { InstructionBudget = 0 };
            Check.True(direct.CardJobTimeoutInstructions > 0,
                "options with InstructionBudget=0 keep the default card job timeout");
            Check.True(direct.PlannerTimeoutInstructions > 0,
                "options with InstructionBudget=0 keep the default planner timeout");
            Check.True(direct.ResponseTimeoutInstructions > 0,
                "options with InstructionBudget=0 keep the default response timeout");

            NativeOsOptions limited = DubnaLoader.CreateNativeOsOptions(123);
            Check.Equal(123L, limited.InstructionBudget, "explicit limit is kept");
            Check.Equal(123L, limited.CardJobTimeoutInstructions,
                "explicit limit still caps the card job as before");
            Check.Throws<ArgumentOutOfRangeException>(
                () => DubnaLoader.CreateNativeOsOptions(-1), "non-negative",
                "negative limit must be rejected when building options");
        });

        runner.Add("DEF-003: --limit 0 (unlimited) reaches planner and finishes by its own events", () =>
        {
            JobRun run = JobRunner.RunNative(null, noCard: true, limit: 0);
            Check.Equal(RunExitCode.Stopped, run.Result.ExitCode,
                "--limit 0 exit code" + (run.Result.Error == null ? "" : $" (error: {run.Result.Error})"));
            Check.True(run.Result.Error == null, $"--limit 0 failed with error: {run.Result.Error}");
            NativeOsBootSession session = run.Session ??
                throw new CheckFailedException("--limit 0: native session is missing");
            Check.True(session.PlannerReached, "--limit 0 must reach the planner prompt");
            Check.Equal(NativeOsPhase.Planner, session.Phase, "--limit 0 phase");
            Check.True(session.Instructions > 0, "--limit 0 must execute instructions");
            Check.True(session.Instructions < NativeOsBootSession.DefaultInstructionBudget,
                "--limit 0 must finish by its own events, not by the default budget");
        });

        runner.Add("DEF-003: --limit 1 still limits execution before the planner", () =>
        {
            JobRun run = JobRunner.RunNative(null, noCard: true, limit: 1);
            Check.Equal(RunExitCode.LimitExceeded, run.Result.ExitCode, "--limit 1 exit code");
            NativeOsBootSession session = run.Session ??
                throw new CheckFailedException("--limit 1: native session is missing");
            Check.True(!session.PlannerReached, "--limit 1 must not reach the planner");
            Check.True(session.Phase != NativeOsPhase.Planner, "--limit 1 phase must not be Planner");
        });

        runner.Add("DEF-003: CLI rejects negative --limit with usage and exit code 2", () =>
        {
            (int exitCode, string stdout, string stderr) = RunCli("--no-card", "--limit", "-1");
            Check.Equal(2, exitCode, "negative --limit exit code");
            Check.True(stderr.Contains("Usage:", StringComparison.Ordinal), "usage must be printed to stderr");
            Check.True(!stderr.Contains("Unhandled exception", StringComparison.Ordinal),
                "negative --limit must not crash with an unhandled exception");
            Check.Equal("", stdout, "negative --limit must not produce stdout");
        });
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
        string stdout = process.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        if (!process.WaitForExit(30_000))
        {
            process.Kill(entireProcessTree: true);
            throw new CheckFailedException("CLI process did not exit within 30 s");
        }
        return (process.ExitCode, stdout, stderr);
    }
}
