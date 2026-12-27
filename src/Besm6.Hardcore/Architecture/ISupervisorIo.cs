namespace Besm6.Hardcore.Architecture;

/// <summary>Гостевые supervisor-регистры и обмен с периферией (минимальный контракт).</summary>
public interface ISupervisorIo
{
    Word48 ReadRegister(uint register);
    void WriteRegister(uint register, Word48 value);
    Word48 ReadDevice(uint address);
    void WriteDevice(uint address, Word48 value);
    ulong PendingExternalInterrupts { get; }
    bool PendingPeripheralInterrupt { get; }
    void LatchPeripheralInterrupt();
    bool Ext32Enabled => true;
    Word48 ReadKadopam(uint address) => new(0);
    void WriteKadopam(uint address, Word48 value) { }
}
