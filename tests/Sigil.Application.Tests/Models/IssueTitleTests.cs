using Sigil.Application.Models.Issues;

namespace Sigil.Application.Tests.Models;

public class IssueTitleTests
{
    [Fact]
    public void Display_UsesTheMessageOfTheExampleEvent() =>
        IssueTitle.Display("Order {int} failed", "Order 812 failed").Should().Be("Order 812 failed");

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void Display_WithoutAnExample_LeavesNoPlaceholderInTheTitle(string? example) =>
        IssueTitle.Display("Order {int} of {str} failed", example).Should().Be("Order … of … failed");

    [Fact]
    public void Display_WithoutATitleOrAnExample_IsNull() =>
        IssueTitle.Display(null, null).Should().BeNull();

    [Fact]
    public void WithoutPlaceholders_KeepsBracesThatAreNotPlaceholders() =>
        IssueTitle.WithoutPlaceholders("Missing {tenant} in {}").Should().Be("Missing {tenant} in {}");

    [Fact]
    public void Pattern_IsOnlySetWhenTheMessagesOfTheGroupCanDiffer()
    {
        IssueTitle.Pattern("Order {int} failed").Should().Be("Order … failed");
        IssueTitle.Pattern("Sequence contains no elements").Should().BeNull();
        IssueTitle.Pattern(null).Should().BeNull();
    }
}
