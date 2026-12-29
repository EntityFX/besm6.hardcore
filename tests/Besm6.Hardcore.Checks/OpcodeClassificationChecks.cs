using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Cpu;
using Besm6.Hardcore.Execution;
using Besm6.Hardcore.Machine;
using Besm6.Hardcore.Timing;

namespace Besm6.Hardcore.Checks;

/// <summary>
/// Инвариант RISK-006 (second-pass/FINDINGS.md:35): признак «экстракод»
/// продублирован в <see cref="OpcodeFamilies.Of"/>,
/// <c>ExtracodeInstructionExecutor.CanExecute</c> и <see cref="Besm6Timing.CostNs"/>,
/// а supervisor-векторы входа заданы в <see cref="SupervisorControl.EnterExtracode"/>.
/// Проверки фиксируют согласованность этих правил для всех декодируемых опкодов
/// (T-14); поведение эмулятора ими не меняется.
/// </summary>
internal static class OpcodeClassificationChecks
{
    private const uint InstructionK = 0x100;
    private const ushort OperandAddress = 0x10;

    /// <summary>Короткие экстракоды 050–077: 0x28..0x3F (ТО БЭСМ-6, ч. IX).</summary>
    private const uint FirstExtracode = 0x28;
    private const uint LastExtracode = 0x3F;

    /// <summary>Длинные экстракоды 0200 и 0210 (длинный формат, <c>InstructionFormat.Long</c>).</summary>
    private const uint LongExtracodeA = 0x80;
    private const uint LongExtracodeB = 0x88;

    /// <summary>Векторы входа экстракодов: 0x140 + opcode (050–077) → 0x168..0x17F; сюда же 0x170/0x171.</summary>
    private const uint FirstExtracodeVector = 0x140 + FirstExtracode;
    private const uint LastExtracodeVector = 0x140 + LastExtracode;

    public static void Register(CheckRunner runner)
    {
        runner.Add("RISK-006: OpcodeFamilies.Of, CanExecute and ExtracodeCostNs agree on extracodes", () =>
        {
            // Короткие опкоды 000–077: экстракоды — только 050–077 (0x28..0x3F).
            for (uint value = 0; value <= 0x3F; value++)
            {
                var opcode = (Opcode)value;
                bool expected = value >= FirstExtracode;
                string label = $"opcode 0o{Convert.ToString(value, 8)}";
                Check.Equal(expected, OpcodeFamilies.Of(opcode) == OpcodeFamily.Extracode,
                    $"{label}: OpcodeFamilies.Of");
                Check.Equal(expected, ExtracodeInstructionExecutor.CanExecute(opcode),
                    $"{label}: ExtracodeInstructionExecutor.CanExecute");
                Check.Equal(expected || SharesExtracodeCost(value),
                    Besm6Timing.CostNs(opcode) == Besm6Timing.ExtracodeCostNs,
                    $"{label}: Besm6Timing.CostNs == ExtracodeCostNs");
            }

            // Длинные экстракоды 0200/0210 (0x80/0x88) — во всех трёх правилах.
            foreach (uint value in new[] { LongExtracodeA, LongExtracodeB })
            {
                var opcode = (Opcode)value;
                string label = $"opcode 0o{Convert.ToString(value, 8)}";
                Check.Equal(OpcodeFamily.Extracode, OpcodeFamilies.Of(opcode), $"{label}: OpcodeFamilies.Of");
                Check.True(ExtracodeInstructionExecutor.CanExecute(opcode), $"{label}: CanExecute");
                Check.Equal(Besm6Timing.ExtracodeCostNs, Besm6Timing.CostNs(opcode), $"{label}: CostNs");
            }

            // Остальные длинные опкоды 0220–0370 — управление, не экстракоды.
            for (uint value = 0x90; value <= 0xF8; value += 8)
            {
                var opcode = (Opcode)value;
                string label = $"opcode 0o{Convert.ToString(value, 8)}";
                Check.Equal(OpcodeFamily.Control, OpcodeFamilies.Of(opcode), $"{label}: OpcodeFamilies.Of");
                Check.True(!ExtracodeInstructionExecutor.CanExecute(opcode), $"{label}: CanExecute");
                Check.Equal(SharesExtracodeCost(value),
                    Besm6Timing.CostNs(opcode) == Besm6Timing.ExtracodeCostNs,
                    $"{label}: Besm6Timing.CostNs == ExtracodeCostNs");
            }
        });

        runner.Add("RISK-006: supervisor profile enters guest vector only for extracode opcodes", () =>
        {
            // Экстракодный опкод в supervisor-профиле уходит через гостевой вектор:
            // 0x140 + opcode для 050–077, 0x170 для 0200, 0x171 для 0210.
            foreach (uint value in ExtracodeOpcodes())
            {
                HardcoreMachine machine = HardcoreMachine.CreateNativeOs();
                ISupervisorControl supervisor = RequireSupervisor(machine);
                Prepare(machine, value, OperandAddress);
                string label = $"opcode 0o{Convert.ToString(value, 8)}";
                Check.True(!machine.Cpu.Step(), $"{label}: extracode entry is not STOP");
                Check.Equal(ExpectedExtracodeVector(value), machine.Cpu.K, $"{label}: guest vector");
                Check.Equal(SupervisorMode.Extracode, supervisor.Mode, $"{label}: supervisor mode");
                Check.Equal((uint)OperandAddress, machine.Cpu.GetM(Constants.ExchangeReg),
                    $"{label}: M14 exchange address");
                Check.True(!machine.Cpu.RightInstruction, $"{label}: vector entered on left half");
            }

            // Не-экстракодный опкод не входит в экстракодный вектор (включая 0x170/0x171,
            // лежащие внутри диапазона 0x168..0x17F). Адрес 0 — нулевой операнд: шаг не
            // зависит от содержимого памяти, а запись в порт 0 устройств (Ext/Op33) — no-op.
            foreach (uint value in NonExtracodeOpcodes())
            {
                HardcoreMachine machine = HardcoreMachine.CreateNativeOs();
                Prepare(machine, value, 0);
                machine.Cpu.Step();
                Check.True(!IsExtracodeVector(machine.Cpu.K),
                    $"opcode 0o{Convert.ToString(value, 8)}: non-extracode must not enter an extracode vector " +
                    $"(K=0o{Convert.ToString(machine.Cpu.K, 8)})");
            }
        });

        runner.Add("RISK-006: SupervisorControl.EnterExtracode maps only extracode opcodes", () =>
        {
            HardcoreMachine machine = HardcoreMachine.CreateNativeOs();
            ISupervisorControl supervisor = RequireSupervisor(machine);

            foreach (uint value in ExtracodeOpcodes())
            {
                machine.Reset();
                string label = $"opcode 0o{Convert.ToString(value, 8)}";
                supervisor.EnterExtracode(value, OperandAddress, InstructionK + 1);
                Check.Equal(ExpectedExtracodeVector(value), machine.Cpu.K, $"{label}: guest vector");
                Check.Equal(SupervisorMode.Extracode, supervisor.Mode, $"{label}: supervisor mode");
                Check.Equal((uint)OperandAddress, machine.Cpu.GetM(Constants.ExchangeReg),
                    $"{label}: M14 exchange address");
            }

            foreach (uint value in NonExtracodeOpcodes())
            {
                Check.Throws<ArgumentOutOfRangeException>(
                    () => supervisor.EnterExtracode(value, OperandAddress, InstructionK + 1), null,
                    $"opcode 0o{Convert.ToString(value, 8)}: non-extracode has no extracode vector");
            }
        });

        runner.Add("RISK-006: Dubna profile rejects extracode opcodes as not implemented", () =>
        {
            var machine = new HardcoreMachine(ProcessorProfile.Dubna);

            // Обычный профиль не исполняет экстракод другой группой: ExtracodeInstructionExecutor
            // сообщает «not implemented» (ExtracodeInstructionExecutor.Execute).
            foreach (uint value in ExtracodeOpcodes())
            {
                Prepare(machine, value, OperandAddress);
                Check.Throws<ProcessorException>(
                    () => machine.Cpu.Step(),
                    $"Extracode {(int)value} not implemented",
                    $"opcode 0o{Convert.ToString(value, 8)}: Dubna profile extracode");
            }

            // Не-экстракодный опкод не должен попадать в экстракодный исполнитель.
            foreach (uint value in NonExtracodeOpcodes())
            {
                Prepare(machine, value, 0);
                try
                {
                    machine.Cpu.Step();
                }
                catch (ProcessorException exception)
                {
                    Check.True(!exception.Message.Contains("Extracode", StringComparison.Ordinal),
                        $"opcode 0o{Convert.ToString(value, 8)}: non-extracode routes to extracode: " +
                        exception.Message);
                }
            }
        });
    }

