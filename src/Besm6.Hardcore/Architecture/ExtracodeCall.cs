namespace Besm6.Hardcore.Architecture;

/// <summary>
/// Полный контекст вызова экстракода процессором.
/// </summary>
public readonly record struct ExtracodeCall(
    Extracode Code,
    uint EffectiveAddress,
    byte Register,
    ushort Address,
    bool WasRightHalf);
