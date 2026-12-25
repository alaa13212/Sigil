namespace Sigil.Server.Auditing;

/// <summary>
/// Marks an endpoint that writes, or looks like it, but is not recorded in the audit log. One with neither this mark
/// nor <see cref="AuditedAttribute"/> is taken for forgotten and fails the tests.
/// </summary>
/// <param name="reason">Why it is left out.</param>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class NotAuditedAttribute(string reason) : Attribute
{
    public string Reason { get; } = reason;
}
