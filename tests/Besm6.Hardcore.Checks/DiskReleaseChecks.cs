using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Devices;
using Besm6.Hardcore.Memory;
using Besm6.Hardcore.Timing;

namespace Besm6.Hardcore.Checks;

/// <summary>
/// Регрессионные проверки DEF-009 (второй проход независимого ревью, TEST-06,
/// second-pass\FINDINGS.md:20, REPORT.md:132): устаревший callback освобождения
/// канала (команда 0x1228) не должен выставлять готовность канала, занятого
/// следующей операцией. Сценарий повторяет TEST-06 (P141–148): освобождение,
/// затем на том же канале передача с тем же CompletionDelayTicks.
/// </summary>
internal static class DiskReleaseChecks
{
    private const int ChannelIndex = 0;
    private const uint ChannelPort = 3;
    private const uint ControlPort = 19;
    private const uint StatusPort = 2051;
    private const uint ErrorRegisterPort = 2077;
    private const uint ReleaseCommand = 0x1228;
    private const uint SelectUnit0Command = 0x401;
    private const uint SetupReadZone0Command = 0x21000;
    private const uint ReadZone0Half0Command = 0x800;
    private const uint ReadTrackHeaderCommand = 7;
    private const uint StatusQueryCommand = 9;
    private const uint InterruptRegister = 31;
    private const ulong ZoneDataWord = 0xD3;
    private const ulong GoodChannelStatus = 0x100;
    private const ulong EmptySelectionStatus = 0xFFFFFFFF;
    private const int ZoneWords = SupervisorIoController.ZoneWords;
    private const ulong TickNs = SupervisorIoController.FunctionalTickNs;
    private const ulong ReleaseDeadlineNs = 20 * TickNs;
    private const ulong TransferDeadlineNs = 21 * TickNs;

