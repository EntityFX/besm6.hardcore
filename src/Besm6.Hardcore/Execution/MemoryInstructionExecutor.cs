using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Arithmetic;
using Besm6.Hardcore.Cpu;

namespace Besm6.Hardcore.Execution;

/// <summary>
/// Исполняет короткие команды памяти и АЛУ 000–037.
/// </summary>
internal sealed class MemoryInstructionExecutor
{
    private readonly ProcessorState _state;
    private readonly IMemory _memory;
    private readonly IAlu _alu;
    private readonly ISupervisorControl? _supervisor;

    internal MemoryInstructionExecutor(ProcessorState state, IMemory memory, IAlu alu,
        ISupervisorControl? supervisor = null)
    {
        _state = state;
        _memory = memory;
        _alu = alu;
        _supervisor = supervisor;
    }

    private bool SupervisorMode => _supervisor is { IsSupervisor: true };

    internal InstructionOutcome Execute(ref ExecutionFrame frame)
    {
        int reg = frame.Instruction.Register;
        uint addr = frame.Address;
        uint[] m = _state.M;

        switch (frame.Instruction.Opcode)
        {
            case Opcode.Xta:
                return ExecuteLoad(ref frame);
            case Opcode.Atx:
                return ExecuteStore(ref frame);
            case Opcode.APlusX:
                return ExecuteAdd(ref frame, false, false);
            case Opcode.AMulX:
                return ExecuteMultiply(ref frame);
            case Opcode.Ntr:
                frame.SetEffectiveAddress(_state, Constants.NormalizeAddress(addr + m[reg]));
                _state.R = frame.EffectiveAddress & Constants.RMask;
                frame.RegistersInState = true;
                return InstructionOutcome.Continue;
            case Opcode.Stx:
                return ExecuteStx(ref frame);
            case Opcode.Mod:
                throw new ProcessorException("Illegal instruction 002 рег/mod");
            case Opcode.Xts:
                return ExecuteXts(ref frame);
            case Opcode.AMinusX:
                return ExecuteAdd(ref frame, false, true);
            case Opcode.XMinusA:
                return ExecuteAdd(ref frame, true, false);
            case Opcode.Amx:
                return ExecuteAdd(ref frame, true, true);
            case Opcode.Aax:
                PrepareStack(addr, reg);
                frame.SetEffectiveAddress(_state, Constants.NormalizeAddress(addr + m[reg]));
                frame.A &= LoadWord(ref frame).Value;
                frame.Y = 0;
                _state.SetLogical();
                break;
            case Opcode.Aex:
                PrepareStack(addr, reg);
                frame.SetEffectiveAddress(_state, Constants.NormalizeAddress(addr + m[reg]));
                ulong previousA = frame.A;
                frame.A = previousA ^ LoadWord(ref frame).Value;
                frame.Y = previousA;
                _state.SetLogical();
                break;
            case Opcode.Arx:
                return ExecuteArx(ref frame);
            case Opcode.Avx:
                PrepareStack(addr, reg);
                frame.SetEffectiveAddress(_state, Constants.NormalizeAddress(addr + m[reg]));
                _alu.ChangeSign(((MemLoad(frame.EffectiveAddress) >> 40) & 1u) != 0);
                Finish(ref frame, additive: true);
                break;
            case Opcode.Aox:
                PrepareStack(addr, reg);
                frame.SetEffectiveAddress(_state, Constants.NormalizeAddress(addr + m[reg]));
                frame.A |= LoadWord(ref frame).Value;
                frame.Y = 0;
                _state.SetLogical();
                break;
            case Opcode.ADivX:
                PrepareStack(addr, reg);
                frame.SetEffectiveAddress(_state, Constants.NormalizeAddress(addr + m[reg]));
                _alu.Divide(LoadWord(ref frame));
                Finish(ref frame, additive: false);
                break;
            case Opcode.Apx:
                PrepareStack(addr, reg);
                frame.SetEffectiveAddress(_state, Constants.NormalizeAddress(addr + m[reg]));
                frame.A = ProcessorBitOperations.Pack(frame.A, LoadWord(ref frame).Value);
                frame.Y = 0;
                _state.SetLogical();
                break;
            case Opcode.Aux:
                PrepareStack(addr, reg);
                frame.SetEffectiveAddress(_state, Constants.NormalizeAddress(addr + m[reg]));
                frame.A = ProcessorBitOperations.Unpack(frame.A, LoadWord(ref frame).Value);
                frame.Y = 0;
                _state.SetLogical();
                break;
            case Opcode.Acx:
                return ExecuteAcx(ref frame);
            case Opcode.Anx:
                return ExecuteAnx(ref frame);
            case Opcode.EPlusX:
                ExecuteExponentFromMemory(ref frame, 1);
                break;
            case Opcode.EMinusX:
                ExecuteExponentFromMemory(ref frame, -1);
                break;
            case Opcode.Asx:
                return ExecuteAsx(ref frame);
            case Opcode.Xtr:
                return ExecuteXtr(ref frame);
            case Opcode.Rte:
                frame.SetEffectiveAddress(_state, Constants.NormalizeAddress(addr + m[reg]));
                frame.A = ((ulong)(_state.R & frame.EffectiveAddress & Constants.ExponentMask)) << 41;
                _state.SetLogical();
                break;
            case Opcode.Yta:
                frame.SetEffectiveAddress(_state, Constants.NormalizeAddress(addr + m[reg]));
                if (_state.IsLogical)
                {
                    frame.A = frame.Y;
                }
                else
                {
                    ulong savedY = frame.Y;
                    frame.A = (frame.A & ~(ulong)Constants.Bits41) |
                              (frame.Y & (ulong)Constants.Bits40);
                    _state.A = Word48.FromInt48(frame.A);
                    _alu.AddExponent((int)(frame.EffectiveAddress & Constants.ExponentMask) - 64);
                    frame.A = _state.A.Value;
                    frame.Y = savedY;
                }
                break;
            case Opcode.Ext:
                throw new ProcessorException("Illegal instruction 032 зпп");
            case Opcode.Op33:
                throw new ProcessorException("Illegal instruction 033 счп");
            case Opcode.EPlusN:
                ExecuteExponentImmediate(ref frame, subtract: false);
                break;
            case Opcode.EMinusN:
                ExecuteExponentImmediate(ref frame, subtract: true);
                break;
            case Opcode.Asn:
                frame.SetEffectiveAddress(_state, Constants.NormalizeAddress(addr + m[reg]));
                _alu.Shift((int)(frame.EffectiveAddress & Constants.ExponentMask) - 64);
                frame.RegistersInState = true;
                _state.SetLogical();
                break;
            default:
                throw new InvalidOperationException(
                    $"Opcode {frame.Instruction.Opcode} is not a memory instruction.");
        }

        return InstructionOutcome.Continue;
    }

