using Besm6.Hardcore.Loading;
using Besm6.Hardcore.Machine;

namespace Besm6.Hardcore.Checks;

internal static class FunctionalChecks
{
    public static void Register(CheckRunner runner)
    {
        AddBasic(runner, "hello.dub", "HELLO");
        AddBasic(runner, "sum.dub", "SUM10");
        AddBasic(runner, "max.dub", "MAX7");
        AddBasic(runner, "raw.dub", "RAW");

        runner.Add("native OS --no-card: reaches planner without card job", () =>
        {
            JobRun run = JobRunner.RunNative(null, noCard: true);
            CheckStopped(run, "--no-card");
            NativeOsBootSession session = RequireSession(run, "--no-card");
            Check.True(session.PlannerReached, "--no-card must reach the planner prompt");
            Check.True(!session.CardJobCompleted, "--no-card must not run a card job");
            Check.Equal(NativeOsPhase.Planner, session.Phase, "--no-card phase");
        });

        AddNative(runner, Path.Combine("decks", "hello.dub"), "HELLO FROM OS DUBNA");
        AddNative(runner, "fortran.dub", "HELLO, WORLD!", slow: true);
        AddNative(runner, "algol.dub", "HELLO, WORLD!", slow: true);
        AddNative(runner, "assem.dub", "HELLO, WORLD!", slow: true);

        runner.Add("dhrystone-os.dub: native card job and guest DMIPS", () =>
        {
            JobRun run = JobRunner.RunNative(RequireExample("dhrystone-os.dub"));
            CheckStopped(run, "dhrystone-os.dub");
            NativeOsBootSession session = RequireSession(run, "dhrystone-os.dub");
            Check.True(session.CardJobCompleted, "dhrystone-os.dub card job must complete");
            Check.True(run.Output.Contains("ALL 18 CONTROL VALUES MATCH", StringComparison.Ordinal),
                "dhrystone-os.dub must report ALL 18 CONTROL VALUES MATCH");
            Check.True(run.Output.Contains("DHRYSTONE GUEST CPU SECONDS:       1.5000", StringComparison.Ordinal),
                "dhrystone-os.dub must report guest CPU seconds 1.5000");
            Check.True(run.Output.Contains("DHRYSTONE GUEST DMIPS:     1.897173", StringComparison.Ordinal),
                "dhrystone-os.dub must report guest DMIPS 1.897173");
        }, slow: true);
    }

    private static void AddBasic(CheckRunner runner, string fileName, string expectedOutput)
    {
        runner.Add($"native OS examples/{fileName}: output contains {expectedOutput}", () =>
        {
            string? examplesDir = Repository.FindExamplesDir();
            if (examplesDir == null)
                Check.Skip($"examples/{fileName} not found upward from {AppContext.BaseDirectory} (need examples/hello,sum,max,raw.dub)");

            JobRun run = JobRunner.RunNative(Path.Combine(examplesDir, fileName));
            CheckStopped(run, fileName);
            NativeOsBootSession session = RequireSession(run, fileName);
            Check.True(session.CardJobCompleted, $"{fileName} card job must complete");
            Check.True(run.Output.Contains(expectedOutput, StringComparison.Ordinal),
                $"{fileName} output must contain '{expectedOutput}'");
        });
    }

    private static void AddNative(CheckRunner runner, string relativePath, string expectedOutput, bool slow = false)
    {
        runner.Add($"native OS examples/{relativePath}: Stopped and contains {expectedOutput}", () =>
        {
            JobRun run = JobRunner.RunNative(RequireExample(relativePath));
            CheckStopped(run, relativePath);
            NativeOsBootSession session = RequireSession(run, relativePath);
            Check.True(session.CardJobCompleted, $"{relativePath} card job must complete");
            Check.True(run.Output.Contains(expectedOutput, StringComparison.Ordinal),
                $"{relativePath} output must contain '{expectedOutput}'");
        }, slow);
    }

    private static string RequireExample(string relativePath)
    {
        string? examplesDir = Repository.FindExamplesDir();
        if (examplesDir == null)
            Check.Skip($"examples/{relativePath} not found upward from {AppContext.BaseDirectory}");
        string path = Path.Combine(examplesDir, relativePath);
        if (!File.Exists(path))
            Check.Skip($"examples/{relativePath} not found under {examplesDir}");
        return path;
    }

    private static NativeOsBootSession RequireSession(JobRun run, string name) =>
        run.Session ?? throw new CheckFailedException($"{name}: native session is missing");

    private static void CheckStopped(JobRun run, string name)
    {
        Check.Equal(RunExitCode.Stopped, run.Result.ExitCode,
            $"{name} exit code" + (run.Result.Error == null ? "" : $" (error: {run.Result.Error})"));
        Check.True(run.Result.Error == null, $"{name} failed with error: {run.Result.Error}");
        Check.True(run.Result.Instructions > 0, $"{name} must execute at least one instruction");
    }
}
