using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Sigil.Domain.Enums;

namespace Sigil.Domain.Entities;

public class Issue
{
    [Key]
    public int Id { get; set; }

    [MaxLength(8192)]
    public string? Title { get; set; }
    
    [Required, StringLength(64)]
    public required string Fingerprint { get; set; }

    [MaxLength(500)]
    public string? ExceptionType { get; set; }

    [MaxLength(8192)]
    public string? Culprit { get; set; }

    public IssueStatus Status { get; set; }
    public Priority Priority { get; set; }

    public DateTime FirstSeen { get; set; }
    public DateTime LastSeen { get; set; }
    public DateTime LastChangedAt { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public int? ResolvedInReleaseId { get; set; }
    public int OccurrenceCount { get; set; }
    
    public Severity Level { get; set; }

    [ForeignKey(nameof(Project))]
    public required int ProjectId { get; set; }
    public Project? Project { get; set; }
    
    [InverseProperty(nameof(CapturedEvent.Issue))]
    public ICollection<CapturedEvent> Events { get; set; } = [];
    
    [InverseProperty(nameof(IssueTag.Issue))]
    public ICollection<IssueTag> Tags { get; set; } = [];
    
    [ForeignKey(nameof(SuggestedEvent))]
    public long? SuggestedEventId { get; set; }
    public CapturedEvent? SuggestedEvent { get; set; }
    
    [ForeignKey(nameof(ResolvedBy))]
    public Guid? ResolvedById { get; set; }
    public User? ResolvedBy { get; set; }
    
    [InverseProperty(nameof(IssueActivity.Issue))]
    public ICollection<IssueActivity> Activities { get; set; } = [];

    [ForeignKey(nameof(MergeSet))]
    public int? MergeSetId { get; set; }
    public MergeSet? MergeSet { get; set; }

    // Set when the issue is ignored with "ignore future events" option
    [ForeignKey(nameof(IgnoreFilter))]
    public int? IgnoreFilterId { get; set; }
    public EventFilter? IgnoreFilter { get; set; }

    /// <summary>When the issue was ignored. Events that arrive later count towards the limits below.</summary>
    public DateTime? IgnoredAt { get; set; }

    // What opens an ignored issue again. At most one is set, and none when it is ignored for good.
    public DateTime? IgnoredUntil { get; set; }
    public int? IgnoredUntilEvents { get; set; }
    public int? IgnoredUntilUsers { get; set; }

    /// <summary>Events within 24 hours that count as an escalation, going by how frequent the issue was before.</summary>
    public int? IgnoredUntilDailyEvents { get; set; }

    /// <summary>Whether the issue opens again without anybody doing so, so its cause still has to be fixed.</summary>
    public bool IsIgnoredTemporarily => Status == IssueStatus.Ignored &&
        (IgnoredUntil ?? (object?)IgnoredUntilEvents ?? IgnoredUntilUsers ?? IgnoredUntilDailyEvents) is not null;

    /// <summary>
    /// When the first event arrived that opened the issue again by itself. Alert rules with conditions wait from here on
    /// for the first event that meets them. Empty once somebody sets the status.
    /// </summary>
    public DateTime? CameBackAt { get; set; }

    // Denormalized for full-text search
    [MaxLength(8192)]
    public string? SuggestedEventMessage { get; set; }

    [MaxLength(8192)]
    public string? SuggestedFramesSummary { get; set; }

    public ICollection<ExternalIssueLink> ExternalLinks { get; set; } = [];
}