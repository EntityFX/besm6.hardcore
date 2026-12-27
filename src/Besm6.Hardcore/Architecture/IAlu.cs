namespace Besm6.Hardcore.Architecture;

public interface IAlu
{
    void Add(Word48 val, bool negateA, bool negateVal);
    void AddExponent(int val);
    void ChangeSign(bool negateA);
    void Multiply(Word48 val);
    void Divide(Word48 val);
    void Shift(int nbits);
    void NormalizeAndRound(MantissaExponent a, ulong y, bool roundFlag);
}
