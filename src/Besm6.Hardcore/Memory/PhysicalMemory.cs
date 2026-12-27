using Besm6.Hardcore.Architecture;

namespace Besm6.Hardcore.Memory;

/// <summary>
/// Физическая память (МОЗУ): массив 50-битных слов. Адресное пространство
/// физической памяти может быть больше 32K (для нативной ОС Dubna — 128K слов).
/// </summary>
public sealed class PhysicalMemory
{
    private readonly MemoryWord50[] _words;

    public PhysicalMemory(int capacityWords)
    {
        if (capacityWords <= 0 || (capacityWords & 1023) != 0)
            throw new ArgumentOutOfRangeException(nameof(capacityWords),
                "Physical capacity must be a positive multiple of 1024 words.");
        if (capacityWords > 32768 && (capacityWords / 1024 & (capacityWords / 1024 - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(capacityWords),
                "Physical page count must be a power of two.");
        _words = new MemoryWord50[capacityWords];
    }

    public uint CapacityWords => (uint)_words.Length;

    public MemoryWord50 ReadRaw(uint physicalAddress)
    {
        Validate(physicalAddress);
        return _words[physicalAddress];
    }

    public void WriteRaw(uint physicalAddress, MemoryWord50 word)
    {
        Validate(physicalAddress);
        _words[physicalAddress] = word;
    }

    private void Validate(uint physicalAddress)
    {
        if (physicalAddress >= CapacityWords)
            throw new ArgumentOutOfRangeException(nameof(physicalAddress));
    }
}
