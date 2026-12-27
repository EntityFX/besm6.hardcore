using System.Globalization;
using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Cpu;

namespace Besm6.Hardcore.Extracodes;

/// <summary>
/// Числовые экстракоды E50–E56 и ABI E50 (разбор и форматирование).
/// </summary>
internal sealed class HostedMathService
{
    private readonly IRegisterOps _cpu;
    private readonly IMemory _memory;
    private readonly Func<double>? _guestTime;
    private const int M14 = 14;

    private int _e50ParseIndex;
    private int _e50ParseLastWordAddr;
    private int _e50ParseLastByteIndex;
    private int _e50FormatDestination;

    public HostedMathService(IRegisterOps cpu, IMemory memory, Func<double>? guestTime = null)
    {
        _cpu = cpu;
        _memory = memory;
        _guestTime = guestTime;
    }

    // --- E50: систематика + сервисы (fn в M[14]) ---
    public void E50()
    {
        var cpu = _cpu;
        long addr = cpu.GetM(M14) & 0x7FFF;
        ulong arg = cpu.A.Value;
        switch (addr)
        {
            case 0:
                cpu.SetA(Besm6Math.Sqrt(arg));
                break;
            case 1:
                cpu.SetA(Besm6Math.Sin(arg));
                break;
            case 2:
                cpu.SetA(Besm6Math.Cos(arg));
                break;
            case 3:
                cpu.SetA(Besm6Math.Atan(arg));
                break;
            case 4:
                cpu.SetA(Besm6Math.Asin(arg));
                break;
            case 5:
                cpu.SetA(Besm6Math.Log(arg));
                break;
            case 6:
                cpu.SetA(Besm6Math.Exp(arg));
                break;
            case 7:
                cpu.SetA(Besm6Math.Floor(arg));
                break;
            case 12:
                E50Parse();
                break; // 014 oct
            case 15:
                E50Format();
                break; // 017 oct
            case 54: // 066 oct - смена страницы графопостроителя (no-op).
                cpu.SetA(0);
                break;
            case 55:
            {
                // Фиксированная дата по умолчанию (как в эталоне при UseWallClock=false):
                // 04.07.2024 23:45:56.
                ulong date =
                    (4UL << 42) | (7UL << 34) | (2UL << 30) | (4UL << 26) |
                    (2UL << 24) | (3UL << 20) | (4UL << 16) | (5UL << 12) |
                    (5UL << 8) | (6UL << 4);
                cpu.SetA(date);
                break;
            }
            case 52: // 064 oct
            case 57: // 071 oct
            case 61: // 075 oct
            case 62: // 076 oct
            case 66: // 0102 oct
            case 67: // 0103 oct
            case 130: // 0202 oct
            case 131: // 0203 oct
            case 133: // 0205 oct
            case 136: // 0210 oct
            case 139: // 0213 oct
            case 28815: // 070217 oct
            case 28819: // 070223 oct
            case 28830: // 070236 oct
            case 29331: // 071223 oct
            case 29824: // 072200 oct
            case 29833: // 072211 oct
            case 29836: // 072214 oct
            case 29838: // 072216 oct
            case 29840: // 072220 oct
            case 29841: // 072221 oct
            case 29842: // 072222 oct
            case 30848: // 074200 oct
            case 31161: // 074671 oct
            case 31163: // 074673 oct
            case 31872: // 076200 oct
                break;
            case 137:
                throw new ProcessorException("Task paused waiting for tape");
            case 28735: // 070077 oct: CTIME commercial seconds.
            case 28808: // 070210 oct: CTIME CPU seconds.
                cpu.SetA(Word48.FromDouble(_guestTime?.Invoke() ?? 0).Value);
                break;
            case 28800:
                cpu.SetA(0x8000UL);
                break; // 070200 oct
            case 28812:
                cpu.SetA(System.Convert.ToUInt64("1234567012345670", 8));
                break; // 070214 oct
            default:
                throw new ProcessorException($"Unimplemented extracode *50 {Convert.ToString(addr, 8)}");
        }
    }

