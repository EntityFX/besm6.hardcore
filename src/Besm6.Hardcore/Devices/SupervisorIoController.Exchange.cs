using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Cpu;
using Besm6.Hardcore.Memory;
using Besm6.Hardcore.Timing;
using System.Buffers.Binary;
using System.Numerics;

namespace Besm6.Hardcore.Devices;

public sealed partial class SupervisorIoController
{
    private readonly DiskImage?[] _disks = new DiskImage?[64];
    private readonly DiskImage?[] _drums = new DiskImage?[2];
    private readonly HardwareEventToken?[] _drumPending = new HardwareEventToken?[2];
    private readonly HardwareEventToken?[] _diskReleasePending = new HardwareEventToken?[2];
    private readonly Channel[] _channels = [new() { Unit = 0 }, new() { Unit = 32 }];
    private uint _diskErrors;
    private uint _drumErrors;
    private bool _msDrumsFromDisk;
    private int _msDiskUnit = 3;
    private int _msDiskPreblocks = 4;
    private MemoryWord50[]? _msDrumImage;
    private bool _msDrumReadOnly;

    public bool MsDrumsFromDisk => _msDrumsFromDisk;
    public int MsDiskUnit => _msDiskUnit;
    public int MsDiskPreblocks => _msDiskPreblocks;

    public void EnableMsDrumsFromDisk(int diskUnit, int diskPreblocks = 4)
    {
        ValidateUnit(diskUnit);
        if (diskPreblocks < 0) throw new ArgumentOutOfRangeException(nameof(diskPreblocks));
        _msDiskUnit = diskUnit;
        _msDiskPreblocks = diskPreblocks;
        _msDrumsFromDisk = true;
        _msDrumImage = null;
        _msDrumReadOnly = false;
    }

    public void DisableMsDrumsFromDisk()
    {
        _msDrumsFromDisk = false;
        _msDrumImage = null;
        _msDrumReadOnly = false;
    }

    public void EnableMsDrumsFromDrum(int sourceController)
    {
        ValidateDrum(sourceController);
        DiskImage source = _drums[sourceController] ??
            throw new InvalidOperationException("MS source drum is not attached.");
        _msDrumImage = source.Words;
        // Право записи MS-образа — по исходному барабану, а не по барабану
        // контроллера 0, через который идёт обмен (DEF-001).
        _msDrumReadOnly = source.ReadOnly;
        _msDrumsFromDisk = true;
    }

    public void AttachDisk(int unit, ReadOnlySpan<MemoryWord50> words, bool readOnly = true)
    {
        ValidateUnit(unit);
        if (_channels[unit / 32].Pending is not null)
            throw new InvalidOperationException("Cannot replace a disk during an exchange.");
        if (words.Length == 0 || words.Length % ZoneWords != 0)
            throw new ArgumentException("A disk image consists of zones of eight service words and 1024 data words.", nameof(words));
        _disks[unit] = new(words.ToArray(), readOnly);
    }

    public void AttachDiskImage(int unit, ReadOnlySpan<byte> bytes, bool readOnly = true,
        bool allowZeroParityClass = false)
    {
        if (bytes.Length == 0 || bytes.Length % (ZoneWords * 8) != 0)
            throw new ArgumentException("Invalid disk image length.", nameof(bytes));
        AttachDisk(unit, DecodeImage(bytes, allowZeroParityClass), readOnly);
    }

    public MemoryWord50[] SnapshotDisk(int unit)
    {
        ValidateUnit(unit);
        return (_disks[unit] ?? throw new InvalidOperationException("Disk is not attached.")).Words.ToArray();
    }

    public void AttachDrum(int controller, ReadOnlySpan<MemoryWord50> words, bool readOnly = false)
    {
        ValidateDrum(controller);
        if (_drumPending[controller] is not null)
            throw new InvalidOperationException("Cannot replace a drum during an exchange.");
        if (words.Length != 256 * ZoneWords)
            throw new ArgumentException("The selected drum controller addresses 256 zones.", nameof(words));
        _drums[controller] = new(words.ToArray(), readOnly);
        RaiseInterrupts(controller == 0 ? Drum1Free : Drum2Free);
    }

