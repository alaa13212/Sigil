namespace Sigil.Domain.Entities;

/// <summary>A tag that an event must have to count for an alert rule. The environment of an event is a tag as well.</summary>
public record AlertCondition(string Tag, string Value);
