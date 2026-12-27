namespace Besm6.Hardcore.Architecture;

/// <summary>
/// Супервизорная память: приписка страниц (RP), защита операндов (RZ),
/// контрольные разряды и управляющие флаги CPU.
/// </summary>
public interface ISupervisorMemory : IMemory
{
    bool Supervisor { get; set; }
    bool AssignmentBlocked { get; set; }
    bool ProtectionBlocked { get; set; }
    bool InvertLeftStoreControl { get; set; }
    bool InvertRightStoreControl { get; set; }
    uint OperandProtectionMask { get; }

    void ApplyControlStatus(ControlUnitStatus status);
    MemoryWord50 ReadOperandBufferRegister(int register);
    void WriteOperandBufferRegister(int register, Word48 value);
    void ValidateImportAssignmentGroup(uint group, Word48 accumulator);
    void ImportAssignmentGroup(uint group, Word48 accumulator);
    void ImportProtectionGroup(uint group, Word48 accumulator);
    void GuestAssignmentChanging();
}

/// <summary>
/// Расширенная (mapped/fault-aware) супервизорная память: выборка команды с
/// проверкой контрольных разрядов нужного полуслова и явные операндные пути.
/// </summary>
public interface IMappedSupervisorMemory : ISupervisorMemory
{
    bool InstructionRightHalf { get; set; }
    void ResetAssignmentAndProtection();
    Word48 FetchInstruction(uint address, bool rightHalf);
    Word48 ReadOperand(uint address);
    void WriteOperand(uint address, Word48 word);
}
