using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Cpu;

namespace Besm6.Hardcore.Memory;

/// <summary>
/// Память БЭСМ-6 с математической адресацией (32 страницы по 1024 слова).
/// Конструктор по умолчанию — плоская память 32K без приписки/защиты (для
/// Processor-тестов Dubna-профиля). Конструктор с физической ёмкостью включает приписку
/// страниц (RP), защиту операндов (RZ), панельные регистры 1..7, контрольные
/// разряды и memory faults по TO-8 §4.19–4.28.
/// Буферы БРЗ в этом этапе не откладывают запись: запись сразу попадает в
/// физическую память, а регистры 0..7 хранят снимки последних записей.
/// </summary>
public sealed class MappedMemory : IMappedSupervisorMemory
{
    private const uint AddressMask = 0x7FFF;
    public const int PageSize = 1024;
    public const int MathematicalPageCount = 32;
    private const int AssignmentGroupCount = 8;
    private const int ProtectionGroupCount = 4;
    private const int OperandBufferCount = 8;

    private readonly bool _legacyFlat;
    private readonly MemoryWord50[] _panel = new MemoryWord50[8];
    private readonly MemoryWord50[] _operandBuffers = new MemoryWord50[OperandBufferCount];
    private readonly uint[] _physicalPages = new uint[MathematicalPageCount];
    private uint _operandProtectionMask;

    public MappedMemory() : this((int)Constants.WordCount, legacyFlat: true) { }

    public MappedMemory(int physicalWords) : this(physicalWords, legacyFlat: false) { }

    private MappedMemory(int physicalWords, bool legacyFlat)
    {
        if (physicalWords < Constants.WordCount)
            throw new ArgumentOutOfRangeException(nameof(physicalWords));
        _legacyFlat = legacyFlat;
        PhysicalMemory = new PhysicalMemory(physicalWords);
        MemoryWord50 zero = MemoryWord50.Form(Word48.Zero, false, false);
        for (uint address = 0; address < PhysicalMemory.CapacityWords; address++)
            PhysicalMemory.WriteRaw(address, zero);
        for (int i = 1; i < _panel.Length; i++) _panel[i] = zero;
        if (legacyFlat)
            for (uint page = 0; page < MathematicalPageCount; page++) _physicalPages[page] = page;
    }

    public PhysicalMemory PhysicalMemory { get; }
    public int Size => (int)PhysicalMemory.CapacityWords;
    public uint PhysicalPageCount => PhysicalMemory.CapacityWords / PageSize;

    public bool Supervisor { get; set; } = true;
    public bool AssignmentBlocked { get; set; } = true;
    public bool ProtectionBlocked { get; set; } = true;
    public bool InvertLeftStoreControl { get; set; }
    public bool InvertRightStoreControl { get; set; }
    public bool InstructionRightHalf { get; set; }
    public uint OperandProtectionMask => _operandProtectionMask;
    public MemoryFault? LastFault { get; private set; }

    public void ApplyControlStatus(ControlUnitStatus status)
    {
        AssignmentBlocked = status.AssignmentBlocked;
        ProtectionBlocked = status.ProtectionBlocked;
    }

    public void ResetAssignmentAndProtection()
    {
        for (uint page = 0; page < MathematicalPageCount; page++) _physicalPages[page] = 0;
        _operandProtectionMask = 0;
        Supervisor = true;
        AssignmentBlocked = true;
        ProtectionBlocked = true;
        InvertLeftStoreControl = false;
        InvertRightStoreControl = false;
        InstructionRightHalf = false;
        LastFault = null;
    }

    public MemoryWord50 ReadOperandBufferRegister(int register)
    {
        ValidateOperandBuffer(register);
        return _operandBuffers[register];
    }

    public void WriteOperandBufferRegister(int register, Word48 value)
    {
        ValidateOperandBuffer(register);
        _operandBuffers[register] =
            MemoryWord50.Form(value, InvertLeftStoreControl, InvertRightStoreControl);
    }