    private void ExecuteExponentFromMemory(ref ExecutionFrame frame, int direction)
    {
        uint addr = frame.Address;
        int reg = frame.Instruction.Register;
        PrepareStack(addr, reg);
        frame.SetEffectiveAddress(_state, Constants.NormalizeAddress(addr + _state.M[reg]));
        int exponent = (int)(MemLoad(frame.EffectiveAddress) >> 41);
        _alu.AddExponent(direction > 0 ? exponent - 64 : 64 - exponent);
        Finish(ref frame, additive: false);
    }

    private void ExecuteExponentImmediate(ref ExecutionFrame frame, bool subtract)
    {
        frame.SetEffectiveAddress(_state,
            Constants.NormalizeAddress(frame.Address + _state.M[frame.Instruction.Register]));
        int exponent = (int)(frame.EffectiveAddress & Constants.ExponentMask);
        _alu.AddExponent(subtract ? 64 - exponent : exponent - 64);
        Finish(ref frame, additive: false);
    }

    private void Finish(ref ExecutionFrame frame, bool additive)
    {
        frame.RegistersInState = true;
        if (additive)
            _state.SetAdditive();
        else
            _state.SetMultiplicative();
    }

    private Word48 LoadWord(ref ExecutionFrame frame) =>
        Word48.FromInt48(MemLoad(frame.EffectiveAddress));

    private void PrepareStack(uint addr, int reg)
    {
        if (addr == 0 && reg == Constants.StackReg)
            _state.M[Constants.StackReg] =
                Constants.NormalizeAddress(_state.M[Constants.StackReg] - 1);
    }

    private uint BeginLoad(ref ExecutionFrame frame)
    {
        PrepareStack(frame.Address, frame.Instruction.Register);
        uint address = Constants.NormalizeAddress(frame.Address + _state.M[frame.Instruction.Register]);
        frame.SetEffectiveAddress(_state, address);
        return address;
    }

