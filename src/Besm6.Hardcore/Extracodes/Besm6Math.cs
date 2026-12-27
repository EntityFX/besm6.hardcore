using Besm6.Hardcore.Architecture;

namespace Besm6.Hardcore.Extracodes;

/// <summary>
/// Математические функции БЭСМ-6 (порт эталонной реализации).
/// Слово: [7-bit exponent (bias 64)][1 sign][40-bit magnitude].
/// </summary>
public static class Besm6Math
{
    public static double Besm6ToDouble(ulong word) => new Word48(word).ToDouble();

    public static ulong DoubleToBesm6(double input) => Word48.FromDouble(input).Value;

    public static ulong Sqrt(ulong word)
    {
        double d = Besm6ToDouble(word);
        if (d < 0) d = 0;
        return DoubleToBesm6(Math.Sqrt(d));
    }

    public static ulong Sin(ulong word)
    {
        double d = Besm6ToDouble(word);
        return DoubleToBesm6(Math.Sin(d));
    }

    public static ulong Cos(ulong word)
    {
        double d = Besm6ToDouble(word);
        return DoubleToBesm6(Math.Cos(d));
    }

    public static ulong Atan(ulong word)
    {
        double d = Besm6ToDouble(word);
        return DoubleToBesm6(Math.Atan(d));
    }

    public static ulong Asin(ulong word)
    {
        double d = Besm6ToDouble(word);
        if (d < -1) d = -1;
        if (d > 1) d = 1;
        return DoubleToBesm6(Math.Asin(d));
    }

    public static ulong Log(ulong word)
    {
        double d = Besm6ToDouble(word);
        if (d <= 0) return 0;
        return DoubleToBesm6(Math.Log(d));
    }

    public static ulong Exp(ulong word)
    {
        double d = Besm6ToDouble(word);
        return DoubleToBesm6(Math.Exp(d));
    }

    public static ulong Floor(ulong word)
    {
        double d = Besm6ToDouble(word);
        return DoubleToBesm6(Math.Floor(d));
    }
}
