using Besm6.Hardcore.Architecture;
using Besm6.Hardcore.Memory;

namespace Besm6.Hardcore.Loading;

/// <summary>
/// Пульт БЭСМ-6: тумблеры ТР1–ТР7 (панельные регистры 1..7) и программа 9,
/// читающая 32 зоны с барабана в физические страницы 0..31.
/// Порт эталонного Pult.cs.
/// </summary>
public sealed class Pult
{
    public static readonly ulong[] BootSwitchDefaults =
    [
        0x4000008000F4UL,
        0x7D8000000001UL,
        0x000000000000UL,
        0x00FFFFFFUL,
        0x01000000UL,
        0xF0FFFF000070UL,
        0x2C0060000UL,
    ];

    public static readonly ulong[] Drum25SwitchDefaults =
    [
        0x4000008000F4UL,
        0x1D8000000001UL,
        0x000000000000UL,
        0x00FFFFFFUL,
        0x01000000UL,
        0xF0FFFF000070UL,
        0x00000000C0060280UL,
    ];

    public const ulong CanonicalDrum0Kus = 0x000000060000UL;
    public const ulong ExperimentalDrum25Kus = 0x000000060280UL;

    public static readonly ulong[] Program9 =
    [
        0x00000000007EUL,
        0x1A7FE1008007UL,
        0x01B0022A6000UL,
        0x0200002F8003UL,
        0x00B0061F8002UL,
        0x0D80010C0005UL,
        0x000000001004UL,
    ];

    private readonly MappedMemory _memory;
    private readonly ulong[] _switches = new ulong[7];
    private int _program;

    public Pult(MappedMemory memory)
    {
        _memory = memory ?? throw new ArgumentNullException(nameof(memory));
        LoadBootSwitchDefaults();
    }

    public int Program => _program;

    public ulong GetSwitch(int number)
    {
        ValidateSwitch(number);
        return _switches[number - 1];
    }

    public void SetSwitch(int number, ulong value)
    {
        ValidateSwitch(number);
        _switches[number - 1] = value & Word48.Mask48;
        if (_program == 0) _memory.SetPanel((uint)number, MemoryWord50.Form(new(value), false, false));
        else if (number == 7) _memory.SetPanel(7, MemoryWord50.Form(new(value), false, false));
    }

    public void LoadBootSwitchDefaults()
    {
        for (int i = 0; i < 7; i++) _switches[i] = BootSwitchDefaults[i];
        if (_program == 0) ApplySwitches();
    }

    public void ClearSwitches()
    {
        Array.Clear(_switches);
        if (_program == 0) ApplySwitches();
    }

    public void LoadDrum25SwitchDefaults()
    {
        for (int i = 0; i < 7; i++) _switches[i] = Drum25SwitchDefaults[i];
        if (_program == 0) ApplySwitches();
    }

    public void SelectProgram(int program)
    {
        if (program is not (0 or 9))
            throw new ArgumentOutOfRangeException(nameof(program), "Only programs 0 and 9 are modelled.");
        _program = program;
        if (program == 0)
        {
            ApplySwitches();
            return;
        }
        for (uint number = 1; number <= 6; number++)
            _memory.SetPanel(number, MemoryWord50.Form(new(Program9[number]), false, false));
        _memory.SetPanel(7, MemoryWord50.Form(new(_switches[6]), false, false));
    }

    private void ApplySwitches()
    {
        for (uint number = 1; number <= 7; number++)
            _memory.SetPanel(number, MemoryWord50.Form(new(_switches[number - 1]), false, false));
    }

    public static Word48[] ClearPageZeroProgram() =>
    [
        new Word48(MinimalAssembler.AssembleWord("xta 0, vtm 1777(1)")),
        new Word48(MinimalAssembler.AssembleWord("atx (1), utm -1(1)")),
        new Word48(MinimalAssembler.AssembleWord("v1m 2(1), stop")),
    ];

    private static void ValidateSwitch(int number)
    {
        if (number is < 1 or > 7) throw new ArgumentOutOfRangeException(nameof(number));
    }
}
