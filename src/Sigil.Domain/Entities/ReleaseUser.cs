namespace Sigil.Domain.Entities;

/// <summary>Somebody who used a release in one environment, which is what crash-free users are counted from.</summary>
public class ReleaseUser
{
    public int ReleaseId { get; set; }
    public Release? Release { get; set; }

    /// <summary>Empty when the SDK did not name one.</summary>
    public required string Environment { get; set; }

    /// <summary>Hash of the id that the SDK sent, which may be personal.</summary>
    public long UserHash { get; set; }

    public DateTime LastSeenAt { get; set; }

    /// <summary>Whether any session of the user crashed.</summary>
    public bool Crashed { get; set; }
}
