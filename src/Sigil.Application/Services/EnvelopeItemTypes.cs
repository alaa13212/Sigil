namespace Sigil.Application.Services;

/// <summary>Sentry envelope item types.</summary>
public static class EnvelopeItemTypes
{
    /// <summary>An error or a message.</summary>
    public const string Event = "event";

    /// <summary>Label of every item type outside the known set, which keeps the labels in the metrics few.</summary>
    public const string Other = "other";

    private static readonly HashSet<string> Known =
    [
        Event,
        "transaction",
        "client_report",
        "session",
        "sessions",
        "attachment",
        "profile",
        "profile_chunk",
        "user_report",
        "feedback",
        "replay_event",
        "replay_recording",
        "replay_video",
        "check_in",
        "statsd",
        "metric_buckets",
        "trace_metric",
        "otel_log",
        "span",
        "log",
    ];

    /// <summary>Maps an item type onto the known set, folding unknown types into one label.</summary>
    public static string Normalize(string? type)
    {
        string trimmed = type?.Trim().ToLowerInvariant() ?? "";
        return Known.Contains(trimmed) ? trimmed : Other;
    }
}
