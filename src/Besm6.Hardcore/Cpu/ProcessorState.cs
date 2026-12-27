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
        set => _r = value & 0x3F;
    }

    public int InterceptCount { get; set; }
    public uint InterceptAddress { get; set; } = 16;
    public bool IsRightHalf { get; set; }
    public bool CActive { get; set; }
    public int StackCorrection { get; set; }
    public uint RawInstruction { get; set; }
    public uint EffectiveAddress { get; set; }

    // Отладочные watchpoints (E67 / *67).
    public bool DebugFetchArmed { get; set; }
    public uint DebugFetchAddress { get; set; }
    public uint DebugFetchContinuation { get; set; }
    public bool DebugFetchPrintInfo { get; set; }
    public bool DebugMemoryArmed { get; set; }
    public uint DebugMemoryAddress { get; set; }
    public uint DebugMemoryContinuation { get; set; }
    public bool DebugMemoryPrintInfo { get; set; }
    public uint DebugMemoryMode { get; set; }
    public bool DebugWatchSuppressed { get; set; }
    public uint PreviousDebugAbort { get; set; }

    public bool TryDebugFetch(uint address, uint opcode)
    {
        if (DebugWatchSuppressed || !DebugFetchArmed ||
            DebugFetchAddress != (address & 0x7FFF))
            return false;
        uint cont = DebugFetchContinuation;
        DebugFetchArmed = false;
        DebugFire(cont);
        return true;
    }

    public bool TryDebugMemory(uint address, uint mode)
    {
        if (DebugWatchSuppressed || !DebugMemoryArmed ||
            DebugMemoryMode != mode || DebugMemoryAddress != (address & 0x7FFF))
            return false;
        uint cont = DebugMemoryContinuation;
        DebugMemoryArmed = false;
        DebugFire(cont);
        return true;
    }

    private void DebugFire(uint cont)
    {
        DebugWatchSuppressed = true;
        try
        {
            PreviousDebugAbort = cont;
            K = cont & 0x7FFF;
            IsRightHalf = false;
            CActive = false;
            C = 0;
        }
        finally
        {
            DebugWatchSuppressed = false;
        }
    }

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
        StackCorrection = 0;
        RawInstruction = 0;
        EffectiveAddress = 0;
        DebugFetchArmed = false;
        DebugMemoryArmed = false;
        DebugWatchSuppressed = false;
        PreviousDebugAbort = 0;
    }
}
