using Besm6.Hardcore.Architecture;

namespace Besm6.Hardcore.Arithmetic;

/// <summary>
/// Аддитивные операции АЛУ: сложение/вычитание, изменение экспоненты и знака.
/// </summary>
internal sealed class AdditiveOperations
{
    private readonly IRegisters _state;
    private readonly NormalizationAndRounding _normalizer;

    internal AdditiveOperations(IRegisters state, NormalizationAndRounding normalizer)
    {
        _state = state;
        _normalizer = normalizer;
    }

    /// <summary>Сложение/вычитание операнда с аккумулятором A (регистры АЛУ A/Y).</summary>
    internal void Add(Word48 val, bool negateA, bool negateVal)
    {
        MantissaExponent a = new MantissaExponent(_state.A);
        MantissaExponent word = new MantissaExponent(val);

        if (!negateA)
        {
            if (!negateVal) { /* сложение */ }
            else { word.Negate(); }
        }
        else
        {
            if (!negateVal) { a.Negate(); }
            else
            {
                if (a.IsNegative()) a.Negate();
                if (!word.IsNegative()) word.Negate();
            }
        }

        MantissaExponent a1, a2;
        int diff = (int)(a.Exponent - word.Exponent);
        if (diff < 0)
        {
            diff = -diff;
            a1 = a;
            a2 = word;
        }
        else
        {
            a1 = word;
            a2 = a;
        }

        Word48 y = Word48.Zero;
        bool neg = a1.IsNegative();
        bool roundFlag = false;

        if (diff == 0)
        {
        }
        else if (diff <= 40)
        {
            y = Word48.FromInt48((ulong)(a1.Mantissa << (40 - diff)) & (ulong)Constants.Bits40);
            roundFlag = y.Value != 0;
            a1.Mantissa = (long)((ulong)((a1.Mantissa >> diff) | (neg ? (~0L << (40 - diff)) : 0)) & (ulong)Constants.Bits42);
        }
        else if (diff <= 80)
        {
            int d2 = diff - 40;
            roundFlag = a1.Mantissa != 0;
            y = Word48.FromInt48((ulong)((a1.Mantissa >> d2) | (neg ? (~0L << (40 - d2)) : 0)) & (ulong)Constants.Bits40);
            a1.Mantissa = neg ? Constants.Bits42 : 0;
        }
        else
        {
            roundFlag = a1.Mantissa != 0;
            if (neg)
            {
                y = Word48.FromInt48((ulong)Constants.Bits40);
                a1.Mantissa = Constants.Bits42;
            }
            else
            {
                y = Word48.Zero;
                a1.Mantissa = 0;
            }
        }

        a.Exponent = a2.Exponent;
        a.Mantissa = a1.Mantissa + a2.Mantissa;

        if (a.IsDenormal())
        {
            roundFlag |= (a.Mantissa & 1) != 0;
            y = Word48.FromInt48((y.Value >> 1) | ((ulong)(a.Mantissa & 1) << 39));
            a.NormalizeToTheRight();
        }

        _normalizer.NormalizeAndRound(a, y.Value, roundFlag);
    }

    /// <summary>Прибавляет к экспоненте A заданное значение (добавление к порядку).</summary>
    internal void AddExponent(int val)
    {
        MantissaExponent a = new MantissaExponent(_state.A);
        a.Exponent += (uint)val;
        _normalizer.ClearLowRegister();
        _normalizer.NormalizeAndRound(a, 0, false);
    }

    /// <summary>Изменение знака аккумулятора A (прямое или через операнд).</summary>
    internal void ChangeSign(bool negateA)
    {
        MantissaExponent a = new MantissaExponent(_state.A);
        if (negateA)
        {
            a.Negate();
            if (a.IsDenormal())
                a.NormalizeToTheRight();
        }
        _normalizer.ClearLowRegister();
        _normalizer.NormalizeAndRound(a, 0, false);
    }
}
