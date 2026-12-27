using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Cpu;

namespace Besm6.Hardcore.Execution;

/// <summary>
/// Локальное изменяемое состояние исполнения одного полуслова.
/// </summary>
internal struct ExecutionFrame
{
    public ExecutionFrame() { }

    internal required DecodedInstruction Instruction { get; init; }
    internal required uint Address { get; set; }
    internal required uint EffectiveAddress { get; set; }
    internal required ulong A { get; set; }
    internal required ulong Y { get; set; }
    internal uint NextC { get; set; }
    internal bool RegistersInState { get; set; }
    internal bool UpdateModificationRegister { get; set; } = true;

    internal void SetEffectiveAddress(ProcessorState state, uint value)
    {
        EffectiveAddress = value;
        state.EffectiveAddress = value;
    }
}
