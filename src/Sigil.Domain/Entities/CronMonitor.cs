using Sigil.Domain.Enums;

namespace Sigil.Domain.Entities;

/// <summary>A scheduled job that reports its runs, in one environment. The SDK sends its schedule.</summary>
public class CronMonitor
{
    public int Id { get; set; }

    public int ProjectId { get; set; }
    public Project? Project { get; set; }

    /// <summary>Name that the application gave the job.</summary>
    public required string Slug { get; set; }

    public required string Environment { get; set; }

    public CronScheduleType ScheduleType { get; set; }

    /// <summary>A crontab expression, or an interval such as <c>2 hour</c>. Without one, only failed runs can be noticed.</summary>
    public string? Schedule { get; set; }

    /// <summary>IANA time zone of a crontab expression.</summary>
    public string? TimeZone { get; set; }

    /// <summary>Minutes a run may start late before it counts as missed.</summary>
    public int MarginMinutes { get; set; } = DefaultMarginMinutes;

    /// <summary>Minutes a run may take.</summary>
    public int MaxRuntimeMinutes { get; set; } = DefaultMaxRuntimeMinutes;

    /// <summary>Failed runs in a row from which on the job is failing.</summary>
    public int FailureThreshold { get; set; } = 1;

    /// <summary>Successful runs in a row after which a failing job is fine again.</summary>
    public int RecoveryThreshold { get; set; } = 1;

    public CronMonitorStatus Status { get; set; }
    public int FailuresInARow { get; set; }
    public int SuccessesInARow { get; set; }

    /// <summary>First of the failed runs in a row that made the job failing.</summary>
    public DateTime? FailingSince { get; set; }

    public DateTime? LastCheckInAt { get; set; }

    /// <summary>When the next run should start. Empty without a usable schedule.</summary>
    public DateTime? NextExpectedAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public ICollection<CronCheckIn> CheckIns { get; set; } = [];

    public const int DefaultMarginMinutes = 1;
    public const int DefaultMaxRuntimeMinutes = 30;
}

/// <summary>One run of a scheduled job, or one that did not happen.</summary>
public class CronCheckIn
{
    public long Id { get; set; }

    public int MonitorId { get; set; }
    public CronMonitor? Monitor { get; set; }

    /// <summary>Id the SDK gave the run. Empty for a run that did not happen.</summary>
    public Guid? CheckInId { get; set; }

    public CheckInStatus Status { get; set; }

    /// <summary>Whether the run started after its margin was over.</summary>
    public bool IsLate { get; set; }

    /// <summary>When the run should have started, if it has a schedule.</summary>
    public DateTime? ExpectedAt { get; set; }

    /// <summary>When it started. For a missed run, when it should have.</summary>
    public DateTime StartedAt { get; set; }

    public DateTime? FinishedAt { get; set; }

    public double? DurationSeconds { get; set; }

    public string? Release { get; set; }
}
