using Besm6.Hardcore.Architecture;

namespace Besm6.Hardcore.Cpu;

/// <summary>
/// Изменяемое архитектурное состояние процессора БЭСМ-6.
/// </summary>
internal sealed class ProcessorState
{
    public uint K { get; set; }
    public Word48 A { get; set; }
    public Word48 Y { get; set; }
    public uint[] M { get; } = new uint[Constants.IndexRegCount];
    public uint C { get; set; }

    private uint _r;
    public uint R
    {
        get => _r;
        set => _r = value & Constants.RMask;
    }

    public int InterceptCount { get; set; }
    public uint InterceptAddress { get; set; } = 16;
    public bool IsRightHalf { get; set; }
    public bool CActive { get; set; }
    public uint EffectiveAddress { get; set; }
    public uint RawInstruction { get; set; }

    public bool IsAdditive => (R & (uint)RFlags.Add) != 0;

    public bool IsMultiplicative =>
        (R & ((uint)RFlags.Add | (uint)RFlags.Mult)) == (uint)RFlags.Mult;

    public bool IsLogical => (R & (uint)RFlags.Mode) == (uint)RFlags.Log;

    public void SetAdditive() =>
        R = (R & ~(uint)RFlags.Mode) | (uint)RFlags.Add;

    public void SetMultiplicative() =>
        R = (R & ~(uint)RFlags.Mode) | (uint)RFlags.Mult;

    public void SetLogical() =>
        R = (R & ~(uint)RFlags.Mode) | (uint)RFlags.Log;

    public void Reset()
    {
        K = 1;
        A = Word48.Zero;
        Y = Word48.Zero;
        Array.Clear(M);
        C = 0;
        R = 0;
        InterceptCount = 0;
        IsRightHalf = false;
        CActive = false;
        EffectiveAddress = 0;
        RawInstruction = 0;
    }
}
