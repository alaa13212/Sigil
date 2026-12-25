namespace Sigil.Domain;

public static class ProjectConfigKeys
{
    public const string HighVolumeThreshold = "high_volume_threshold";

    // Per-project rate limit override (null = use global default from AppConfig)
    public const string RateLimitMaxEventsPerWindow = "rate_limit_max_events_per_window";

    // Per-project retention overrides (null = use global defaults from AppConfig)
    public const string RetentionMaxAgeDays = "retention_max_age_days";
    public const string RetentionMaxEventCount = "retention_max_event_count";

    // Per-project limits of attached files (null = use global defaults from AppConfig)
    public const string AttachmentMaxFileMegabytes = "attachment_max_file_mb";
    public const string AttachmentMaxTotalMegabytes = "attachment_max_total_mb";

    // What to remove from events before they are stored, as JSON (null = the defaults)
    public const string Scrubbing = "scrubbing";

    // Comma-separated list of origins allowed to submit SDK events for this project
    public const string AllowedCorsOrigins = "allowed_cors_origins";
}
