namespace Besm6.Hardcore.Architecture;

/// <summary>Минимальный контракт supervisor-состояния процессора.</summary>
public interface ISupervisorControl
{
    bool ArithmeticStopBlocked { get; }
    bool AcceptsExternalInterrupt { get; }
    ulong InternalInterrupts { get; }
    ISupervisorIo? Io { get; set; }
    bool IsSupervisor { get; }
    SupervisorMode Mode { get; set; }
    bool PanelStopEnabled { get; set; }
    uint SavedFlags { get; }
    ControlUnitStatus Status { get; set; }

    void CompletedInstruction();
    void EnterExternal();
    void EnterExtracode(uint opcode, uint effectiveAddress, uint returnWord);
    void EnterInternal(ulong interruptFlags, uint returnWord, uint savedFlags);
    uint GetComparisonAddress(int register);
    uint ReadModifier(int register);
    Word48 ReadRegister(uint address);
    void ResetCpu();
    void ReturnFromInterrupt(uint instructionRegister);
    SupervisorSnapshot Snapshot();
    void WriteModifier(int register, uint value);
    void WriteRegister(uint address, Word48 value);
    void AcceptInternalInterrupt(ulong signal, uint returnWord, uint savedFlags);
    void LatchInternalCause(ulong interruptFlags);
}
