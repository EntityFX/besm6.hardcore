using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Devices;
using Besm6.Hardcore.Memory;
using Besm6.Hardcore.Timing;

namespace Besm6.Hardcore.Checks;

/// <summary>
/// Регрессионные проверки DEF-001 (второй проход независимого ревью):
/// право записи в барабан проверяется по фактически выбранному носителю
/// (MS-образ с барабана/диска или прямой барабан), а не по барабану
/// пишущего контроллера. Чтение read-only носителя остаётся разрешённым.
/// </summary>
internal static class DrumPermissionChecks
{
    // Формат команды TransferDrum: бит 18 — страница (1024 слова), бит 17 — чтение.
    private const uint WriteZone0Page = 0x40000;
    private const uint ReadZone0Page = 0x60000;
    private const uint Channel0Port = 1;
    private const uint Channel1Port = 2;
    private const uint ErrorRegisterPort = 2077;
    private const uint Channel0Failure = 64;
    private const uint Channel1Failure = 32;
    private const ulong Word8Value = 0x22;
    private const ulong WrittenValue = 0xAB;
    private const ulong ServiceWordValue = 0x5;

    public static void Register(CheckRunner runner)
    {
        runner.Add("drum MS: write through controller 0 to a read-only source drum is denied", () =>
        {
            (SupervisorIoController io, MappedMemory memory, _) = CreateIo();
            io.AttachDrum(0, CreateDrum(word8: 0), readOnly: false);
            io.AttachDrum(1, CreateDrum(Word8Value), readOnly: true);
            io.EnableMsDrumsFromDrum(1);
            memory.PhysicalMemory.WriteRaw(0, Number(WrittenValue));
            memory.PhysicalMemory.WriteRaw(8, Number(WrittenValue));

            io.WriteDevice(Channel0Port, new Word48(WriteZone0Page));

            Check.Equal(Word8Value, io.SnapshotDrum(1)[8].Data.Value,
                "read-only MS source drum data word 8 must stay intact");
            Check.Equal(0UL, io.SnapshotDrum(1)[0].Data.Value,
                "read-only MS source drum service word 0 must stay intact");
            Check.Equal(Channel0Failure, io.ReadDevice(ErrorRegisterPort).Value,
                "controller 0 drum failure bit must be raised");
            Check.Equal(0, io.CompletedDrumTransfers, "denied write completes no transfer");
            Check.True(io.NextScheduledNanoseconds is null, "denied write schedules no device event");

            // Прямой доступ к тому же барабану через его контроллер 1 тоже отвергается.
            io.WriteDevice(Channel1Port, new Word48(WriteZone0Page));

            Check.Equal(Word8Value, io.SnapshotDrum(1)[8].Data.Value,
                "direct read-only drum data word 8 must stay intact");
            Check.Equal(Channel0Failure | Channel1Failure, io.ReadDevice(ErrorRegisterPort).Value,
                "controller 1 drum failure bit must be raised");
            Check.True(io.NextScheduledNanoseconds is null, "denied direct write schedules no device event");
        });

        runner.Add("drum MS: write through controller 0 to a writable source drum is allowed", () =>
        {
            (SupervisorIoController io, MappedMemory memory, HardwareTimeline timeline) = CreateIo();
            io.AttachDrum(0, CreateDrum(word8: 0), readOnly: false);
            io.AttachDrum(1, CreateDrum(Word8Value), readOnly: false);
            io.EnableMsDrumsFromDrum(0);
            memory.PhysicalMemory.WriteRaw(0, Number(WrittenValue));
            memory.PhysicalMemory.WriteRaw(8, Number(ServiceWordValue));

            io.WriteDevice(Channel0Port, new Word48(WriteZone0Page));

            Check.Equal(WrittenValue, io.SnapshotDrum(0)[8].Data.Value,
                "writable MS source drum data word 8 must receive memory word 0");
            Check.Equal(ServiceWordValue, io.SnapshotDrum(0)[0].Data.Value,
                "writable MS source drum service word 0 must receive memory word 8");
            Check.Equal(Word8Value, io.SnapshotDrum(1)[8].Data.Value,
                "the other drum must stay intact");
            Check.Equal(0UL, io.ReadDevice(ErrorRegisterPort).Value,
                "allowed write must not raise drum failure bits");
            AdvanceCompletion(io, timeline);
            Check.Equal(1, io.CompletedDrumTransfers, "allowed write completes the transfer");
        });

        runner.Add("drum MS: read from a read-only source drum is allowed", () =>
        {
            (SupervisorIoController io, MappedMemory memory, HardwareTimeline timeline) = CreateIo();
            io.AttachDrum(0, CreateDrum(word8: 0), readOnly: false);
            io.AttachDrum(1, CreateDrum(Word8Value), readOnly: true);
            io.EnableMsDrumsFromDrum(1);

            io.WriteDevice(Channel0Port, new Word48(ReadZone0Page));

            Check.Equal(Word8Value, memory.PhysicalMemory.ReadRaw(0).Data.Value,
                "MS read copies read-only source drum data word 8 into memory word 0");
            Check.Equal(0UL, io.ReadDevice(ErrorRegisterPort).Value,
                "read of a read-only MS source must not raise drum failure bits");
            Check.Equal(Word8Value, io.SnapshotDrum(1)[8].Data.Value,
                "read must not modify the read-only source drum");
            AdvanceCompletion(io, timeline);
            Check.Equal(1, io.CompletedDrumTransfers, "MS read completes the transfer");

            // Прямое чтение read-only барабана через его контроллер тоже разрешено.
            memory.PhysicalMemory.WriteRaw(0, Number(0));
            io.WriteDevice(Channel1Port, new Word48(ReadZone0Page));

            Check.Equal(Word8Value, memory.PhysicalMemory.ReadRaw(0).Data.Value,
                "direct read copies read-only drum data word 8 into memory word 0");
            Check.Equal(0UL, io.ReadDevice(ErrorRegisterPort).Value,
                "direct read of a read-only drum must not raise drum failure bits");
            Check.Equal(Word8Value, io.SnapshotDrum(1)[8].Data.Value,
                "direct read must not modify the read-only drum");
            AdvanceCompletion(io, timeline);
            Check.Equal(2, io.CompletedDrumTransfers, "direct read completes the transfer");
        });
    }

    private static (SupervisorIoController Io, MappedMemory Memory, HardwareTimeline Timeline) CreateIo()
    {
        var memory = new MappedMemory();
        var timeline = new HardwareTimeline();
        return (new SupervisorIoController(memory, timeline), memory, timeline);
    }

    private static MemoryWord50[] CreateDrum(ulong word8)
    {
        var words = new MemoryWord50[256 * SupervisorIoController.ZoneWords];
        Array.Fill(words, Number(0));
        words[8] = Number(word8);
        return words;
    }

    private static MemoryWord50 Number(ulong value) => MemoryWord50.Form(new Word48(value), true, true);

    private static void AdvanceCompletion(SupervisorIoController io, HardwareTimeline timeline) =>
        timeline.AdvanceTo(new HardwareInstant(
            timeline.Now.Nanoseconds + io.CompletionDelayTicks * SupervisorIoController.FunctionalTickNs));
}
