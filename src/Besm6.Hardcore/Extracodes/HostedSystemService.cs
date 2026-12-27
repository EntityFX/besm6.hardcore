using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Cpu;

namespace Besm6.Hardcore.Extracodes;

/// <summary>
/// Системные экстракоды E63, E65, E67, E72, E75, E76 (порт эталона).
/// </summary>
internal sealed class HostedSystemService
{
    private readonly IRegisterOps _cpu;
    private readonly IMemory _memory;
    private const int M14 = 14;

    private static readonly long[] AllToIso =
    {
        0xF00F00300000L,
        0xF10F5B312001L,
        0xF20F7E326202L,
        0xF30F00336303L,
        0xF40F00346404L,
        0xF55D00356605L,
        0xF61400366706L,
        0xF70F00376907L,
        0xF80F00382E08L,
        0xF90F24390009L,
        0x4E0F002B2A0AL,
        0x600F002D6A0BL,
        0x610F212F6C0CL,
        0x6B0F0000710DL,
        0x4B4E0000760EL,
        0x404F00002F0FL,
        0xC51B2A0D3010L,
        0x6F0F000A3111L,
        0x4D0F5D1E3212L,
        0x5D0F00183313L,
        0x5C0F00003414L,
        0x7E0F7E003515L,
        0x5E115D003616L,
        0x4A1000203717L,
        0x5A1C005E3818L,
        0x5C5E002A3919L,
        0x7D540000781AL,
        0x7D1A00003A1BL,
        0x7B520000701CL,
        0x4C5500002D1DL,
        0x6E5000112B1EL,
        0x7A530014791FL,
        0xC10FA0417A20L,
        0xBA5B4B624121L,
        0xC25C51424222L,
        0xBF1C55674323L,
        0xBC57E0644424L,
        0xC5564A454525L,
        0xEC5157764626L,
        0xFA1A417A4727L,
        0xCB1258694828L,
        0xCC13466A4929L,
        0xD219594B4A2AL,
        0xCE0A536C4B2BL,
        0xD40D424D4C2CL,
        0xC80B44484D2DL,
        0xD60E5A4F4E2EL,
        0xDC0C45704F2FL,
        0xD70056505030L,
        0xC30143435131L,
        0xE30250545232L,
        0xE80349595333L,
        0xBE0447665434L,
        0xE70552585535L,
        0xBB064C635636L,
        0xFE070A7E5737L,
        0xFB084D7B5838L,
        0xFD094E7D5939L,
        0xEF1F48795A3AL,
        0xEE1620787B3BL,
        0xFC1D4F7C7C3CL,
        0xB8150D607D3DL,
        0xDD1E54717E3EL,
        0xC411C000603FL,
        0xC65EA05D0040L,
        0xC7204B2C0041L,
        0xC922712E0042L,
        0xD13159000043L,
        0xD33FE0400044L,
        0xD5256A280045L,
        0xD84042290046L,
        0xD94141000047L,
        0xE22D783B0048L,
        0xE442665B0049L,
        0xE5437920004AL,
        0xE62A433D004BL,
        0xE944623E004CL,
        0xE02C6400004DL,
        0xC0457A00004EL,
        0xD02E4500004FL,
        0x6A3076000050L,
        0x5046630A0051L,
        0x5B4770180052L,
        0x5F48691A0053L,
        0x7A3267000054L,
        0x7E4950000055L,
        0x6C4A6C000056L,
        0x5B4B0A200057L,
        0x6A354D5F0058L,
        0x6033483F0059L,
        0x6D4C5800005AL,
        0x4F172000005BL,
        0x7F4D4F00005CL,
        0xEE180D00005DL,
        0x7C595400005EL,
        0x7D5AC000005FL,
        0x403DA0000060L,
        0x402028250041L,
        0x402131570062L,
        0x403637470063L,
        0x4024E0440064L,
        0x4025603A0045L,
        0x403432560066L,
        0x40232D5A0067L,
        0x40352F490058L,
        0x40287C4A0069L,
        0x40293600006AL,
        0x402A274C004BL,
        0x402B1E00006CL,
        0x402C184E004DL,
        0x402D2B000048L,
        0x402E3300004FL,
        0x402F3D520070L,
        0x403E3A530071L,
        0x403030000050L,
        0x403138550043L,
        0x40327B460054L,
        0x4033343C0059L,
        0x402629230076L,
        0x40220A000042L,
        0x403B2E270078L,
        0x403A2C270079L,
        0x40277D21007AL,
        0x40382026007BL,
        0x403C3900007CL,
        0x40390D24007DL,
        0x40373551007EL,
        0x400FC000007FL,
    };

    public HostedSystemService(IRegisterOps cpu, IMemory memory)
    {
        _cpu = cpu;
        _memory = memory;
    }