    public void ValidateImportAssignmentGroup(uint group, Word48 accumulator)
    {
        if (group >= AssignmentGroupCount) throw new ArgumentOutOfRangeException(nameof(group));
        if (PhysicalPageCount <= MathematicalPageCount && (accumulator.Value & 0xF0000000UL) != 0)
            throw new ArgumentOutOfRangeException(nameof(accumulator), "64K assignment is unsupported by 32K memory.");
    }

    public void ImportAssignmentGroup(uint group, Word48 accumulator)
    {
        ValidateImportAssignmentGroup(group, accumulator);
        Span<uint> pages = stackalloc uint[4];
        for (int field = 0; field < 4; field++)
        {
            uint page = (uint)((accumulator.Value >> (field * 5)) & 31);
            if (PhysicalPageCount > MathematicalPageCount)
            {
                for (int bit = 5; bit < 10; bit++)
                    page |= (uint)((accumulator.Value >> (28 + (bit - 5) * 4 + field)) & 1) << bit;
                page &= PhysicalPageCount - 1;
            }
            pages[field] = page;
        }
        uint first = group * 4;
        for (int field = 0; field < 4; field++)
            _physicalPages[first + (uint)field] = pages[field];
    }

    public void ImportProtectionGroup(uint group, Word48 accumulator)
    {
        if (group >= ProtectionGroupCount) throw new ArgumentOutOfRangeException(nameof(group));
        int shift = (int)group * 8;
        uint bits = (uint)((accumulator.Value >> 20) & 255);
        _operandProtectionMask = (_operandProtectionMask & ~(255u << shift)) | (bits << shift);
    }

    public void GuestAssignmentChanging() { }

    public uint GetPhysicalPage(uint mathematicalPage)
    {
        ValidateMathematicalPage(mathematicalPage);
        return _physicalPages[mathematicalPage];
    }

    public void SetPhysicalPage(uint mathematicalPage, uint physicalPage)
    {
        ValidateMathematicalPage(mathematicalPage);
        if (physicalPage >= PhysicalPageCount)
            throw new ArgumentOutOfRangeException(nameof(physicalPage));
        _physicalPages[mathematicalPage] = physicalPage;
    }

    public ResolvedMemoryAddress ResolveInstruction(uint address, bool supervisor, bool rightHalf)
    {
        ValidateAddress(address);
        if (supervisor)
            return ResolveDirect(address);
        uint physicalPage = _physicalPages[address >> 10];
        // Нулевая приписка закрывает страницу для команд (TO-8 §4.28).
        if (physicalPage == 0)
            throw new MemoryProtectionException(address, rightHalf
                ? MemoryAccessKind.InstructionRight : MemoryAccessKind.InstructionLeft);
        return Physical(physicalPage * PageSize + address % PageSize);
    }

    public ResolvedMemoryAddress ResolveOperand(uint address, bool write,
        bool assignmentBlocked, bool protectionBlocked, bool supervisor)
    {
        ValidateAddress(address);
        if (address == 0)
            return new(MemoryAddressKind.ZeroOperand, 0);
        bool panelExemption = supervisor && assignmentBlocked && address <= 7;
        if (!protectionBlocked && !panelExemption &&
            (_operandProtectionMask & (1u << (int)(address >> 10))) != 0)
            throw new MemoryProtectionException(address, write
                ? MemoryAccessKind.OperandWrite : MemoryAccessKind.OperandRead);
        return assignmentBlocked ? ResolveDirect(address)
            : Physical(_physicalPages[address >> 10] * PageSize + address % PageSize);
    }

    public MemoryWord50 GetPanel(uint address)
    {
        ValidatePanel(address);
        return _panel[address];
    }

    public void SetPanel(uint address, MemoryWord50 word)
    {
        ValidatePanel(address);
        _panel[address] = word;
    }

    public Word48 FetchInstruction(uint address, bool rightHalf) =>
        FetchInstructionCore(address, rightHalf, latchFault: true);

