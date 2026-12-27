using System.Numerics;

namespace Besm6.Hardcore.Architecture;

/// <summary>
/// 48 бит данных и два контрольных разряда (TO-8 §4.5–4.8).
/// Бит 50 управляет левой половиной, бит 49 — правой.
/// </summary>
public readonly record struct MemoryWord50
{
    public const ulong Mask50 = (1UL << 50) - 1;
    private const ulong HalfMask = (1UL << 24) - 1;

    public ulong RawValue { get; }
    public Word48 Data => new(RawValue);
    public bool LeftControlBit => (RawValue & (1UL << 49)) != 0;
    public bool RightControlBit => (RawValue & (1UL << 48)) != 0;

    /// <summary>Сохраняет переданные контрольные разряды, включая намеренно неверные.</summary>
    public MemoryWord50(ulong rawValue)
    {
        if (rawValue > Mask50)
            throw new ArgumentOutOfRangeException(nameof(rawValue));
        RawValue = rawValue;
    }

    /// <summary>
    /// Формирует контрольные разряды по PKL/PKP. Оба false — слово команды;
    /// оба true — число. Смешанные значения — неверный контроль операнда (§4.8).
    /// </summary>
    public static MemoryWord50 Form(Word48 data, bool invertLeft, bool invertRight)
    {
        ulong left = (ulong)(BitOperations.PopCount(data.Value >> 24) & 1);
        ulong right = (ulong)(1 ^ (BitOperations.PopCount(data.Value & HalfMask) & 1));
        if (invertLeft) left ^= 1;
        if (invertRight) right ^= 1;
        return new MemoryWord50(data.Value | (left << 49) | (right << 48));
    }

    public bool HasValidInstructionControl(bool rightHalf) => rightHalf
        ? ((BitOperations.PopCount(RawValue & HalfMask) + (RightControlBit ? 1 : 0)) & 1) == 1
        : ((BitOperations.PopCount(Data.Value >> 24) + (LeftControlBit ? 1 : 0)) & 1) == 0;

    public bool HasValidOperandControl => (BitOperations.PopCount(RawValue) & 1) == 1;
}
