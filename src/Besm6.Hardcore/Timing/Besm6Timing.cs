using Besm6.Hardcore.Architecture;

namespace Besm6.Hardcore.Timing;

/// <summary>
/// Детерминированная таблица стоимости команд БЭСМ-6 в наносекундах.
/// Совпадает с эталонной legacy-таблицей <c>Besm6.Runtime.Profiling.Besm6Timing</c>:
/// один такт — 100 нс, значения из книги §3.4/§3.7 и ТО-IX для входа экстракодов
/// и отсутствующих в книге команд (002/032/033/036/046/047/Stop).
/// </summary>
public static class Besm6Timing
{
    public const ulong CycleNs = 100;

    /// <summary>Такты по умолчанию для опкода, отсутствующего в таблице (2 такта).</summary>
    public const ulong DefaultCostNs = 2 * CycleNs;

    /// <summary>Вход экстракода (050–077, 0200/0210): 7 тактов по ТО-IX §3.55.</summary>
    public const ulong ExtracodeCostNs = 7 * CycleNs;

    public static ulong CostNs(Opcode opcode)
    {
        int code = (int)opcode;
        if (code is >= 0x28 and <= 0x3F || code == 0x80 || code == 0x88)
            return ExtracodeCostNs;

        return opcode switch
        {
            // Пересылки и работа с памятью
            Opcode.Atx or Opcode.Stx or Opcode.Xts or Opcode.Xta => 2 * CycleNs,

            // Арифметика с плавающей точкой
            Opcode.APlusX or Opcode.AMinusX or Opcode.XMinusA or Opcode.Amx => 2 * CycleNs,
            Opcode.Avx => CycleNs,
            Opcode.ADivX => 12 * CycleNs,
            Opcode.AMulX => 7 * CycleNs,
            Opcode.EPlusX or Opcode.EMinusX or Opcode.EPlusN or Opcode.EMinusN => 4 * CycleNs,

            // Логические и побитовые операции
            Opcode.Aax or Opcode.Aex or Opcode.Aox => CycleNs,
            Opcode.Arx or Opcode.Acx or Opcode.Anx => 4 * CycleNs,
            Opcode.Apx or Opcode.Aux or Opcode.Asx or Opcode.Asn => 2 * CycleNs,

            // Индекс-регистры
            Opcode.Ati or Opcode.Sti or Opcode.Ita or Opcode.Its or
            Opcode.Mtj or Opcode.JPlusM => CycleNs,

            // Привилегированные и режимные
            Opcode.Mod => 2 * CycleNs,
            Opcode.Xtr or Opcode.Rte or Opcode.Yta or Opcode.Ntr => CycleNs,
            Opcode.Ext or Opcode.Op33 => 3 * CycleNs,
            Opcode.Op46 or Opcode.Op47 => DefaultCostNs,

            // Модификация и адресация
            Opcode.Utc or Opcode.Wtc or Opcode.Vtm or Opcode.Utm => CycleNs,

            // Переходы
            Opcode.Uza or Opcode.U1a or Opcode.Uj or Opcode.Vjm or Opcode.Ij or
            Opcode.Vzm or Opcode.V1m or Opcode.Vlm => 2 * CycleNs,
            Opcode.Stop => 7 * CycleNs,
            Opcode.Op36 => 7 * CycleNs, // ТО-IX §3.65: как 034 (ПИО), УУ 7/4

            _ => DefaultCostNs,
        };
    }
}