    // E63: запросы ОС Дубны.
    public void E63()
    {
        var cpu = _cpu;
        long addr = cpu.GetM(M14) & 0x7FFF;
        switch (addr)
        {
            case 1:
                cpu.SetA(206L);
                return;
            case 3:
                return;
            case 4:
                cpu.SetA(206L);
                return;
            case 7:
                cpu.SetA(5L << 33);
                return;
            case 322:
                cpu.SetA(1024L);
                return;
            case 324:
                cpu.SetA(0L);
                return;
            case 379:
                cpu.SetA(2048L);
                return;
            case 381:
                cpu.SetA(2560L);
                return;
            case 450:
                cpu.SetA(0);
                return;
            case 452:
                cpu.SetA(1L << 43);
                return;
            case 496:
                cpu.SetA(1536L);
                return;
            case 497:
                cpu.SetA(1536L);
                return;
            case 501:
                cpu.SetA(116888797660524L);
                return;
            case 502:
                cpu.SetA(87149724850530L);
                return;
            case 1024:
                cpu.SetA(342391L);
                return;
            case 1536:
                cpu.SetA(0);
                return;
            case 1537:
                cpu.SetA(0);
                return;
            case 1544:
                cpu.SetA(0);
                return;
            case 1545:
                cpu.SetA(0);
                return;
            case 2048:
                cpu.SetA(0);
                return;
            case 12273:
                return;
            default:
                throw new ProcessorException($"Unimplemented extracode *63 {Convert.ToString(addr, 8)}");
        }
    }

    // E65: выключатели пульта.
    public void E65()
    {
        var cpu = _cpu;
        long addr = cpu.GetM(M14) & 0x7FFF;
        switch (addr)
        {
            case 1:
            case 2:
            case 3:
            case 4:
            case 5:
            case 6:
            case 7:
                cpu.SetA(0);
                return;
            case 322:
                cpu.SetA(1024L);
                return;
            case 342:
                cpu.SetA(3072L);
                return;
            case 368:
                cpu.SetA(2560L);
                return;
            case 372:
                cpu.SetA(512L);
                return;
            case 381:
                cpu.SetA(4608L);
                return;
            case 382:
                cpu.SetA(3584L);
                return;
            case 496:
                cpu.SetA(0x800000600L);
                return;
            case 497:
                cpu.SetA(2048L);
                return;
            case 498:
                cpu.SetA(4096L);
                return;
            case 500:
                cpu.SetA(0x82828F5C28F6L);
                return;
            case 502:
                cpu.SetA(0x4F4320645962L);
                return;
            case 514:
                cpu.SetA(233475L);
                return;
            case 1024:
                cpu.SetA(0);
                return;
            case 1536:
                cpu.SetA(0);
                return;
            case 1537:
                cpu.SetA(0);
                return;
            case 1541:
                cpu.SetA(0);
                return;
            case 2048:
                cpu.SetA(0);
                return;
            case 2561:
                cpu.SetA(0);
                return;
            case 4608:
            case 4609:
            case 4610:
            case 4611:
            case 4612:
            case 4613:
            case 4614:
            case 4615:
            case 4616:
            case 4617:
            case 4618:
            case 4619:
            case 4620:
            case 4621:
            case 4622:
            case 4623:
                cpu.SetA(0);
                return;
            default:
                if (addr >= 448 && addr < 496)
                {
                    cpu.SetA((ulong)(1L << ((int)(495 - addr))));
                    return;
                }

                if (addr >= 3072 && addr < 3072 + 128)
                {
                    cpu.SetA((ulong)AllToIso[(int)(addr - 3072)]);
                    return;
                }

                throw new ProcessorException($"Unimplemented extracode *65 {Convert.ToString(addr, 8)}");
        }
    }

    // E67: отладка (jump/watchpoint).
    public void E67()
    {
        var cpu = _cpu;
        ulong word = (ulong)_memory.Read((uint)(cpu.GetM(M14) & 0x7FFF)).Value;
        uint xfer = (uint)(word >> 24) & 0x7FFF;
        bool printInfo = ((word >> 23) & 1) != 0;
        uint mode = (uint)(word >> 20) & 3;
        uint watch = (uint)word & 0x7FFF;
        uint cont = cpu.K;
        if (cpu is Processor processor)
            processor.ArmDebugWatch(xfer, printInfo, mode, watch, cont);
        else
            cpu.K = xfer;
    }

    // E72: страницы памяти.
    public void E72()
    {
        uint addr = _cpu.GetM(M14) & 0x7FFF;
        if (addr == 4 || addr >= 8)
            return;
        throw new ProcessorException($"Unimplemented extracode *72 {Convert.ToString(addr, 8)}");
    }

    // E75: запись A в память.
    public void E75()
    {
        var cpu = _cpu;
        long addr = cpu.GetM(M14) & 0x7FFF;
        if (addr > 0)
        {
            _memory.Write((uint)addr, cpu.A);
            if (addr == 16)
                cpu.InterceptCount = 1;
        }
    }

    // E76: рутины ядра.
    public void E76()
    {
        var cpu = _cpu;
        long addr = cpu.GetM(M14) & 0x7FFF;
        if (addr == 0 || addr == 1)
            return;
        if (addr >= 10)
            return;
        throw new ProcessorException($"Unimplemented extracode *76 {Convert.ToString(addr, 8)}");
    }
}
