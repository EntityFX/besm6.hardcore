using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Cpu;
using Besm6.Hardcore.Devices;
using Besm6.Hardcore.Machine;
using Besm6.Hardcore.Timing;

namespace Besm6.Hardcore.Checks;

/// <summary>
/// Регрессионные проверки DEF-007 (TO-8 ч. IX §§6.24, 6.33, 6.40; SIMH
/// besm6_cpu.c: <c>if (PRP &amp; MPRP) GRP |= GRP_SLAVE</c>): включённый периферийный
/// запрос (PRP &amp; MPRP != 0) сразу выставляет бит 37 главного регистра (виден
/// в регистре 31), а главная маска (регистр 30) управляет только доставкой.
/// Сводка не защёлкивается после входа: незамаскированный по MPRP источник её
/// не выставляет, а снятие/маскирование источника убирает бит.
/// </summary>
internal static class InterruptAdmissionChecks
{
    /// <summary>PRP бит 12 (0o4000): консольный ввод и программная установка через порт 98.</summary>
    private const uint RequestBit = 0x800;
    private const uint MainMaskRegister = 30;
    private const uint MainRegister = 31;
    /// <summary>Бит 37 главного регистра (нумерация с нуля — бит 36).</summary>
    private const ulong Summary = SupervisorIoController.PeripheralInterrupt;
    private const uint ForegroundMarkerRegister = 5;
    private const uint HandlerMarkerRegister = 6;
    private const uint ForegroundMarker = 0x11;
    private const uint HandlerMarker = 0x55;
    private const uint StartK = 0x100;
    private const uint HandlerVector = 0x141;
    private const uint ReturnLinkRegister = 27;
    private const uint SavedFlagsRegister = 23;
    private const ulong SavedFlagsOnEntry = 0x7;
    private const ulong SavedFlagsInitial = 0x407;

