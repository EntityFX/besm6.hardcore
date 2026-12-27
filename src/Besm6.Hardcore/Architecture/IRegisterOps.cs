namespace Besm6.Hardcore.Architecture;

public interface IRegisterOps
{
    Word48 A { get; set; }
    Word48 Y { get; set; }
    uint R { get; set; }
    uint K { get; set; }
    int InterceptCount { get; set; }
    uint GetM(int index);
    void SetM(int index, uint value);
    void SetA(ulong value);
    void SetY(ulong value);
    bool Intercept(string message);
}
