using Sigil.Application.Models.AuditLog;
using Sigil.Domain.Enums;

namespace Sigil.Application.Interfaces;

/// <summary>Writes the audit log.</summary>
public interface IAuditTrail
{
    /// <summary>Reads what a request can change, before it does.</summary>
    Task<AuditSnapshot> TakeSnapshotAsync(AuditScope scope);

    /// <summary>Records how the rows differ from the snapshot. Writes nothing if they are the same.</summary>
    /// <param name="onlyId">Id of the row the request was about, if it told. Keeps out what others changed meanwhile.</param>
    Task RecordChangesAsync(Guid userId, AuditSnapshot before, string? onlyId = null);

    /// <summary>Records something that leaves no row to compare.</summary>
    Task RecordAsync(Guid userId, AuditAction action, string subject, string subjectName);
}
