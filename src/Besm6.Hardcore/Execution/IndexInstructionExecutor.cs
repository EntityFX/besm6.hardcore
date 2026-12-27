using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Cpu;

namespace Besm6.Hardcore.Execution;

/// <summary>
/// Исполняет индексные команды 040–047.
/// </summary>
internal sealed class IndexInstructionExecutor
{
    private readonly ProcessorState _state;
    private readonly MemoryInstructionExecutor _data;

    internal IndexInstructionExecutor(ProcessorState state, MemoryInstructionExecutor data)
    {
        _state = state;
        _data = data;
    }

    internal InstructionOutcome Execute(ref ExecutionFrame frame)
    {
        int reg = frame.Instruction.Register;
        uint[] m = _state.M;

        switch (frame.Instruction.Opcode)
        {
            case Opcode.Ati:
                frame.RegistersInState = true;
                frame.SetEffectiveAddress(_state, Constants.NormalizeAddress(frame.Address + m[reg]));
                m[frame.EffectiveAddress & Constants.IndexMask] = Constants.NormalizeAddress((uint)frame.A);
                m[0] = 0;
                break;
            case Opcode.Sti:
                return _data.ExecuteSti(ref frame);
            case Opcode.Ita:
                frame.SetEffectiveAddress(_state, Constants.NormalizeAddress(frame.Address + m[reg]));
                frame.A = Constants.NormalizeAddress(m[frame.EffectiveAddress & Constants.IndexMask]);
                _state.SetLogical();
                break;
            case Opcode.Its:
                return _data.ExecuteIts(ref frame);
            case Opcode.Mtj:
                frame.RegistersInState = true;
                frame.SetEffectiveAddress(_state, frame.Address);
                m[frame.EffectiveAddress & Constants.IndexMask] = m[reg];
                m[0] = 0;
                break;
            case Opcode.JPlusM:
                frame.RegistersInState = true;
                frame.SetEffectiveAddress(_state, frame.Address);
                uint index = frame.EffectiveAddress & Constants.IndexMask;
                m[index] = Constants.NormalizeAddress(m[index] + m[reg]);
                m[0] = 0;
                break;
            case Opcode.Op46:
                throw new ProcessorException("Illegal instruction 046 соп");
            case Opcode.Op47:
                throw new ProcessorException("Illegal instruction 047");
            default:
                throw new InvalidOperationException(
                    $"Opcode {frame.Instruction.Opcode} is not an index instruction.");
        }

        return InstructionOutcome.Continue;
    }
}
