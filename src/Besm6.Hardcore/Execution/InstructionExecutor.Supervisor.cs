using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Cpu;
using Besm6.Hardcore.Memory;

namespace Besm6.Hardcore.Execution;

internal sealed partial class InstructionExecutor
{
    private bool ExecuteSupervisor()
    {
        var supervisor = _supervisor!;
        if (supervisor.Io is { } io &&
            (io.PendingExternalInterrupts != 0 || io.PendingPeripheralInterrupt) &&
            !_state.IsRightHalf &&
            (supervisor.Status.Flags & ControlUnitFlags.ExternalInterruptsBlocked) == 0 &&
            supervisor.AcceptsExternalInterrupt)
        {
            supervisor.EnterExternal();
        }

        uint start = _state.K;
        bool right = _state.IsRightHalf;
        uint stackBefore = _state.M[Constants.StackReg];
        if (_memory is IMappedSupervisorMemory mappedMemory)
            mappedMemory.InstructionRightHalf = right;
        try
        {
            bool stopped = ExecuteCore();
            supervisor.CompletedInstruction();
            return stopped;
        }
        catch (Exception failure) when (IsSupervisorGuestFailure(failure))
        {
            _state.M[Constants.StackReg] = stackBefore;
            var fault = DescribeSupervisorFailure(failure, start, right);
            supervisor.AcceptInternalInterrupt(fault.Signal, fault.ReturnWord, fault.Flags);
            return false;
        }
        finally
        {
            if (_memory is IMappedSupervisorMemory contextMemory)
                contextMemory.InstructionRightHalf = _state.IsRightHalf;
        }
    }

    private static bool IsSupervisorGuestFailure(Exception failure) =>
        failure is MemoryProtectionException or MemoryControlException ||
        failure is ProcessorException cpuFailure &&
        (cpuFailure.Message.StartsWith("Illegal instruction", StringComparison.Ordinal) ||
         cpuFailure.Message.StartsWith("Unknown instruction", StringComparison.Ordinal) ||
         cpuFailure.Message == "Division by zero" ||
         cpuFailure.Message == "Arithmetic overflow");

    private readonly record struct SupervisorFailureDescription(ulong Signal, uint ReturnWord, uint Flags);

    private SupervisorFailureDescription DescribeSupervisorFailure(Exception exception, uint start, bool right)
    {
        switch (exception)
        {
            case MemoryProtectionException failure:
            {
                if (Environment.GetEnvironmentVariable("BESM6_TRACE_FAULTS") is not null)
                    Console.Error.WriteLine($"[mprot] K={start:X} right={right} mode={_supervisor!.Mode} pb={_supervisor.Status.ProtectionBlocked} ab={_supervisor.Status.AssignmentBlocked} raw={_state.RawInstruction:X6} op={(Opcode)((_state.RawInstruction >> 12) & 0x3F)} addr={failure.MathematicalAddress:X} page={failure.MathematicalPage:X} kind={failure.AccessKind} M15={_state.M[15]:X} A={_state.A.Value:X12} nextK={_state.K:X}");
                bool command = failure.AccessKind is MemoryAccessKind.InstructionLeft or MemoryAccessKind.InstructionRight;
                ulong signal = command ? 1UL << 13 : (1UL << 19) | ((ulong)failure.MathematicalPage << 4);
                uint saved = command ? (right ? 0x200u : 0x300u) : (right ? 0x300u : 0x200u);
                return new(signal,
                    command && !right ? start : Constants.NormalizeAddress(start + 1), saved);
            }
            case MemoryControlException failure:
            {
                bool command = failure.AccessKind is MemoryAccessKind.InstructionLeft or MemoryAccessKind.InstructionRight;
                bool registerRead = ((Opcode)((_state.RawInstruction >> 12) & 0x3F)) == Opcode.Mod &&
                    (_state.EffectiveAddress & 0x7F) < 8;
                ulong detail = registerRead
                    ? failure.PhysicalAddress & 7
                    : 8UL | (failure.PhysicalAddress & 7);
                ulong signal = command ? 1UL << 14 : (1UL << 20) | detail;
                return new(signal, right ? Constants.NormalizeAddress(start + 1) : start,
                    right ? 0u : 0x100u);
            }
            case ProcessorException failure:
            {
                if (Environment.GetEnvironmentVariable("BESM6_TRACE_FAULTS") is not null)
                    Console.Error.WriteLine($"[pex] K={start:X} right={right} raw={_state.RawInstruction:X6} op={(Opcode)((_state.RawInstruction >> 12) & 0x3F)} msg={failure.Message} M15={_state.M[15]:X} A={_state.A.Value:X12} nextK={_state.K:X}");
                ulong signal = failure.Message == "Division by zero" ? (7UL << 20) | 0x8UL :
                    failure.Message == "Arithmetic overflow" ? (3UL << 20) | 0x8UL : 1UL << 12;
                return new(signal,
                    right ? Constants.NormalizeAddress(start + 1) : start,
                    right ? 0u : 0x100u);
            }
            default:
                throw new InvalidOperationException("Not a supervisor guest failure.", exception);
        }
    }

