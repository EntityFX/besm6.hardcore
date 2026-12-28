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
        var kept = normalized.Split('\n');
        return string.Join("\n", kept);
    }

    /// <summary>
    /// Разрешает бюджет инструкций по значению <c>--limit</c>:
    /// <c>null</c> — <see cref="NativeOsBootSession.DefaultInstructionBudget"/>,
    /// <c>0</c> — без ограничения по числу инструкций, <c>&gt;0</c> — точный лимит;
    /// отрицательное значение — <see cref="ArgumentOutOfRangeException"/>.
    /// </summary>
    public static long ResolveInstructionBudget(long? limit)
    {
        if (limit is null) return NativeOsBootSession.DefaultInstructionBudget;
        if (limit.Value < 0)
            throw new ArgumentOutOfRangeException(nameof(limit), limit.Value,
                "Instruction limit must be non-negative (0 means unlimited).");
        return limit.Value;
    }

    /// <summary>
    /// Создаёт опции нативного сеанса OS Dubna. Бюджет инструкций <c>0</c> («без лимита»)
    /// не превращает таймауты в ноль: таймаут карточного задания остаётся
    /// <see cref="NativeOsOptions.DefaultCardJobTimeoutInstructions"/>, а таймауты ответа и
    /// планировщика — значениями по умолчанию из <see cref="NativeOsOptions"/>.
    /// </summary>
    public static NativeOsOptions CreateNativeOsOptions(long? instructionLimit, string? deckText = null,
        string deckName = "deck", bool? runCardJob = null, string? mediaDirectory = null,
        Func<string?>? readInputLine = null, ulong inputCharTicks = 1_000)
    {
        long budget = ResolveInstructionBudget(instructionLimit);
        return new NativeOsOptions
        {
            DeckText = deckText,
            DeckName = deckName,
            RunCardJob = runCardJob,
            InstructionBudget = budget,
            CardJobTimeoutInstructions = budget > 0 ? budget : NativeOsOptions.DefaultCardJobTimeoutInstructions,
            MediaDirectory = mediaDirectory,
            ReadInputLine = readInputLine,
            InputCharTicks = inputCharTicks,
        };
    }

    /// <summary>
    /// Загрузить ОС Dubna на supervisor CPU и подать текстовый .dub-дек как
    /// карточное задание (либо только дойти до планировщика при noCard).
    /// Контракт <paramref name="instructionLimit"/>: <c>null</c> — бюджет по умолчанию
    /// (<see cref="NativeOsBootSession.DefaultInstructionBudget"/>), <c>0</c> — без ограничения
    /// по числу инструкций, <c>&gt;0</c> — точный лимит; отрицательное значение —
    /// <see cref="ArgumentOutOfRangeException"/>.
    /// </summary>
    public LoadResult RunNativeOs(string? deckPath, bool noCard = false, long? instructionLimit = null,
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
        NativeOsOptions options = CreateNativeOsOptions(instructionLimit, deckText, name,
            noCard || deckText is null ? false : true, mediaDirectory, readInputLine, inputCharTicks);
        var session = NativeOsBootSession.Create(_machine, options);
        NativeSession = session;
        session.Prepare(progress);
        if (session.Phase == NativeOsPhase.Failed)
            return new LoadResult(RunExitCode.Error, session.Instructions, _machine.Cpu.K, 0,
                session.ErrorMessage ?? "Native OS boot failed.");
        session.RunOperator(options.InstructionBudget, progress);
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
