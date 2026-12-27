using Sigil.Domain.Entities;
using Sigil.Domain.Enums;

namespace Sigil.Application.Models.AuditLog;

public record AuditLogEntryResponse(
    long Id,
    DateTime Timestamp,
    string UserName,
    AuditAction Action,
    string Subject,
    string SubjectName,
    int? ProjectId,
    string? ProjectName,
    List<AuditChange> Changes);

/// <summary>The rows a request can change.</summary>
/// <param name="Entity">Type of the rows.</param>
/// <param name="Keys">Values of properties the rows have in common. Empty for all rows.</param>
public sealed record AuditScope(Type Entity, IReadOnlyDictionary<string, string> Keys);

/// <summary>The rows of a scope at one time, ready to be compared.</summary>
public sealed record AuditSnapshot(AuditScope Scope, IReadOnlyDictionary<string, AuditedRow> Rows);

/// <summary>A row in the words of the audit log.</summary>
/// <param name="Values">What the fields hold, without those that say nothing about a setting.</param>
/// <param name="Secrets">Fields of which only a change is recorded.</param>
public sealed record AuditedRow(
    string Name,
    int? ProjectId,
    string? ProjectName,
    IReadOnlyDictionary<string, string?> Values,
    IReadOnlySet<string> Secrets);
