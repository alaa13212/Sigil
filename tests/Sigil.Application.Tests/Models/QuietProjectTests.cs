using Sigil.Application.Models.Overview;

namespace Sigil.Application.Tests.Models;

public class QuietProjectTests
{
    [Theory]
    [InlineData(0, 5, true)]
    [InlineData(0, 4, false)] // Often has days without events
    [InlineData(1, 7, false)] // Still reports
    public void Detect_FindsSilenceThatIsUnusual(int recentEvents, int daysBefore, bool quiet) =>
        QuietProject.Detect(recentEvents, 40, daysBefore).Should().Be(quiet ? new QuietProject(40) : null);
}
