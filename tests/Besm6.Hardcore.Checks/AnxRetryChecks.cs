using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Cpu;
using Besm6.Hardcore.Machine;

namespace Besm6.Hardcore.Checks;

/// <summary>
/// Регрессионные проверки DEF-006: ANX не должна менять A/Y и режим до успешного
/// чтения операнда. После отказа защиты операнда допустим повтор с исходным
/// входом (ТО БЭСМ-6, ч. IX, §§6.17, 6.19), и результат повтора совпадает с
/// непрерывным исполнением.
/// </summary>
internal static class AnxRetryChecks
{
    private const uint InstructionK = 0x100;
    private const int ProtectedPage = 2;
    private const uint ProtectedOperandAddress = ProtectedPage * 1024;
    private const uint FaultVector = 0x140;
    private const ulong InitialY = 0x123456789AUL;

    private readonly record struct AnxResult(Word48 A, Word48 Y, uint R, uint K, bool Right, uint M15);

    public static void Register(CheckRunner runner)
    {
        runner.Add("Processor: ANX operand fault preserves A/Y/mode/SP and retry matches baseline", () =>
        {
            (ulong InitialA, ulong ExpectedA, ulong ExpectedY)[] cases =
            {
                (0x800000000000UL, 1UL, 0UL),
                (0x000000000003UL, 47UL, 0x800000000000UL),
            };

            foreach ((ulong initialA, ulong expectedA, ulong expectedY) in cases)
            {
                string label = $"A=0x{initialA:X}";

                HardcoreMachine baseline = CreateAnxMachine(initialA, operand: 0, rightHalf: false,
                    protectOperand: false);
                Check.True(!baseline.Cpu.Step(), $"baseline ANX is not STOP ({label})");
                AnxResult expected = ReadResult(baseline);
                Check.Equal(Word48.FromInt48(expectedA), expected.A, $"baseline A ({label})");
                Check.Equal(Word48.FromInt48(expectedY), expected.Y, $"baseline Y ({label})");
                Check.Equal((uint)RFlags.Log, expected.R, $"baseline mode ({label})");
                Check.Equal(InstructionK, expected.K, $"baseline K ({label})");
                Check.True(expected.Right, $"baseline left-half ANX advances to right half ({label})");
                Check.Equal(ProtectedOperandAddress, expected.M15, $"baseline SP decremented once ({label})");

                HardcoreMachine machine = CreateAnxMachine(initialA, operand: 0, rightHalf: false,
                    protectOperand: true);
                Check.Equal(1u, (machine.Memory.OperandProtectionMask >> ProtectedPage) & 1u,
                    $"RZ bit for protected page ({label})");
                ISupervisorControl supervisor = RequireSupervisor(machine);
                Word48 aBefore = machine.Cpu.A;
                Word48 yBefore = machine.Cpu.Y;
                uint rBefore = machine.Cpu.R;
                uint m15Before = machine.Cpu.GetM(Constants.StackReg);
                Check.Equal((uint)RFlags.Add, rBefore, $"initial mode is additive ({label})");

                Check.True(!machine.Cpu.Step(), $"faulting ANX is not STOP ({label})");
                Check.Equal(aBefore, machine.Cpu.A, $"A preserved on fault ({label})");
                Check.Equal(yBefore, machine.Cpu.Y, $"Y preserved on fault ({label})");
                Check.Equal(rBefore, machine.Cpu.R, $"mode flags preserved on fault ({label})");
                Check.Equal(m15Before, machine.Cpu.GetM(Constants.StackReg), $"SP restored on fault ({label})");
                Check.Equal(FaultVector, machine.Cpu.K, $"fault vector K ({label})");
                Check.Equal(SupervisorMode.Interrupt, supervisor.Mode, $"fault supervisor mode ({label})");
                Check.Equal((1UL << 19) | ((ulong)ProtectedPage << 4), supervisor.InternalInterrupts,
                    $"operand protection signal ({label})");

                // Снять защиту операнда и повторить ту же ANX с сохранёнными A/Y.
                machine.Memory.ImportProtectionGroup(0, Word48.Zero);
                machine.Memory.ProtectionBlocked = true;
                machine.Cpu.StartAt(InstructionK);
                Check.True(!machine.Cpu.Step(), $"retried ANX is not STOP ({label})");
                AnxResult actual = ReadResult(machine);
                Check.Equal(expected, actual, $"retry matches baseline ({label})");
                Check.Equal(Word48.FromInt48(expectedA), machine.Cpu.A, $"retry A ({label})");
                Check.Equal(Word48.FromInt48(expectedY), machine.Cpu.Y, $"retry Y ({label})");
            }
        });

        runner.Add("Processor: ANX successful path keeps zero branch, operand add and right half", () =>
        {
            (ulong InitialA, ulong Operand, ulong ExpectedA, ulong ExpectedY, bool RightHalf, uint ExpectedK)[] cases =
            {
                (0UL, 0UL, 0UL, 0UL, false, InstructionK),
                (0UL, 5UL, 5UL, 0UL, false, InstructionK),
                (0x800000000000UL, 5UL, 6UL, 0UL, false, InstructionK),
                (0x800000000000UL, 0UL, 1UL, 0UL, true, InstructionK + 1),
            };

            foreach ((ulong initialA, ulong operand, ulong expectedA, ulong expectedY, bool rightHalf,
                         uint expectedK) in cases)
            {
                string label = $"A=0x{initialA:X}, operand={operand}, right={rightHalf}";
                HardcoreMachine machine = CreateAnxMachine(initialA, operand, rightHalf, protectOperand: false);
                if (rightHalf)
                {
                    Check.True(!machine.Cpu.Step(), $"left-half Utc is not STOP ({label})");
                    Check.True(machine.Cpu.RightInstruction, $"left half prepares right half ({label})");
                    Check.Equal(Word48.FromInt48(initialA), machine.Cpu.A, $"Utc leaves A unchanged ({label})");
                }
                Check.True(!machine.Cpu.Step(), $"ANX is not STOP ({label})");
                Check.Equal(Word48.FromInt48(expectedA), machine.Cpu.A, $"successful A ({label})");
                Check.Equal(Word48.FromInt48(expectedY), machine.Cpu.Y, $"successful Y ({label})");
                Check.Equal((uint)RFlags.Log, machine.Cpu.R, $"successful mode ({label})");
                Check.Equal(expectedK, machine.Cpu.K, $"successful K ({label})");
                Check.Equal(!rightHalf, machine.Cpu.RightInstruction, $"successful half flag ({label})");
                Check.Equal(ProtectedOperandAddress, machine.Cpu.GetM(Constants.StackReg),
                    $"successful SP decremented once ({label})");
            }
        });

        runner.Add("Processor: ANX right-half operand fault preserves input and retry matches baseline", () =>
        {
            const ulong initialA = 0x800000000000UL;

            HardcoreMachine baseline = CreateAnxMachine(initialA, operand: 0, rightHalf: true,
                protectOperand: false);
            Check.True(!baseline.Cpu.Step(), "baseline left-half Utc is not STOP");
            Check.True(!baseline.Cpu.Step(), "baseline right-half ANX is not STOP");
            AnxResult expected = ReadResult(baseline);
            Check.Equal(Word48.FromInt48(1), expected.A, "baseline right-half A");
            Check.Equal(Word48.FromInt48(0), expected.Y, "baseline right-half Y");
            Check.Equal((uint)RFlags.Log, expected.R, "baseline right-half mode");
            Check.Equal(InstructionK + 1, expected.K, "baseline right-half advances K");
            Check.True(!expected.Right, "baseline right-half clears right flag");
            Check.Equal(ProtectedOperandAddress, expected.M15, "baseline right-half SP decremented once");

            HardcoreMachine machine = CreateAnxMachine(initialA, operand: 0, rightHalf: true,
                protectOperand: true);
            Check.True(!machine.Cpu.Step(), "left-half Utc is not STOP");
            Check.True(machine.Cpu.RightInstruction, "right flag set before ANX");
            ISupervisorControl supervisor = RequireSupervisor(machine);
            Word48 aBefore = machine.Cpu.A;
            Word48 yBefore = machine.Cpu.Y;
            uint rBefore = machine.Cpu.R;
            uint m15Before = machine.Cpu.GetM(Constants.StackReg);

            Check.True(!machine.Cpu.Step(), "faulting right-half ANX is not STOP");
            Check.Equal(aBefore, machine.Cpu.A, "right-half A preserved on fault");
            Check.Equal(yBefore, machine.Cpu.Y, "right-half Y preserved on fault");
            Check.Equal(rBefore, machine.Cpu.R, "right-half mode flags preserved on fault");
            Check.Equal(m15Before, machine.Cpu.GetM(Constants.StackReg), "right-half SP restored on fault");
            Check.Equal(FaultVector, machine.Cpu.K, "right-half fault vector K");
            Check.Equal(SupervisorMode.Interrupt, supervisor.Mode, "right-half fault supervisor mode");
            Check.True(!machine.Cpu.RightInstruction, "right-half fault enters vector on left half");
            Check.Equal((1UL << 19) | ((ulong)ProtectedPage << 4), supervisor.InternalInterrupts,
                "right-half operand protection signal");

            machine.Memory.ImportProtectionGroup(0, Word48.Zero);
            machine.Memory.ProtectionBlocked = true;
            machine.Cpu.StartAt(InstructionK);
            Check.True(!machine.Cpu.Step(), "retry left-half Utc is not STOP");
            Check.True(!machine.Cpu.Step(), "retry right-half ANX is not STOP");
            AnxResult actual = ReadResult(machine);
            Check.Equal(expected, actual, "retry right-half matches baseline");
        });
    }

