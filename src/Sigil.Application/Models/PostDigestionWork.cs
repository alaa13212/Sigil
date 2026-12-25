using Sigil.Domain.Enums;

namespace Sigil.Application.Models;

public record PostDigestionWork(
    int ProjectId,
    List<int> IssueIds,
    HashSet<int> NewIssueIds,
    HashSet<int> RegressionIssueIds,
    List<EventBucketIncrement> BucketIncrements,
    List<PriorityChange> PriorityChanges,
    Dictionary<int, EventIdRange> NewEvents);

/// <summary>The lowest and highest id of the events that one batch added to an issue.</summary>
public record EventIdRange(long First, long Last);

public record EventBucketIncrement(int IssueId, DateTime BucketStart, int Count);

public record PriorityChange(int IssueId, Priority OldPriority, Priority NewPriority, string Reason);
