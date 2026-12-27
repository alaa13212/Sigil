using Microsoft.Extensions.Logging.Abstractions;
using Sigil.Infrastructure.Symbolication;
using System.Text.Json;
using Sigil.Domain.Ingestion;
using Sigil.Infrastructure.Parsing;
using Sigil.Infrastructure.Parsing.Models;

namespace Sigil.Infrastructure.Tests.Parsing;

public class SentryEventParserPayloadTests
{
    private static readonly JsonSerializerOptions SnakeCaseOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private static EventParsingContext MakeContext() => new()
    {
        ProjectId = 1,
        NormalizationRules = [],
        AutoTagRules = [],
        InboundFilters = [],
        StackTraceFilters = [],
    };

    private static async Task<ParsedEvent> ParseAsync(string payloadFragment)
    {
        string payload = $$"""
            {"event_id":"{{Guid.NewGuid():N}}","timestamp":"2026-07-01T12:00:00Z","platform":"csharp"{{payloadFragment}}}
            """;

        string envelope = $$"""
            {"event_id":"{{Guid.NewGuid():N}}","sent_at":"2026-07-01T12:00:00Z"}
            {"type":"event","length":{{payload.Length}}}
            {{payload}}
            """;

        var parser = new SentryEventParser([], SnakeCaseOptions, new EventSymbolicator([], NullLogger<EventSymbolicator>.Instance));
        var events = await parser.Parse(MakeContext(), envelope, DateTime.UtcNow);

        events.Should().HaveCount(1);
        return events[0];
    }

    [Fact]
    public async Task Parse_EmptyContexts_RuntimeIsNull()
    {
        var parsed = await ParseAsync(",\"contexts\":{}");

        parsed.Runtime.Should().BeNull();
    }

    [Fact]
    public async Task Parse_ContextsWithoutRuntimeKey_RuntimeIsNull()
    {
        var parsed = await ParseAsync(",\"contexts\":{\"os\":{\"name\":\"Android\"}}");

        parsed.Runtime.Should().BeNull();
    }

    [Fact]
    public async Task Parse_RuntimeWithoutVersion_KeepsNameAndEmptyVersion()
    {
        var parsed = await ParseAsync(",\"contexts\":{\"runtime\":{\"name\":\"Unity\"}}");

        parsed.Runtime.Should().NotBeNull();
        parsed.Runtime!.Name.Should().Be("Unity");
        parsed.Runtime.Version.Should().BeEmpty();
    }

    [Fact]
    public async Task Parse_RuntimeWithNameAndVersion_KeepsBoth()
    {
        var parsed = await ParseAsync(",\"contexts\":{\"runtime\":{\"name\":\".NET\",\"version\":\"10.0.0\"}}");

        parsed.Runtime.Should().NotBeNull();
        parsed.Runtime!.Name.Should().Be(".NET");
        parsed.Runtime.Version.Should().Be("10.0.0");
    }

    [Fact]
    public async Task Parse_RuntimeWithNumericVersion_KeepsNameAndNumericVersion()
    {
        var parsed = await ParseAsync(",\"contexts\":{\"runtime\":{\"name\":\"Unity\",\"version\":6000}}");

        parsed.Runtime.Should().NotBeNull();
        parsed.Runtime!.Name.Should().Be("Unity");
        parsed.Runtime.Version.Should().Be("6000");
    }

    [Fact]
    public async Task Parse_RuntimeThatIsNotAnObject_RuntimeIsNull()
    {
        var parsed = await ParseAsync(",\"contexts\":{\"runtime\":\"Unity\"}");

        parsed.Runtime.Should().BeNull();
    }

    [Fact]
    public async Task Parse_RuntimeWithoutName_RuntimeIsNull()
    {
        var parsed = await ParseAsync(",\"contexts\":{\"runtime\":{\"version\":\"10.0.0\"}}");

        parsed.Runtime.Should().BeNull();
    }

    [Fact]
    public async Task Parse_RuntimeWithNullVersion_KeepsNameAndEmptyVersion()
    {
        var parsed = await ParseAsync(",\"contexts\":{\"runtime\":{\"name\":\"Unity\",\"version\":null}}");

        parsed.Runtime.Should().NotBeNull();
        parsed.Runtime!.Name.Should().Be("Unity");
        parsed.Runtime.Version.Should().BeEmpty();
    }