    public static void Register(CheckRunner runner)
    {
        runner.Add("Processor: peripheral request sets main bit 37 before entry and main mask gates delivery", () =>
        {
            (ulong MainMask, uint PeripheralMask, bool Enters, string Label)[] cases =
            {
                (0UL, RequestBit, false, "main mask closed"),
                (SupervisorIoController.TimerInterrupt, RequestBit, false, "unrelated main mask bit"),
                (Summary, RequestBit, true, "main mask contains bit 37"),
                (Summary, 0x400u, false, "unrelated peripheral mask bit"),
                (Summary, 0u, false, "peripheral mask closed"),
            };

            foreach ((ulong mainMask, uint peripheralMask, bool enters, string label) in cases)
            {
                HardcoreMachine machine = CreateMachine();
                ISupervisorControl supervisor = RequireSupervisor(machine);
                SupervisorIoController io = machine.NativeIo!;
                supervisor.WriteRegister(MainMaskRegister, new Word48(mainMask));
                io.WriteDevice(28, new Word48(peripheralMask));
                io.WriteDevice(98, new Word48(RequestBit));

                bool enabled = (RequestBit & peripheralMask) != 0;
                ulong expectedRaw = enabled ? Summary : 0UL;
                Check.Equal(enabled, io.PendingPeripheralInterrupt, $"PRP & MPRP pending ({label})");
                Check.Equal(expectedRaw, io.ReadRegister(MainRegister).Value, $"controller reg 31 summary ({label})");
                Check.Equal(expectedRaw, supervisor.ReadRegister(0x9F).Value, $"supervisor reg 31 summary ({label})");
                Check.Equal(expectedRaw & mainMask, io.PendingExternalInterrupts, $"pending external ({label})");

                Step(machine, label);

                if (enters)
                {
                    Check.Equal(HandlerVector, machine.Cpu.K, $"handler vector K ({label})");
                    Check.Equal(SupervisorMode.Interrupt, supervisor.Mode, $"interrupt mode ({label})");
                    Check.Equal(HandlerMarker, machine.Cpu.GetM((int)HandlerMarkerRegister), $"handler marker M6 ({label})");
                    Check.Equal(0u, machine.Cpu.GetM((int)ForegroundMarkerRegister), $"foreground marker M5 ({label})");
                    Check.Equal(StartK, supervisor.ReadModifier((int)ReturnLinkRegister), $"M27 return link ({label})");
                    Check.Equal(SavedFlagsOnEntry, supervisor.SavedFlags, $"M23 saved flags ({label})");
                }
                else
                {
                    Check.Equal(StartK, machine.Cpu.K, $"foreground K ({label})");
                    Check.True(machine.Cpu.RightInstruction, $"left half executed to right half ({label})");
                    Check.Equal(SupervisorMode.Extracode, supervisor.Mode, $"mode stays extracode ({label})");
                    Check.Equal(ForegroundMarker, machine.Cpu.GetM((int)ForegroundMarkerRegister), $"foreground marker M5 ({label})");
                    Check.Equal(0u, machine.Cpu.GetM((int)HandlerMarkerRegister), $"handler marker M6 ({label})");
                    Check.Equal(0u, supervisor.ReadModifier((int)ReturnLinkRegister), $"M27 not saved ({label})");
                    Check.Equal(SavedFlagsInitial, supervisor.SavedFlags, $"M23 untouched ({label})");
                }
            }
        });

        runner.Add("Processor: peripheral summary from console input and direct main bit 37 visibility", () =>
        {
            // Запланированный ввод консоли (реальный путь устройства, без порта 98).
            HardcoreMachine console = CreateMachine();
            ISupervisorControl consoleSupervisor = RequireSupervisor(console);
            SupervisorIoController consoleIo = console.NativeIo!;
            consoleSupervisor.WriteRegister(MainMaskRegister, new Word48(0));
            consoleIo.ConfigureConsole(0);
            consoleIo.WriteDevice(24, Word48.Zero); // снять биты конфигурации консоли из PRP
            consoleIo.WriteDevice(28, new Word48(RequestBit));
            consoleIo.TypeConsoleText(0, "A", 1);
            console.Timeline.AdvanceTo(new HardwareInstant(SupervisorIoController.FunctionalTickNs));

            Check.True(consoleIo.PendingPeripheralInterrupt, "console input pending in PRP");
            Check.Equal(Summary, consoleIo.ReadRegister(MainRegister).Value, "console summary visible");
            Check.Equal(0UL, consoleIo.PendingExternalInterrupts, "console request masked by closed main mask");

            Step(console, "console input");
            Check.Equal(StartK, console.Cpu.K, "no entry for console input with closed main mask");
            Check.Equal(ForegroundMarker, console.Cpu.GetM((int)ForegroundMarkerRegister), "console foreground marker");

            // Прямая установка бита 37 (порт 25 / RaiseInterrupts) остаётся управляемой главной маской.
            HardcoreMachine direct = CreateMachine();
            ISupervisorControl directSupervisor = RequireSupervisor(direct);
            SupervisorIoController directIo = direct.NativeIo!;
            directSupervisor.WriteRegister(MainMaskRegister, new Word48(Summary));
            directIo.RaiseInterrupts(Summary);

            Check.True(!directIo.PendingPeripheralInterrupt, "direct bit 37 has no peripheral source");
            Check.Equal(Summary, directIo.ReadRegister(MainRegister).Value, "direct bit 37 visible");
            Check.Equal(Summary, directIo.PendingExternalInterrupts, "direct bit 37 pending under open main mask");

            Step(direct, "direct bit 37");
            Check.Equal(HandlerVector, direct.Cpu.K, "direct bit 37 enters handler");
            Check.Equal(HandlerMarker, direct.Cpu.GetM((int)HandlerMarkerRegister), "direct bit 37 handler marker");
            Check.Equal(StartK, directSupervisor.ReadModifier((int)ReturnLinkRegister), "direct bit 37 M27");
        });

        runner.Add("Processor: peripheral request waits for left half and late main mask opening", () =>
        {
            HardcoreMachine machine = CreateMachine();
            ISupervisorControl supervisor = RequireSupervisor(machine);
            SupervisorIoController io = machine.NativeIo!;
            supervisor.WriteRegister(MainMaskRegister, new Word48(0));
            io.WriteDevice(28, new Word48(RequestBit));

            Step(machine, "before request"); // 0x100:L -> 0x100:R, фоновая метка M5=11
            io.WriteDevice(98, new Word48(RequestBit));
            Check.Equal(Summary, io.ReadRegister(MainRegister).Value, "summary visible with closed main mask");
            supervisor.WriteRegister(MainMaskRegister, new Word48(Summary));
            Check.Equal(Summary, io.PendingExternalInterrupts, "pending after late main mask opening");

            Step(machine, "right half");
            Check.Equal(StartK + 1, machine.Cpu.K, "right half does not admit external interrupt");
            Check.True(!machine.Cpu.RightInstruction, "right half executed to next word left half");
            Check.Equal(0x22u, machine.Cpu.GetM((int)ForegroundMarkerRegister), "right half foreground marker");
            Check.Equal(0u, machine.Cpu.GetM((int)HandlerMarkerRegister), "handler not entered on right half");

            Step(machine, "next left half");
            Check.Equal(HandlerVector, machine.Cpu.K, "next left half enters handler");
            Check.Equal(SupervisorMode.Interrupt, supervisor.Mode, "late opening interrupt mode");
            Check.Equal(HandlerMarker, machine.Cpu.GetM((int)HandlerMarkerRegister), "late opening handler marker");
            Check.Equal(StartK + 1, supervisor.ReadModifier((int)ReturnLinkRegister), "M27 saved next word");
        });

        runner.Add("Processor: peripheral ack, source removal and global block", () =>
        {
            // Ack при включённом источнике: запись в рег. 31 не теряет запрос — сводка
            // выставляется снова, пока PRP & MPRP != 0 (TO-8 §6.40, SIMH main loop).
            HardcoreMachine ack = CreateMachine();
            ISupervisorControl ackSupervisor = RequireSupervisor(ack);
            SupervisorIoController ackIo = ack.NativeIo!;
            ackSupervisor.WriteRegister(MainMaskRegister, new Word48(Summary));
            ackIo.WriteDevice(28, new Word48(RequestBit));
            ackIo.WriteDevice(98, new Word48(RequestBit));
            ackSupervisor.WriteRegister(MainRegister, Word48.Zero); // ack

            Check.True(ackIo.PendingPeripheralInterrupt, "source remains enabled after ack");
            Check.Equal(Summary, ackIo.ReadRegister(MainRegister).Value, "summary re-asserted after ack");
            Check.Equal(Summary, ackIo.PendingExternalInterrupts, "request not lost after ack");

            Step(ack, "after ack");
            Check.Equal(HandlerVector, ack.Cpu.K, "request re-delivered after ack while source enabled");
            Check.Equal(HandlerMarker, ack.Cpu.GetM((int)HandlerMarkerRegister), "handler marker after ack");

            // Снятие источника: сводка снимается, повторного входа после возврата нет.
            ackIo.WriteDevice(24, Word48.Zero);
            Check.True(!ackIo.PendingPeripheralInterrupt, "source cleared by port 24");
            Check.Equal(0UL, ackIo.ReadRegister(MainRegister).Value, "summary cleared after source removal");
            Check.Equal(0UL, ackIo.PendingExternalInterrupts, "pending cleared after source removal");

            Step(ack, "handler return"); // IJ 3 -> возврат на 0x100:L без блокировки
            Check.Equal(StartK, ack.Cpu.K, "return to foreground K");
            Check.True(!ack.Cpu.RightInstruction, "return to foreground left half");
            Check.Equal(SupervisorMode.Extracode, ackSupervisor.Mode, "return to extracode mode");

            Step(ack, "after return");
            Check.Equal(StartK, ack.Cpu.K, "no re-entry after source removal");
            Check.Equal(ForegroundMarker, ack.Cpu.GetM((int)ForegroundMarkerRegister), "foreground resumed after return");
            Check.Equal(HandlerMarker, ack.Cpu.GetM((int)HandlerMarkerRegister), "handler marker kept after return");

            // Снятие источника при закрытой главной маске, затем открытие маски: бит не выставляется заново.
            HardcoreMachine late = CreateMachine();
            ISupervisorControl lateSupervisor = RequireSupervisor(late);
            SupervisorIoController lateIo = late.NativeIo!;
            lateSupervisor.WriteRegister(MainMaskRegister, new Word48(0));
            lateIo.WriteDevice(28, new Word48(RequestBit));
            lateIo.WriteDevice(98, new Word48(RequestBit));
            Check.Equal(Summary, lateIo.ReadRegister(MainRegister).Value, "summary visible before removal");
            lateIo.WriteDevice(24, Word48.Zero);
            Check.Equal(0UL, lateIo.ReadRegister(MainRegister).Value, "summary removed with source");
            lateSupervisor.WriteRegister(MainMaskRegister, new Word48(Summary));
            Check.Equal(0UL, lateIo.PendingExternalInterrupts, "no pending after source removal and mask opening");
            Step(late, "late opening after removal");
            Check.Equal(StartK, late.Cpu.K, "no entry after source removal");
            Check.Equal(0UL, lateIo.ReadRegister(MainRegister).Value, "summary not set again after source removal");

            // Маскирование источника периферийной маской: та же картина.
            HardcoreMachine masked = CreateMachine();
            ISupervisorControl maskedSupervisor = RequireSupervisor(masked);
            SupervisorIoController maskedIo = masked.NativeIo!;
            maskedSupervisor.WriteRegister(MainMaskRegister, new Word48(Summary));
            maskedIo.WriteDevice(28, new Word48(RequestBit));
            maskedIo.WriteDevice(98, new Word48(RequestBit));
            Check.Equal(Summary, maskedIo.ReadRegister(MainRegister).Value, "summary visible before masking");
            maskedIo.WriteDevice(28, new Word48(0x400u));
            Check.Equal(0UL, maskedIo.ReadRegister(MainRegister).Value, "summary removed by peripheral mask");
            Check.Equal(0UL, maskedIo.PendingExternalInterrupts, "pending removed by peripheral mask");
            Step(masked, "masked source");
            Check.Equal(StartK, masked.Cpu.K, "no entry after peripheral mask change");
            Check.Equal(ForegroundMarker, masked.Cpu.GetM((int)ForegroundMarkerRegister), "masked foreground marker");

            // Глобальная блокировка (M17, бит ExternalInterruptsBlocked) по-прежнему блокирует вход.
            HardcoreMachine blocked = CreateMachine(blocked: true);
            ISupervisorControl blockedSupervisor = RequireSupervisor(blocked);
            SupervisorIoController blockedIo = blocked.NativeIo!;
            blockedSupervisor.WriteRegister(MainMaskRegister, new Word48(Summary));
            blockedIo.WriteDevice(28, new Word48(RequestBit));
            blockedIo.WriteDevice(98, new Word48(RequestBit));
            Check.Equal(Summary, blockedIo.ReadRegister(MainRegister).Value, "summary visible while globally blocked");
            Check.Equal(Summary, blockedIo.PendingExternalInterrupts, "request pending while globally blocked");

            Step(blocked, "globally blocked");
            Check.Equal(StartK, blocked.Cpu.K, "global block prevents entry");
            Check.Equal(ForegroundMarker, blocked.Cpu.GetM((int)ForegroundMarkerRegister), "blocked foreground marker");
            Check.Equal(0u, blocked.Cpu.GetM((int)HandlerMarkerRegister), "blocked handler marker");

            blockedSupervisor.WriteModifier(17, 3u); // снять глобальную блокировку
            Step(blocked, "blocked right half");
            Check.Equal(StartK + 1, blocked.Cpu.K, "blocked run advances to next word");
            Check.Equal(0u, blocked.Cpu.GetM((int)HandlerMarkerRegister), "still no entry until left half");
            Step(blocked, "unblocked left half");
            Check.Equal(HandlerVector, blocked.Cpu.K, "entry after global block removed");
            Check.Equal(HandlerMarker, blocked.Cpu.GetM((int)HandlerMarkerRegister), "unblocked handler marker");
            Check.Equal(StartK + 1, blockedSupervisor.ReadModifier((int)ReturnLinkRegister), "unblocked M27");
        });

        runner.Add("Processor: guest MOD/OVU path sees peripheral summary in register 31", () =>
        {
            HardcoreMachine machine = CreateMachine();
            ISupervisorControl supervisor = RequireSupervisor(machine);
            machine.Memory.Write(0x200, new Word48(RequestBit));
            machine.Memory.Write(0x201, new Word48(RequestBit));
            StoreWord(machine, 0xFD, Op(Opcode.Mod, (ushort)MainMaskRegister), Op(Opcode.Xta, 0x200));
            StoreWord(machine, 0xFE, Op(Opcode.Op33, 28), Op(Opcode.Xta, 0x201));
            StoreWord(machine, 0xFF, Op(Opcode.Op33, 98), Op(Opcode.Mod, 0x9F));
            machine.Cpu.SetA(0UL);
            machine.Cpu.StartAt(0xFD);

            Step(machine, "guest main mask");   // MOD 30 = 0: главная маска закрыта
            Step(machine, "guest peripheral mask"); // XTA 0x200 = RequestBit
            Step(machine, "guest write MPRP");  // Op33 28: _peripheralMask = RequestBit
            Step(machine, "guest request");     // XTA 0x201 = RequestBit
            Step(machine, "guest raise");       // Op33 98: _peripheral |= RequestBit

            Check.Equal(0xFFu, machine.Cpu.K, "guest program K before reg 31 read");
            Check.True(machine.Cpu.RightInstruction, "guest program at right half");
            Check.Equal(Summary, supervisor.ReadRegister(0x9F).Value, "guest reg 31 read shows summary");

            Step(machine, "guest read register 31"); // MOD 0x9F: A = главный регистр
            Check.Equal(Summary, machine.Cpu.A.Value, "guest accumulator sees summary");
            Check.Equal(0x100u, machine.Cpu.K, "guest program falls through without entry");
            Check.True(!machine.Cpu.RightInstruction, "guest program returns to left half");
            Check.Equal(0u, machine.Cpu.GetM((int)HandlerMarkerRegister), "guest handler not entered");
        });
    }

