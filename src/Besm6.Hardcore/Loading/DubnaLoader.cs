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

    /// <summary>
    /// Загрузить ОС Dubna на supervisor CPU и подать текстовый .dub-дек как
    /// карточное задание (либо только дойти до планировщика при noCard).
    /// </summary>
    public LoadResult RunNativeOs(string? deckPath, bool noCard = false, long instructionLimit = 0,
        string? mediaDirectory = null, Action<NativeOsProgress>? progress = null)
    {
        if (_machine.NativeIo is null)
            throw new InvalidOperationException("Native OS path requires a supervisor HardcoreMachine.");
        string? deckText = null;
        string name = "deck";
        if (!noCard && deckPath is not null)
        {
            deckText = File.ReadAllText(deckPath);
            name = Path.GetFileName(deckPath);
        }
        long budget = instructionLimit > 0 ? instructionLimit : NativeOsBootSession.DefaultInstructionBudget;
        var options = new NativeOsOptions
        {
            DeckText = deckText,
            DeckName = name,
            RunCardJob = noCard || deckText is null ? false : true,
            InstructionBudget = budget,
            MediaDirectory = mediaDirectory,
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
