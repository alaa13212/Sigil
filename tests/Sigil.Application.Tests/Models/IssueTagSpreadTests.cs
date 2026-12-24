using Sigil.Application.Models.Issues;

namespace Sigil.Application.Tests.Models;

public class IssueTagSpreadTests
{
    private static IssueTagGroup Tag(string key, params int[] counts) =>
        new(key, counts.Select((count, i) => new IssueTagValue($"{key}{i}", count)).ToList(), counts.Sum());

    [Fact]
    public void Of_SeparatesTagsThatDifferFromThoseThatDoNot()
    {
        var spread = IssueTagSpread.Of([Tag("os", 10), Tag("browser", 6, 4), Tag("arch", 10)], occurrences: 10);

        spread.Varying.Select(t => t.Group.Key).Should().Equal("browser");
        spread.Shared.Select(t => t.Key).Should().Equal("arch", "os");
    }

    [Fact]
    public void Of_ATagThatSomeEventsLack_IsNotTheSameEverywhere()
    {
        var tag = IssueTagSpread.Of([Tag("job", 3)], occurrences: 10).Varying.Should().ContainSingle().Which;

        tag.Missing.Should().Be(7);
        tag.Total.Should().Be(10);
    }

    [Fact]
    public void Of_WithoutTheNumberOfEvents_CountsNoneAsMissing() =>
        IssueTagSpread.Of([Tag("job", 3)], occurrences: null).Shared.Should().ContainSingle();

    [Fact]
    public void Of_MoreCountsThanEvents_AreNotNegative() =>
        IssueTagSpread.Of([Tag("job", 6, 6)], occurrences: 10).Varying.Single().Should().Match<VaryingTag>(t => t.Missing == 0 && t.Total == 12);

    [Fact]
    public void Of_ListsClearMajoritiesFirstAndValuesThatNeverRepeatLast()
    {
        var spread = IssueTagSpread.Of([Tag("request", 1, 1, 1, 1), Tag("page", 2, 2), Tag("browser", 3, 1)], occurrences: 4);

        spread.Varying.Select(t => t.Group.Key).Should().Equal("browser", "page", "request");
        spread.Varying[^1].IsDifferentEveryTime.Should().BeTrue();
    }
}
