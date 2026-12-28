using Besm6.Hardcore.Loading;
using Besm6.Hardcore.Machine;
using Besm6.Hardcore.Timing;

namespace Besm6.Hardcore.Checks;

/// <summary>
/// Регрессионные проверки DEF-008 (независимое ревью second-pass, TEST-06):
/// загрузка останавливается на первом провалившемся шаге — не патчит контрольную
/// сумму диска, не запускает диспетчер и отменяет отложенные callback'и устройств.
/// </summary>
internal static class BootFailureChecks
{
    public static void Register(CheckRunner runner)
    {
        runner.Add("native OS boot: failed program-9 stops Prepare before checksum patch and dispatcher", () =>
        {
            string? media = Repository.FindMediaDir();
            if (media == null)
                Check.Skip("media/os-dubna (disk9.bin) not found; set BESM6_OSDUBNA_IMAGES");

            var machine = HardcoreMachine.CreateNativeOs();
            var session = NativeOsBootSession.Create(machine, new NativeOsOptions { MediaDirectory = media });
            machine.NativeIo!.CompletionDelayTicks = 2_000_001;
            ulong checksumBefore = machine.Memory.PhysicalMemory.ReadRaw(NativeDubnaBoot.DiscChecksumWord).Data.Value;

            IReadOnlyList<NativeOsStep> steps = session.Prepare();

            Check.Equal(NativeOsPhase.Failed, session.Phase, "failed boot phase");
            string error = session.ErrorMessage ??
                throw new CheckFailedException("failed boot must report an error message");
            Check.Equal(3, steps.Count, "steps recorded up to the failed program-9");
            Check.True(error == steps[2].Error ||
                       error.Contains("program-9", StringComparison.Ordinal),
                $"error message must be the first cause or name the failed step, got: {error}");
            Check.Equal("power-on", steps[0].Name, "step 0");
            Check.Equal("clear-page-zero", steps[1].Name, "step 1");
            Check.True(steps[1].Success, "clear-page-zero must succeed");
            Check.Equal("program-9", steps[2].Name, "step 2");
            Check.True(!steps[2].Success, "program-9 must be marked failed");
            Check.True(session.Steps.All(step => step.Name != "dispatcher"), "dispatcher step must not run");
            Check.True(machine.Cpu.K != NativeDubnaBoot.DispatcherEntry, "dispatcher must not be started (K=0x200)");
            Check.Equal(checksumBefore,
                machine.Memory.PhysicalMemory.ReadRaw(NativeDubnaBoot.DiscChecksumWord).Data.Value,
                "disk checksum word must not be patched");
            Check.Equal(0, session.CompletedDrumTransfers, "no drum transfer may complete");

            // Отложенный callback барабана (2 000 001 тик) отменён и не должен сработать позже.
            Check.True(machine.NativeIo.NextScheduledNanoseconds is null,
                "no pending device events may remain after failed boot");
            machine.Timeline.AdvanceTo(new HardwareInstant(1_000_000_000_000UL));
            Check.Equal(0, session.CompletedDrumTransfers, "cancelled drum transfer must not complete later");
            Check.Equal(checksumBefore,
                machine.Memory.PhysicalMemory.ReadRaw(NativeDubnaBoot.DiscChecksumWord).Data.Value,
                "disk checksum word must stay untouched");
            Check.Equal(NativeOsPhase.Failed, session.Phase, "phase must stay Failed");

            // Повторный Prepare после провала не перезапускает шаги.
            IReadOnlyList<NativeOsStep> again = session.Prepare();
            Check.Equal(3, again.Count, "repeated Prepare must not re-run failed boot");
            Check.Equal(0, session.CompletedDrumTransfers, "repeated Prepare must not schedule transfers");
        });
    }
}
