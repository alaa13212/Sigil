namespace Sigil.Domain.Enums;

/// <summary>Why a request with events was turned away for good. The numbers are stored.</summary>
public enum IngestionLossReason
{
    /// <summary>The project, or the whole installation, was over its limit.</summary>
    RateLimited = 0,

    /// <summary>More arrived than could be stored in time.</summary>
    QueueFull = 1,

    /// <summary>The database refused the data.</summary>
    NotStorable = 2,
}
