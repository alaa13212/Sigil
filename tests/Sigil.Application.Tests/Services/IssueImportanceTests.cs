using Sigil.Application.Services;
using Sigil.Domain.Enums;

namespace Sigil.Application.Tests.Services;

public class IssueImportanceTests
{
    [Fact]
    public void MoreSevere_RanksHigher_WithTheSameEvents()
    {
        var scores = new[] { Severity.Fatal, Severity.Error, Severity.Warning, Severity.Info, Severity.Debug }
            .Select(level => IssueImportance.Score(level, 100, 10, regressed: false));

        scores.Should().BeInDescendingOrder().And.OnlyHaveUniqueItems();
    }

    [Fact]
    public void FloodOfInformation_DoesNotOutrankACrash() =>
        IssueImportance.Score(Severity.Info, 100_000, 0, regressed: false)
            .Should().BeLessThan(IssueImportance.Score(Severity.Fatal, 5, 2, regressed: false));

    [Fact]
    public void ManyUsers_OutrankManyEventsOfOneUser() =>
        IssueImportance.Score(Severity.Error, 200, 100, regressed: false)
            .Should().BeGreaterThan(IssueImportance.Score(Severity.Error, 2_000, 1, regressed: false));

    [Fact]
    public void Regression_RaisesTheScore() =>
        IssueImportance.Score(Severity.Error, 10, 1, regressed: true)
            .Should().BeGreaterThan(IssueImportance.Score(Severity.Error, 10, 1, regressed: false));
}
