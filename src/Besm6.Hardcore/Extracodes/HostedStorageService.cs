using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Cpu;
using Besm6.Hardcore.Storage;

namespace Besm6.Hardcore.Extracodes;

/// <summary>
/// E57 (ленты/файлы) и E70 (диск/барабан), порт эталона.
/// </summary>
internal sealed class HostedStorageService
{
    private readonly IRegisterOps _cpu;
    private readonly IMemory _memory;
    private readonly HostedStorageBindings _tapes;
    private const int M16 = 14;
    private int _mappedDrum = -1;
    private TapeImage? _physIoDisk;

    public HostedStorageService(IRegisterOps cpu, IMemory memory, HostedStorageBindings tapes)
    {
        _cpu = cpu;
        _memory = memory;
        _tapes = tapes;
    }

    public void MapDrumToDisk(int drum, int diskUnit, TapeImage disk)
    {
        _mappedDrum = drum;
        _physIoDisk = new TapeImage(disk.VolumeId, (byte[])disk.Data.Clone(), readOnly: false);
    }

    // ─── E57: монтаж лент / файлов ──────────────────────────────────────────
    public void E57()
    {
        var cpu = _cpu;
        long addr = cpu.GetM(M16) & 0x7FFF;
        switch (addr)
        {
            case 0:
                cpu.SetA(Besm6Math.Floor(cpu.A.Value));
                return;
            case 2: // Calcomp plotter вне MVP.
                cpu.SetA(0);
                return;
            case 3:
                return;
            case 5:
                cpu.SetA(0);
                return;
            case 7:
                throw new ProcessorException("E57: Task paused waiting for tape");
        }

        if (addr == 32767)
        {
            E57File();
            return;
        }

        if (addr >= 8)
        {
            const long E57_WRITE = 64;
            const long E57_READY = 32;
            const long E57_ASSIGN = 1024;
            const long E57_RELEASE = 2048;
            if ((addr & E57_ASSIGN) != 0)
            {
                long tapeIdAssign = (long)cpu.A.Value;
                int diskUnit = (int)(cpu.GetM(13) & 0x7F);
                bool writePermit = (addr & E57_WRITE) != 0;
                bool ok = _tapes.MountTapeWithMode != null
                    ? _tapes.MountTapeWithMode(tapeIdAssign, diskUnit, writePermit)
                    : _tapes.MountTape(tapeIdAssign, diskUnit);
                if (!ok)
                    throw new ProcessorException($"E57 ASSIGN: cannot mount tape 0x{tapeIdAssign:X} on unit {diskUnit}");
                cpu.SetA((ulong)diskUnit);
                return;
            }

            if ((addr & E57_RELEASE) != 0)
            {
                if ((addr & E57_READY) == 0)
                    _tapes.ReleaseTapes((long)cpu.A.Value);
                cpu.SetA(0);
                return;
            }

            long tapeIdFind = (long)cpu.A.Value;
            int unit = _tapes.FindTape(tapeIdFind);
            cpu.SetA((ulong)unit);
            return;
        }

        throw new ProcessorException($"E57: unimplemented extracode *57 {Convert.ToString((int)addr, 8)}");
    }

    private void E57File()
    {
        const ulong keyValue = 0xD38EA0800000UL;
        const ulong keyMask = 0xFFFFE0F00000UL;
        const ulong discLocal = 0xB2F8E1B00000UL;
        const ulong discHome = 0xA2FB65000000UL;
        const ulong discTmp = 0xD2DC00000000UL;
        const ulong bit48 = 1UL << 47;
        const int noAccess = 8;
        const int notFound = 16;
        var cpu = _cpu;
        ulong request = cpu.A.Value;
        if ((request & keyMask) != keyValue)
            throw new ProcessorException("Wrong access key in *57 77777");
        int infoAddr = (int)(request & 0x7FFF);
        int operation = (int)((request >> 15) & 0x1F);
        ulong Read(int address) => _memory.Read((uint)(address & 0x7FFF)).Value;
        void Write(int address, ulong value) => _memory.Write((uint)(address & 0x7FFF), new Word48(value));
        switch (operation)
        {
            case 0: // VOLUME_OPEN
            {
                ulong disc = Read(infoAddr + 1) & 0xFFFFFFFFF000UL;
                if (disc != discLocal && disc != discHome && disc != discTmp)
                    throw new ProcessorException($"Unsupported disc name: 0x{disc:X12}");
                cpu.SetA(0);
                return;
            }
            case 1:
                throw new ProcessorException("Extracode *57 77777: operation 'Release Volume' not supported yet");
            case 2: // FILE_SEARCH
            {
                ulong disc = Read(infoAddr);
                for (int address = infoAddr + 1; ; address += 4)
                {
                    if (Read(address) == bit48)
                        break;
                    ulong fileName = Read(address + 1);
                    ulong reply = Read(address + 2);
                    bool writeMode = ((reply >> 29) & 1) != 0;
                    uint offset = _tapes.FileSearch(disc, fileName, writeMode);
                    int error = offset == 0 ? (writeMode ? noAccess : notFound) : 0;
                    reply &= ~((1UL << 29) - 1);
                    reply &= ~(0x3FUL << 42);
                    reply |= offset & ((1U << 29) - 1U);
                    reply |= (ulong)error << 42;
                    Write(address + 2, reply);
                }
                cpu.SetA(0);
                return;
            }
            case 3: // FILE_OPEN
            {
                for (int address = infoAddr + 1; ; address++)
                {
                    ulong item = Read(address);
                    if (item == 0)
                        break;
                    uint offset = (uint)(item & ((1UL << 29) - 1));
                    bool writeMode = ((item >> 29) & 1) != 0;
                    int unit = (int)((item >> 36) & 0x3F);
                    int error = _tapes.FileMount(unit, offset, writeMode, 0);
                    item = (item & ~(0x3FUL << 42)) | ((ulong)(error & 0x3F) << 42);
                    Write(address, item);
                }
                cpu.SetA(0);
                return;
            }
            case 4: // SCRATCH_OPEN
            {
                for (int address = infoAddr; ; address++)
                {
                    ulong item = Read(address);
                    if (item == 0)
                        break;
                    int size = (int)(item & 0x1F);
                    int unit = (int)((item >> 36) & 0x3F);
                    _tapes.ScratchMount(unit, size * 32);
                }
                cpu.SetA(0);
                return;
            }
            case 5:
                throw new ProcessorException("Extracode *57 77777: operation 'Release File' not supported yet");
            case 6:
                throw new ProcessorException("Extracode *57 77777: operation 'Release All' not supported yet");
            case 31:
                throw new ProcessorException("Extracode *57 77777: operation 'Change File Status' not supported yet");
            default:
                throw new ProcessorException($"Extracode *57 77777: unknown operation {Convert.ToString(operation, 8)}");
        }
    }

