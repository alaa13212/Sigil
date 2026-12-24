using System.Text.Json;
using Sigil.Application.Models;
using Sigil.Infrastructure.Parsing;

namespace Sigil.Infrastructure.Tests.Parsing;

public class EventPayloadReaderTests
{
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void ReadRequest_ReturnsTheRequestLineHeadersAndBody()
    {
        var request = EventPayloadReader.ReadRequest(Json(
            """{"request":{"method":"POST","url":"https://shop.example/orders","query_string":"a=1","headers":{"Host":"shop.example"},"data":{"id":7}}}"""));

        request!.Method.Should().Be("POST");
        request.Url.Should().Be("https://shop.example/orders");
        request.QueryString.Should().Be("a=1");
        request.Headers.Should().Equal(new TagSummary("Host", "shop.example"));
        JsonDocument.Parse(request.Body!).RootElement.GetProperty("id").GetInt32().Should().Be(7);
    }

    [Theory]
    [InlineData("Authorization")]
    [InlineData("cookie")]
    [InlineData("X-Api-Key")]
    [InlineData("X-CSRF-Token")]
    public void ReadRequest_HidesTheValueOfHeadersThatCarryCredentials(string header)
    {
        var request = EventPayloadReader.ReadRequest(Json("{\"request\":{\"headers\":{\"" + header + "\":\"s3cret\"}}}"));

        request!.Headers.Should().Equal(new TagSummary(header, "[hidden]"));
    }

    [Fact]
    public void ReadRequest_AcceptsHeadersAsAListOfPairs()
    {
        var request = EventPayloadReader.ReadRequest(Json("""{"request":{"headers":[["Accept","*/*"],["broken"]]}}"""));

        request!.Headers.Should().Equal(new TagSummary("Accept", "*/*"));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"request":null}""")]
    [InlineData("""{"request":{}}""")]
    [InlineData("""{"request":"GET /"}""")]
    [InlineData("[]")]
    public void ReadRequest_WithoutRequestData_ReturnsNull(string json) =>
        EventPayloadReader.ReadRequest(Json(json)).Should().BeNull();

    [Fact]
    public void ReadContexts_KeepsEveryGroupThatHasValues()
    {
        var contexts = EventPayloadReader.ReadContexts(Json(
            """{"contexts":{"os":{"type":"os","name":"Linux","rooted":false,"build":null},"empty":{"type":"x"},"odd":3}}"""));

        contexts.Should().ContainSingle();
        contexts[0].Name.Should().Be("os");
        contexts[0].Values.Should().Equal(new TagSummary("name", "Linux"), new TagSummary("rooted", "false"));
    }
}
