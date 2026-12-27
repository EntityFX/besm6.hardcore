namespace Besm6.Hardcore.Architecture;

/// <summary>Хост-наблюдение supervisor-состояния.</summary>
public sealed record SupervisorSnapshot(
    ControlUnitStatus Status,
    SupervisorMode Mode,
    ulong InternalInterrupts,
    uint[] SpecialRegisters,
    bool ArithmeticStopBlocked,
    bool PanelStopEnabled,
    bool InstructionWatchActive,
    bool OperandWatchActive,
    int InstructionWatchDelay);
