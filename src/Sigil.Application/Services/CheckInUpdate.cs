using System.Text.Json;
using Sigil.Domain.Enums;

namespace Sigil.Application.Services;

/// <summary>When a scheduled job should run, as the SDK describes it.</summary>
/// <param name="Schedule">A crontab expression, or an interval such as <c>2 hour</c>.</param>
public sealed record CheckInSchedule(
    CronScheduleType Type,
    string Schedule,
    string? TimeZone,
    int? MarginMinutes,
    int? MaxRuntimeMinutes,
    int? FailureThreshold,
    int? RecoveryThreshold);

/// <summary>What a <c>check_in</c> item reports about one run of a scheduled job.</summary>
/// <param name="CheckInId">Id of the run, or <c>null</c> when it means the latest one that has not ended.</param>
/// <param name="Slug">Name of the job.</param>
/// <param name="Schedule">Only set when the SDK sent one. The job keeps the one it had otherwise.</param>
public sealed record CheckInUpdate(
    Guid? CheckInId,
    string Slug,
    string Environment,
    CheckInStatus Status,
    double? DurationSeconds,
    string? Release,
    CheckInSchedule? Schedule)
{
    public const int MaxSlugLength = 200;
    public const int MaxEnvironmentLength = 200;
    public const int MaxReleaseLength = 200;
    public const int MaxScheduleLength = 200;
    public const int MaxTimeZoneLength = 100;

    /// <summary>What the Sentry SDKs mean when they name no environment.</summary>
    public const string DefaultEnvironment = "production";

    private const int MinutesInAYear = 366 * 24 * 60;
    private const int MaxThreshold = 720;
    private static readonly string[] Units = ["minute", "hour", "day", "week", "month", "year"];

    /// <summary>Reads what an item reports.</summary>
    /// <exception cref="JsonException">The payload is not a check-in.</exception>
    public static CheckInUpdate Read(EnvelopeItem item)
    {
        using var document = JsonDocument.Parse(item.Payload);
        var root = document.RootElement;

        string slug = root.Text("monitor_slug") ?? "";
        if (slug.Length is 0 or > MaxSlugLength)
            throw new JsonException("The check-in names no usable job.");

        string environment = root.Text("environment") ?? DefaultEnvironment;
        if (environment.Length > MaxEnvironmentLength)
            throw new JsonException("The name of the environment is too long.");

        var status = root.Text("status") switch
        {
            "in_progress" => CheckInStatus.InProgress,
            "ok" => CheckInStatus.Ok,
            "error" => CheckInStatus.Error,
            _ => throw new JsonException("The check-in has no known status."),
        };

        string? release = root.Text("release");
        return new CheckInUpdate(
            Guid.TryParse(root.Text("check_in_id"), out var id) && id != Guid.Empty ? id : null,
            slug,
            environment,
            status,
            root.Property("duration") is { ValueKind: JsonValueKind.Number } duration && duration.TryGetDouble(out double seconds) && seconds is >= 0 and < MinutesInAYear * 60.0
                ? seconds
                : null,
            release?.Length <= MaxReleaseLength ? release : null,
            ReadSchedule(root.Property("monitor_config")));
    }

    private static CheckInSchedule? ReadSchedule(JsonElement config)
    {
        var schedule = config.Property("schedule");
        var type = schedule.Text("type") == "interval" ? CronScheduleType.Interval : CronScheduleType.Crontab;
        string? value = schedule.Text("value");
        if (type == CronScheduleType.Interval)
        {
            string? unit = schedule.Text("unit");
            value = int.TryParse(value, out int count) && count > 0 && Units.Contains(unit) ? $"{count} {unit}" : null;
        }

        if (value is null || value.Length > MaxScheduleLength) return null;

        string? timeZone = config.Text("timezone");
        return new CheckInSchedule(type, value,
            timeZone?.Length <= MaxTimeZoneLength ? timeZone : null,
            Number(config, "checkin_margin", 0, MinutesInAYear),
            Number(config, "max_runtime", 1, MinutesInAYear),
            Number(config, "failure_issue_threshold", 1, MaxThreshold),
            Number(config, "recovery_threshold", 1, MaxThreshold));
    }

    private static int? Number(JsonElement element, string name, int min, int max) =>
        element.Property(name) is { ValueKind: JsonValueKind.Number } value && value.TryGetDouble(out double number) && !double.IsNaN(number)
            ? (int)Math.Clamp(number, min, max)
            : null;
}
