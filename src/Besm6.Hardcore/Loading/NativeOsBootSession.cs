using System.Text;
using Besm6.Hardcore.Devices;
using Besm6.Hardcore.Machine;

namespace Besm6.Hardcore.Loading;

public enum NativeOsPhase
{
    Idle,
    PowerOn,
    ClearPageZero,
    Program9,
    Dispatcher,
    Operator,
    Planner,
    CardJob,
    Completed,
    Failed,
}

public sealed record NativeOsStep(string Name, bool Stopped, long Instructions, uint K, string? Error)
{
    public bool Success => Stopped && Error is null;
}

public sealed record NativeOsProgress(NativeOsPhase Phase, long Instructions, string State, string? Message = null);

/// <summary>Минимальные опции нативного сеанса OS Dubna (без DISPAK/лент).</summary>
public sealed class NativeOsOptions
{
    public const long DefaultCardJobTimeoutInstructions = 300_000_000;

    public bool Drum25 { get; init; } = true;
    public int PrinterUnits { get; init; } = 2;
    public ulong TimerPeriodTicks { get; init; } = 32_000;
    public ulong SerialPeriodTicks { get; init; } = 26_664;
    /// <summary>Бюджет инструкций фазы оператора: 0 — без ограничения, &gt;0 — лимит.</summary>
    public long InstructionBudget { get; init; } = NativeOsBootSession.DefaultInstructionBudget;
    public long ChunkInstructions { get; init; } = 10_000;
    public bool? RunCardJob { get; init; }
    public string? MediaDirectory { get; init; }
    public string? DeckText { get; init; }
    public string DeckName { get; init; } = "deck";
    public int DeckUnit { get; init; }
    public long ResponseTimeoutInstructions { get; init; } = 5_000_000;
    public long PlannerTimeoutInstructions { get; init; } = 500_000_000;
    public long CardJobTimeoutInstructions { get; init; } = DefaultCardJobTimeoutInstructions;
    public string DateLine { get; init; } = "040489D";
    public string PrinterReadyLine { get; init; } = "A1P";
    public string CardJobLine { get; init; } = "01В";
    public string OfflineLine { get; init; } = "T";
    /// <summary>Источник строк консольного ввода для программы задания (null — нет ввода).</summary>
    public Func<string?>? ReadInputLine { get; init; }
    /// <summary>Задержка на символ при подаче консольного ввода, в функциональных тиках.</summary>
    public ulong InputCharTicks { get; init; } = 1_000;
}

/// <summary>
/// Минимальная хореография нативного сеанса OS Dubna: холодная загрузка до
/// планировщика, диалог оператора и подача карточного .dub-дека.
/// Гость исполняется на supervisor CPU, экстракоды идут через гостевые
/// supervisor-векторы, устройства — через SupervisorIoController.
/// </summary>
public sealed class NativeOsBootSession
{
    public const long DefaultInstructionBudget = 300_000_000;
    private const string JobEndMarker = "\u0417A\u0414A\u0427\u0418";

    private readonly NativeOsOptions _options;
    private readonly SupervisorIoController _io;
    private readonly List<NativeOsStep> _steps = new();
    private readonly string? _deckText;
    private NativeOsPhase _phase = NativeOsPhase.Idle;
    private long _preparedInstructions;
    private long _operatorInstructions;
    private long _preparedBusy;
    private bool _prepared;
    private int _operatorState;
    private bool _plannerReached;
    private bool _cardJobStarted;
    private bool _cardJobCompleted;
    private bool _cardJobFailed;
    private string? _error;
    private long _jobStartInstruction;
    private long _jobEndInstruction;
    private int _jobPrinterStart;
    private int _jobPrinterEnd;
    private int _printerLinesSeen;
    private bool _printerJobEnded;
    private int _jobConsoleStart;

