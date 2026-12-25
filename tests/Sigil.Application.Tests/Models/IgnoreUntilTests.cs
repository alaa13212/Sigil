using Sigil.Application.Models.Issues;

namespace Sigil.Application.Tests.Models;

public class IgnoreUntilTests
{
    private static readonly DateTime Now = new(2026, 3, 10, 12, 0, 0, DateTimeKind.Utc);

    public static TheoryData<IgnoreUntil, string?> Limits => new()
    {
        { new(Time: Now.AddHours(1)), "until 10 Mar 2026, 13:00 UTC" },
        { new(Events: 1), "until the next event" },
        { new(Events: 1500), "until 1,500 new events" },
        { new(Users: 20), "until new events affect 20 users" },
        { new(Escalates: true), "until it escalates" },
        { new(), null },
        { new(Events: 1, Users: 1), null },
        { new(Time: Now), null },
        { new(Events: 0), null },
        { new(Users: IgnoreUntil.MaxCount + 1), null },
    };

    [Theory, MemberData(nameof(Limits))]
    public void ALimit_IsEitherDescribedOrRefused(IgnoreUntil until, string? description)
    {
        (until.Problem(Now) is null).Should().Be(description is not null);
        if (description is not null)
            until.Describe().Should().Be(description);
    }

    [Fact]
    public void Escalation_IsTwiceTheBusiestDayOfTheWeek()
    {
        IssueEscalation.Threshold([(Now.AddHours(-1), 30), (Now.AddHours(-20), 30), (Now.AddHours(-30), 50), (Now.AddDays(-8), 900)], Now).Should().Be(120);
        IssueEscalation.Threshold([(Now.AddHours(-1), 3)], Now).Should().Be(IssueEscalation.MinimumEvents);
        IssueEscalation.Threshold([], Now).Should().Be(IssueEscalation.MinimumEvents);
    }
}
