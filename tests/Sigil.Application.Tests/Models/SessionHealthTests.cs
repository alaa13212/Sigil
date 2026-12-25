using Sigil.Application.Models.Releases;

namespace Sigil.Application.Tests.Models;

public class SessionHealthTests
{
    [Theory]
    [InlineData(0, 10, "100%")]
    [InlineData(1, 1000, "99.9%")]
    [InlineData(1, 1_000_000, "99.99%")]
    [InlineData(1, 3, "66.66%")]
    [InlineData(3, 3, "0%")]
    [InlineData(0, 0, "—")]
    public void Format_RoundsDown_SoThatOnlyNoCrashIsAHundredPercent(int crashed, int total, string expected) =>
        SessionHealth.Format(SessionHealth.Rate(crashed, total)).Should().Be(expected);

    [Theory]
    [InlineData(null, "—")]
    [InlineData(0.0, "0%")]
    [InlineData(0.001, "<1%")]
    [InlineData(0.5, "50%")]
    [InlineData(0.999, ">99%")]
    [InlineData(1.0, "100%")]
    public void FormatAdoption_KeepsTheExtremesApart(double? adoption, string expected) =>
        SessionHealth.FormatAdoption((decimal?)adoption).Should().Be(expected);

    [Theory]
    [InlineData(1000, 50, 1000, 5, true)]
    [InlineData(1_000_000, 5000, 1_000_000, 1000, true)]
    [InlineData(1_000_000, 1500, 1_000_000, 1000, false)] // certain, but tiny
    [InlineData(100, 5, 100, 1, false)] // could be chance
    [InlineData(99, 99, 1000, 0, false)] // too few sessions
    [InlineData(1000, 50, 99, 0, false)]
    [InlineData(1000, 5, 1000, 50, false)] // better than before
    [InlineData(1000, 0, 1000, 0, false)]
    public void IsClear_NeedsADropThatIsLargeAndNotChance(int sessions, int crashed, int previousSessions, int previousCrashed, bool expected) =>
        CrashFreeDrop.IsClear(sessions, crashed, previousSessions, previousCrashed).Should().Be(expected);
}