    // ─── E70: disk/drum I/O ─────────────────────────────────────────────────
    public void E70()
    {
        var cpu = _cpu;
        long execAddr = cpu.GetM(M16) & 0x7FFF;
        long ctrl = (execAddr == 0) ? (long)cpu.A.Value : (long)_memory.Read((uint)execAddr).Value;
        bool isRead = (ctrl & (1L << 39)) != 0;
        int unit = (int)((ctrl >> 12) & 0x3F);
        int page = (int)((ctrl >> 30) & 0x1F);

        if (unit >= 24 && unit < 56)
        {
            if ((ctrl & (1L << 40)) != 0)
                return;
            int zone = (int)(ctrl & 0xFFF);
            int memAddr = page << 10;
            TapeImage? disk = _tapes.DiskByUnit(unit);
            if (disk == null)
            {
                _tapes.MountTape(0, unit);
                disk = _tapes.DiskByUnit(unit);
                if (disk == null)
                    throw new ProcessorException($"E70: disk unit 0{Convert.ToString(unit, 8)} not mounted");
            }

            if (isRead)
                disk.ReadToMemory(_memory, (uint)zone, 0, memAddr, 1024);
            else
                disk.WriteFromMemory(_memory, (uint)zone, 0, memAddr, 1024);
        }
        else
        {
            int tract = (int)(ctrl & 0x1F);
            int sector = (int)((ctrl >> 6) & 0x3);
            int paragraph = (int)((ctrl >> 24) & 0x3);
            bool physIo = (ctrl & (1L << 38)) != 0;
            bool sectIo = (ctrl & (1L << 47)) != 0;
            bool rawSect = (ctrl & (1L << 35)) != 0;
            int memAddr = page << 10;
            if (sectIo)
                memAddr += paragraph << 8;
            if (rawSect && sectIo)
            {
                int raw = (int)(ctrl & 0xFFF);
                sector = raw & 3;
                tract = (raw >> 2) & 31;
            }

            int thisDrum = unit & 31;
            if (physIo && _mappedDrum >= 0 && thisDrum >= _mappedDrum)
            {
                if (_physIoDisk != null)
                {
                    int diskZone = tract + (thisDrum - _mappedDrum) * 32;
                    if (!sectIo)
                    {
                        if (isRead)
                            _physIoDisk.ReadToMemory(_memory, (uint)diskZone, 0, memAddr, 1024);
                        else
                            _physIoDisk.WriteFromMemory(_memory, (uint)diskZone, 0, memAddr, 1024);
                    }
                    else
                    {
                        if (isRead)
                            _physIoDisk.ReadToMemory(_memory, (uint)diskZone, (uint)sector, memAddr, 256);
                        else
                            _physIoDisk.WriteFromMemory(_memory, (uint)diskZone, (uint)sector, memAddr, 256);
                    }
                }
                return;
            }

            int nwords = sectIo ? 256 : 1024;
            TapeImage? drum = _tapes.DrumByUnit(thisDrum);
            if (drum == null)
                throw new ProcessorException($"E70: drum unit 0{Convert.ToString(thisDrum, 8)} not available");
            if (isRead)
                drum.ReadToMemory(_memory, (uint)tract, sectIo ? (uint)sector : 0, memAddr, nwords);
            else
                drum.WriteFromMemory(_memory, (uint)tract, sectIo ? (uint)sector : 0, memAddr, nwords);
        }
    }
}
