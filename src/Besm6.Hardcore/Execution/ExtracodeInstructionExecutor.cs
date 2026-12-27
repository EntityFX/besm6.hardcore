using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Cpu;

namespace Besm6.Hardcore.Execution;

/// <summary>
/// Экстракод вне supervisor-режима: ведёт себя как незакрытая операция
/// (в supervisor-профиле экстракод всегда уходит через гостевой вектор).
/// </summary>
internal sealed class ExtracodeInstructionExecutor
{
    private readonly ProcessorState _state;

    internal ExtracodeInstructionExecutor(ProcessorState state)
    {
        _state = state;
    }

    internal InstructionOutcome Execute(ref ExecutionFrame frame)
    {
        int reg = frame.Instruction.Register;
        uint effectiveAddress = Constants.NormalizeAddress(frame.Address + _state.M[reg]);
        frame.SetEffectiveAddress(_state, effectiveAddress);
        _state.M[Constants.ExchangeReg] = effectiveAddress;

        // Инструкция уже продвинута до диспетчеризации, поэтому флаг
        // инвертирован: это признак того, что экстракод был в правом полуслове.
        bool wasRightHalf = !_state.IsRightHalf;
        if (_state.IsRightHalf)
        {
            _state.K = Constants.NormalizeAddress(_state.K + 1);
            _state.IsRightHalf = false;
        }

        throw new ProcessorException(
            $"Extracode {(int)frame.Instruction.Opcode} not implemented (profile is not Supervisor, rightHalf={wasRightHalf})");
    }

    internal static bool CanExecute(Opcode opcode)
    {
        uint value = (uint)opcode;
        return value is >= 0x28 and <= 0x3F or 0x80 or 0x88;
    }
}