    private static IEnumerable<uint> ExtracodeOpcodes()
    {
        for (uint value = FirstExtracode; value <= LastExtracode; value++)
            yield return value;
        yield return LongExtracodeA;
        yield return LongExtracodeB;
    }

    private static IEnumerable<uint> NonExtracodeOpcodes()
    {
        for (uint value = 0; value < FirstExtracode; value++)
            yield return value;
        for (uint value = 0x90; value <= 0xF8; value += 8)
            yield return value;
    }

    /// <summary>
    /// Не-экстракоды, у которых стоимость по значению равна
    /// <see cref="Besm6Timing.ExtracodeCostNs"/> (7 тактов): умножение 010
    /// (<see cref="Opcode.AMulX"/>, ТО-IX §3.4), <see cref="Opcode.Stop"/> (0330) и
    /// <see cref="Opcode.Op36"/> (0360, ТО-IX §3.65). Это совпадение стоимости, а не
    /// классификации: <see cref="OpcodeFamilies.Of"/> и
    /// <c>ExtracodeInstructionExecutor.CanExecute</c> их экстракодами не считают.
    /// </summary>
    private static bool SharesExtracodeCost(uint opcode) =>
        opcode == (uint)Opcode.AMulX || opcode == (uint)Opcode.Stop || opcode == (uint)Opcode.Op36;

    private static uint ExpectedExtracodeVector(uint opcode) => opcode switch
    {
        >= FirstExtracode and <= LastExtracode => 0x140 + opcode,
        LongExtracodeA => 0x170,
        LongExtracodeB => 0x171,
        _ => throw new ArgumentOutOfRangeException(nameof(opcode), opcode, "Not an extracode opcode."),
    };

    private static bool IsExtracodeVector(uint address) =>
        address is >= FirstExtracodeVector and <= LastExtracodeVector;

    private static ISupervisorControl RequireSupervisor(HardcoreMachine machine) =>
        machine.Cpu.Supervisor ?? throw new CheckFailedException("supervisor control is missing");

    private static void Prepare(HardcoreMachine machine, uint opcode, ushort address)
    {
        machine.Reset();
        machine.Memory.StoreCommand(InstructionK, new Word48(LeftHalfWord(opcode, address)));
        machine.Cpu.StartAt(InstructionK);
    }

    private static ulong LeftHalfWord(uint opcode, ushort address)
    {
        InstructionFormat format = opcode >= 0x80 ? InstructionFormat.Long : InstructionFormat.Short;
        uint half = InstructionCodec.EncodeHalf(new DecodedInstruction(0, (Opcode)opcode, address, format));
        return (ulong)half << 24;
    }
}
