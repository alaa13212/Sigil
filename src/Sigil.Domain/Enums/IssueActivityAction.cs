namespace Sigil.Domain.Enums;

/// <summary>What happened to an issue. The numbers are stored, and 4 to 6 belonged to actions that no longer exist.</summary>
public enum IssueActivityAction
{
    Created = 0,
    Resolved = 1,
    Unresolved = 2,
    Ignored = 3,
    Merged = 7,
    Unmerged = 8,
    Bookmarked = 9,
    PriorityChanged = 10,
}
