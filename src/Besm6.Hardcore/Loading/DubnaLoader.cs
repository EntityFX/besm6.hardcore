using System.Text.RegularExpressions;
using Besm6.Hardcore.Machine;

namespace Besm6.Hardcore.Loading;

/// <summary>
/// Загрузчик `.dub`-деков: подаёт текстовый дек как карточное задание
/// нативной OS Dubna (supervisor CPU, гостевые векторы, устройства).
/// </summary>
public sealed class DubnaLoader
{
    private readonly HardcoreMachine _machine;

    public DubnaLoader(HardcoreMachine machine)
    {
        _machine = machine ?? throw new ArgumentNullException(nameof(machine));
    }

    /// <summary>Последний нативный сеанс OS Dubna (для вывода устройств/диагностики).</summary>
    public NativeOsBootSession? NativeSession { get; private set; }

    private static readonly Regex HostOnlyCard = new(
        @"^\s*\*\s*(call|disc|file|tape|library|trans-main|end\s+record|record|overlay|from|time|express|libra|table|liblist|take|copy)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Карты старого hosted-загрузчика (монтаж лент/файлов, overlay, вызов библиотек) не являются
    /// командами карточной ОС и приводят к её ожиданию; при подаче дека в OS Dubna они отбрасываются.
    /// </summary>
    internal static string FilterHostOnlyCards(string deckText)
    {
        string normalized = deckText.Replace("\r\n", "\n").Replace('\r', '\n');
        var kept = normalized.Split('\n').Where(line => !HostOnlyCard.IsMatch(line));
        return string.Join("\n", kept);
    }

    /// <summary>
    /// Загрузить ОС Dubna на supervisor CPU и подать текстовый .dub-дек как
    /// карточное задание (либо только дойти до планировщика при noCard).
    /// </summary>
    public LoadResult RunNativeOs(string? deckPath, bool noCard = false, long instructionLimit = 0,
        string? mediaDirectory = null, Action<NativeOsProgress>? progress = null,
        Func<string?>? readInputLine = null, ulong inputCharTicks = 1_000)
    {
        if (_machine.NativeIo is null)
            throw new InvalidOperationException("Native OS path requires a supervisor HardcoreMachine.");
        string? deckText = null;
        string name = "deck";
        if (!noCard && deckPath is not null)
        {
            deckText = FilterHostOnlyCards(File.ReadAllText(deckPath));
            name = Path.GetFileName(deckPath);
        }
        long budget = instructionLimit > 0 ? instructionLimit : NativeOsBootSession.DefaultInstructionBudget;
        var options = new NativeOsOptions
        {
            DeckText = deckText,
            DeckName = name,
            RunCardJob = noCard || deckText is null ? false : true,
            InstructionBudget = budget,
            CardJobTimeoutInstructions = budget,
            MediaDirectory = mediaDirectory,
            ReadInputLine = readInputLine,
            InputCharTicks = inputCharTicks,
        };
        var session = NativeOsBootSession.Create(_machine, options);
        NativeSession = session;
        session.Prepare(progress);
        if (session.Phase == NativeOsPhase.Failed)
            return new LoadResult(RunExitCode.Error, session.Instructions, _machine.Cpu.K, 0,
                session.ErrorMessage ?? "Native OS boot failed.");
        session.RunOperator(budget, progress);
        RunExitCode exit = RunExitCode.Stopped;
        string? error = session.ErrorMessage;
        if (error is not null || session.Phase == NativeOsPhase.Failed)
        {
            exit = RunExitCode.Error;
            error ??= "Native OS session failed.";
        }
        else if (!session.PlannerReached)
        {
            exit = RunExitCode.LimitExceeded;
            error = "planner prompt was not reached";
        }
        else if (session.RunCardJob && !session.CardJobCompleted)
        {
            exit = RunExitCode.Error;
            error = "Card job did not complete.";
        }
        return new LoadResult(exit, session.Instructions, _machine.Cpu.K, 0, error);
    }
}
