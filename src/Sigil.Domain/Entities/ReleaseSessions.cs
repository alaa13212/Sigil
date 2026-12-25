namespace Sigil.Domain.Entities;

/// <summary>Sessions of a release that started within one hour, in one environment. Single sessions are not stored.</summary>
public class ReleaseSessions
{
    public int ReleaseId { get; set; }
    public Release? Release { get; set; }

    /// <summary>Empty when the SDK did not name one.</summary>
    public required string Environment { get; set; }

    /// <summary>Start of the hour (UTC).</summary>
    public DateTime Hour { get; set; }

    public long Started { get; set; }

    /// <summary>Sessions that ended with a crash of the application.</summary>
    public long Crashed { get; set; }

    /// <summary>Sessions with an unhandled error that the application survived, as a web page does.</summary>
    public long Unhandled { get; set; }
}
