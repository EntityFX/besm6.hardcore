using System.Text;
using Besm6.Hardcore.Loading;
using Besm6.Hardcore.Machine;

namespace Besm6.Hardcore.Checks;

internal static class Repository
{
    public const long DefaultInstructionLimit = NativeOsBootSession.DefaultInstructionBudget;

    /// <summary>Каталог examples/ с базовыми hello/sum/max/raw (ищется вверх от каталога сборки и CWD).</summary>
    public static string? FindExamplesDir()
    {
        string? root = FindUpward(dir =>
        {
            string examples = Path.Combine(dir, "examples");
            return File.Exists(Path.Combine(examples, "hello.dub")) &&
                   File.Exists(Path.Combine(examples, "sum.dub")) &&
                   File.Exists(Path.Combine(examples, "max.dub")) &&
                   File.Exists(Path.Combine(examples, "raw.dub"));
        });
        return root == null ? null : Path.Combine(root, "examples");
    }

    /// <summary>Каталог media/os-dubna с каноническими образами OS Dubna.</summary>
    public static string? FindMediaDir() => NativeOsBootSession.FindMediaDirectory();

    private static string? FindUpward(Func<string, bool> predicate)
    {
        string[] starts = { AppContext.BaseDirectory, Environment.CurrentDirectory };
        foreach (string start in starts)
        {
            string? dir = Path.GetFullPath(start);
            for (int depth = 0; depth < 16 && dir != null; depth++)
            {
                if (predicate(dir))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }
        }
        return null;
    }
}

internal sealed record JobRun(LoadResult Result, string Output, NativeOsBootSession? Session);

internal static class JobRunner
{
    public static JobRun RunNative(string? deckPath, bool noCard = false,
        long limit = Repository.DefaultInstructionLimit, string? mediaDir = null)
    {
        string? media = mediaDir ?? Repository.FindMediaDir();
        if (media == null)
            Check.Skip("media/os-dubna (disk9.bin) not found; set BESM6_OSDUBNA_IMAGES");
        var output = new StringBuilder();
        var machine = HardcoreMachine.CreateNativeOs();
        var loader = new DubnaLoader(machine);
        LoadResult result = loader.RunNativeOs(deckPath, noCard, limit, media);
        NativeOsBootSession? session = loader.NativeSession;
        if (session != null)
            output.Append(session.ConsoleText).Append(session.PrinterText);
        return new JobRun(result, output.ToString(), session);
    }
}