    public void AttachDrumImage(int controller, ReadOnlySpan<byte> bytes, bool readOnly = false,
        bool allowZeroParityClass = false)
    {
        ValidateDrum(controller);
        if (bytes.Length == 0 || bytes.Length != 256 * ZoneWords * 8)
            throw new ArgumentException("A drum image must contain exactly 256 zones.", nameof(bytes));
        AttachDrum(controller, DecodeImage(bytes, allowZeroParityClass), readOnly);
    }

    private static MemoryWord50[] DecodeImage(ReadOnlySpan<byte> bytes, bool allowZeroParityClass)
    {
        var words = new MemoryWord50[bytes.Length / 8];
        for (int i = 0; i < words.Length; i++)
        {
            ulong value = BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(i * 8, 8));
            ulong tag = value >> 48;
            if (tag is not (1 or 2) && !(allowZeroParityClass && tag == 0))
                throw new ArgumentException($"Unsupported parity class at word {i}.", nameof(bytes));
            bool commandClass = tag == 1;
            words[i] = MemoryWord50.Form(new(value), !commandClass, !commandClass);
        }
        return words;
    }

    public MemoryWord50[] SnapshotDrum(int controller)
    {
        ValidateDrum(controller);
        return (_drums[controller] ?? throw new InvalidOperationException("Drum is not attached.")).Words.ToArray();
    }

    private void SetupDisk(int index, uint command)
    {
        var channel = _channels[index];
        if (channel.Pending is not null)
            throw new InvalidOperationException("Disk channel already has a pending exchange.");
        uint block = (command & 0x7800000) >> 8;
        uint page = (command & ((command & PageMode) != 0 ? 0x1F000U : 0x1F800U)) >> 2;
        uint address = block | page;
        uint length = (command & PageMode) != 0 ? 1024U : 512U;
        if (address + length > _memory.PhysicalMemory.CapacityWords)
            throw new ArgumentOutOfRangeException(nameof(command), "The memory configuration cannot address this DMA range.");
        channel.Command = command;
        channel.Memory = address;
        channel.Format = false;
        _diskErrors &= ~FailureMask(index);
        _interrupts &= ~ReadyMask(index);
    }

    private void ControlDisk(int index, uint command)
    {
        var channel = _channels[index];
        if (channel.Pending is not null)
            throw new InvalidOperationException("Disk channel already has a pending exchange.");
        if ((command & 0x800) != 0)
        {
            BeginTransfer(index, (int)((command >> 1) & 1023), (int)(command & 1));
        }
        else if ((command & 0x400) != 0)
        {
            uint mask = command & 255;
            if (mask == 0)
            {
                channel.Unit = -1;
                return;
            }
            channel.Unit = index * 32 + channel.Group * 8 + BitOperations.Log2(mask);
            if (Environment.GetEnvironmentVariable("BESM6_TRACE_IO") is not null)
                Console.Error.WriteLine($"[disk-unit] ch={index} cmd=0{Convert.ToString(command, 8)} grp={channel.Group} mask={mask} unit={channel.Unit} exists={SelectedDisk(channel) is not null}");
            if (SelectedDisk(channel) is null) _diskErrors |= FailureMask(index);
            RaiseInterrupts(ReadyMask(index));
        }
        else if ((command & 0x100) != 0)
        {
            if ((command & 0x3FC) == 0x300)
            {
                channel.Group = (int)(command & 3);
                channel.Unit = -1;
            }
            RaiseInterrupts(ReadyMask(index));
        }
        else if (command == 0x1228)
        {
            channel.Group = 0;
            channel.Unit = -1;
            _interrupts &= ~ReadyMask(index);
            Cancel(_diskReleasePending[index]);
            int generation = channel.Generation;
            _diskReleasePending[index] = ScheduleTicks(_completionDelayTicks, () =>
            {
                _diskReleasePending[index] = null;
                // DEF-009: освобождение публикует готовность только для того же поколения
                // операций канала и только если канал не занят новой операцией (передачей
                // или чтением заголовка); устаревший callback не делает ничего.
                if (channel.Generation != generation || channel.Pending is not null) return;
                RaiseInterrupts(ReadyMask(index));
            });
        }
        else
        {
            switch (command & 63)
            {
                case 6:
                case 0: case 1: case 2: case 3: case 4: case 35: case 36: case 40:
                    break;
                case 5: channel.Format = true; break;
                case 8: channel.Status = 0; break;
                case 9:
                    channel.Status = channel.Unit < 0 ? ~0u :
                        SelectedDisk(channel) is null ? 0 : GoodStatus & 4095;
                    break;
                case 25:
                    if (channel.Unit < 0) break;
                    channel.Status = SelectedDisk(channel) is { } disk ?
                        (GoodStatus >> 12) | (disk.ReadOnly ? 0x80u : 0u) : 0x200u;
                    break;
                case 7: case 39: ReadTrackHeader(index); break;
                default: throw Unsupported("disk control", command);
            }
        }
    }

    private DiskImage? SelectedDisk(Channel channel) =>
        channel.Unit < 0 ? null : _disks[channel.Unit];

    private void BeginTransfer(int index, int zone, int half)
    {
        var channel = _channels[index];
        var image = SelectedDisk(channel);
        if (image is null || zone >= image.Words.Length / ZoneWords ||
            ((channel.Command & ReadOperation) == 0 && image.ReadOnly))
        {
            if (Environment.GetEnvironmentVariable("BESM6_TRACE_IO") is not null)
                Console.Error.WriteLine($"[disk-fail] ch={index} unit={channel.Unit} zone={zone} read={(channel.Command & ReadOperation) != 0} image={image is not null}");
            _diskErrors |= FailureMask(index);
            return;
        }
        uint command = channel.Command;
        if (Environment.GetEnvironmentVariable("BESM6_TRACE_IO") is not null)
            Console.Error.WriteLine($"[disk-xfer] ch={index} unit={channel.Unit} zone={zone} half={half} read={(command & ReadOperation) != 0} page={(command & PageMode) != 0}");
        channel.Zone = zone;
        channel.Half = half;
        uint address = channel.Memory;
        bool page = (command & PageMode) != 0;
        bool read = (command & ReadOperation) != 0;
        DiskTransfer?.Invoke(index, zone, address, read);
        bool serviceOnly = (command & SystemDataOnly) != 0;
        int count = page ? 1024 : 512;
        int serviceCount = page ? 8 : 4;
        int serviceOffset = zone * ZoneWords + (page ? 0 : half * 4);
        int dataOffset = zone * ZoneWords + 8 + (page ? 0 : half * 512);
        uint serviceAddress = (uint)(index == 0 ? 24 : 32) + (uint)(page ? 0 : half * 4);
        _interrupts &= ~ReadyMask(index);
        channel.Generation++; // новый обмен отменяет актуальность отложенного освобождения (DEF-009)
        bool transferDone = false, delayDone = false, finished = false;
        void Finish()
        {
            if (finished) return;
            finished = true;
            channel.Pending = null;
            CompletedTransfers++;
            RaiseInterrupts(ReadyMask(index));
        }
        void Abort()
        {
            if (finished) return;
            finished = true;
            channel.Pending = null;
        }
        if (!read && channel.Format)
        {
            transferDone = true;
        }
        else
        {
            TransferMedia(read, image.Words, serviceOffset, serviceCount, serviceAddress,
                dataOffset, read && serviceOnly ? 0 : count, address, () =>
                {
                    transferDone = true;
                    if (delayDone) Finish();
                }, Abort);
        }
        if (!finished && channel.Pending is null)
            channel.Pending = ScheduleTicks(_completionDelayTicks, () =>
            {
                channel.Pending = null;
                delayDone = true;
                if (transferDone) Finish();
            });
    }

    private void ReadTrackHeader(int index)
    {
        var channel = _channels[index];
        if (SelectedDisk(channel) is null)
        {
            _diskErrors |= FailureMask(index);
            return;
        }
        int absoluteHead = channel.Zone * 2 + channel.Half;
        uint addressCode = (uint)((absoluteHead / 10 << 20) | (absoluteHead % 10 << 16));
        if (channel.Zone >= 1000) addressCode |= 1U << 29;
        uint a = addressCode >> 12, b = addressCode >> 24;
        while (b != 0) { uint carry = a & b; a ^= b; b = carry >> 1; }
        addressCode |= ~a & 4095;
        ulong[] header = [0xF04000000000UL | (ulong)addressCode << 8, 0x7E0,
            0x100000003FFFUL | (ulong)addressCode << 14, Word48.Mask48];
        var words = new MemoryWord50[4];
        for (int i = 0; i < 4; i++)
        {
            ulong comb = 0;
            for (int column = 0; column < 5; column++)
                for (int row = 0; row < 9; row++)
                    comb |= ((header[i] >> (column * 9 + row)) & 1) << (column + row * 5);
            words[i] = MemoryWord50.Form(new(comb), true, true);
        }
        uint serviceAddress = (uint)(index == 0 ? 24 : 32) + (uint)(channel.Half * 4);
        _diskErrors &= ~FailureMask(index);
        _interrupts &= ~ReadyMask(index);
        channel.Generation++; // новое чтение заголовка отменяет актуальность освобождения (DEF-009)
        bool transferDone = false, delayDone = false, finished = false;
        void Finish()
        {
            if (finished) return;
            finished = true;
            channel.Pending = null;
            CompletedHeaderReads++;
            RaiseInterrupts(ReadyMask(index));
        }
        void Abort()
        {
            if (finished) return;
            finished = true;
            channel.Pending = null;
        }
        TransferMedia(true, words, 0, 4, serviceAddress, 0, 0, 0, () =>
        {
            transferDone = true;
            if (delayDone) Finish();
        }, Abort);
        if (!finished && channel.Pending is null)
            channel.Pending = ScheduleTicks(_completionDelayTicks, () =>
            {
                channel.Pending = null;
                delayDone = true;
                if (transferDone) Finish();
            });
    }

    private void TransferDrum(int controller, uint command)
    {
        if (_drumPending[controller] is not null)
            throw new InvalidOperationException("Drum channel already has a pending exchange.");
        if ((command & 0x400000) != 0 || ((command & ReadOperation) == 0 && (command & 0x200000) != 0))
            throw new NotSupportedException($"Drum overlay or malformed-parity write is unsupported: 0{Convert.ToString(command, 8)}.");
        bool page = (command & PageMode) != 0;
        bool read = (command & ReadOperation) != 0;
        bool serviceOnly = (command & SystemDataOnly) != 0;
        uint address = (command & (page ? 0x1F000U : 0x1FC00U)) >> 2 | (command & 0x7800000) >> 8;
        uint count = page ? 1024U : 256U;
        if (address + count > _memory.PhysicalMemory.CapacityWords)
            throw new ArgumentOutOfRangeException(nameof(command), "The memory configuration cannot address this DMA range.");
        int zone = (int)((command & 0x3FC) >> 2);
        int sector = page ? 0 : (int)(command & 3);
        int serviceCount = page ? 8 : 2;
        MemoryWord50[]? image;
        int serviceOffset, dataOffset;
        bool readOnly = false;
        if (_msDrumImage is not null && controller == 0 && zone <= 0x7F)
        {
            image = _msDrumImage;
            readOnly = _msDrumReadOnly;
            serviceOffset = zone * ZoneWords + sector * 2;
            dataOffset = zone * ZoneWords + 8 + sector * 256;
        }
        else if (_msDrumsFromDisk && controller == 0 && zone <= 0x7F)
        {
            DiskImage? disk = _disks[_msDiskUnit];
            if (disk is null)
            {
                _drumErrors |= controller == 0 ? 64U : 32U;
                return;
            }
            image = disk.Words;
            readOnly = disk.ReadOnly;
            int diskZone = _msDiskPreblocks + zone;
            serviceOffset = diskZone * ZoneWords + sector * 2;
            dataOffset = diskZone * ZoneWords + 8 + sector * 256;
        }
        else
        {
            DiskImage? drum = _drums[controller];
            image = drum?.Words;
            readOnly = drum?.ReadOnly ?? false;
            serviceOffset = zone * ZoneWords + sector * 2;
            dataOffset = zone * ZoneWords + 8 + sector * 256;
        }
        uint serviceAddress = (uint)(controller == 0 ? 8 : 16) + (uint)(sector * 2);
        uint failure = controller == 0 ? 64U : 32U;
        if (Environment.GetEnvironmentVariable("BESM6_TRACE_IO") is not null)
            Console.Error.WriteLine($"[drum-xfer] ctrl={controller} zone={zone} read={read} addr={address:X}");
        DrumTransfer?.Invoke(controller, zone, address, read);
        // Право доступа — к фактически выбранному носителю (MS-образ/диск/прямой барабан).
        if (image is null || (!read && readOnly))
        {
            if (Environment.GetEnvironmentVariable("BESM6_TRACE_IO") is not null)
                Console.Error.WriteLine($"[drum-fail] ctrl={controller} zone={zone} read={read} image={image is not null} readOnly={readOnly}");
            _drumErrors |= failure;
            return;
        }
        ulong ready = controller == 0 ? Drum1Free : Drum2Free;
        _drumErrors &= ~failure;
        _interrupts &= ~ready;
        bool transferDone = false, delayDone = false, finished = false;
        void Finish()
        {
            if (finished) return;
            finished = true;
            _drumPending[controller] = null;
            CompletedDrumTransfers++;
            DrumCompleted?.Invoke(controller, zone, address);
            RaiseInterrupts(ready);
        }
        void Abort()
        {
            if (finished) return;
            finished = true;
            _drumPending[controller] = null;
        }
        TransferMedia(read, image, serviceOffset, serviceCount, serviceAddress,
            dataOffset, read && serviceOnly ? 0 : checked((int)count), address, () =>
            {
                transferDone = true;
                if (delayDone) Finish();
            }, Abort);
        if (!finished && _drumPending[controller] is null)
            _drumPending[controller] = ScheduleTicks(_completionDelayTicks, () =>
            {
                _drumPending[controller] = null;
                delayDone = true;
                if (transferDone) Finish();
            });
    }

    private void TransferMedia(bool toMemory, MemoryWord50[] media, int serviceOffset, int serviceCount,
        uint serviceAddress, int dataOffset, int dataCount, uint dataAddress, Action completed, Action aborted)
    {
        try
        {
            if (toMemory)
            {
                for (int i = 0; i < serviceCount; i++)
                    _memory.PhysicalMemory.WriteRaw(serviceAddress + (uint)i, media[serviceOffset + i]);
                for (int i = 0; i < dataCount; i++)
                    _memory.PhysicalMemory.WriteRaw(dataAddress + (uint)i, media[dataOffset + i]);
            }
            else
            {
                for (int i = 0; i < serviceCount; i++)
                    media[serviceOffset + i] = _memory.PhysicalMemory.ReadRaw(serviceAddress + (uint)i);
                for (int i = 0; i < dataCount; i++)
                    media[dataOffset + i] = _memory.PhysicalMemory.ReadRaw(dataAddress + (uint)i);
            }
            completed();
        }
        catch
        {
            aborted();
            throw;
        }
    }

    private static ulong ReadyMask(int index) => index == 0 ? Channel3Free : Channel4Free;
    private static uint FailureMask(int index) => index == 0 ? 16U : 8U;

    private static void ValidateDrum(int controller)
    {
        if (controller is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(controller));
    }

    private static void ValidateUnit(int unit)
    {
        if (unit is < 0 or > 63) throw new ArgumentOutOfRangeException(nameof(unit));
    }

    private sealed record DiskImage(MemoryWord50[] Words, bool ReadOnly);

    private sealed class Channel
    {
        public uint Command;
        public uint Memory;
        public int Unit;
        public int Group;
        public bool Format;
        public int Zone;
        public int Half;
        public uint Status;
        public HardwareEventToken? Pending;
        public int Generation; // поколение операций канала: отложенный release сверяет его (DEF-009)
    }
}