    // --- E51-E56 ---
    public void E51()
    {
        var cpu = _cpu;
        long addr = cpu.GetM(M14);
        switch (addr)
        {
            case 0:
                cpu.SetA(Besm6Math.Sin(cpu.A.Value));
                return;
            case 1:
                cpu.SetA(Besm6Math.Cos(cpu.A.Value));
                return;
            default:
                throw new ProcessorException($"Unimplemented extracode *51 {Convert.ToString(addr, 8)}");
        }
    }

    public void E52()
    {
        var cpu = _cpu;
        long addr = cpu.GetM(M14);
        if (addr != 0)
            throw new ProcessorException($"Unimplemented extracode *52 {Convert.ToString(addr, 8)}");
        cpu.SetA(Besm6Math.Cos(cpu.A.Value));
    }

    public void E53()
    {
        var cpu = _cpu;
        long addr = cpu.GetM(M14);
        if (addr != 0)
            throw new ProcessorException($"Unimplemented extracode *53 {Convert.ToString(addr, 8)}");
        cpu.SetA(Besm6Math.Atan(cpu.A.Value));
    }

    public void E54()
    {
        var cpu = _cpu;
        long addr = cpu.GetM(M14);
        if (addr != 0)
            throw new ProcessorException($"Unimplemented extracode *54 {Convert.ToString(addr, 8)}");
        cpu.SetA(Besm6Math.Asin(cpu.A.Value));
    }

    public void E55()
    {
        var cpu = _cpu;
        long addr = cpu.GetM(M14);
        if (addr != 0)
            throw new ProcessorException($"Unimplemented extracode *55 {Convert.ToString(addr, 8)}");
        cpu.SetA(Besm6Math.Log(cpu.A.Value));
    }

    public void E56()
    {
        var cpu = _cpu;
        long addr = cpu.GetM(M14);
        if (addr != 0)
            throw new ProcessorException($"Unimplemented extracode *56 {Convert.ToString(addr, 8)}");
        cpu.SetA(Besm6Math.Exp(cpu.A.Value));
    }

    // --- E50 014: разбор строки ---
    private static bool IsDigit(byte c) => c >= (byte)'0' && c <= (byte)'9';
    private static bool IsChar(byte c) => (c >= 65 && c <= 90) || (c >= 96 && c <= 126);

