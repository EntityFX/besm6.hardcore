using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Cpu;

namespace Besm6.Hardcore.Execution;

/// <summary>
/// Единый конвейер fetch/decode/dispatch/finalize для одного полуслова БЭСМ-6.
/// </summary>
internal sealed class InstructionExecutor
{
    private readonly ProcessorState _state;
    private readonly IMemory _memory;
    private readonly MemoryInstructionExecutor _memoryInstructions;
    private readonly IndexInstructionExecutor _indexInstructions;
    private readonly ControlInstructionExecutor _controlInstructions;
    private readonly ExtracodeInstructionExecutor _extracodeInstructions;

    internal InstructionExecutor(ProcessorState state, IMemory memory, IAlu alu)
    {
        _state = state;
        _memory = memory;
        _memoryInstructions = new MemoryInstructionExecutor(state, memory, alu);
        _indexInstructions = new IndexInstructionExecutor(state, _memoryInstructions);
        _controlInstructions = new ControlInstructionExecutor(state, _memoryInstructions);
        _extracodeInstructions = new ExtracodeInstructionExecutor(state);
    }

    internal Func<ExtracodeCall, bool>? ExtracodeDispatch
    {
        get => _extracodeInstructions.Dispatch;
        set => _extracodeInstructions.Dispatch = value;
    }

    /// <summary>Выполняет одну инструкцию; true означает команду STOP.</summary>
    internal bool Execute()
    {
        _state.StackCorrection = 0;
        _state.K = Constants.NormalizeAddress(_state.K);

        ulong rawWord = _memory.Fetch(_state.K);
        uint rawInstruction = _state.IsRightHalf
            ? (uint)rawWord
            : (uint)(rawWord >> 24);
        rawInstruction &= 0xFFFFFFu;
        _state.RawInstruction = rawInstruction;
        DecodedInstruction instruction = InstructionCodec.DecodeHalf(rawInstruction);
        if (!_state.IsRightHalf && _state.DebugFetchArmed &&
            _state.TryDebugFetch(_state.K, (uint)instruction.Opcode))
            return false;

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
            outcome = Dispatch(ref frame);
        }
        catch (DebugWatchAbortException)
        {
            return false;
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
        uint opcode = (uint)frame.Instruction.Opcode;
        if (opcode <= (uint)Opcode.Ntr)
            return _memoryInstructions.Execute(ref frame);
        if (opcode is >= (uint)Opcode.Ati and <= (uint)Opcode.Op47)
            return _indexInstructions.Execute(ref frame);
        if (opcode >= (uint)Opcode.Utc)
            return _controlInstructions.Execute(ref frame);
        if (ExtracodeInstructionExecutor.CanExecute(frame.Instruction.Opcode))
            return _extracodeInstructions.Execute(ref frame);
        throw new ProcessorException($"Unknown instruction {opcode}");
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