    private InstructionOutcome DispatchSupervisor(ISupervisorControl supervisor, ref ExecutionFrame frame)
    {
        Opcode opcode = frame.Instruction.Opcode;
        int reg = frame.Instruction.Register;
        uint ea = Constants.NormalizeAddress(frame.Address + _state.M[reg]);

        if ((uint)opcode == 0x2F && Environment.GetEnvironmentVariable("BESM6_HOST_E57") is not null &&
            supervisor.Io is Besm6.Hardcore.Devices.SupervisorIoController tapeIo &&
            HandleHostE57(ref frame, ea, tapeIo))
        {
            frame.UpdateModificationRegister = false;
            return InstructionOutcome.Continue;
        }
        if (ExtracodeInstructionExecutor.CanExecute(opcode))
        {
            supervisor.EnterExtracode((uint)opcode, ea,
                Constants.NormalizeAddress(_state.K + (_state.IsRightHalf ? 1u : 0u)));
            frame.SetEffectiveAddress(_state, ea);
            frame.RegistersInState = true;
            frame.UpdateModificationRegister = false;
            return InstructionOutcome.Continue;
        }

        bool privileged = supervisor.Mode != SupervisorMode.Mathematical;
        if (opcode == Opcode.Stop && !privileged)
        {
            if ((supervisor.Status.Flags & ControlUnitFlags.StopOnControlInterrupt) == 0)
            {
                supervisor.EnterExtracode(0x33, ea,
                    Constants.NormalizeAddress(_state.K + (_state.IsRightHalf ? 1u : 0u)));
                frame.UpdateModificationRegister = false;
            }
            frame.RegistersInState = true;
            return InstructionOutcome.Continue;
        }

        if (opcode is Opcode.Mod or Opcode.Ext or Opcode.Op33 or Opcode.Ij)
        {
            if (!privileged)
                throw new ProcessorException("Illegal instruction: supervisor command in mathematical mode");
            _state.EffectiveAddress = ea;
            if (opcode == Opcode.Mod)
            {
                if ((ea & 0x80) != 0)
                {
                    frame.A = supervisor.ReadRegister(ea).Value;
                    _state.SetLogical();
                }
                else
                {
                    supervisor.WriteRegister(ea, new Word48(frame.A));
                }
            }
            else if (opcode == Opcode.Ext)
            {
                var io = supervisor.Io ?? throw new NotSupportedException("No supervisor peripheral controller.");
                if (!io.Ext32Enabled)
                {
                    bool write = (_state.RawInstruction & (1u << 18)) != 0;
                    if (write)
                    {
                        uint dksAddress = Constants.NormalizeAddress(
                            (frame.Address & 0xFFF) + _state.M[reg]);
                        io.WriteKadopam(dksAddress, new Word48(frame.A));
                    }
                    else
                    {
                        frame.A = io.ReadKadopam(ea).Value;
                        _state.SetLogical();
                    }
                }
                else if ((ea & 0x800) != 0)
                {
                    if (Environment.GetEnvironmentVariable("BESM6_TRACE_IOR") is not null && ((ea & 0x8FF) is 2115 or 2117 or 2118))
                        Console.Error.WriteLine($"[ior] K={_state.K:X} ea={ea:X} A={_state.A.Value:X}");
                    frame.A = io.ReadDevice(ea).Value;
                    _state.SetLogical();
                }
                else
                {
                    if (Environment.GetEnvironmentVariable("BESM6_TRACE_IOACC") is not null && (ea & 0x8FF) >= 64 && (ea & 0x8FF) <= 95)
                        Console.Error.WriteLine($"[ioacc] K={_state.K:X} ea={ea:X} A={_state.A.Value:X}");
                    io.WriteDevice(ea, new Word48(frame.A));
                }
            }
            else if (opcode == Opcode.Op33)
            {
                var io = supervisor.Io ?? throw new NotSupportedException("No supervisor peripheral controller.");
                if ((ea & 0x800) != 0)
                {
                    if (Environment.GetEnvironmentVariable("BESM6_TRACE_IOR") is not null && ((ea & 0x8FF) is 2115 or 2117 or 2118))
                        Console.Error.WriteLine($"[ior33] K={_state.K:X} ea={ea:X} A={_state.A.Value:X}");
                    frame.A = io.ReadDevice(ea).Value;
                    _state.SetLogical();
                }
                else
                {
                    if (Environment.GetEnvironmentVariable("BESM6_TRACE_IOACC") is not null && (ea & 0x8FF) >= 64 && (ea & 0x8FF) <= 95)
                        Console.Error.WriteLine($"[ioacc33] K={_state.K:X} ea={ea:X} A={_state.A.Value:X}");
                    io.WriteDevice(ea, new Word48(frame.A));
                }
            }
            else
            {
                supervisor.ReturnFromInterrupt((uint)reg);
                frame.RegistersInState = true;
                frame.UpdateModificationRegister = false;
            }
            return InstructionOutcome.Continue;
        }

        if (opcode is Opcode.Op46 or Opcode.Op47)
        {
            if (!privileged)
                throw new ProcessorException("Illegal instruction: unused command in mathematical mode");
            uint target = frame.Address & 15;
            uint value = frame.Address;
            if (opcode == Opcode.Op47) value += _state.M[target];
            _state.M[target] = Constants.NormalizeAddress(value);
            _state.M[0] = 0;
            _state.EffectiveAddress = frame.Address;
            frame.RegistersInState = true;
            return InstructionOutcome.Continue;
        }

        if (privileged && reg == 0 && opcode is Opcode.Vtm or Opcode.Utm)
        {
            supervisor.Status = supervisor.Status.WithSupervisorAddressControls(frame.Address);
            frame.RegistersInState = true;
            return InstructionOutcome.Continue;
        }

        if (privileged && opcode is >= Opcode.Ati and <= Opcode.JPlusM)
        {
            if (opcode == Opcode.Sti) return _memoryInstructions.ExecuteSti(ref frame);
            if (opcode == Opcode.Its) return _memoryInstructions.ExecuteIts(ref frame);
            uint target = (opcode is Opcode.Mtj or Opcode.JPlusM ? frame.Address : ea) & 31;
            _state.EffectiveAddress = target;
            if (opcode == Opcode.Ati)
            {
                uint value = Constants.NormalizeAddress((uint)frame.A);
                supervisor.WriteModifier((int)target, value);
            }
            else if (opcode == Opcode.Ita)
            {
                frame.A = supervisor.ReadModifier((int)target);
                _state.SetLogical();
            }
            else
            {
                uint value = _state.M[reg];
                if (opcode == Opcode.JPlusM && target < 16)
                    value += supervisor.ReadModifier((int)target);
                supervisor.WriteModifier((int)target, Constants.NormalizeAddress(value));
            }
            return InstructionOutcome.Continue;
        }

        return Dispatch(ref frame);
    }

