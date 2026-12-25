using Sigil.Application.Models.Common;

namespace Sigil.Application.Tests.Models;

public class TimeSeriesSplitTests
{
    private static readonly DateTimeOffset From = new(2026, 5, 1, 0, 0, 0, TimeSpan.Zero);

    private static TimeSeries Series(params int[] counts) =>
        new(From, From.AddDays(counts.Length), TimeSpan.FromDays(1), [.. counts.Select((count, day) => new TimeSeriesPoint(From.AddDays(day), count))]);

    [Fact]
    public void Sum_AddsUpEachBucket()
    {
        var sum = TimeSeriesSplit.Sum([Series(1, 2), Series(10, 0)]);

        sum.Points.Select(p => p.Count).Should().Equal(11, 2);
        sum.From.Should().Be(From);
    }

    [Fact]
    public void Sum_OfNothing_IsEmpty() => TimeSeriesSplit.Sum([]).Should().Be(TimeSeries.Empty);

    [Fact]
    public void Split_UpToTheLimit_NamesEveryone()
    {
        var parts = TimeSeriesSplit.Split([.. Enumerable.Range(0, TimeSeriesSplit.MaxParts).Select(i => ($"p{i}", Series(i)))]);

        parts.Select(p => p.Slot).Should().Equal(Enumerable.Range(0, TimeSeriesSplit.MaxParts).Select(i => (int?)i));
    }

    [Fact]
    public void Split_BeyondTheLimit_AddsUpThoseWithTheFewestEvents()
    {
        // The first two have the fewest
        var parts = TimeSeriesSplit.Split([.. Enumerable.Range(1, TimeSeriesSplit.MaxParts + 2).Select(i => ($"p{i}", Series(i)))]);

        parts.Should().HaveCount(TimeSeriesSplit.MaxParts + 1);
        parts[0].Name.Should().Be("p3");
        parts[^1].Should().BeEquivalentTo(new { Name = TimeSeriesSplit.RestName, Slot = (int?)null });
        parts[^1].Points.Single().Count.Should().Be(3);
    }

    [Fact]
    public void Place_GroupsMarkersByBucket_AndLeavesOutThoseOutsideTheWindow()
    {
        TimeSeriesMarker At(double days) => new(From.AddDays(days), $"{days}", "");

        var groups = TimeSeriesSplit.Place(Series(0, 0, 0), [At(2.5), At(2.1), At(0), At(-0.1), At(3)]);

        groups.Select(g => g.Index).Should().Equal(0, 2);
        groups[1].Markers.Select(m => m.At).Should().Equal(From.AddDays(2.1), From.AddDays(2.5));
    }

    [Fact]
    public void Place_OnAnEmptySeries_HasNoMarkers() =>
        TimeSeriesSplit.Place(TimeSeries.Empty, [new TimeSeriesMarker(From, "1.0", "")]).Should().BeEmpty();
}
