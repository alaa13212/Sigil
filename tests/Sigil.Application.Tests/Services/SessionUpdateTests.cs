using System.Text;
using System.Text.Json;
using Sigil.Application.Services;

namespace Sigil.Application.Tests.Services;

public class SessionUpdateTests
{
    private static readonly DateTime Started = new(2026, 12, 25, 3, 30, 59, DateTimeKind.Utc);

    private static IReadOnlyList<SessionUpdate> Read(string json, string type = "session") =>
        SessionUpdate.Read(new EnvelopeItem(type, Encoding.UTF8.GetBytes(json)));

    private static string Session(string fields) =>
        "{\"sid\":\"a\",\"started\":\"2026-12-25T06:30:59+03:00\"," + fields + "\"attrs\":{\"release\":\"app@1\",\"environment\":\"production\"}}";

    [Theory]
    [InlineData("\"init\":true,", 1, 0, 0)]
    [InlineData("\"init\":true,\"status\":\"crashed\",", 1, 1, 0)]
    [InlineData("\"init\":false,\"status\":\"crashed\",", 0, 1, 0)]
    [InlineData("\"status\":\"unhandled\",", 0, 0, 1)]
    public void Read_Session_AddsWhatTheUpdateReportsForTheFirstTime(string fields, int started, int crashed, int unhandled)
    {
        Read(Session("\"did\":\"ann\"," + fields)).Should().Equal(new SessionUpdate("app@1", "production", Started, "ann", started, crashed, unhandled));
    }

    [Theory]
    [InlineData("\"init\":false,\"status\":\"exited\",")]
    [InlineData("\"errors\":1,")]
    public void Read_Session_LeavesOutUpdatesThatChangeNoTotal(string fields) => Read(Session(fields)).Should().BeEmpty();

    [Fact]
    public void Read_Aggregates_AddsUpEveryOutcome()
    {
        Read("""
             {"aggregates":[{"started":"2026-12-25T03:30:59Z","exited":4,"errored":3,"abnormal":2,"crashed":1,"unhandled":5},
                            {"started":1798169459,"did":"bob","exited":1},
                            {"started":"2026-12-25T03:30:59Z","exited":-4}],
              "attrs":{"release":"app@1"}}
             """, "sessions").Should().Equal(
            new SessionUpdate("app@1", "", Started, null, 15, 1, 5),
            new SessionUpdate("app@1", "", Started, "bob", 1, 0, 0));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("nothing")]
    [InlineData("{\"init\":true,\"attrs\":{\"release\":\"app@1\"}}")]
    [InlineData("{\"init\":true,\"started\":\"yesterday\",\"attrs\":{\"release\":\"app@1\"}}")]
    [InlineData("{\"init\":true,\"started\":\"2026-12-25T00:00:00Z\",\"attrs\":{\"release\":\"\\ud800\"}}")]
    public void Read_RefusesWhatIsNoSession(string json) => FluentActions.Invoking(() => Read(json)).Should().Throw<JsonException>();

    [Fact]
    public void Read_RemovesZeroCharacters() =>
        Read("{\"init\":true,\"started\":\"2026-12-25T00:00:00Z\",\"attrs\":{\"release\":\"a\\u0000pp\"}}").Single().Release.Should().Be("app");
}
