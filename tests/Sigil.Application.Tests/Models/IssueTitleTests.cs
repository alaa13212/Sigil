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

    [Fact]
    public void Pattern_ReplacesThePlaceholdersOfCustomRules()
    {
        IssueTitle.Pattern("Upload of {kibibytes} KiB took {millis} ms", "Upload of 512 KiB took 90 ms")
            .Should().Be("Upload of … KiB took … ms");
    }

    [Fact]
    public void Pattern_KeepsBracesTheApplicationWrote()
    {
        IssueTitle.Pattern("Missing {tenant} in {int} rows", "Missing {tenant} in 4 rows").Should().Be("Missing {tenant} in … rows");
        IssueTitle.Pattern("Missing {tenant}", "Missing {tenant}").Should().BeNull();
        IssueTitle.Pattern("Missing {tenant}").Should().BeNull();
    }

    [Theory]
    [InlineData("Cart is empty", "Cart is empty")]
    [InlineData("Query failed:\r\nSELECT 1", "Query failed…")]
    [InlineData("  padded  ", "padded")]
    public void Headline_IsTheFirstLine(string message, string expected) =>
        IssueTitle.Headline(message).Should().Be(expected);

    [Fact]
    public void Headline_OfALongLine_IsCutAtAWord()
    {
        IssueTitle.Headline("Timeout while waiting for a lock, table orders", maxLength: 24).Should().Be("Timeout while waiting…");
        IssueTitle.Headline(new string('x', 50), maxLength: 24).Should().Be(new string('x', 24) + "…");
    }

    [Theory]
    [InlineData("Order 812 failed for ann", "Order … failed for …", "Order |[812]| failed for |[ann]")]
    [InlineData("812 of 9 items", "… of … items", "[812]| of |[9]| items")]
    [InlineData("Host a:1 is down", "Host …… is down", "Host |[a:1]| is down")]
    [InlineData("a, b, c", "…, …", "[a]|, |[b, c]")]
    public void Split_MarksTheValuesThatDifferBetweenEvents(string message, string pattern, string expected)
    {
        var parts = IssueTitle.Split(message, pattern)!;

        string.Join("|", parts.Select(p => p.Varies ? $"[{p.Text}]" : p.Text)).Should().Be(expected);
        string.Concat(parts.Select(p => p.Text)).Should().Be(message);
    }

    [Theory]
    [InlineData("Order 812 fai", "Order … failed")]
    [InlineData("Order ", "Order …")]
    [InlineData("Order  failed", "Order …  failed")]
    [InlineData("Timeout", "Order … failed")]
    [InlineData("Order failed", "Order failed")]
    public void Split_AMessageThatDoesNotFollowThePattern_IsNull(string message, string pattern) =>
        IssueTitle.Split(message, pattern).Should().BeNull();
}
