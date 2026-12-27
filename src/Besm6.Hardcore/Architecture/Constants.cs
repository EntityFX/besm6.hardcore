namespace Besm6.Hardcore.Architecture;

/// <summary>
/// Архитектурные константы БЭСМ-6: маски, номера разрядов, номера специальных
/// регистров. Нумерация битов историческая: бит 1 — младший.
/// </summary>
public static class Constants
{
    /// <summary>40-й бит — старший разряд мантиссы.</summary>
    public const long Bit40 = 1L << 39;

    /// <summary>41-й бит — знак мантиссы.</summary>
    public const long Bit41 = 1L << 40;

    /// <summary>42-й бит — дубль-знак в мантиссе.</summary>
    public const long Bit42 = 1L << 41;

    /// <summary>48-й бит.</summary>
    public const long Bit48 = 1L << 47;

    public const long Bits40 = (1L << 40) - 1;
    public const long Bits41 = (1L << 41) - 1;
    public const long Bits42 = (1L << 42) - 1;
    public const long Bits48 = (1L << 48) - 1;

    /// <summary>Адресная часть слова (младшие 15 бит).</summary>
    public const uint AddrMask = 0x7FFF;

    /// <summary>Маска 6-битного регистра режимов R.</summary>
    public const uint RMask = 0x3F;

    /// <summary>Маска 4-битного номера индексного регистра.</summary>
    public const uint IndexMask = 0xF;

    /// <summary>Маска 7-битного поля порядка.</summary>
    public const uint ExponentMask = 0x7F;

    // Специальные регистры.
    public const int IndexRegCount = 16;
    public const int StackReg = 15;
    public const int ExchangeReg = 14;
    public const int ExponentStartBit = 41;

    /// <summary>Смещение порядка в числе с плавающей точкой.</summary>
    public const int ExponentBias = 64;

    /// <summary>Число слов в блоке ОЗУ.</summary>
    public const uint WordCount = 32768;

    /// <summary>Нормализует адрес: младшие 15 бит, старшие биты отброшены.</summary>
    public static uint NormalizeAddress(uint a) => a & AddrMask;
}
