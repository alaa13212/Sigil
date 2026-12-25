using Sigil.Application.Models.Alerts;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;

namespace Sigil.Application.Tests.Models;

public class AlertRuleCheckTests
{
    private static readonly CreateAlertRuleRequest Increase = new("Rule", AlertTrigger.EventIncrease, 1, 20, TimeSpan.FromHours(1), ChangePercent: 100);

    public static TheoryData<CreateAlertRuleRequest> Accepted => new()
    {
        new("Rule", AlertTrigger.NewIssue, 1),
        new("Rule", AlertTrigger.UsersAffected, 1, 5, TimeSpan.FromHours(1)),
        Increase,
        Increase with { ComparisonOffset = TimeSpan.FromHours(1) },
        Increase with { Conditions = [new("environment", "production")] },
    };

    public static TheoryData<CreateAlertRuleRequest> Refused => new()
    {
        new("Rule", AlertTrigger.UsersAffected, 1),
        new("Rule", AlertTrigger.ThresholdExceeded, 1, 0, TimeSpan.FromHours(1)),
        new("Rule", AlertTrigger.ThresholdExceeded, 1, 5, TimeSpan.Zero),
        Increase with { ChangePercent = null },
        Increase with { ThresholdCount = null },
        Increase with { ComparisonOffset = TimeSpan.FromMinutes(59) },
        Increase with { Conditions = [new("environment", " ")] },
        Increase with { Conditions = [new("", "production")] },
        Increase with { Conditions = [new("environment", new string('x', AlertRuleCheck.MaxConditionLength + 1))] },
        Increase with { Conditions = [.. Enumerable.Repeat(new AlertCondition("a", "b"), AlertRuleCheck.MaxConditions + 1)] },
    };

    [Theory, MemberData(nameof(Accepted))]
    public void Problem_OfAUsableRule_IsNull(CreateAlertRuleRequest rule) => AlertRuleCheck.Problem(rule).Should().BeNull();

    [Theory, MemberData(nameof(Refused))]
    public void Problem_OfARuleThatCannotWork_IsTold(CreateAlertRuleRequest rule) => AlertRuleCheck.Problem(rule).Should().NotBeNullOrEmpty();
}
