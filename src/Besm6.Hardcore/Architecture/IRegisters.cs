namespace Besm6.Hardcore.Architecture;

public interface IRegisters
{
    Word48 A { get; set; }
    Word48 Y { get; set; }
    uint R { get; set; }
}