    [Fact]
    public async Task Parse_ExtraWithNonStringValues_ConvertsEachValueToText()
    {
        var parsed = await ParseAsync(",\"extra\":{\"count\":3,\"ok\":true,\"obj\":{\"a\": 1},\"s\":\"x\"}");

        parsed.Extra.Should().NotBeNull();
        parsed.Extra!["count"].Should().Be("3");
        parsed.Extra["ok"].Should().Be("true");
        parsed.Extra["obj"].Should().Be("{\"a\":1}");
        parsed.Extra["s"].Should().Be("x");
    }

    [Fact]
    public async Task Parse_ExtraWithArrayValue_ConvertsValueToCompactJson()
    {
        var parsed = await ParseAsync(",\"extra\":{\"items\":[1, 2]}");

        parsed.Extra.Should().NotBeNull();
        parsed.Extra!["items"].Should().Be("[1,2]");
    }

    [Fact]
    public async Task Parse_UserDataWithNonStringValues_ConvertsEachValueToText()
    {
        var parsed = await ParseAsync(",\"user\":{\"id\":\"u1\",\"segment\":7}");

        parsed.User.Should().NotBeNull();
        parsed.User!.Id.Should().Be("u1");
        parsed.User.Data.Should().NotBeNull();
        parsed.User.Data!["segment"].Should().Be("7");
    }

    // --- Timestamps ---

    [Theory]
    [InlineData("1782907200.123")]
    [InlineData("\"1782907200.123\"")]
    [InlineData("\"2026-07-01T12:00:00.123Z\"")]
    [InlineData("\"2026-07-01T14:00:00.123+02:00\"")]
    [InlineData("\"2026-07-01T12:00:00.123\"")]
    public async Task Parse_Timestamp_AcceptsTextAndUnixTime(string timestamp)
    {
        // The last of two properties with the same name counts
        var parsed = await ParseAsync($",\"timestamp\":{timestamp}");

        parsed.Timestamp.Should().Be(new DateTime(2026, 7, 1, 12, 0, 0, 123, DateTimeKind.Utc));
        parsed.Timestamp.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Theory]
    [InlineData("1782907200.123")]
    [InlineData("\"2026-07-01T12:00:00Z\"")]
    [InlineData("\"yesterday\"")]
    [InlineData("1e300")]
    [InlineData("null")]
    [InlineData("{}")]
    public async Task Parse_BreadcrumbTimestamp_NeverDiscardsTheEvent(string timestamp)
    {
        var parsed = await ParseAsync($",\"message\":\"kept\",\"breadcrumbs\":{{\"values\":[{{\"timestamp\":{timestamp},\"message\":\"x\"}}]}}");

        parsed.Message.Should().Be("kept");
    }

    [Theory]
    [InlineData("[{\"message\":\"good\"},{\"level\":5},\"text\",null,{\"message\":\"also good\"}]")]
    [InlineData("{\"values\":[{\"message\":\"good\"},{\"data\":\"text\"},{\"message\":\"also good\"}]}")]
    public void Breadcrumbs_LeaveOutTheOnesThatCannotBeRead(string json)
    {
        JsonSerializer.Deserialize<SentryBreadcrumbs>(json, SnakeCaseOptions)!.Values!
            .Select(b => b.Message).Should().Equal("good", "also good");
    }

    [Theory]
    [InlineData("{\"headers\":[[\"Host\",\"example.com\"]],\"query_string\":[[\"a\",\"1\"]]}")]
    [InlineData("{\"headers\":{\"Accept\":[\"a\",\"b\"]},\"cookies\":{\"a\":\"1\"}}")]
    public async Task Parse_RequestInAnyShape_KeepsTheEvent(string request)
    {
        (await ParseAsync($",\"message\":\"kept\",\"request\":{request}")).Message.Should().Be("kept");
    }

    // --- Messages ---

    [Theory]
    [InlineData("\"message\":\"Cache warmed\"")]
    [InlineData("\"message\":{\"formatted\":\"Cache warmed\"}")]
    [InlineData("\"message\":{\"message\":\"Cache warmed\",\"params\":[1,null,\"x\"]}")]
    [InlineData("\"logentry\":\"Cache warmed\"")]
    [InlineData("\"logentry\":{\"message\":\"Cache %s\",\"formatted\":\"Cache warmed\"}")]
    [InlineData("\"message\":\"Cache warmed\",\"threads\":{\"values\":[]}")]
    [InlineData("\"message\":\"Cache warmed\",\"threads\":{\"values\":[{\"id\":1}]}")]
    public async Task Parse_MessageOnlyEvent_KeepsItsMessage(string fragment)
    {
        (await ParseAsync("," + fragment)).Message.Should().Be("Cache warmed");
    }

