using System.Numerics;

namespace Besm6.Hardcore.Architecture;

/// <summary>
/// Вспомогательная структура для работы с числом БЭСМ-6 в формате «порядок и мантисса».
/// Используется для точной эмуляции АЛУ.
/// Мантисса хранится как знаковое 64-битное значение (знаковое расширение из бита 40).
/// </summary>
public struct MantissaExponent
{
    public uint Exponent;
    public long Mantissa;

    public MantissaExponent(Word48 word)
    {
        ulong val = word.Value;
        Exponent = (uint)((val >> Constants.ExponentStartBit) & 0x7F);
        Mantissa = (long)(val & (ulong)Constants.Bits41);

        // Sign extend: 41-битное значение (биты 40..0, знак в бите 40) -> 64 бита.
        Mantissa <<= 23;
        Mantissa >>= 23;
    }

    public MantissaExponent(uint exponent, long mantissa)
    {
        Exponent = exponent;
        Mantissa = mantissa;
    }

    public void Negate()
    {
        Mantissa = -Mantissa;
    }

    /// <summary>
    /// Отрицательное ли число. Проверяется бит 42, а не бит 40.
    /// </summary>
    public bool IsNegative()
    {
        return (Mantissa & Constants.Bit42) != 0;
    }

    /// <summary>
    /// Возвращает true, если число ненормализованное.
    /// У нормализованного числа биты 42 и 41 совпадают.
    /// </summary>
    public bool IsDenormal()
    {
        return (((Mantissa >> 40) ^ (Mantissa >> Constants.ExponentStartBit)) & 1) != 0;
    }

    public void NormalizeToTheRight()
    {
        // Арифметический сдвиг вправо (для отрицательных — sign fill).
        Mantissa >>= 1;
        Exponent++;
    }

    /// <summary>
    /// Умножение мантиссы на знаковое 41-битное целое.
    /// Верхние 41 бит (знаковые) сохраняются в мантиссе.
    /// Возвращает младшие 40 бит (беззнаковые).
    /// </summary>
    public long Multiply(long x)
    {
        long negative = 0;
        if (Mantissa < 0)
        {
            Mantissa = -Mantissa;
            negative ^= 1;
        }
        if (x < 0)
        {
            x = -x;
            negative ^= 1;
        }

        long a = x >> 20;
        long b = x & 0xFFFFF;

        long mr = Mantissa * b;
        Mantissa *= a;
        mr += (Mantissa & 0xFFFFF) << 20;
        Mantissa >>= 20;
        Mantissa += mr >> 40;
        mr &= Constants.Bits40;

        if (negative != 0)
        {
            Mantissa = ~Mantissa;
            mr ^= Constants.Bits40;
            mr += 1;
            Mantissa += mr >> 40;
            mr &= Constants.Bits40;
        }
        return mr;
    }

    public static int HighestBit(long value)
    {
        if (value == 0) return -1;
        return 63 - BitOperations.LeadingZeroCount((ulong)value);
    }
}