    private void E50Parse()
    {
        var cpu = _cpu;
        long input = (long)cpu.A.Value;
        int srcAddr = (int)(input & 0x7FFF);
        bool starSlashFlag = ((input >> 16) & 1) != 0;
        bool charMode = ((input >> 18) & 1) != 0;
        int srcReg = (int)((input >> 20) & 0xF);
        var mem = _memory;
        int wordAddr = _e50ParseLastWordAddr;
        int byteIdx = _e50ParseLastByteIndex;
        int index = _e50ParseIndex;
        if (srcReg != 0)
            srcAddr = (srcAddr + (int)cpu.GetM(srcReg)) & 0x7FFF;
        if (srcAddr != 0)
        {
            wordAddr = srcAddr;
            byteIdx = 0;
            index = 0;
        }
        else
        {
            if (wordAddr == 0)
            {
                cpu.SetM(14, 0);
                cpu.SetA(0);
                return;
            }
        }

        if (charMode)
        {
            var bp = new BytePointer(mem, (uint)wordAddr, (uint)byteIdx);
            for (;;)
            {
                if (bp.WordAddr == 0)
                {
                    cpu.SetM(14, 0);
                    cpu.SetY((ulong)index << 24);
                    cpu.SetA(0);
                    return;
                }

                byte c = bp.Get();
                index++;
                if (c == 0 || c == 0x0A)
                {
                    cpu.SetM(14, 0);
                    cpu.SetY(((ulong)index << 24) | c);
                    long result = ((long)c << 40) | ((long)' ' << 32) | ((long)' ' << 24) | ((long)' ' << 16) | ((long)' ' << 8) | ' ';
                    cpu.SetA((ulong)result);
                }
                else if (IsDigit(c))
                {
                    cpu.SetM(14, 1);
                    cpu.SetY(((ulong)index << 24) | c);
                    long result = ((long)c << 40) | ((long)' ' << 32) | ((long)' ' << 24) | ((long)' ' << 16) | ((long)' ' << 8) | ' ';
                    cpu.SetA((ulong)result);
                }
                else if ((c == '*' || c == '/') && starSlashFlag)
                {
                    cpu.SetM(14, 2);
                    cpu.SetY(((ulong)index << 24) | c);
                    long result = ((long)c << 40) | ((long)' ' << 32) | ((long)' ' << 24) | ((long)' ' << 16) | ((long)' ' << 8) | ' ';
                    cpu.SetA((ulong)result);
                }
                else if (IsChar(c))
                {
                    cpu.SetM(14, 2);
                    cpu.SetY(((ulong)index << 24) | c);
                    long result = ((long)c << 40) | ((long)' ' << 32) | ((long)' ' << 24) | ((long)' ' << 16) | ((long)' ' << 8) | ' ';
                    cpu.SetA((ulong)result);
                }
                else
                {
                    cpu.SetM(14, 3);
                    cpu.SetY(((ulong)index << 24) | c);
                    long result = ((long)c << 40) | ((long)' ' << 32) | ((long)' ' << 24) | ((long)' ' << 16) | ((long)' ' << 8) | ' ';
                    cpu.SetA((ulong)result);
                }

                _e50ParseLastWordAddr = (int)bp.WordAddr;
                _e50ParseLastByteIndex = (int)bp.ByteIndex;
                _e50ParseIndex = index;
                return;
            }
        }

        {
            var bp = new BytePointer(mem, (uint)wordAddr, (uint)byteIdx);
            for (;;)
            {
                if (bp.WordAddr == 0)
                {
                    cpu.SetM(14, 0);
                    cpu.SetA(0);
                    return;
                }

                byte c = bp.Get();
                index++;
                switch (c)
                {
                    case 0:
                    case 0x0A:
                        cpu.SetM(14, 6);
                        _e50ParseLastWordAddr = (int)bp.WordAddr;
                        _e50ParseLastByteIndex = (int)bp.ByteIndex;
                        _e50ParseIndex = index;
                        cpu.SetA(c);
                        return;
                    case (byte)' ':
                        continue;
                    case (byte)'0':
                    case (byte)'1':
                    case (byte)'2':
                    case (byte)'3':
                    case (byte)'4':
                    case (byte)'5':
                    case (byte)'6':
                    case (byte)'7':
                    case (byte)'8':
                    case (byte)'9':
                    {
                        long value = c - '0';
                        for (;;)
                        {
                            c = bp.Get();
                            index++;
                            if (!IsDigit(c))
                                break;
                            value = (value << 3) + (c - '0');
                        }

                        cpu.SetM(14, 1);
                        cpu.SetY(((ulong)index << 24) | c);
                        _e50ParseLastWordAddr = (int)bp.WordAddr;
                        _e50ParseLastByteIndex = (int)bp.ByteIndex;
                        _e50ParseIndex = index;
                        cpu.SetA((ulong)value);
                        return;
                    }

                    case (byte)'-':
                    {
                        byte peek = bp.Peek();
                        if (IsDigit(peek))
                        {
                            c = bp.Get();
                            index++;
                            long value = c - '0';
                            for (;;)
                            {
                                c = bp.Get();
                                index++;
                                if (!IsDigit(c))
                                    break;
                                value = (value << 3) + (c - '0');
                            }

                            cpu.SetM(14, 1);
                            cpu.SetY(((ulong)index << 24) | c);
                            _e50ParseLastWordAddr = (int)bp.WordAddr;
                            _e50ParseLastByteIndex = (int)bp.ByteIndex;
                            _e50ParseIndex = index;
                            cpu.SetA((ulong)(-value));
                            return;
                        }

                        cpu.SetM(14, 6);
                        _e50ParseLastWordAddr = (int)bp.WordAddr;
                        _e50ParseLastByteIndex = (int)bp.ByteIndex;
                        _e50ParseIndex = index;
                        cpu.SetA((byte)'-');
                        return;
                    }

                    case (byte)'*':
                    case (byte)'/':
                        if (starSlashFlag)
                        {
                            E50ParseIdent(ref bp, ref index, starSlashFlag, c);
                            return;
                        }

                        cpu.SetM(14, 6);
                        _e50ParseLastWordAddr = (int)bp.WordAddr;
                        _e50ParseLastByteIndex = (int)bp.ByteIndex;
                        _e50ParseIndex = index;
                        cpu.SetA(c);
                        return;
                    default:
                        if (!IsChar(c))
                        {
                            cpu.SetM(14, 6);
                            _e50ParseLastWordAddr = (int)bp.WordAddr;
                            _e50ParseLastByteIndex = (int)bp.ByteIndex;
                            _e50ParseIndex = index;
                            cpu.SetA(c);
                            return;
                        }

                        E50ParseIdent(ref bp, ref index, starSlashFlag, c);
                        return;
                }
            }
        }
    }

