using Besm6.Hardcore.Architecture;

namespace Besm6.Hardcore.Extracodes;

/// <summary>
/// Байтовый указатель: 6 байт на 48-битное слово.
/// byte_index 0 — старшие биты (shift 40), byte_index 5 — младшие (shift 0).
/// </summary>
public struct BytePointer
{
    private readonly IMemory _memory;

    public uint WordAddr;
    public uint ByteIndex;

    public BytePointer(IMemory memory, uint wordAddr, uint byteIndex = 0)
    {
        _memory = memory;
        WordAddr = wordAddr;
        ByteIndex = byteIndex;
    }

    public byte Peek()
    {
        ulong word = _memory.Read(WordAddr).Value;
        int shift = (int)(40 - ByteIndex * 8);
        return (byte)((word >> shift) & 0xFF);
    }

    public byte Get()
    {
        byte ch = Peek();
        Increment();
        return ch;
    }

    public void Put(byte ch)
    {
        ulong word = _memory.Read(WordAddr).Value;
        int shift = (int)(40 - ByteIndex * 8);
        ulong mask = (ulong)0xFFL << shift;
        word = (word & ~mask) | ((ulong)ch << shift);
        _memory.Write(WordAddr, new Word48(word));
        Increment();
    }

    public void Increment()
    {
        ByteIndex++;
        if (ByteIndex == 6)
        {
            ByteIndex = 0;
            WordAddr = (WordAddr + 1) & 0x7FFF;
        }
    }
}
