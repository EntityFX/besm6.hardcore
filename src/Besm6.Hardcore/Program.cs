// Besm6.Hardcore — минимальная «Hardcore»-реализация эмулятора БЭСМ-6.
// Минимальный хост: загрузка .dub-задания и аппаратное исполнение
// с hosted-экстракодами. Подробности см. в SDD.md, раздел 12.

using Besm6.Hardcore.Loading;
using Besm6.Hardcore.Machine;

const long DefaultLimit = 50_000_000;

string? jobPath = null;
long limit = DefaultLimit;
bool guestClock = false;
for (int i = 0; i < args.Length; i++)
{
    string a = args[i];
    if (a == "--guest-clock")
    {
        guestClock = true;
    }
    else if (a == "--limit" && i + 1 < args.Length &&
        long.TryParse(args[++i], out long parsedLimit))
    {
        limit = parsedLimit;
    }
    else if (a.StartsWith("--limit=", StringComparison.Ordinal) &&
             long.TryParse(a.Substring("--limit=".Length), out parsedLimit))
    {
        limit = parsedLimit;
    }
    else if (jobPath == null)
    {
        jobPath = a;
    }
}

if (jobPath == null)
{
    Console.Error.WriteLine("Usage: Besm6.Hardcore <job.dub> [--limit N] [--guest-clock]");
    return 2;
}

try
{
    var machine = new HardcoreMachine();
    var loader = new DubnaLoader(machine) { InstructionLimit = limit, GuestClockEnabled = guestClock };
    var r = loader.RunJob(jobPath);

    if (r.Error != null)
        Console.Error.WriteLine(r.Error);

    return r.ExitCode == RunExitCode.Stopped ? 0 : 1;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
