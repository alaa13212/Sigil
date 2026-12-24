using Sigil.Server.Client.Services;

namespace Sigil.Server.Tests;

public class IssueQueueTests
{
    private const string ListUrl = "/projects/1/issues?page=2&q=is%3amine";

    private static IssueQueue SecondPage()
    {
        var queue = new IssueQueue();
        queue.Record(1, ListUrl, [30, 10, 20], offset: 50, total: 53);
        return queue;
    }

    [Fact]
    public void Find_InTheMiddle_LeadsToBothNeighbours() =>
        SecondPage().Find(1, 10).Should().Be(new IssueQueuePosition(52, 53, PreviousId: 30, NextId: 20));

    [Fact]
    public void Find_AtTheEnds_HasOneNeighbour()
    {
        SecondPage().Find(1, 30)!.PreviousId.Should().BeNull();
        SecondPage().Find(1, 20)!.NextId.Should().BeNull();
    }

    [Theory]
    [InlineData(1, 99)]
    [InlineData(2, 10)]
    public void Find_IssueOutsideTheList_ReturnsNull(int projectId, int issueId) =>
        SecondPage().Find(projectId, issueId).Should().BeNull();

    [Fact]
    public void ListUrl_KeepsTheFiltersOfTheSameProjectOnly()
    {
        SecondPage().ListUrl(1).Should().Be(ListUrl);
        SecondPage().ListUrl(2).Should().Be("/projects/2/issues");
    }
}
