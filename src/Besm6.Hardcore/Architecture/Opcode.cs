namespace Besm6.Hardcore.Architecture;

/// <summary>
/// Опкоды инструкций БЭСМ-6 (восьмеричные номера).
/// </summary>
public enum Opcode : ushort
{
    // 000–037 (короткий формат)
    Atx = 0x00,
    Stx = 0x01,
    Mod = 0x02,
    Xts = 0x03,
    APlusX = 0x04,
    AMinusX = 0x05,
    XMinusA = 0x06,
    Amx = 0x07,
    Xta = 0x08,
    Aax = 0x09,
    Aex = 0x0A,
    Arx = 0x0B,
    Avx = 0x0C,
    Aox = 0x0D,
    ADivX = 0x0E,
    AMulX = 0x0F,
    Apx = 0x10,
    Aux = 0x11,
    Acx = 0x12,
    Anx = 0x13,
    EPlusX = 0x14,
    EMinusX = 0x15,
    Asx = 0x16,
    Xtr = 0x17,
    Rte = 0x18,
    Yta = 0x19,
    Ext = 0x1A,
    Op33 = 0x1B,
    EPlusN = 0x1C,
    EMinusN = 0x1D,
    Asn = 0x1E,
    Ntr = 0x1F,

    // 040–047 (индексные регистры)
    Ati = 0x20,
    Sti = 0x21,
    Ita = 0x22,
    Its = 0x23,
    Mtj = 0x24,
    JPlusM = 0x25,
    Op46 = 0x26,
    Op47 = 0x27,

    // Длинный формат (0220–0370)
    Utc = 0x90,
    Wtc = 0x98,

    Vtm = 0xA0,
    Utm = 0xA8,

    Uza = 0xB0,
    U1a = 0xB8,

    Uj = 0xC0,
    Vjm = 0xC8,

    Ij = 0xD0,
    Stop = 0xD8,

    Vzm = 0xE0,
    V1m = 0xE8,

    Op36 = 0xF0,
    Vlm = 0xF8,
}

/// <summary>Семейство команд, определяющее исполнитель.</summary>
internal enum OpcodeFamily
{
    Memory,
    Index,
    Extracode,
    Control,
    Unknown,
}

internal static class OpcodeFamilies
{
    public static OpcodeFamily Of(Opcode opcode)
    {
        uint value = (uint)opcode;
        if (value <= (uint)Opcode.Ntr) return OpcodeFamily.Memory;
        if (value <= (uint)Opcode.Op47) return OpcodeFamily.Index;
        if (value <= 0x3F || value is 0x80 or 0x88) // 050–077, 0200, 0210
            return OpcodeFamily.Extracode;
        return value >= (uint)Opcode.Utc ? OpcodeFamily.Control : OpcodeFamily.Unknown;
    }
}
