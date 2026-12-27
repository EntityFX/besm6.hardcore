namespace Besm6.Hardcore.Machine;

public enum RunExitCode
{
    Stopped,
    LimitExceeded,
    Error,
}

public sealed record RunResult(
    RunExitCode ExitCode,
    long Instructions,
    uint FinalK,
    string? Error = null);
