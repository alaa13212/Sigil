namespace Sigil.Application.Models.Common;

/// <summary>What one contributor adds to a series, with a bucket for each of its own.</summary>
/// <param name="Slot">Number of its colour, which stays the same however many others are shown, or <c>null</c> for the rest.</param>
public record TimeSeriesPart(string Name, int? Slot, IReadOnlyList<TimeSeriesPoint> Points);

/// <summary>An instant worth pointing out on a chart.</summary>
public record TimeSeriesMarker(DateTimeOffset At, string Name, string Href);

/// <summary>Markers that share a bucket, and so cannot be told apart on the chart.</summary>
public record TimeSeriesMarkerGroup(int Index, IReadOnlyList<TimeSeriesMarker> Markers);

/// <summary>Adds up and splits several series that cover the same buckets.</summary>
public static class TimeSeriesSplit
{
    /// <summary>Colours that can be told apart. Further contributors are added up as the rest.</summary>
    public const int MaxParts = 8;

    public const string RestName = "Other";

    /// <summary>The sum of all series, which must cover the same buckets.</summary>
    public static TimeSeries Sum(IReadOnlyCollection<TimeSeries> series)
    {
        if (series.Count == 0) return TimeSeries.Empty;

        var first = series.First();
        return first with { Points = AddUp(series.Select(s => s.Points).ToList()) };
    }

    /// <summary>
    /// The contributors in the order given, each with a colour of its own. When there are too many, those with the
    /// fewest events become the rest.
    /// </summary>
    public static IReadOnlyList<TimeSeriesPart> Split(IReadOnlyList<(string Name, TimeSeries Series)> contributors)
    {
        if (contributors.Count <= MaxParts)
            return [.. contributors.Select((c, index) => new TimeSeriesPart(c.Name, index, c.Series.Points))];

        var named = contributors
            .OrderByDescending(c => c.Series.Points.Sum(p => p.Count))
            .Take(MaxParts)
            .ToHashSet();
        var parts = contributors.Where(named.Contains)
            .Select((c, index) => new TimeSeriesPart(c.Name, index, c.Series.Points)).ToList();
        parts.Add(new TimeSeriesPart(RestName, null, AddUp(contributors.Where(c => !named.Contains(c)).Select(c => c.Series.Points).ToList())));
        return parts;
    }

    /// <summary>The markers inside the window of <paramref name="series"/>, by the bucket they fall into.</summary>
    public static IReadOnlyList<TimeSeriesMarkerGroup> Place(TimeSeries series, IEnumerable<TimeSeriesMarker> markers) =>
        series.Interval <= TimeSpan.Zero ? [] :
        [
            .. markers
                .Where(m => m.At >= series.From)
                .GroupBy(m => (int)((m.At - series.From) / series.Interval))
                .Where(g => g.Key < series.Points.Count)
                .OrderBy(g => g.Key)
                .Select(g => new TimeSeriesMarkerGroup(g.Key, [.. g.OrderBy(m => m.At)])),
        ];

    private static List<TimeSeriesPoint> AddUp(List<IReadOnlyList<TimeSeriesPoint>> series) =>
        [.. series[0].Select((point, index) => point with { Count = series.Sum(points => points[index].Count) })];
}