    private void E50ParseIdent(ref BytePointer bp, ref int index, bool starSlashFlag, byte firstChar)
    {
        var cpu = _cpu;
        char[] ident = new char[16];
        int identLen = 0;
        ident[identLen++] = (char)firstChar;
        while (identLen < 16)
        {
            byte c = bp.Get();
            index++;
            if (!IsChar(c) && !IsDigit(c) && !(starSlashFlag && (c == '*' || c == '/')))
                break;
            ident[identLen++] = (char)c;
        }

        for (int i = identLen; i < 16; i++)
            ident[i] = ' ';
        cpu.SetM(14, 4);
        long y = 0;
        for (int i = 6; i < 12; i++)
            y |= (long)(byte)ident[i] << ((11 - i) * 8);
        cpu.SetY((ulong)y);
        _e50ParseLastWordAddr = (int)bp.WordAddr;
        _e50ParseLastByteIndex = (int)bp.ByteIndex;
        _e50ParseIndex = index;
        long a = 0;
        for (int i = 0; i < 6; i++)
            a |= (long)(byte)ident[i] << ((5 - i) * 8);
        cpu.SetA((ulong)a);
    }

    // --- E50 017: format real number ---
    private void E50Format()
    {
        var cpu = _cpu;
        long input = (long)cpu.A.Value;
        int destAddr = (int)(input & 0x7FFF);
        int precision = (int)((input >> 15) & 0xF);
        bool rightAlign = ((input >> 19) & 1) != 0;
        int destReg = (int)((input >> 20) & 0xF);
        int srcAddr = (int)((input >> 24) & 0x7FFF);
        int width = (int)((input >> 39) & 0x1F);
        int srcReg = (int)((input >> 44) & 0xF);
        int actualSrc = srcAddr;
        if (srcReg != 0)
            actualSrc = (srcAddr + (int)cpu.GetM(srcReg)) & 0x7FFF;
        double value = _memory.Read((uint)actualSrc).ToDouble();
        if (destAddr != 0 || destReg != 0)
            _e50FormatDestination = (destAddr + (int)cpu.GetM(destReg)) & 0x7FFF;
        if (width == 0)
        {
            cpu.SetM(14, 0);
            cpu.SetA(0);
            return;
        }

        string result;
        string scientific = value.ToString("E" + precision, CultureInfo.InvariantCulture).ToUpperInvariant();
        if (GoodForFixedFormat(value, precision))
        {
            string fixedPoint = value.ToString("F" + precision, CultureInfo.InvariantCulture);
            if (fixedPoint.Length <= scientific.Length)
                result = fixedPoint;
            else
                result = scientific;
        }
        else
        {
            result = scientific;
        }

        bool overflow = result.Length > width;
        if (!rightAlign)
        {
            if (result.Length < width)
                result = result.PadRight(width);
            else if (overflow)
                result = result.Substring(0, width);
        }
        else if (overflow)
        {
            result = result.Substring(result.Length - width);
        }
        else if (result.Length < width)
        {
            result = result.PadLeft(width);
        }

        var mem = _memory;
        var bp = new BytePointer(mem, (uint)_e50FormatDestination, 0);
        foreach (char ch in result)
            bp.Put((byte)ch);
        while (bp.ByteIndex != 0)
            bp.Put((byte)' ');
        cpu.SetM(14, (uint)(overflow ? 1 : 0));
        cpu.SetA((ulong)width);
    }

    private static bool GoodForFixedFormat(double value, int precision)
    {
        if (value < 0)
            value = -value;
        if (value == 0)
            return true;
        if (value >= 1)
            return true;
        value *= Math.Pow(10, precision);
        return value >= 1;
    }
}
