using System.Text.Json;
using Sigil.Application.Services;

namespace Sigil.Application.Tests.Services;

public class MinidumpUploadTests
{
    private static readonly DateTime Now = new(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc);
    private static readonly MinidumpUploadFile Dump = new(MinidumpUpload.MinidumpField, "5d1b1a1e", "application/octet-stream", "MDMP-rest"u8.ToArray());

    private static JsonElement EventOf(Envelope? envelope) => JsonDocument.Parse(envelope!.Items.Single(i => i.Type == EnvelopeItemTypes.Event).Payload).RootElement;

    private static MinidumpUploadFile Packed(string field, string hex) => new(field, field, null, Convert.FromHexString(hex));

    [Fact]
    public void Form_BecomesAnEventWithItsFiles()
    {
        // { "event_id": "fb2e1f66-624a-4a48-895f-10b82f1b3325", "release": "a" }
        var @event = Packed("__sentry-event", "82A86576656E745F6964D924" + Convert.ToHexString("fb2e1f66-624a-4a48-895f-10b82f1b3325"u8) + "A772656C65617365A161");
        var log = new MinidumpUploadFile("log", "game.log", "text/plain", "x"u8.ToArray());

        var envelope = MinidumpUpload.Read([Dump, @event, log], """{"environment":"beta"}""", Now);

        envelope!.ReadEventId().Should().Be("fb2e1f66624a4a48895f10b82f1b3325");
        var json = EventOf(envelope);
        json.GetProperty("event_id").GetString().Should().Be("fb2e1f66624a4a48895f10b82f1b3325");
        json.GetProperty("release").GetString().Should().Be("a");
        json.GetProperty("environment").GetString().Should().Be("beta");
        json.GetProperty("timestamp").GetDateTime().Should().Be(Now);
        envelope.Items.Where(i => i.Type == EnvelopeItemTypes.Attachment).Select(i => (i.FileName, i.AttachmentType))
            .Should().Equal(("minidump.dmp", "event.minidump"), ("game.log", null));
    }

    [Fact]
    public void Breadcrumbs_OfBothFiles_AreInOrder()
    {
        // { "timestamp": "1".."3" }
        static string Crumb(char time) => "81A974696D657374616D70A1" + Convert.ToHexString([(byte)time]);

        var envelope = MinidumpUpload.Read([Dump, Packed("__sentry-breadcrumb1", Crumb('3')), Packed("__sentry-breadcrumb2", Crumb('1') + Crumb('2'))], null, Now);

        EventOf(envelope).GetProperty("breadcrumbs").EnumerateArray().Select(b => b.GetProperty("timestamp").GetString()).Should().Equal("1", "2", "3");
        envelope!.Items.Should().HaveCount(2);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"event_id\":\"nonsense\"}")]
    public void BadEventJson_DoesNotLoseTheCrash(string json) =>
        MinidumpUpload.Read([Dump], json, Now)!.ReadEventId().Should().HaveLength(32);

    [Fact]
    public void FormWithoutMinidump_IsRefused()
    {
        MinidumpUpload.Read([], null, Now).Should().BeNull();
        MinidumpUpload.Read([Dump with { Content = "text"u8.ToArray() }], null, Now).Should().BeNull();
        MinidumpUpload.Read([Dump with { Field = "other" }], null, Now).Should().BeNull();
    }
}
