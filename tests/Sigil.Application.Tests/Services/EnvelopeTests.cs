using System.Text;
using System.Text.Json;
using Sigil.Application.Services;

namespace Sigil.Application.Tests.Services;

public class EnvelopeTests
{
    private const string Header = "{\"event_id\":\"5d1b1a1e\"}\n";
    private const string Event = "{\"type\":\"event\",\"length\":2}\n{}\n";
    private static readonly byte[] Binary = [0x89, (byte)'P', (byte)'\n', 0, 0xFF, (byte)'\n', 1];

    private static Envelope Read(params object[] parts) =>
        Envelope.Read(parts.SelectMany(p => p as byte[] ?? Encoding.UTF8.GetBytes((string)p)).ToArray());

    private static string Text(ReadOnlyMemory<byte> bytes) => Encoding.UTF8.GetString(bytes.Span);

    [Fact]
    public void Read_SplitsItemsAroundABinaryPayload()
    {
        var envelope = Read(Header, Event, "{\"type\":\"attachment\",\"length\":7}\n", Binary, "\n", Event);

        Text(envelope.Header).Should().Be(Header.TrimEnd());
        envelope.Items.Select(i => i.Type).Should().Equal("event", "attachment", "event");
        envelope.Items[1].Payload.ToArray().Should().Equal(Binary);
        Text(envelope.Items[2].Payload).Should().Be("{}");
    }

    [Theory]
    [InlineData("{\"type\":\"log\",\"length\":10}\nfirst\nsé")]
    [InlineData("{\"type\":\"log\",\"length\":10}\r\nfirst\nsé\r\n")]
    public void Read_TakesAPayloadThatSpansLinesByItsLength(string item)
    {
        // "é" is two bytes
        var envelope = Read(Header, item.Replace("10", "9"));

        Text(envelope.Items.Should().ContainSingle().Which.Payload).Should().Be("first\nsé");
    }

    [Theory]
    [InlineData("{\"type\":\"session\"}\n")]
    [InlineData("{\"type\":\"session\",\"length\":99}\n")]
    [InlineData("{\"type\":\"session\",\"length\":3}\n")]
    [InlineData("{\"type\":\"session\",\"length\":-1}\n")]
    public void Read_TakesOneLineWhenTheLengthIsMissingOrWrong(string itemHeader)
    {
        var envelope = Read(Header, itemHeader, "{\"a\":1}\n", Event);

        envelope.Items.Select(i => Text(i.Payload)).Should().Equal("{\"a\":1}", "{}");
    }

    [Fact]
    public void Read_KeepsAnEmptyPayload()
    {
        Read(Header, "{\"type\":\"attachment\",\"length\":0}\n\n", Event).Items.Select(i => i.Payload.Length).Should().Equal(0, 2);
    }

    [Fact]
    public void Read_AcceptsAByteOrderMarkAndNoItems()
    {
        Read(Encoding.UTF8.Preamble.ToArray(), Header, "\n").Items.Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]\n")]
    [InlineData("not a header\n")]
    [InlineData("{}\nnot a header\n{}")]
    [InlineData("{}\nnull\n{}")]
    [InlineData("{}\n{\"type\":\"event\",\"length\":\"two\"}\n{}")]
    public void Read_RefusesWhatIsNotAnEnvelope(string text)
    {
        FluentActions.Invoking(() => Read(text)).Should().Throw<JsonException>();
    }

    [Theory]
    [InlineData("client_report", "client_report")]
    [InlineData(" Event ", "event")]
    [InlineData("something_new", "other")]
    [InlineData(null, "other")]
    public void Normalize_FoldsUnknownTypesIntoOneLabel(string? type, string expected)
    {
        EnvelopeItemTypes.Normalize(type).Should().Be(expected);
    }
}
