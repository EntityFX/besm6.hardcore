namespace Besm6.Hardcore.Architecture;

/// <summary>Управляющие флаги M17 (PSW) по TO-8 §7.7.</summary>
[Flags]
public enum ControlUnitFlags : uint
{
    None = 0,
    AssignmentBlocked = 0x001,
    ProtectionBlocked = 0x002,
    StopOnInternalInterrupt = 0x004,
    StopOnControlInterrupt = 0x008,
    MatchWriteAddress = 0x010,
    ExternalInterruptsBlocked = 0x400,
    AutomaticB = 0x800
}

/// <summary>Снимок управляющих разрядов M17 (PSW).</summary>
public readonly record struct ControlUnitStatus
{
    public const uint RegisterNumber = 17;
    public const uint KnownMask = 0xC1F;
    public const uint AddressControlMask = 0x403;

    public ControlUnitFlags Flags { get; }
    public uint EncodedControls => (uint)Flags;
    public bool AssignmentBlocked => (Flags & ControlUnitFlags.AssignmentBlocked) != 0;
    public bool ProtectionBlocked => (Flags & ControlUnitFlags.ProtectionBlocked) != 0;

    public ControlUnitStatus(ControlUnitFlags flags)
    {
        if (((uint)flags & ~KnownMask) != 0)
            throw new ArgumentOutOfRangeException(nameof(flags), "Unknown host control flag; not a guest hardware fault.");
        Flags = flags;
    }

    /// <summary>PA/SA с регистром 00: замена адресных управляющих битов (TO-8 §7.8).</summary>
    public ControlUnitStatus WithSupervisorAddressControls(uint address)
    {
        if (address > 0x7FFF) throw new ArgumentOutOfRangeException(nameof(address));
        return new((ControlUnitFlags)((EncodedControls & ~AddressControlMask) | (address & AddressControlMask)));
    }
}
