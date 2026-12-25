namespace Sigil.Domain.Enums;

/// <summary>How one run of a scheduled job went. The numbers are stored.</summary>
public enum CheckInStatus
{
    InProgress = 0,
    Ok = 1,
    Error = 2,

    /// <summary>The job did not start in time.</summary>
    Missed = 3,

    /// <summary>The job started, but did not finish in time.</summary>
    TimedOut = 4,
}

/// <summary>The numbers are stored.</summary>
public enum CronMonitorStatus
{
    /// <summary>No run has ended yet.</summary>
    Waiting = 0,
    Ok = 1,
    Failing = 2,
}

/// <summary>The numbers are stored.</summary>
public enum CronScheduleType
{
    Crontab = 0,
    Interval = 1,
}
