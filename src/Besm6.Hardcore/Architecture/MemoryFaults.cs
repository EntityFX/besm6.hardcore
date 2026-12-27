namespace Besm6.Hardcore.Architecture;

/// <summary>Вид обращения к памяти, для которого диагностируется fault (TO-8 §4.19–4.28).</summary>
public enum MemoryAccessKind
{
    InstructionLeft,
    InstructionRight,
    OperandRead,
    OperandWrite
}

/// <summary>
/// Адрес на границе запроса к памяти: 15 адресных битов и признак физического
/// (не транслируемого через RP) адреса.
/// </summary>
public readonly record struct MemoryRequestAddress
{
    public uint Address { get; }
    public bool IsPhysical { get; }
    public uint EncodedValue => Address | (IsPhysical ? 0x8000u : 0u);

    public MemoryRequestAddress(uint address, bool isPhysical)
    {
        if (address >= Constants.WordCount)
            throw new ArgumentOutOfRangeException(nameof(address));
        Address = address;
        IsPhysical = isPhysical;
    }
}

public enum MemoryAddressKind
{
    PhysicalMemory,
    ZeroOperand,
    PanelRegister
}

public readonly record struct ResolvedMemoryAddress(MemoryAddressKind Kind, uint Address);

public enum MemoryFaultSource
{
    Protection,
    OperandBuffer,
    InstructionBuffer,
    PhysicalMemory,
    Panel
}

/// <summary>Защёлкнутый сигнал memory fault (хост-наблюдение, не гостевой регистр).</summary>
public readonly record struct MemoryFault(MemoryRequestAddress Request, MemoryAccessKind Access,
    MemoryFaultSource Source, uint? PhysicalAddress);

/// <summary>Сигнал ошибки контрольных разрядов слова памяти.</summary>
public sealed class MemoryControlException : Exception
{
    public uint PhysicalAddress { get; }
    public MemoryAccessKind AccessKind { get; }

    public MemoryControlException(uint physicalAddress, MemoryAccessKind accessKind)
        : base($"Memory control failure at physical address {physicalAddress}, access {accessKind}")
    {
        PhysicalAddress = physicalAddress;
        AccessKind = accessKind;
    }
}

/// <summary>Сигнал защиты страницы (RP/RZ/закрытая для команд страница 0).</summary>
public sealed class MemoryProtectionException : Exception
{
    public uint MathematicalAddress { get; }
    public uint MathematicalPage => MathematicalAddress >> 10;
    public MemoryAccessKind AccessKind { get; }

    public MemoryProtectionException(uint mathematicalAddress, MemoryAccessKind accessKind)
        : base($"Memory protection at mathematical address {mathematicalAddress}, access {accessKind}")
    {
        MathematicalAddress = mathematicalAddress;
        AccessKind = accessKind;
    }
}
