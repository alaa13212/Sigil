namespace Sigil.Domain.Enums;

/// <summary>Why a request with events was turned away for good, or why an SDK dropped an event. The numbers are stored.</summary>
public enum IngestionLossReason
{
    /// <summary>The project, or the whole installation, was over its limit.</summary>
    RateLimited = 0,

    /// <summary>More arrived than could be stored in time.</summary>
    QueueFull = 1,

    /// <summary>The database refused the data.</summary>
    NotStorable = 2,

    /// <summary>The SDK held an event back because a request before it was over the limit.</summary>
    SdkRateLimited = 3,

    /// <summary>The SDK did not reach the server, or got an error from it.</summary>
    SdkNotSent = 4,

    /// <summary>The application reported more than the SDK could send in time.</summary>
    SdkOverflow = 5,

    /// <summary>The SDK dropped an event because of its size or an error of its own.</summary>
    SdkOther = 6,
}
