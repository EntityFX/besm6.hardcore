using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Cpu;

namespace Besm6.Hardcore.Memory;

/// <summary>
/// Плоская память 32 768 слов (15-битный адрес) без буферизации и приписки страниц.
/// Хранит 50-битные слова (48 бит данных + контрольные разряды).
/// </summary>
public sealed class MappedMemory : IMemory
{
    private const uint AddressMask = 0x7FFF;
    private const int WordCount = 32768;

    private readonly MemoryWord50[] _words;

    public MappedMemory()
    {
        _words = new MemoryWord50[WordCount];
        MemoryWord50 empty = MemoryWord50.Form(Word48.Zero, false, false);
        for (int i = 0; i < _words.Length; i++)
            _words[i] = empty;
    }

    public int Size => WordCount;

    public Word48 Read(uint address)
    {
        address &= AddressMask;
        MemoryWord50 word = _words[address];
        if (!word.HasValidOperandControl)
            throw new ProcessorException("Memory operand control error");

        return word.Data;
    }

    public void Write(uint address, Word48 word)
    {
        address &= AddressMask;
        _words[address] = MemoryWord50.Form(word, false, false);
    }

    public ulong Fetch(uint address)
    {
        address &= AddressMask;
        if (address == 0)
            throw new ProcessorException("Jump to zero");

        return _words[address].Data.Value;
    }
}
