using Besm6.Hardcore.Machine;

namespace Besm6.Hardcore.Loading;

/// <summary>
/// Результат загрузки и исполнения .dub-задания.
/// </summary>
public sealed record LoadResult(
    RunExitCode ExitCode,
    long Instructions,
    uint FinalK,
    int LoadedBase,
    string? Error = null);
