namespace Sigil.Domain.Enums;

public enum AlertTrigger
{
    NewIssue,           // first occurrence of a new issue
    IssueRegression,    // resolved issue receives new events, or an ignored one reaches its limit
    ThresholdExceeded,  // issue exceeds N events in time window
    NewHighSeverity,    // new issue with error/fatal severity
    UsersAffected,      // issue affects N users in time window
    EventIncrease,      // issue has N percent more events than in an earlier period
    MonitorFailure,     // scheduled job fails, does not start or does not end in time
}
