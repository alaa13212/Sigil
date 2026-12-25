namespace Sigil.Domain.Enums;

/// <summary>What the SDK attached to an event. The numbers are stored.</summary>
public enum AttachmentKind
{
    File = 0,

    /// <summary>The elements on the screen of an app, as JSON.</summary>
    ViewHierarchy = 1,

    /// <summary>Memory of a crashed native process.</summary>
    Minidump = 2,

    AppleCrashReport = 3,
}
