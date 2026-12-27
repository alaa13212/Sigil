namespace Sigil.Domain.Enums;

/// <summary>What happened to the subject of an entry in the audit log. The numbers are stored.</summary>
public enum AuditAction
{
    Created = 0,
    Changed = 1,
    Deleted = 2,
}