    private NativeOsBootSession(HardcoreMachine machine, NativeOsOptions options)
    {
        Machine = machine ?? throw new ArgumentNullException(nameof(machine));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        if (machine.Cpu.Profile != Architecture.ProcessorProfile.Supervisor ||
            machine.Memory is null || machine.NativeIo is null)
            throw new ArgumentException("Native OS session requires a native supervisor machine.", nameof(machine));
        _io = machine.NativeIo;
        _deckText = options.DeckText;
        Boot = new NativeDubnaBoot(machine, options.Drum25);
        string media = FindMediaDirectory(options.MediaDirectory)
            ?? throw new FileNotFoundException(
                "OS Dubna media directory not found (expected media/os-dubna with disk9.bin; set BESM6_OSDUBNA_IMAGES or --media-dir).");
        Boot.AttachDefaultOsDubnaMedia(media);
    }

    public static NativeOsBootSession Create(HardcoreMachine machine, NativeOsOptions? options = null) =>
        new(machine, options ?? new NativeOsOptions());

    public HardcoreMachine Machine { get; }
    public NativeDubnaBoot Boot { get; }
    public NativeOsPhase Phase => _phase;
    public bool PlannerReached => _plannerReached;
    public bool CardJobStarted => _cardJobStarted;
    public bool CardJobCompleted => _cardJobCompleted;
    public bool CardJobFailed => _cardJobFailed;
    public bool HasCardDeck => _deckText is not null;
    public bool RunCardJob => _options.RunCardJob ?? HasCardDeck;
    public long Instructions => _preparedInstructions + _operatorInstructions;
    public long JobStartInstruction => _jobStartInstruction;
    public long JobEndInstruction => _jobEndInstruction;
    public int JobPrinterLineStart => _jobPrinterStart;
    public int JobPrinterLineEnd => _jobPrinterEnd;
    public string? ErrorMessage => _error;
    public string DeckName => _options.DeckName;
    public string ConsoleText => Boot.ConsoleText;
    public string PrinterText => string.Join(Environment.NewLine, Boot.PrinterLines);
    public IReadOnlyList<string> PrinterLines => Boot.PrinterLines;
    public IReadOnlyList<NativeOsStep> Steps => _steps;
    public int CompletedDrumTransfers => _io.CompletedDrumTransfers;
    public int CompletedDiskTransfers => _io.CompletedTransfers;
    public ulong ModelNanoseconds => Machine.Timeline.Now.Nanoseconds;

