using System.Numerics;
using Besm6.Hardcore.Architecture;

namespace Besm6.Hardcore.Arithmetic;

/// <summary>
/// Битовые операции БЭСМ-6: pack, unpack, подсчёт единиц и старшего бита,
/// нормализация адреса и установка бита.
/// </summary>
public static class ProcessorBitOperations
{
    /// <summary>Нормализует адрес к 15 битам (маска 0x7FFF).</summary>
    public static uint Addr(uint x) => Constants.NormalizeAddress(x);

    /// <summary>Возвращает 48-битное слово с установленным битом n (нумерация БЭСМ-6, с 1).</summary>
    public static ulong OnBit(int n) => 1UL << (n - 1);

    /// <summary>
    /// Индекс старшего установленного бита в 48-битном слове
    /// (порт reference model). Возвращает номер бита в нумерации БЭСМ-6.
    /// </summary>
    public static int Besm6HighestBit(ulong val)
    {
        return val == 0 ? 48 : BitOperations.LeadingZeroCount(val) - 15;
    }

    /// <summary>Подсчитывает число установленных битов в 48-битном слове.</summary>
    public static int Besm6CountOnes(ulong word)
    {
        return BitOperations.PopCount(word);
    }

    /// <summary>
    /// Упаковывает значение по маске (порт reference model): единичные биты маски
    /// выбирают биты значения, собирая их к младшему концу результата.
    /// </summary>
    public static ulong Pack(ulong val, ulong mask)
    {
        ulong result = 0;
        while (mask != 0)
        {
            if ((mask & 1) != 0)
            {
                result >>= 1;
                if ((val & 1) != 0)
                    result |= (ulong)Constants.Bit48;
            }
            mask >>= 1;
            val >>= 1;
        }
        return result & (ulong)Constants.Bits48;
    }

    /// <summary>
    /// Распаковывает значение по маске (порт reference model): единичные биты маски
    /// указывают позиции, в которые вставляются биты значения от младшего к старшему.
    /// </summary>
    public static ulong Unpack(ulong val, ulong mask)
    {
        ulong result = 0;
        for (int i = 0; i < 48; i++)
        {
            result <<= 1;
            if ((mask & (ulong)Constants.Bit48) != 0)
            {
                if ((val & (ulong)Constants.Bit48) != 0)
                    result |= 1;
                val <<= 1;
            }
            mask <<= 1;
        }
        return result & (ulong)Constants.Bits48;
    }
}