    private Word48 FetchInstructionCore(uint address, bool rightHalf, bool latchFault)
    {
        if (_legacyFlat)
        {
            address &= AddressMask;
            if (address == 0) throw new ProcessorException("Jump to zero");
            return PhysicalMemory.ReadRaw(address).Data;
        }
        var request = new MemoryRequestAddress(address, Supervisor);
        MemoryAccessKind access = rightHalf
            ? MemoryAccessKind.InstructionRight : MemoryAccessKind.InstructionLeft;
        ResolvedMemoryAddress resolved;
        try
        {
            resolved = ResolveInstruction(address, Supervisor, rightHalf);
        }
        catch (MemoryProtectionException)
        {
            if (latchFault) LastFault = new(request, access, MemoryFaultSource.Protection, null);
            throw;
        }
        bool panel = resolved.Kind == MemoryAddressKind.PanelRegister;
        MemoryWord50 word = panel ? _panel[address] : PhysicalMemory.ReadRaw(resolved.Address);
        if (!word.HasValidInstructionControl(rightHalf))
        {
            if (latchFault)
                LastFault = new(request, access,
                    panel ? MemoryFaultSource.Panel : MemoryFaultSource.PhysicalMemory, resolved.Address);
            throw new MemoryControlException(resolved.Address, access);
        }
        return word.Data;
    }

    public Word48 Read(uint address)
    {
        if (_legacyFlat)
        {
            address &= AddressMask;
            MemoryWord50 legacy = PhysicalMemory.ReadRaw(address);
            if (!legacy.HasValidOperandControl)
                throw new ProcessorException("Memory operand control error");
            return legacy.Data;
        }
        return ReadOperandCore(address & AddressMask);
    }

    public Word48 ReadOperand(uint address) => Read(address);

    public void Write(uint address, Word48 word)
    {
        if (_legacyFlat)
        {
            address &= AddressMask;
            PhysicalMemory.WriteRaw(address,
                MemoryWord50.Form(word, InvertLeftStoreControl, InvertRightStoreControl));
            return;
        }
        address &= AddressMask;
        // DMA и загрузка образа по-прежнему могут хранить слово 0;
        // CPU-исполнители обрабатывают адрес 0 как нулевой операнд отдельно.
        if (address == 0)
        {
            PhysicalMemory.WriteRaw(0,
                MemoryWord50.Form(word, InvertLeftStoreControl, InvertRightStoreControl));
            return;
        }
        WriteOperandCore(address, word);
    }

    public void WriteOperand(uint address, Word48 word)
    {
        if (_legacyFlat) { Write(address, word); return; }
        WriteOperandCore(address & AddressMask, word);
    }

    public ulong Fetch(uint address) => FetchCore(address, latchFault: true);

    /// <summary>
    /// Спекулятивное чтение слова команды без публикации <see cref="LastFault"/>
    /// (превью/логирование). Исключения те же, что у <see cref="Fetch"/>.
    /// </summary>
    public ulong PeekFetch(uint address) => FetchCore(address, latchFault: false);

    private ulong FetchCore(uint address, bool latchFault)
    {
        if (_legacyFlat)
        {
            address &= AddressMask;
            if (address == 0) throw new ProcessorException("Jump to zero");
            return PhysicalMemory.ReadRaw(address).Data.Value;
        }
        address &= AddressMask;
        if (address == 0) throw new ProcessorException("Jump to zero");
        return FetchInstructionCore(address, InstructionRightHalf, latchFault).Value;
    }

    /// <summary>Хост-запись команды с формированием контрольных разрядов команды.</summary>
    public void StoreCommand(uint address, Word48 word)
    {
        address &= AddressMask;
        if (_legacyFlat)
        {
            PhysicalMemory.WriteRaw(address, MemoryWord50.Form(word, false, false));
            return;
        }
        var request = new MemoryRequestAddress(address, AssignmentBlocked);
        ResolvedMemoryAddress resolved;
        try
        {
            resolved = ResolveOperand(address, true, AssignmentBlocked, ProtectionBlocked, Supervisor);
        }
        catch (MemoryProtectionException)
        {
            LastFault = new(request, MemoryAccessKind.OperandWrite, MemoryFaultSource.Protection, null);
            throw;
        }
        if (resolved.Kind != MemoryAddressKind.PhysicalMemory) return;
        PhysicalMemory.WriteRaw(resolved.Address, MemoryWord50.Form(word, false, false));
    }