    private uint BeginStore(ref ExecutionFrame frame)
    {
        uint address = Constants.NormalizeAddress(frame.Address + _state.M[frame.Instruction.Register]);
        frame.SetEffectiveAddress(_state, address);
        return address;
    }

    private void FinishLoad(ref ExecutionFrame frame, ulong word)
    {
        frame.A = word;
        _state.SetLogical();
    }

    private void FinishStore(ref ExecutionFrame frame)
    {
        if (frame.Address == 0 && frame.Instruction.Register == Constants.StackReg)
            _state.M[Constants.StackReg] =
                Constants.NormalizeAddress(_state.M[Constants.StackReg] + 1);
    }

    private InstructionOutcome ExecuteLoad(ref ExecutionFrame frame)
    {
        FinishLoad(ref frame, MemLoad(BeginLoad(ref frame)));
        return InstructionOutcome.Continue;
    }

    private InstructionOutcome ExecuteStore(ref ExecutionFrame frame)
    {
        MemStore(BeginStore(ref frame), frame.A);
        FinishStore(ref frame);
        return InstructionOutcome.Continue;
    }

    private InstructionOutcome ExecuteStx(ref ExecutionFrame frame)
    {
        MemStore(BeginStore(ref frame), frame.A);
        FinishLoad(ref frame, MemLoad(PopDataStack()));
        return InstructionOutcome.Continue;
    }

    private InstructionOutcome ExecuteXts(ref ExecutionFrame frame)
    {
        MemStore(_state.M[Constants.StackReg], frame.A);
        FinishLoad(ref frame, MemLoad(BeginSecondXts(ref frame)));
        return InstructionOutcome.Continue;
    }

    private InstructionOutcome ExecuteArx(ref ExecutionFrame frame)
    {
        FinishCyclic(ref frame, MemLoad(BeginLoad(ref frame)), count: false);
        return InstructionOutcome.Continue;
    }

    private InstructionOutcome ExecuteAcx(ref ExecutionFrame frame)
    {
        FinishCyclic(ref frame, MemLoad(BeginLoad(ref frame)), count: true);
        return InstructionOutcome.Continue;
    }

    private InstructionOutcome ExecuteAnx(ref ExecutionFrame frame)
    {
        // ТО БЭСМ-6, ч. IX, §§6.17, 6.19: после отказа защиты операнда
        // допустим повтор с исходными A/Y. Операнд читается до сдвига и
        // выборки бита, чтобы отказ не менял A/Y (DEF-006).
        ulong word = MemLoad(BeginLoad(ref frame));
        if (frame.A != 0)
        {
            int bit = ProcessorBitOperations.Besm6HighestBit(frame.A);
            _alu.Shift(48 - bit);
            frame.Y = _state.Y.Value;
            frame.A = (ulong)bit;
        }
        else
        {
            frame.Y = 0;
        }
        FinishAnx(ref frame, word);
        return InstructionOutcome.Continue;
    }

    private InstructionOutcome ExecuteAsx(ref ExecutionFrame frame)
    {
        FinishShift(ref frame, MemLoad(BeginLoad(ref frame)));
        return InstructionOutcome.Continue;
    }

    private InstructionOutcome ExecuteXtr(ref ExecutionFrame frame)
    {
        FinishMode(MemLoad(BeginLoad(ref frame)));
        return InstructionOutcome.Continue;
    }

    internal InstructionOutcome ExecuteSti(ref ExecutionFrame frame)
    {
        FinishSti(ref frame, MemLoad(BeginSti(ref frame)));
        return InstructionOutcome.Continue;
    }

    internal InstructionOutcome ExecuteIts(ref ExecutionFrame frame)
    {
        MemStore(BeginIts(ref frame), frame.A);
        FinishIts(ref frame);
        return InstructionOutcome.Continue;
    }

    internal InstructionOutcome ExecuteWtc(ref ExecutionFrame frame)
    {
        FinishWtc(ref frame, MemLoad(BeginWtc(ref frame)));
        return InstructionOutcome.Continue;
    }

    private uint PopDataStack()
    {
        _state.M[Constants.StackReg] =
            Constants.NormalizeAddress(_state.M[Constants.StackReg] - 1);
        return _state.M[Constants.StackReg];
    }

    private uint BeginSecondXts(ref ExecutionFrame frame)
    {
        _state.M[Constants.StackReg] =
            Constants.NormalizeAddress(_state.M[Constants.StackReg] + 1);
        return BeginStore(ref frame);
    }

