namespace Besm6.Hardcore.Architecture;

/// <summary>
/// Флаги регистра режима арифметического устройства R (РАУ).
/// </summary>
[Flags]
public enum RFlags : byte
{
    /// <summary>Запрет нормализации.</summary>
    NormDisable = 0b000001,
    /// <summary>Запрет округления.</summary>
    RoundDisable = 0b000010,
    /// <summary>Логический режим.</summary>
    Log = 0b000100,
    /// <summary>Мультипликативный режим.</summary>
    Mult = 0b001000,
    /// <summary>Аддитивный режим.</summary>
    Add = 0b010000,
    /// <summary>Запрет прерывания по переполнению.</summary>
    OvfDisable = 0b100000,

    /// <summary>Маска режима (Log|Mult|Add).</summary>
    Mode = Log | Mult | Add,
}
