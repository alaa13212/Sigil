using Sigil.Application.Models;
using Sigil.Application.Models.Events;
using Sigil.Domain.Enums;

namespace Sigil.Application.Tests.Models;

public class EventFactsTests
{
    private static EventDetailResponse Event(
        string? release = null, string? environment = null, List<TagSummary>? tags = null, List<EventContextResponse>? contexts = null) =>
        new(1, null, 1, "Payment failed", null, null, Severity.Error, DateTime.UnixEpoch, Platform.CSharp,
            release, environment, null, [], tags ?? [], null, Contexts: contexts);

    [Fact]
    public void RepeatedTags_CoversTheFactsThatAreShownAndTheLevel()
    {
        var e = Event("shop@2.1.0", "production",
            [new("environment", "production"), new("release", "shop@2.1.0"), new("level", "error"), new("tenant", "blue")]);

        EventFacts.RepeatedTags(e).Should().Contain(["environment", "release", "level"]).And.NotContain("tenant");
    }

    [Fact]
    public void RepeatedTags_LeavesOutTagsWithoutAFact() =>
        EventFacts.RepeatedTags(Event()).Should().NotContain(["environment", "release", "browser", "device"]);

    [Fact]
    public void Of_ContextGoesBeforeTheTagOfTheSameName()
    {
        var e = Event(
            tags: [new("os", "Android"), new("browser", "Firefox 140")],
            contexts: [new("os", [new("name", "Android"), new("version", "16")])]);

        var facts = EventFacts.Of(e).ToDictionary(f => f.Label, f => f.Value);

        facts["System"].Should().Be("Android 16");
        facts["Browser"].Should().Be("Firefox 140");
    }

    [Fact]
    public void Of_AnUnknownPlatform_IsNoFact() =>
        EventFacts.Of(Event() with { Platform = Platform.Other }).Should().NotContain(f => f.Label == "Runtime");

    [Fact]
    public void Of_WithoutARuntime_NamesThePlatform_WhichNoTagRepeats()
    {
        var runtime = EventFacts.Of(Event()).Single(f => f.Label == "Runtime");

        runtime.Value.Should().NotBeEmpty();
        runtime.SaidByTags.Should().BeEmpty();
    }
}
