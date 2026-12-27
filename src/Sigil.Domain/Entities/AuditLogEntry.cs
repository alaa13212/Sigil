using System.ComponentModel.DataAnnotations;
using Sigil.Domain.Enums;

namespace Sigil.Domain.Entities;

/// <summary>
/// One change of a setting, an access right or a key. Holds names as they were at that time, so it can still be read
/// after what it is about has been deleted.
/// </summary>
public class AuditLogEntry
{
    public const int MaxNameLength = 300;

    public long Id { get; set; }
    public DateTime Timestamp { get; set; }

    /// <summary>Who made the change.</summary>
    public Guid? UserId { get; set; }
    public User? User { get; set; }

    [MaxLength(MaxNameLength)]
    public required string UserName { get; set; }

    public AuditAction Action { get; set; }

    /// <summary>What kind of thing was changed, such as "Alert rule".</summary>
    [MaxLength(100)]
    public required string Subject { get; set; }

    [MaxLength(MaxNameLength)]
    public required string SubjectName { get; set; }

    /// <summary>The project it belongs to. Not a reference, as the entry outlives the project.</summary>
    public int? ProjectId { get; set; }

    [MaxLength(MaxNameLength)]
    public string? ProjectName { get; set; }

    public List<AuditChange> Changes { get; set; } = [];
}

/// <summary>A field before and after a change. Both are <c>null</c> for a secret, of which only the change is recorded.</summary>
public sealed record AuditChange(string Field, string? Before, string? After);
