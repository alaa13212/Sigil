namespace Sigil.Application.Models.Issues;

/// <summary>A tag whose value is not the same in every event of an issue.</summary>
/// <param name="Group">The tag and its values, the most common first.</param>
/// <param name="Total">Events the shares are taken of.</param>
/// <param name="Missing">Events without the tag.</param>
public sealed record VaryingTag(IssueTagGroup Group, int Total, int Missing)
{
    /// <summary>Whether no value comes back, as with the id of a request. Listing some of them would say nothing.</summary>
    public bool IsDifferentEveryTime => Group.Values.Count > 1 && Group.Values[0].Count == 1;
}

/// <summary>
/// Sorts the tags of an issue by what they say about it. One that differs between the events can point at the cause;
/// one that is the same everywhere only describes them.
/// </summary>
public sealed record IssueTagSpread(IReadOnlyList<VaryingTag> Varying, IReadOnlyList<IssueTagGroup> Shared)
{
    public static readonly IssueTagSpread Empty = new([], []);

    /// <param name="tags">Tags of the issue with their values.</param>
    /// <param name="occurrences">Events the tags were counted in, or <c>null</c> when they were not counted in all of them.</param>
    public static IssueTagSpread Of(IEnumerable<IssueTagGroup> tags, int? occurrences)
    {
        var varying = new List<VaryingTag>();
        var shared = new List<IssueTagGroup>();

        foreach (var tag in tags.Where(t => t.Values.Count > 0))
        {
            var missing = Math.Max(0, (occurrences ?? 0) - tag.TotalCount);
            if (tag.Values.Count > 1 || missing > 0)
                varying.Add(new VaryingTag(tag, tag.TotalCount + missing, missing));
            else
                shared.Add(tag);
        }

        return new IssueTagSpread(
            [.. varying.OrderBy(t => t.IsDifferentEveryTime).ThenByDescending(t => (double)t.Group.Values[0].Count / t.Total).ThenBy(t => t.Group.Key, StringComparer.Ordinal)],
            [.. shared.OrderBy(t => t.Key, StringComparer.Ordinal)]);
    }
}
