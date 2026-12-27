namespace Besm6.Hardcore.Architecture;

/// <summary>
/// Формат инструкции БЭСМ-6.
/// </summary>
public enum InstructionFormat
{
    Short, // бит 20 = 0: 12-битный адрес, 6-битный опкод
    Long,  // бит 20 = 1: 15-битный адрес, длинный опкод
}
