namespace Sigil.Application.Models.Issues;

/// <summary>When an ignored issue counts as escalated: a day with clearly more events than any in the week before it was ignored.</summary>
public static class IssueEscalation
{
    public static readonly TimeSpan History = TimeSpan.FromDays(7);
    public static readonly TimeSpan Period = TimeSpan.FromHours(24);

    /// <summary>Keeps a rare issue from escalating over a handful of events.</summary>
    public const int MinimumEvents = 20;

    private const int Factor = 2;

    /// <summary>How many events within <see cref="Period"/> are an escalation.</summary>
    /// <param name="buckets">Events of the issue per hour.</param>
    /// <param name="now">The moment the issue is ignored.</param>
    public static int Threshold(IEnumerable<(DateTime Start, int Count)> buckets, DateTime now)
    {
        var busiestDay = buckets
            .Where(b => b.Start > now - History)
            .GroupBy(b => (int)((now - b.Start) / Period), b => (long)b.Count)
            .Select(day => day.Sum())
            .DefaultIfEmpty()
            .Max();
        return (int)Math.Clamp(busiestDay * Factor, MinimumEvents, int.MaxValue);
    }
}