    private static HardcoreMachine CreateMachine(bool blocked = false)
    {
        var machine = HardcoreMachine.CreateNativeOs();
        ISupervisorControl supervisor = RequireSupervisor(machine);
        supervisor.Mode = SupervisorMode.Extracode;
        // M17: 0x403 — глобальная блокировка внешних прерываний, 3 — обычный supervisor.
        supervisor.WriteModifier(17, blocked ? 0x403u : 3u);
        // 0x100: фоновая программа (метки M5 = 11/22/33); 0x141: обработчик (M6 = 55, возврат IJ 3).
        StoreWord(machine, 0x100, Op(Opcode.Vtm, 0x11, (byte)ForegroundMarkerRegister),
            Op(Opcode.Vtm, 0x22, (byte)ForegroundMarkerRegister));
        StoreWord(machine, 0x101, Op(Opcode.Vtm, 0x33, (byte)ForegroundMarkerRegister), Op(Opcode.Utc));
        StoreWord(machine, HandlerVector, Op(Opcode.Vtm, 0x55, (byte)HandlerMarkerRegister), Op(Opcode.Ij, 0, 3));
        machine.Cpu.StartAt(StartK);
        return machine;
    }

    private static DecodedInstruction Op(Opcode opcode, ushort address = 0, byte register = 0) =>
        new(register, opcode, address,
            (uint)opcode >= 0x80 ? InstructionFormat.Long : InstructionFormat.Short);

    private static void StoreWord(HardcoreMachine machine, uint address,
        DecodedInstruction left, DecodedInstruction right) =>
        machine.Memory.StoreCommand(address, new Word48(InstructionCodec.EncodeWord(left, right)));

    private static void Step(HardcoreMachine machine, string label)
    {
        if (machine.Cpu.Step())
            throw new CheckFailedException($"{label}: unexpected STOP at K={machine.Cpu.K:X}");
    }

    private static ISupervisorControl RequireSupervisor(HardcoreMachine machine) =>
        machine.Cpu.Supervisor ?? throw new CheckFailedException("supervisor control is missing");
}