    public static void Register(CheckRunner runner)
    {
        runner.Add("DEF-009: stale disk release does not advertise a busy channel as free", () =>
        {
            (SupervisorIoController io, MappedMemory memory, HardwareTimeline timeline) = CreateIo();

            // TEST-06: освобождение на тике 0 (дедлайн — тик 20), затем на тике 1
            // выбор устройства, слово КУС и чтение зоны 0 (дедлайн — тик 21).
            io.WriteDevice(ControlPort, new Word48(ReleaseCommand));
            Check.True(!ChannelFree(io), "release clears channel readiness immediately");
            AdvanceTicks(timeline, 1);
            io.WriteDevice(ControlPort, new Word48(SelectUnit0Command));
            io.WriteDevice(ChannelPort, new Word48(SetupReadZone0Command));
            io.WriteDevice(ControlPort, new Word48(ReadZone0Half0Command));
            Check.Equal(ZoneDataWord, memory.PhysicalMemory.ReadRaw(0x400).Data.Value,
                "new transfer copies zone data word into memory");
            Check.Equal(0UL, io.ReadDevice(ErrorRegisterPort).Value, "new transfer raises no disk failure bit");

            AdvanceTicks(timeline, 18); // тик 19
            Check.True(!ChannelFree(io), "channel is not ready before the transfer deadline");
            Check.Equal(0, io.CompletedTransfers, "no transfer completed at tick 19");
            Check.Equal(ReleaseDeadlineNs, io.NextScheduledNanoseconds,
                "stale release is still scheduled at tick 20");

            AdvanceTicks(timeline, 1); // тик 20: момент устаревшего освобождения
            Check.True(!ChannelFree(io), "stale release must not raise readiness of a busy channel");
            Check.Equal(0, io.CompletedTransfers, "stale release completes no transfer");
            Check.Equal(TransferDeadlineNs, io.NextScheduledNanoseconds,
                "the transfer deadline remains the next device event");
            Check.Throws<InvalidOperationException>(() => io.WriteDevice(ControlPort, new Word48(StatusQueryCommand)),
                "pending exchange", "status query is still rejected while the transfer is pending");

            AdvanceTicks(timeline, 1); // тик 21: окончание новой передачи
            Check.True(ChannelFree(io), "transfer completion raises channel readiness");
            Check.Equal(1, io.CompletedTransfers, "the new transfer completes once");
            Check.True(io.NextScheduledNanoseconds is null, "no device event remains after completion");
            io.WriteDevice(ControlPort, new Word48(StatusQueryCommand));
            Check.Equal(GoodChannelStatus, io.ReadDevice(StatusPort).Value,
                "status query is accepted after the transfer completes");
        });

        runner.Add("DEF-009: stale disk release does not raise readiness during a track-header read", () =>
        {
            (SupervisorIoController io, _, HardwareTimeline timeline) = CreateIo();

            io.WriteDevice(ControlPort, new Word48(ReleaseCommand));
            AdvanceTicks(timeline, 1);
            io.WriteDevice(ControlPort, new Word48(SelectUnit0Command));
            io.WriteDevice(ControlPort, new Word48(ReadTrackHeaderCommand));
            Check.True(!ChannelFree(io), "track-header read clears channel readiness");

            AdvanceTicks(timeline, 19); // тик 20: момент устаревшего освобождения
            Check.True(!ChannelFree(io), "stale release must not raise readiness during a header read");
            Check.Equal(0, io.CompletedHeaderReads, "header read is still pending at tick 20");
            Check.Throws<InvalidOperationException>(() => io.WriteDevice(ControlPort, new Word48(StatusQueryCommand)),
                "pending exchange", "status query is rejected during the header read");

            AdvanceTicks(timeline, 1); // тик 21: окончание чтения заголовка
            Check.True(ChannelFree(io), "header read completion raises channel readiness");
            Check.Equal(1, io.CompletedHeaderReads, "the header read completes once");
            Check.True(io.NextScheduledNanoseconds is null, "no device event remains after the header read");
        });

        runner.Add("DEF-009: an ordinary disk release raises readiness after CompletionDelayTicks", () =>
        {
            (SupervisorIoController io, _, HardwareTimeline timeline) = CreateIo();

            io.WriteDevice(ControlPort, new Word48(ReleaseCommand));
            Check.True(!ChannelFree(io), "release clears channel readiness immediately");
            Check.Equal(ReleaseDeadlineNs, io.NextScheduledNanoseconds, "release is scheduled at tick 20");

            AdvanceTicks(timeline, 19);
            Check.True(!ChannelFree(io), "release does not raise readiness before its deadline");

            AdvanceTicks(timeline, 1);
            Check.True(ChannelFree(io), "release raises readiness at its deadline");
            Check.Equal(0, io.CompletedTransfers, "release completes no transfer");
            Check.True(io.NextScheduledNanoseconds is null, "no device event remains after the release");
            io.WriteDevice(ControlPort, new Word48(StatusQueryCommand));
            Check.Equal(EmptySelectionStatus, io.ReadDevice(StatusPort).Value,
                "status query after release reports the deselected channel");
        });

        runner.Add("DEF-009: a repeated disk release replaces the earlier pending release", () =>
        {
            (SupervisorIoController io, _, HardwareTimeline timeline) = CreateIo();

            io.WriteDevice(ControlPort, new Word48(ReleaseCommand));
            AdvanceTicks(timeline, 10);
            io.WriteDevice(ControlPort, new Word48(ReleaseCommand));
            Check.Equal(30 * TickNs, io.NextScheduledNanoseconds,
                "the repeated release reschedules its own deadline");

            AdvanceTicks(timeline, 10); // тик 20: прежний дедлайн отменён
            Check.True(!ChannelFree(io), "the cancelled release does not raise readiness");
            AdvanceTicks(timeline, 10); // тик 30: дедлайн повторного освобождения
            Check.True(ChannelFree(io), "the repeated release raises readiness at its deadline");
            Check.True(io.NextScheduledNanoseconds is null, "no device event remains after the release");
        });
    }

    private static (SupervisorIoController Io, MappedMemory Memory, HardwareTimeline Timeline) CreateIo()
    {
        var memory = new MappedMemory();
        var timeline = new HardwareTimeline();
        var io = new SupervisorIoController(memory, timeline);
        var image = new MemoryWord50[ZoneWords];
        Array.Fill(image, Number(0));
        image[8] = Number(ZoneDataWord);
        io.AttachDisk(ChannelIndex, image, readOnly: true);
        return (io, memory, timeline);
    }

    private static bool ChannelFree(SupervisorIoController io) =>
        (io.ReadRegister(InterruptRegister).Value & SupervisorIoController.Channel3Free) != 0;

    private static MemoryWord50 Number(ulong value) => MemoryWord50.Form(new Word48(value), true, true);

    private static void AdvanceTicks(HardwareTimeline timeline, ulong ticks) =>
        timeline.AdvanceTo(new HardwareInstant(timeline.Now.Nanoseconds + ticks * TickNs));
}
