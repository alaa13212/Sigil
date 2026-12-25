using System.Text.Json;
using Sigil.Application.Models.Attachments;

namespace Sigil.Application.Tests.Models;

public class ViewHierarchyTests
{
    [Fact]
    public void Parse_ReadsTheElementsOfEveryWindow()
    {
        var window = ViewHierarchyNode.Parse("""
            {"rendering_system":"android_view_system","windows":[{"type":"DecorView","visible":true,"width":100.5,
             "children":[{"type":"Button","identifier":"save"},{"type":"Text","tag":"title"}]}]}
            """).Should().ContainSingle().Subject;

        window.Type.Should().Be("DecorView");
        window.Details.Should().Contain(KeyValuePair.Create("width", "100.5"));
        window.Children.Select(c => (c.Type, c.Identifier)).Should().Equal(("Button", "save"), ("Text", "title"));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("no json")]
    public void Parse_RefusesAnotherFile(string text) =>
        FluentActions.Invoking(() => ViewHierarchyNode.Parse(text)).Should().Throw<JsonException>();
}
