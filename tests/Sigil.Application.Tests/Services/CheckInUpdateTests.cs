using System.Text;
using System.Text.Json;
using Sigil.Application.Services;
using Sigil.Domain.Enums;

namespace Sigil.Application.Tests.Services;

public class CheckInUpdateTests
{
    private static EnvelopeItem Item(string type, string json) =>
        new(type, Encoding.UTF8.GetBytes(json));

    private static CheckInUpdate Read(string json) => CheckInUpdate.Read(Item("check_in", json));

    [Fact]
    public void Read_TakesTheRunAndItsCrontabSchedule()
    {
        var update = Read("""
            {"check_in_id":"5d1b1a1e00000000000000000000abcd","monitor_slug":"nightly","status":"ok","duration":12.5,"release":"app@1","environment":"staging",
             "monitor_config":{"schedule":{"type":"crontab","value":"0 3 * * *"},"checkin_margin":5,"max_runtime":60,"timezone":"Europe/Berlin","failure_issue_threshold":2,"recovery_threshold":3}}
            """);

        update.Should().Be(new CheckInUpdate(Guid.Parse("5d1b1a1e00000000000000000000abcd"), "nightly", "staging", CheckInStatus.Ok, 12.5, "app@1",
            new CheckInSchedule(CronScheduleType.Crontab, "0 3 * * *", "Europe/Berlin", 5, 60, 2, 3)));
    }

    [Fact]
    public void Read_TakesAnInterval()
    {
        var update = Read("""{"monitor_slug":"sync","status":"in_progress","monitor_config":{"schedule":{"type":"interval","value":2,"unit":"hour"}}}""");

        update.Schedule.Should().Be(new CheckInSchedule(CronScheduleType.Interval, "2 hour", null, null, null, null, null));
        update.Environment.Should().Be("production");
        update.CheckInId.Should().BeNull();
    }

    [Theory]
    [InlineData("""{"type":"interval","value":0,"unit":"hour"}""")]
    [InlineData("""{"type":"interval","value":2,"unit":"fortnight"}""")]
    [InlineData("""{"type":"crontab"}""")]
    public void Read_LeavesOutAScheduleItCannotUse(string schedule) =>
        Read("""{"monitor_slug":"sync","status":"ok","monitor_config":{"schedule":""" + schedule + "}}").Schedule.Should().BeNull();

    [Theory]
    [InlineData("""{"status":"ok"}""")]
    [InlineData("""{"monitor_slug":"sync","status":"missed"}""")]
    [InlineData("""{"monitor_slug":"sync"}""")]
    [InlineData("[]")]
    public void Read_RefusesWhatIsNoCheckIn(string json) =>
        FluentActions.Invoking(() => Read(json)).Should().Throw<JsonException>();

    [Fact]
    public void ClientReport_CountsLostEvents_AndLeavesOutWhatTheApplicationFilters()
    {
        var lost = ClientReport.ReadLostEvents(Item("client_report", """
            {"timestamp":1,"discarded_events":[
              {"reason":"ratelimit_backoff","category":"error","quantity":3},
              {"reason":"network_error","category":"error","quantity":2},
              {"reason":"send_error","category":"default","quantity":1},
              {"reason":"queue_overflow","category":"error","quantity":4},
              {"reason":"before_send","category":"error","quantity":50},
              {"reason":"sample_rate","category":"transaction","quantity":70},
              {"reason":"network_error","category":"transaction","quantity":9},
              {"reason":"network_error","category":"error","quantity":-5}]}
            """));

        lost.Should().BeEquivalentTo(new Dictionary<IngestionLossReason, int>
        {
            [IngestionLossReason.SdkRateLimited] = 3,
            [IngestionLossReason.SdkNotSent] = 3,
            [IngestionLossReason.SdkOverflow] = 4,
        });
    }
}
