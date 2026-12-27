namespace Sigil.Application.Services;

/// <summary>Sentry envelope item types.</summary>
public static class EnvelopeItemTypes
{
    /// <summary>An error or a message.</summary>
    public const string Event = "event";

    /// <summary>A single session, or an update of one.</summary>
    public const string Session = "session";

    /// <summary>Sessions that the SDK added up itself, as servers do.</summary>
    public const string Sessions = "sessions";

    /// <summary>A run of a scheduled job, or an update of one.</summary>
    public const string CheckIn = "check_in";

    /// <summary>What the SDK dropped before it could send it.</summary>
    public const string ClientReport = "client_report";

    /// <summary>A file that belongs to an event.</summary>
    public const string Attachment = "attachment";

    /// <summary>Label of every item type outside the known set, which keeps the labels in the metrics few.</summary>
    public const string Other = "other";

    private static readonly HashSet<string> Known =
    [
        Event,
        "transaction",
        ClientReport,
        Session,
        Sessions,
        Attachment,
        "profile",
        "profile_chunk",
        "user_report",
        "feedback",
        "replay_event",
        "replay_recording",
        "replay_video",
        CheckIn,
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
