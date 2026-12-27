using System.Text;
using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Cpu;
using Besm6.Hardcore.Storage;

namespace Besm6.Hardcore.Extracodes;

/// <summary>
/// Терминал E71 и дисплей/плоттер E61.
/// </summary>
internal sealed class HostedTerminalService
{
    private readonly IRegisterOps _cpu;
    private readonly IMemory _memory;
    private readonly Action<string> _output;
    private readonly Func<string, string> _input;
    private readonly Action _finishPrint;
    private const int M14 = 14;

    public HostedTerminalService(
        IRegisterOps cpu,
        IMemory memory,
        Action<string> output,
        Func<string, string> input,
        Action finishPrint)
    {
        _cpu = cpu;
        _memory = memory;
        _output = output;
        _input = input;
        _finishPrint = finishPrint;
    }

    // E61: дисплей/плоттер (no-op, проверка target).
    public void E61()
    {
        long addr = _cpu.GetM(M14);
        if (addr == 0x7FFF)
        {
            uint target = (uint)((_cpu.A.Value >> 36) & 0xFFF);
            if (target != 0 && target != 0x300)
                throw new ProcessorException($"Extracode *61 77777: unknown target {Convert.ToString(((int)_cpu.A.Value >> 36) & 0xFFF, 8)}");
        }
        _cpu.SetA(0);
    }

    // E71: терминал / перфокарты.
    public void E71()
    {
        var cpu = _cpu;
        int ctlAddr = (int)(cpu.GetM(M14) & 0x7FFF);
        long word = (long)_memory.Read((uint)ctlAddr).Value;
        int startReg = (int)((word >> 44) & 0xF);
        int flags = (int)((word >> 39) & 0x1F);
        int startOff = (int)((word >> 24) & 0x7FFF);
        int endReg = (int)((word >> 20) & 0xF);
        int endOff = (int)(word & 0x7FFF);
        int start = (startOff + (int)cpu.GetM(startReg)) & 0x7FFF;
        int end = (endOff + (int)cpu.GetM(endReg)) & 0x7FFF;
        switch (flags)
        {
            case 1: // перфоратор: контроль размера буфера (вывод не эмулируется).
                if ((end - start + 1) % 24 != 0)
                    throw new ProcessorException("Punched card buffer " + Convert.ToString(start, 8) + "-" + Convert.ToString(end, 8) + " has fractional cards");
                return;
            case 4: // вывод на терминал (KOI-7 -> Unicode до NUL или end).
            {
                int a1 = start, a2 = end;
                _finishPrint();
                var bp = new BytePointer(_memory, (uint)a1);
                byte c = 1;
                var sb = new StringBuilder();
                while (c != 0)
                {
                    if (a2 != 0 && a1 > a2)
                        break;
                    for (int i = 0; c != 0 && i < 6; i++)
                    {
                        c = bp.Get();
                        if (c == 0)
                            break;
                        sb.Append(CosyCodec.Koi7ToUnicode(c));
                        a1++;
                    }
                }

                _output(sb.ToString() + "\n");
                return;
            }

            case 6: // ввод с терминала (строка -> KOI-7 в памяти).
            {
                int endOrMax = end != 0 ? end : 0x7FFF;
                int buflen = (endOrMax - start + 1) * 6;
                _finishPrint();
                _output("-\r");
                string inp = _input("");
                string koi7 = CosyCodec.Utf8ToKoi7(inp, buflen);
                if (koi7.Length < buflen)
                    koi7 += '\0';
                var bp = new BytePointer(_memory, (uint)start);
                for (int i = 0; i < koi7.Length; i++)
                    bp.Put((byte)koi7[i]);
                while (bp.ByteIndex != 0)
                    bp.Put(0);
                return;
            }

            default:
                return;
        }
    }
}