    private Word48 ReadOperandCore(uint address)
    {
        if (Environment.GetEnvironmentVariable("BESM6_TRACE_SYS") is not null &&
            ((address >= 0x28 && address <= 0x2F) || (address >= 0x30 && address <= 0x37)))
            Console.Error.WriteLine($"[sysread] A={address:X} V={PhysicalMemory.ReadRaw(address).Data.Value:X}");
        var request = new MemoryRequestAddress(address, AssignmentBlocked);
        ResolvedMemoryAddress resolved;
        try
        {
            resolved = ResolveOperand(address, false, AssignmentBlocked, ProtectionBlocked, Supervisor);
        }
        catch (MemoryProtectionException)
        {
            LastFault = new(request, MemoryAccessKind.OperandRead, MemoryFaultSource.Protection, null);
            throw;
        }
        if (resolved.Kind == MemoryAddressKind.ZeroOperand) return Word48.Zero;
        if (resolved.Kind == MemoryAddressKind.PanelRegister)
            return CheckOperand(request, _panel[address], address, MemoryFaultSource.Panel);
        return CheckOperand(request, PhysicalMemory.ReadRaw(resolved.Address),
            resolved.Address, MemoryFaultSource.PhysicalMemory);
    }

    private Word48 CheckOperand(MemoryRequestAddress request, MemoryWord50 word,
        uint physical, MemoryFaultSource source)
    {
        if (!word.HasValidOperandControl)
        {
            LastFault = new(request, MemoryAccessKind.OperandRead, source, physical);
            throw new MemoryControlException(physical, MemoryAccessKind.OperandRead);
        }
        return word.Data;
    }

    private void WriteOperandCore(uint address, Word48 word)
    {
        var request = new MemoryRequestAddress(address, AssignmentBlocked);
        ResolvedMemoryAddress resolved;
        try
        {
            resolved = ResolveOperand(address, true, AssignmentBlocked, ProtectionBlocked, Supervisor);
        }
        catch (MemoryProtectionException)
        {
            LastFault = new(request, MemoryAccessKind.OperandWrite, MemoryFaultSource.Protection, null);
            throw;
        }
        if (resolved.Kind == MemoryAddressKind.ZeroOperand) return;
        // Гостевая запись никогда не изменяет панельные регистры.
        if (resolved.Kind == MemoryAddressKind.PanelRegister) return;
        PhysicalMemory.WriteRaw(resolved.Address,
            MemoryWord50.Form(word, InvertLeftStoreControl, InvertRightStoreControl));
    }

    private static ResolvedMemoryAddress Physical(uint address) =>
        new(MemoryAddressKind.PhysicalMemory, address);

    private static ResolvedMemoryAddress ResolveDirect(uint address) => address is >= 1 and <= 7
        ? new(MemoryAddressKind.PanelRegister, address) : Physical(address);

    private static void ValidateOperandBuffer(int register)
    {
        if ((uint)register >= OperandBufferCount)
            throw new ArgumentOutOfRangeException(nameof(register));
    }

    private static void ValidatePanel(uint address)
    {
        if (address is < 1 or > 7) throw new ArgumentOutOfRangeException(nameof(address));
    }

    private static void ValidateMathematicalPage(uint page)
    {
        if (page >= MathematicalPageCount) throw new ArgumentOutOfRangeException(nameof(page));
    }

    private static void ValidateAddress(uint address)
    {
        if (address >= Constants.WordCount) throw new ArgumentOutOfRangeException(nameof(address));
    }
}
