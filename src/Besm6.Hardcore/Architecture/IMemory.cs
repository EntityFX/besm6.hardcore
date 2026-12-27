namespace Besm6.Hardcore.Architecture;

public interface IMemory
{
    int Size { get; }
    Word48 Read(uint address);
    void Write(uint address, Word48 word);
    ulong Fetch(uint address);
}