    public static string? FindMediaDirectory(string? configured = null)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            string full = Path.GetFullPath(configured);
            if (File.Exists(Path.Combine(full, "disk9.bin"))) return full;
        }
        string? environment = Environment.GetEnvironmentVariable("BESM6_OSDUBNA_IMAGES");
        if (!string.IsNullOrWhiteSpace(environment))
        {
            string full = Path.GetFullPath(environment);
            if (File.Exists(Path.Combine(full, "disk9.bin"))) return full;
        }
        string[] starts = { AppContext.BaseDirectory, Environment.CurrentDirectory };
        foreach (string start in starts)
        {
            string? dir = Path.GetFullPath(start);
            for (int depth = 0; depth < 16 && dir is not null; depth++)
            {
                string candidate = Path.Combine(dir, "media", "os-dubna");
                if (File.Exists(Path.Combine(candidate, "disk9.bin"))) return candidate;
                dir = Path.GetDirectoryName(dir);
            }
        }
        return null;
    }

    /// <summary>
    /// Выполняет холодную загрузку до пульта оператора. Останавливается на первом
    /// провалившемся шаге (<see cref="NativeOsPhase.Failed"/>, причина в
    /// <see cref="ErrorMessage"/>), не патчит контрольную сумму диска и не запускает
    /// диспетчер. Повторный вызов после провала возвращает уже выполненные шаги.
    /// </summary>
    public IReadOnlyList<NativeOsStep> Prepare(Action<NativeOsProgress>? progress = null)
    {
        if (_prepared || _phase == NativeOsPhase.Failed) return _steps;
        _steps.Clear();
        _phase = NativeOsPhase.PowerOn;
        progress?.Invoke(new(_phase, 0, "power-on"));
        Boot.PowerOn();
        _steps.Add(new("power-on", true, 0, Machine.Cpu.K, null));

        _phase = NativeOsPhase.ClearPageZero;
        progress?.Invoke(new(_phase, 0, "clear-page-zero"));
        var clear = Boot.ClearPageZero();
        _preparedInstructions += clear.Instructions;
        _preparedBusy += clear.Instructions;
        var clearStep = new NativeOsStep("clear-page-zero", clear.ExitCode == RunExitCode.Stopped,
            clear.Instructions, clear.FinalK, clear.Error);
        _steps.Add(clearStep);
        if (!clearStep.Success) return FailPrepare(clearStep, clear.ExitCode);

        _phase = NativeOsPhase.Program9;
        progress?.Invoke(new(_phase, _preparedInstructions, "program-9"));
        var program9 = Boot.RunProgram9();
        _preparedInstructions += program9.Instructions;
        _preparedBusy += program9.Instructions;
        var program9Step = new NativeOsStep("program-9", program9.ExitCode == RunExitCode.Stopped,
            program9.Instructions, program9.FinalK, program9.Error);
        _steps.Add(program9Step);
        if (!program9Step.Success) return FailPrepare(program9Step, program9.ExitCode);

        _phase = NativeOsPhase.Dispatcher;
        progress?.Invoke(new(_phase, _preparedInstructions, "dispatcher"));
        Boot.LoadSwitchRegisters();
        Boot.PatchDiscChecksum();
        Boot.StartDispatcher();
        Boot.ConfigureConsole(_options.SerialPeriodTicks, _options.TimerPeriodTicks);
        _io.CompletionDelayTicks = 20;
        _io.CardColumnTicks = 5_000;
        if (_options.PrinterUnits > 0)
        {
            Boot.ConfigurePrinter(0);
            if (_options.PrinterUnits > 1) Boot.ConfigurePrinter(1);
            _io.PrinterPulseTicks = 1_400;
            _io.PrinterZeroTicks = 1_000;
            _io.PrinterSlowStartTicks = 100_000;
            _io.PrinterFastStartTicks = 1_000;
        }
        if (_deckText is not null) _io.AttachCardDeck(_options.DeckUnit, _deckText);
        _steps.Add(new("dispatcher", true, 0, Machine.Cpu.K, null));
        _prepared = true;
        _phase = NativeOsPhase.Operator;
        progress?.Invoke(new(_phase, _preparedInstructions, "operator"));
        return _steps;
    }

    private IReadOnlyList<NativeOsStep> FailPrepare(NativeOsStep step, RunExitCode exitCode)
    {
        _io.CancelPendingOperations();
        _phase = NativeOsPhase.Failed;
        _error ??= step.Error ??
            $"{step.Name} did not stop (exit={exitCode}, K=0x{step.K:X})";
        return _steps;
    }

    /// <summary>
    /// Выполняет фазу оператора, диалог с планировщиком и (при наличии дека) карточное задание.
    /// Контракт <paramref name="instructionBudget"/>: -1 (по умолчанию) — взять
    /// <see cref="NativeOsOptions.InstructionBudget"/>; 0 — без ограничения по числу инструкций
    /// (сессия завершается по своим событиям и таймаутам опций); &gt;0 — ровно указанный бюджет;
    /// прочие отрицательные значения — <see cref="ArgumentOutOfRangeException"/>.
    /// </summary>
    public LoadResult RunOperator(long instructionBudget = -1, Action<NativeOsProgress>? progress = null)
    {
        if (!_prepared) throw new InvalidOperationException("Prepare() must run before the operator phase.");
        if (_phase == NativeOsPhase.Failed)
            return new LoadResult(RunExitCode.Error, Instructions, Machine.Cpu.K, 0, _error ?? "Native OS session has failed.");
        long budget = instructionBudget switch
        {
            -1 => _options.InstructionBudget,
            >= 0 => instructionBudget,
            _ => throw new ArgumentOutOfRangeException(nameof(instructionBudget), instructionBudget,
                "Instruction budget must be -1 (use NativeOsOptions.InstructionBudget), 0 (unlimited) or positive."),
        };
        if (budget < 0)
            throw new ArgumentOutOfRangeException(nameof(NativeOsOptions.InstructionBudget), budget,
                "NativeOsOptions.InstructionBudget must be 0 (unlimited) or positive.");
        bool unlimited = budget == 0;
        long startTotal = _operatorInstructions;
        long total = startTotal;
        long sentAt = total;
        int idleChunks = 0;
        var last = new LoadResult(RunExitCode.LimitExceeded, 0, Machine.Cpu.K, 0, null);
        _phase = NativeOsPhase.Operator;

        while (unlimited || total - startTotal < budget)
        {
            long chunk = unlimited
                ? _options.ChunkInstructions
                : Math.Min(_options.ChunkInstructions, budget - (total - startTotal));
            var chunkResult = RunChunk(chunk);
            total += chunkResult.Executed;
            _operatorInstructions = total;
            last = new LoadResult(chunkResult.ExitCode, total, chunkResult.K, 0, chunkResult.Error);
            idleChunks = chunkResult.Executed == 0 ? idleChunks + 1 : 0;
            if (chunkResult.Error is not null)
            {
                _error = chunkResult.Error;
                _phase = NativeOsPhase.Failed;
                break;
            }
            if (idleChunks >= 50)
            {
                _phase = NativeOsPhase.Completed;
                break;
            }
            if (_operatorState == 5 && chunkResult.ExitCode == RunExitCode.Stopped)
            {
                _phase = NativeOsPhase.Completed;
                break;
            }
            if (AdvanceOperator(total, ref sentAt, progress)) break;
            progress?.Invoke(new(_phase, Instructions, StateName()));
        }

        if (!unlimited && _phase is not (NativeOsPhase.Failed or NativeOsPhase.Completed or NativeOsPhase.Planner))
            _phase = total - startTotal >= budget ? NativeOsPhase.Completed : _phase;
        return last;
    }

    private (RunExitCode ExitCode, long Executed, uint K, string? Error) RunChunk(long chunk)
    {
        long before = Machine.InstructionsExecuted;
        long target = checked(before + Math.Max(1, chunk));
        var run = Machine.Run(target);
        return (run.ExitCode, run.Instructions - before, run.FinalK, run.Error);
    }

    private bool AdvanceOperator(long total, ref long sentAt, Action<NativeOsProgress>? progress)
    {
        string console = ConsoleText;
        if (_operatorState == 6)
        {
            _phase = _cardJobCompleted ? NativeOsPhase.Completed : NativeOsPhase.Planner;
            return true;
        }
        switch (_operatorState)
        {
            case 0 when console.Contains("W23", StringComparison.Ordinal):
                Boot.TypeConsoleLine("");
                sentAt = total;
                _operatorState = 1;
                progress?.Invoke(new(NativeOsPhase.Operator, _preparedInstructions + total, "catalog-done"));
                break;
            case 1 when console.Contains("!!!", StringComparison.Ordinal)
                        || total - sentAt > _options.ResponseTimeoutInstructions:
                Boot.TypeConsoleLine(_options.DateLine);
                sentAt = total;
                _operatorState = 2;
                break;
            case 2 when console.Contains("04/04/89", StringComparison.Ordinal)
                        || total - sentAt > _options.ResponseTimeoutInstructions:
                Boot.TypeConsoleLine(_options.OfflineLine);
                sentAt = total;
                _operatorState = 3;
                break;
            case 3 when console.Contains("ПЛАНИРОВЩИК", StringComparison.Ordinal):
                Boot.SetPlannerSwitches();
                _plannerReached = true;
                progress?.Invoke(new(NativeOsPhase.Planner, _preparedInstructions + total, "planner"));
                if (!RunCardJob || !TryStartNextCardJob(total, console, ref sentAt, progress))
                {
                    _operatorState = 6;
                    _phase = _cardJobCompleted ? NativeOsPhase.Completed : NativeOsPhase.Planner;
                    return true;
                }
                break;
            case 3 when total - sentAt > _options.PlannerTimeoutInstructions:
                _error = "planner prompt was not reached";
                _phase = NativeOsPhase.Failed;
                return true;
            case 4 when (ConsoleSegment(console).Contains("А1Р", StringComparison.Ordinal) &&
                         _io.IsConsoleInputIdle)
                        || total - sentAt > _options.ResponseTimeoutInstructions:
                Boot.TypeConsoleLine(_options.CardJobLine);
                sentAt = total;
                _operatorState = 5;
                _phase = NativeOsPhase.CardJob;
                progress?.Invoke(new(NativeOsPhase.CardJob, _preparedInstructions + total, "card-job"));
                break;
            case 5 when CardJobFinished(console):
                CompleteJob(_preparedInstructions + total);
                _operatorState = 6;
                _phase = NativeOsPhase.Completed;
                return true;
            case 5 when total - sentAt > _options.CardJobTimeoutInstructions:
                CompleteJob(_preparedInstructions + total, failed: true, "Card job timed out.");
                _operatorState = 6;
                return true;
            case 5:
                if (_io.IsConsoleInputIdle && _io.IsSerialIdle &&
                    _options.ReadInputLine?.Invoke() is { } inputLine)
                {
                    Boot.TypeConsoleLine(inputLine, 0, _options.InputCharTicks);
                    Boot.TypeLine(inputLine);
                }
                break;
        }
        return false;
    }

    private bool TryStartNextCardJob(long total, string console, ref long sentAt,
        Action<NativeOsProgress>? progress)
    {
        if (_cardJobStarted || _deckText is null) return false;
        _cardJobStarted = true;
        _printerJobEnded = false;
        _jobStartInstruction = _preparedInstructions + total;
        _jobPrinterStart = PrinterLines.Count;
        _jobPrinterEnd = _jobPrinterStart;
        _printerLinesSeen = _jobPrinterStart;
        _jobConsoleStart = console.Length;
        Boot.TypeConsoleLine(_options.PrinterReadyLine);
        sentAt = total;
        _operatorState = 4;
        _phase = NativeOsPhase.CardJob;
        progress?.Invoke(new(NativeOsPhase.CardJob, _jobStartInstruction, "card-job"));
        return true;
    }

    private void CompleteJob(long instruction, bool failed = false, string? error = null)
    {
        _jobEndInstruction = instruction;
        _jobPrinterEnd = PrinterLines.Count;
        if (failed)
        {
            _cardJobFailed = true;
            _error = error;
            _phase = NativeOsPhase.Failed;
        }
        else
        {
            _cardJobCompleted = true;
        }
    }

    private string ConsoleSegment(string console) =>
        console.Length > _jobConsoleStart ? console[_jobConsoleStart..] : "";

    private void UpdatePrinterJobEnded()
    {
        if (PrinterLines.Count == _printerLinesSeen) return;
        for (int i = _printerLinesSeen; i < PrinterLines.Count; i++)
            _printerJobEnded |= PrinterLines[i].Contains(JobEndMarker, StringComparison.Ordinal);
        _printerLinesSeen = PrinterLines.Count;
    }

    private bool CardJobFinished(string console)
    {
        UpdatePrinterJobEnded();
        return _printerJobEnded && ConsoleSegment(console).Contains("КШ01", StringComparison.Ordinal);
    }

    private string StateName() => _operatorState switch
    {
        0 => "catalog",
        1 => "banner",
        2 => "date",
        3 => "planner",
        4 => "printer-ready",
        5 => "card-job",
        _ => "operator",
    };
}
