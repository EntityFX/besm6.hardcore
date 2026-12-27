using Besm6.Hardcore.Architecture;

namespace Besm6.Hardcore.Timing;

/// <summary>Детерминированная таблица стоимости команд БЭСМ-6 в наносекундах.</summary>
public static class Besm6Timing
{
    public const ulong ExtracodeCostNs = 5000;

    public static ulong CostNs(Opcode opcode)
    {
        int code = (int)opcode;
        if (code is >= 0x28 and <= 0x3F || code == 0x80 || code == 0x88)
            return ExtracodeCostNs;

        return opcode switch
        {
            Opcode.Ati or Opcode.Sti or Opcode.Ita or Opcode.Its or
            Opcode.Mtj or Opcode.JPlusM or Opcode.Utc or Opcode.Wtc or
            Opcode.Vtm or Opcode.Utm or Opcode.Aax or Opcode.Aex or
            Opcode.Aox or Opcode.Apx or Opcode.Aux or Opcode.Stop => 100,

            Opcode.Atx or Opcode.Stx or Opcode.Xts or
            Opcode.APlusX or Opcode.AMinusX or Opcode.XMinusA or Opcode.Amx or
            Opcode.Xta or Opcode.Asx or Opcode.Xtr or Opcode.Rte or
            Opcode.Yta or Opcode.Asn or Opcode.Ntr or
            Opcode.Uza or Opcode.U1a or Opcode.Uj or Opcode.Vjm or
            Opcode.Vzm or Opcode.V1m or Opcode.Op36 or Opcode.Vlm => 200,

            Opcode.Arx or Opcode.Acx or Opcode.Anx or
            Opcode.EPlusX or Opcode.EMinusX or Opcode.EPlusN or Opcode.EMinusN => 400,

            Opcode.AMulX => 700,
            Opcode.ADivX => 1200,

            _ => 200,
        };
    }
}
