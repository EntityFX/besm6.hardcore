namespace Besm6.Hardcore.Architecture;

/// <summary>
/// Декодированное 24-битное полуслово команды БЭСМ-6.
/// </summary>
public readonly record struct DecodedInstruction(
    byte Register,
    Opcode Opcode,
    ushort Address,
    InstructionFormat Format);
