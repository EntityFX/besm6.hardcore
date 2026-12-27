namespace Besm6.Hardcore.Cpu;

/// <summary>Аппаратный останов по управляющему разряду при внутреннем прерывании.</summary>
public sealed class SupervisorHaltException : Exception
{
    public ulong Signal { get; }
    public SupervisorHaltException(ulong signal)
        : base("Supervisor CPU stopped on an internal hardware signal.") => Signal = signal;
}
