namespace Besm6.Hardcore.Architecture;

/// <summary>TO-8: supervisor — объединение режимов экстракодов и прерываний.</summary>
[Flags]
public enum SupervisorMode
{
    Mathematical = 0,
    Extracode = 1,
    Interrupt = 2,
}
