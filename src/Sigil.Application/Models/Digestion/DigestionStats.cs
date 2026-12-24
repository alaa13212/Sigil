namespace Sigil.Application.Models.Digestion;

public class DigestionStats
{
    public int PendingCount { get; init; }
    public int FailedCount { get; init; }
    public int BatchSize { get; init; }
    public DateTime? OldestPendingAt { get; init; }
    public List<ProjectEnvelopeStats> ByProject { get; init; } = [];

    // Throughput metrics (rolling 60-minute window)
    public double EventsPerMinute { get; init; }
    public double AvgDigestMs { get; init; }
    public double AvgParseMs { get; init; }
    public int PeakQueueDepth { get; init; }
    public int BatchesInLastHour { get; init; }
}

public class ProjectEnvelopeStats
{
    public int ProjectId { get; init; }
    // Stryker disable once String : default empty string; always overwritten by the caller
    public string ProjectName { get; init; } = string.Empty;
    public int PendingCount { get; init; }
    public int FailedCount { get; init; }
}

/// <summary>Envelopes of one project that failed with the same error.</summary>
public class EnvelopeFailureGroup
{
    public int ProjectId { get; init; }
    // Stryker disable once String : default empty string; always overwritten by the caller
    public string ProjectName { get; init; } = string.Empty;
    public string Error { get; init; } = string.Empty;
    public int Count { get; init; }
    public DateTime FirstReceivedAt { get; init; }
    public DateTime LastReceivedAt { get; init; }
}