    [Fact]
    public async Task Parse_MessageNextToAnException_StillShowsTheException()
    {
        // The message is part of the fingerprint, so this may not change
        var parsed = await ParseAsync(",\"message\":\"while saving\",\"exception\":[{\"type\":\"IOException\",\"value\":\"disk full\"}]");

        parsed.Message.Should().Be("disk full");
        parsed.Stacktrace.Should().BeEmpty();
    }

    [Fact]
    public async Task Parse_WithoutAnyMessage_HasNone()
    {
        (await ParseAsync("")).Message.Should().BeNull();
    }

    // --- Culprit ---

    private static string LoggedWith(params string[] frames) =>
        $",\"message\":\"m\",\"exception\":[{{\"type\":\"T\",\"value\":\"v\",\"stacktrace\":{{\"frames\":[{string.Join(",", frames)}]}}}}]";

    private const string Handler = "{\"module\":\"Shop.Orders, Version=1.0.0.0\",\"function\":\"Handle\",\"filename\":\"Orders.cs\"}";
    private const string Logger = "{\"module\":\"Microsoft.Extensions.Logging.Logger, Microsoft.Extensions.Logging\",\"function\":\"Log\",\"filename\":\"Logger.cs\"}";

    [Fact]
    public async Task Parse_LoggedEventWithoutAppFrames_TakesTheCallerOfTheLogger()
    {
        (await ParseAsync(LoggedWith(Handler, Logger, Logger))).Culprit.Should().Be("Shop.Orders, Version=1.0.0.0 in Handle");
    }

    [Fact]
    public async Task Parse_AppFrame_StaysTheCulprit()
    {
        var app = "{\"module\":\"Shop.App\",\"function\":\"Run\",\"in_app\":true}";

        (await ParseAsync(LoggedWith(app, Handler, Logger))).Culprit.Should().Be("Shop.App in Run");
    }

    [Fact]
    public async Task Parse_LoggedEvent_KeepsEveryFrameForTheFingerprint()
    {
        (await ParseAsync(LoggedWith(Handler, Logger))).Stacktrace.Select(f => f.Function).Should().Equal("Log", "Handle");
    }

    [Theory]
    [InlineData("first line\nsecond line")]
    [InlineData("première ligne\r\nligne 2\n")]
    [InlineData("")]
    public async Task Parse_EventNextToAnAttachment_ReadsTheEvent(string content)
    {
        const string payload = """{"event_id":"9ec79c33ec9942ab8353589fcb2e04dc","timestamp":"2026-07-01T12:00:00Z","platform":"csharp"}""";
        string attachment = $$"""{"type":"attachment","length":{{System.Text.Encoding.UTF8.GetByteCount(content)}}}""" + $"\n{content}\n";
        string item = $$"""{"type":"event","length":{{payload.Length}}}""" + $"\n{payload}\n";
        var parser = new SentryEventParser([], SnakeCaseOptions, new EventSymbolicator([], NullLogger<EventSymbolicator>.Instance));

        var before = await parser.Parse(MakeContext(), "{}\n" + attachment + item, DateTime.UtcNow);
        var after = await parser.Parse(MakeContext(), "{}\n" + item + attachment, DateTime.UtcNow);

        before.Should().ContainSingle().Which.RawJson.Should().Be(payload);
        after.Should().ContainSingle().Which.RawJson.Should().Be(payload);
    }

    [Theory]
    [InlineData(@"a\u0000b", "ab")]
    [InlineData(@"\u0000\u0000", "")]
    [InlineData(@"a\\\u0000b", @"a\b")]
    [InlineData(@"a\\u0000b", @"a\u0000b")]
    public async Task Parse_ZeroCharacters_AreRemoved(string json, string expected)
    {
        var parsed = await ParseAsync($$""","tags":{"key":"{{json}}"}""");

        parsed.Tags!["key"].Should().Be(expected);
        parsed.RawJson.Should().NotContain("\0");
    }
}
