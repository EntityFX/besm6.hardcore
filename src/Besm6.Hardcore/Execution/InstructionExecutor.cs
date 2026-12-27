using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Cpu;

namespace Besm6.Hardcore.Execution;

/// <summary>
/// Единый конвейер fetch/decode/dispatch/finalize для одного полуслова БЭСМ-6.
/// </summary>
internal sealed partial class InstructionExecutor
{
    private readonly ProcessorState _state;
    private readonly IMemory _memory;
    private readonly ISupervisorControl? _supervisor;
    private readonly MemoryInstructionExecutor _memoryInstructions;
    private readonly IndexInstructionExecutor _indexInstructions;
    private readonly ControlInstructionExecutor _controlInstructions;
    private readonly ExtracodeInstructionExecutor _extracodeInstructions;

    internal InstructionExecutor(ProcessorState state, IMemory memory, IAlu alu,
        ProcessorProfile profile = ProcessorProfile.Dubna, ISupervisorControl? supervisor = null)
    {
        _state = state;
        _memory = memory;
        _supervisor = profile == ProcessorProfile.Supervisor ? supervisor : null;
        _memoryInstructions = new MemoryInstructionExecutor(state, memory, alu, _supervisor);
        _indexInstructions = new IndexInstructionExecutor(state, _memoryInstructions);
        _controlInstructions = new ControlInstructionExecutor(state, _memoryInstructions);
        _extracodeInstructions = new ExtracodeInstructionExecutor(state);
    }

    /// <summary>Выполняет одну инструкцию; true означает команду STOP.</summary>
    internal bool Execute() => _supervisor is null ? ExecuteCore() : ExecuteSupervisor();

    private bool ExecuteCore()
    {
        _state.K = Constants.NormalizeAddress(_state.K);

        ulong rawWord = _memory.Fetch(_state.K);
        uint rawInstruction = InstructionCodec.SelectHalf(rawWord, _state.IsRightHalf);
        DecodedInstruction instruction = InstructionCodec.DecodeHalf(rawInstruction);
        _state.RawInstruction = rawInstruction;
        var frame = new ExecutionFrame
        {
            Instruction = instruction,
            Address = instruction.Address,
            EffectiveAddress = _state.EffectiveAddress,
            A = _state.A.Value,
            Y = _state.Y.Value,
        };

        AdvanceInstructionHalf();
        frame.Address = ModifiedInstructionAddress(frame.Address);

        InstructionOutcome outcome;
        try
        {
            outcome = _supervisor is null
                ? Dispatch(ref frame)
                : DispatchSupervisor(_supervisor, ref frame);
        }
        catch (ProcessorException exception) when (string.IsNullOrEmpty(exception.Message))
        {
            FinalizeInstruction(ref frame, updateRegistersAndModification: false);
            throw;
        }

        FinalizeInstruction(ref frame, updateRegistersAndModification: true);
        return outcome == InstructionOutcome.Stop;
    }

    private uint ModifiedInstructionAddress(uint address) => _state.CActive
        ? Constants.NormalizeAddress(address + _state.C)
        : address;

    private InstructionOutcome Dispatch(ref ExecutionFrame frame)
    {
        Opcode opcode = frame.Instruction.Opcode;
        return OpcodeFamilies.Of(opcode) switch
        {
            OpcodeFamily.Memory => _memoryInstructions.Execute(ref frame),
            OpcodeFamily.Index => _indexInstructions.Execute(ref frame),
            OpcodeFamily.Control => _controlInstructions.Execute(ref frame),
            OpcodeFamily.Extracode => _extracodeInstructions.Execute(ref frame),
            _ => throw new ProcessorException($"Unknown instruction {(uint)opcode}"),
        };
    }

    private void AdvanceInstructionHalf()
    {
        if (_state.IsRightHalf)
        {
            _state.K = Constants.NormalizeAddress(_state.K + 1);
            _state.IsRightHalf = false;
        }
        else
        {
            _state.IsRightHalf = true;
        }
    }

    private void FinalizeInstruction(ref ExecutionFrame frame, bool updateRegistersAndModification)
    {
        if (!updateRegistersAndModification)
            return;

        if (frame.UpdateModificationRegister)
        {
            if (frame.NextC != 0)
            {
                _state.C = frame.NextC;
                _state.CActive = true;
            }
            else
            {
                _state.CActive = false;
            }
        }

        if (!frame.RegistersInState)
        {
            _state.A = Word48.FromInt48(frame.A);
            _state.Y = Word48.FromInt48(frame.Y);
        }
    }
}