    private static HardcoreMachine CreateAnxMachine(ulong initialA, ulong operand, bool rightHalf,
        bool protectOperand)
    {
        var machine = HardcoreMachine.CreateNativeOs();
        // ANX 0(15): PrepareStack уменьшает M[15] до адреса операнда на защищённой странице.
        var anx = new DecodedInstruction(Constants.StackReg, Opcode.Anx, 0, InstructionFormat.Short);
        ulong word = rightHalf
            ? InstructionCodec.EncodeWord(
                new DecodedInstruction(0, Opcode.Utc, 0, InstructionFormat.Long), anx)
            : (ulong)InstructionCodec.EncodeHalf(anx) << 24;
        machine.Memory.StoreCommand(InstructionK, new Word48(word));
        machine.Memory.StoreCommand(ProtectedOperandAddress, new Word48(operand));
        machine.Cpu.SetM(Constants.StackReg, ProtectedOperandAddress + 1);
        machine.Cpu.SetA(initialA);
        machine.Cpu.SetY(InitialY);
        machine.Cpu.R = (uint)RFlags.Add;
        machine.Cpu.StartAt(InstructionK);
        if (protectOperand)
        {
            machine.Memory.AssignmentBlocked = true;
            machine.Memory.ProtectionBlocked = false;
            machine.Memory.ImportProtectionGroup(0, new Word48(1UL << (20 + ProtectedPage)));
        }
        return machine;
    }

    private static AnxResult ReadResult(HardcoreMachine machine) => new(
        machine.Cpu.A, machine.Cpu.Y, machine.Cpu.R, machine.Cpu.K,
        machine.Cpu.RightInstruction, machine.Cpu.GetM(Constants.StackReg));

    private static ISupervisorControl RequireSupervisor(HardcoreMachine machine) =>
        machine.Cpu.Supervisor ?? throw new CheckFailedException("supervisor control is missing");
}
