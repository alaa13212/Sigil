using Sigil.Application.Models.Issues;

namespace Sigil.Application.Tests.Models;

public class SearchCompletionTests
{
    [Theory]
    [InlineData(null, "", null, "")]
    [InlineData("bro", "", null, "bro")]
    [InlineData("timeout bro", "timeout ", null, "bro")]
    [InlineData("browser:", "", "browser", "")]
    [InlineData("is:unviewed browser:Ch", "is:unviewed ", "browser", "Ch")]
    [InlineData("browser:\"Mobile Sa", "", "browser", "Mobile Sa")]
    [InlineData("browser:Chrome ", "browser:Chrome ", null, "")]
    [InlineData(":x", "", null, ":x")]
    public void At_FindsTheTokenBeingTyped(string? search, string before, string? key, string text) =>
        SearchCompletion.At(search).Should().Be(new SearchCompletion(before, key, text));

    [Fact]
    public void WithKey_KeepsTheRestOfTheQuery() =>
        SearchCompletion.At("timeout bro").WithKey("browser").Should().Be("timeout browser:");

    [Fact]
    public void WithValue_QuotesAValueWithSpaces() =>
        SearchCompletion.At("is:unviewed browser:mob").WithValue("browser", "Mobile Safari").Should().Be("is:unviewed browser:\"Mobile Safari\" ");
}
