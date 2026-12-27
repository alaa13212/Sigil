using System.Text.Json;
using Sigil.Application.Models.Scrubbing;
using Sigil.Application.Services.Scrubbing;

namespace Sigil.Application.Tests.Services;

public class EventScrubberTests
{
    private static string Text(string text) => EventScrubber.Default.ScrubText(text);

    [Theory]
    [InlineData("""{"extra":{"password":"x"}}""", """{"extra":{"password":"[Filtered]"}}""")]
    [InlineData("""{"extra":{"X-Api-Key":"x","apiKey":7}}""", """{"extra":{"X-Api-Key":"[Filtered]","apiKey":"[Filtered]"}}""")]
    [InlineData("""{"request":{"headers":{"Authorization":"abc","Accept":"*/*"}}}""", """{"request":{"headers":{"Authorization":"[Filtered]","Accept":"*/*"}}}""")]
    [InlineData("""{"request":{"headers":[["Cookie","a=b"],["Accept","x"]]}}""", """{"request":{"headers":[["Cookie","[Filtered]"],["Accept","x"]]}}""")]
    [InlineData("""{"tags":[{"key":"auth_token","value":"x"}]}""", """{"tags":[{"key":"auth_token","value":"[Filtered]"}]}""")]
    [InlineData("""{"request":{"cookies":{"theme":"dark","n":[1]}}}""", """{"request":{"cookies":{"theme":"[Filtered]","n":["[Filtered]"]}}}""")]
    [InlineData("""{"request":{"data":"{\"user\":\"ada\",\"pwd\":\"x\"}"}}""", """{"request":{"data":"{\"user\":\"ada\",\"pwd\":\"[Filtered]\"}"}}""")]
    [InlineData("""{"extra":{"card":4111111111111111}}""", """{"extra":{"card":"[Filtered]"}}""")]
    [InlineData("""{"exception":{"values":[{"stacktrace":{"frames":[{"vars":{"token":"x"}}]}}]}}""", """{"exception":{"values":[{"stacktrace":{"frames":[{"vars":{"token":"[Filtered]"}}]}}]}}""")]
    public void ScrubEvent_RemovesSecretFields(string json, string expected) =>
        EventScrubber.Default.ScrubEvent(json).Should().Be(expected);

    [Theory]
    [InlineData("""{ "message" : "a  <b>  \u00e9", "extra": {"has_password":true,"max_tokens":100,"author":"ada","cookie":null} }""")]
    [InlineData("""{"modules":{"jsonwebtoken":"9.0.0","secrets":"1.0"},"sdk":{"name":"x"}}""")]
    [InlineData("""{"frames":[{"context_line":"var token=GetToken();","pre_context":["password=read()"]}]}""")]
    [InlineData("""{"event_id":"4111111111111111aaaaaaaaaaaaaaaa","timestamp":1798174388.067513,"id":4111111111111112}""")]
    public void ScrubEvent_LeavesEverythingElseExactlyAsItWas(string json) =>
        EventScrubber.Default.ScrubEvent(json).Should().BeSameAs(json);

    [Theory]
    [InlineData("GET https://x.test/?user=ada&access_token=abc&page=2", "GET https://x.test/?user=ada&access_token=[Filtered]&page=2")]
    [InlineData("Host=db;Username=u;Password=p w;Port=1", "Host=db;Username=u;Password=[Filtered] w;Port=1")]
    [InlineData("postgres://user:pass@db/app", "postgres://[Filtered]@db/app")]
    [InlineData("sent Authorization: Bearer abc123def456", "sent Authorization: Bearer [Filtered]")]
    [InlineData("card 4111 1111 1111 1111 declined", "card [Filtered] declined")]
    [InlineData("card 3782-822463-10005.", "card [Filtered].")]
    [InlineData("jwt eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0In0.abc-def", "jwt [Filtered]")]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----\nabc\n-----END RSA PRIVATE KEY----- end", "[Filtered] end")]
    public void ScrubText_RemovesWhatLooksLikeASecret(string text, string expected) => Text(text).Should().Be(expected);

    [Theory]
    [InlineData("Unexpected token = at line 4")]
    [InlineData("Basic settings are missing for the bearer")]
    [InlineData("order 4111111111111112 of 1234567890123456")]
    [InlineData("a.b.4111111111111111 v4111111111111111")]
    [InlineData("see http://x.test:8080/a@b")]
    public void ScrubText_KeepsOrdinaryText(string text) => Text(text).Should().Be(text);

    [Fact]
    public void Settings_AddFieldsAndPatterns_AndKeepOthers()
    {
        var scrubber = new EventScrubber(new ScrubbingSettings(true, ["birth_date", "internal*"], ["session-token"], [@"EMP-\d+"]));

        scrubber.ScrubEvent("""{"extra":{"birthDate":"1990","internalNote":"x","sessionToken":"token=keep","password":"x","note":"by emp-12"}}""")
            .Should().Be("""{"extra":{"birthDate":"[Filtered]","internalNote":"[Filtered]","sessionToken":"token=keep","password":"[Filtered]","note":"by [Filtered]"}}""");
    }

    [Fact]
    public void Settings_WithoutAnything_ChangeNothing()
    {
        const string json = """{"extra":{"password":"x"}}""";
        new EventScrubber(new ScrubbingSettings(false, [], [], [])).ScrubEvent(json).Should().BeSameAs(json);
        new EventScrubber(new ScrubbingSettings(false, ["other"], [], [])).ScrubEvent(json).Should().BeSameAs(json);
    }

    [Theory]
    [InlineData("(", false)]
    [InlineData("a*", false)]
    [InlineData("(?=a)b", false)]
    [InlineData(@"\bX\d+", true)]
    public void TryCreatePattern_RefusesWhatItCannotUse(string pattern, bool usable)
    {
        EventScrubber.TryCreatePattern(pattern, out _, out var problem).Should().Be(usable);
        (problem is null).Should().Be(usable);
    }

    [Fact]
    public void ScrubEvent_ScrubsBrokenJsonAsText() =>
        EventScrubber.Default.ScrubEvent("{\"password\":\"x\"").Should().Be("{\"password\":\"[Filtered]\"");
}
