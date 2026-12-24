using System.Text.RegularExpressions;
using Sigil.Domain.Entities;
using Sigil.Infrastructure.Persistence;

namespace Sigil.Infrastructure.Tests.Persistence;

public class DefaultNormalizationRulesTests
{
    private const string OldDates = @"\b\d{4}-\d{2}-\d{2}(?:[ T]\d{2}:\d{2}:\d{2}(?:\.\d{1,6})?)?\b";
    private static readonly DateTime Now = new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static List<TextNormalizationRule> Defaults() => DefaultNormalizationRules.Create(Now);

    private static string Normalize(IEnumerable<TextNormalizationRule> rules, string message) =>
        rules.OrderByDescending(r => r.Priority).Aggregate(message, (m, r) => Regex.Replace(m, r.Pattern, r.Replacement));

    [Fact]
    public void FindUpdates_NewProject_IsEmpty() =>
        DefaultNormalizationRules.FindUpdates(Defaults()).Should().BeEmpty();

    [Fact]
    public void FindUpdates_ReportsMissingAndOutdatedRules()
    {
        var rules = Defaults();
        rules.RemoveAll(r => r.Description == "Duration");
        rules.Single(r => r.Description == "Dates").Pattern = OldDates;

        var updates = DefaultNormalizationRules.FindUpdates(rules);

        updates.Select(u => (u.Name, u.CurrentPattern)).Should().Equal(("Dates", OldDates), ("Duration", null));
    }

    [Fact]
    public void FindUpdates_LeavesRulesTheProjectEdited()
    {
        var rules = Defaults();
        rules.Single(r => r.Description == "Numbers").Pattern = @"\b\d{3,}\b";

        DefaultNormalizationRules.FindUpdates(rules).Should().BeEmpty();
    }

    [Fact]
    public void FindUpdates_LeavesAnEditedRuleThatStillHasTheMisspelledName()
    {
        var rules = Defaults();
        var rule = rules.Single(r => r.Description == "Quoted Strings (Double Quotes)");
        rule.Description = "Quoted Strings (Souble Quotes)";
        rule.Pattern = "\"[^\"]{3,}\"";

        DefaultNormalizationRules.FindUpdates(rules).Should().BeEmpty();
    }

    [Fact]
    public void Apply_UpdatesInPlaceAndKeepsWhatTheProjectSet()
    {
        var rules = Defaults();
        var dates = rules.Single(r => r.Description == "Dates");
        (dates.Pattern, dates.Priority, dates.Enabled) = (OldDates, 7, false);

        DefaultNormalizationRules.Apply(rules, ["Dates"], 1, Now);

        rules.Should().HaveCount(DefaultNormalizationRules.All.Count);
        dates.Pattern.Should().NotBe(OldDates);
        dates.Priority.Should().Be(7);
        dates.Enabled.Should().BeFalse();
    }

    [Fact]
    public void Apply_IgnoresUpdatesThatWereNotChosen()
    {
        List<TextNormalizationRule> rules = [];

        DefaultNormalizationRules.Apply(rules, ["Numbers", "unknown"], 1, Now);

        rules.Should().ContainSingle().Which.Description.Should().Be("Numbers");
    }

    [Fact]
    public void Apply_ToProjectWithoutRules_GivesTheRulesOfANewProject()
    {
        List<TextNormalizationRule> rules = [];

        DefaultNormalizationRules.Apply(rules, DefaultNormalizationRules.All.Select(p => p.Description).ToList(), 5, Now);

        rules.Select(r => (r.Pattern, r.Priority)).Should().Equal(Defaults().Select(r => (r.Pattern, r.Priority)));
        rules.Should().OnlyContain(r => r.ProjectId == 5);
    }

    [Fact]
    public void Apply_PutsAMissingRuleAfterTheDefaultsBeforeIt()
    {
        // A copy from before "Duration" existed: every priority is 10 lower
        var rules = Defaults();
        rules.RemoveAll(r => r.Description == "Duration");
        rules.ForEach(r => r.Priority -= 10);
        const string Slow = "Command took 30,025ms";
        const string Slower = "Command took 31,053ms";
        Normalize(rules, Slow).Should().NotBe(Normalize(rules, Slower));

        DefaultNormalizationRules.Apply(rules, ["Duration"], 1, Now);

        rules.Select(r => r.Priority).Should().OnlyHaveUniqueItems();
        rules.MinBy(r => r.Priority)!.Description.Should().Be("Duration");
        Normalize(rules, Slow).Should().Be(Normalize(rules, Slower));
    }
}