    private void FinishCyclic(ref ExecutionFrame frame, ulong word, bool count)
    {
        frame.A = CyclicAdd(
            count ? (ulong)ProcessorBitOperations.Besm6CountOnes(frame.A) : frame.A,
            word);
        frame.Y = 0;
        if (count)
            _state.SetLogical();
        else
            _state.SetMultiplicative();
    }

    private void FinishAnx(ref ExecutionFrame frame, ulong word)
    {
        frame.A = CyclicAdd(frame.A, word);
        _state.SetLogical();
    }

    private void FinishShift(ref ExecutionFrame frame, ulong word)
    {
        _alu.Shift((int)(word >> 41) - 64);
        frame.RegistersInState = true;
        _state.SetLogical();
    }

    private void FinishMode(ulong word) => _state.R = (uint)((word >> 41) & Constants.RMask);

    private uint BeginSti(ref ExecutionFrame frame)
    {
        bool supervisor = SupervisorMode;
        uint target = BeginStore(ref frame) & (supervisor ? 31u : Constants.IndexMask);
        if (supervisor)
            frame.SetEffectiveAddress(_state, target);
        return target != Constants.StackReg ? PopDataStack() : Constants.NormalizeAddress((uint)frame.A);
    }

    private void FinishSti(ref ExecutionFrame frame, ulong word)
    {
        uint address = Constants.NormalizeAddress((uint)frame.A);
        frame.A = word;
        _state.SetLogical();
        if (SupervisorMode)
        {
            _supervisor!.WriteModifier((int)frame.EffectiveAddress, address);
        }
        else
        {
            _state.M[frame.EffectiveAddress & Constants.IndexMask] = address;
            _state.M[0] = 0;
        }
    }

    private uint BeginIts(ref ExecutionFrame frame)
    {
        if (SupervisorMode)
            frame.SetEffectiveAddress(_state,
                (frame.Address + _state.M[frame.Instruction.Register]) & 31);
        return _state.M[Constants.StackReg];
    }

    private void FinishIts(ref ExecutionFrame frame)
    {
        _state.M[Constants.StackReg] =
            Constants.NormalizeAddress(_state.M[Constants.StackReg] + 1);
        if (SupervisorMode)
        {
            frame.A = _supervisor!.ReadModifier((int)frame.EffectiveAddress);
        }
        else
        {
            BeginStore(ref frame);
            frame.A = Constants.NormalizeAddress(_state.M[frame.EffectiveAddress & Constants.IndexMask]);
            _state.M[0] = 0;
        }
        _state.SetLogical();
    }

    private uint BeginWtc(ref ExecutionFrame frame)
    {
        frame.RegistersInState = false;
        return BeginLoad(ref frame);
    }

    private void FinishWtc(ref ExecutionFrame frame, ulong word) => frame.NextC = Constants.NormalizeAddress((uint)word);

    private InstructionOutcome ExecuteAdd(ref ExecutionFrame frame,
        bool negateAccumulator, bool negateOperand)
    {
        PrepareStack(frame.Address, frame.Instruction.Register);
        frame.SetEffectiveAddress(_state, Constants.NormalizeAddress(frame.Address + _state.M[frame.Instruction.Register]));
        _alu.Add(LoadWord(ref frame), negateAccumulator, negateOperand);
        Finish(ref frame, additive: true);
        return InstructionOutcome.Continue;
    }

    private InstructionOutcome ExecuteMultiply(ref ExecutionFrame frame)
    {
        PrepareStack(frame.Address, frame.Instruction.Register);
        frame.SetEffectiveAddress(_state, Constants.NormalizeAddress(frame.Address + _state.M[frame.Instruction.Register]));
        _alu.Multiply(LoadWord(ref frame));
        Finish(ref frame, additive: false);
        return InstructionOutcome.Continue;
    }

    private ulong MemLoad(uint address)
    {
        uint a = Constants.NormalizeAddress(address);
        if (a == 0)
            return 0;
        return _memory.Read(a).Value;
    }

    private void MemStore(uint address, ulong value)
    {
        uint a = Constants.NormalizeAddress(address);
        if (a == 0)
            return;
        _memory.Write(a, new Word48(value));
    }

    private static ulong CyclicAdd(ulong a, ulong b)
    {
        ulong result = a + b;
        return (result & (1UL << 48)) == 0
            ? result
            : (result + 1) & (ulong)Constants.Bits48;
    }

}