    private bool HandleHostE57(ref ExecutionFrame frame, uint ea, Besm6.Hardcore.Devices.SupervisorIoController io)
    {
        ulong a = _state.A.Value;
        int m13 = (int)(_state.M[13] & 0x7F);
        const long Assign = 1024, Release = 2048, Write = 64;
        string? name = a == 0x929CF08636D9UL ? "bemsh.739" : null;
        if (Environment.GetEnvironmentVariable("BESM6_TRACE_HOSTE57") is not null)
            Console.Error.WriteLine($"[hoste57] A={a:X} ea={ea:X} M13={m13:X} name={name}");
        if ((ea & Assign) != 0)
        {
            if (name is null) return false;
            string? dir = Environment.GetEnvironmentVariable("BESM6_TAPE_DIR");
            if (dir is null || !File.Exists(Path.Combine(dir, name + ".tap"))) return false;
            var tape = new Besm6.Hardcore.Storage.TapeRecordImage(File.ReadAllBytes(Path.Combine(dir, name + ".tap")));
            var zones = new List<MemoryWord50>();
            while (tape.ReadForward(out byte[]? rec) == Besm6.Hardcore.Storage.TapeRecordStatus.Ok && rec is not null)
                for (int i = 0; i < 1032; i++)
                    zones.Add(new MemoryWord50(System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(rec.AsSpan(i * 8, 8))));
            const int hardUnit = 5;
            io.AttachDisk(hardUnit, zones.ToArray(), readOnly: (ea & Write) == 0);
            frame.A = (ulong)(24 + hardUnit);
            return true;
        }
        if ((ea & Release) != 0) return false;
        if (ea >= 8 && name is not null)
        {
            frame.A = 0;
            return true;
        }
        return false;
    }
}
