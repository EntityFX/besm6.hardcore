using Besm6.Hardcore.Architecture;

namespace Besm6.Hardcore.Cpu;

/// <summary>
/// Отладочные watchpoints E67 (*67): вооружение и срабатывание на fetch/память.
/// </summary>
internal sealed class DebugWatch
{
    private bool _fetchArmed;
    private uint _fetchAddress;
    private uint _fetchContinuation;
    private bool _memoryArmed;
    private uint _memoryAddress;
    private uint _memoryContinuation;
    private uint _memoryMode;
    private uint _previousAbort;

    /// <summary>Вооружает watchpoint и возвращает нормализованный адрес перехода.</summary>
    public uint Arm(uint xfer, bool printInfo, uint mode, uint watch, uint cont)
    {
        _ = printInfo; // трассировка E67 в минимальном эмуляторе не выводится
        xfer = Constants.NormalizeAddress(xfer);
        watch = Constants.NormalizeAddress(watch);
        cont = Constants.NormalizeAddress(cont);
        if (xfer == 0)
            xfer = _previousAbort != 0 ? _previousAbort : cont;

        switch (mode)
        {
            case 0:
                _fetchArmed = true;
                _fetchAddress = watch;
                _fetchContinuation = cont;
                break;
            case 1:
            case 2:
                _memoryArmed = true;
                _memoryAddress = watch;
                _memoryContinuation = cont;
                _memoryMode = mode;
                break;
            default:
                throw new ProcessorException("Bad debug watchpoint mode");
        }

        return xfer;
    }

    public bool TryFetch(ProcessorState state, uint address)
    {
        if (!_fetchArmed || _fetchAddress != Constants.NormalizeAddress(address))
            return false;
        uint cont = _fetchContinuation;
        _fetchArmed = false;
        Fire(state, cont);
        return true;
    }

    public bool TryMemory(ProcessorState state, uint address, uint mode)
    {
        if (!_memoryArmed || _memoryMode != mode ||
            _memoryAddress != Constants.NormalizeAddress(address))
            return false;
        uint cont = _memoryContinuation;
        _memoryArmed = false;
        Fire(state, cont);
        return true;
    }

    private void Fire(ProcessorState state, uint cont)
    {
        _previousAbort = cont;
        state.K = cont;
        state.IsRightHalf = false;
        state.CActive = false;
        state.C = 0;
    }

    public void Reset()
    {
        _fetchArmed = false;
        _memoryArmed = false;
        _previousAbort = 0;
    }
}
