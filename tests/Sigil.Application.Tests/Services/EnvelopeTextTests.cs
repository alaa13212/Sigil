using System.Text;
using Sigil.Application.Services;

namespace Sigil.Application.Tests.Services;

public class EnvelopeTextTests
{
    private const string Header = "{\"event_id\":\"5d1b1a1e\"}\n";
    private const string Event = "{\"type\":\"event\",\"length\":2}\n{}\n";
    private static readonly byte[] Binary = [0x89, (byte)'P', (byte)'\n', 0, 0xFF, (byte)'\n', 1];

    private static byte[] Bytes(params object[] parts) =>
        parts.SelectMany(p => p as byte[] ?? Encoding.UTF8.GetBytes((string)p)).ToArray();

    [Fact]
    public void Decode_KeepsATextEnvelopeAsItWasSent()
    {
        string envelope = Header + "{\"type\":\"attachment\",\"length\":10}\r\nfirst\nsé\n" + Event;

        EnvelopeText.Decode(Bytes(envelope)).Should().Be(envelope);
    }

    [Fact]
    public void Decode_LeavesOutAByteOrderMark()
    {
        EnvelopeText.Decode([.. Encoding.UTF8.Preamble, .. Bytes(Header)]).Should().Be(Header);
    }

    [Fact]
    public void Decode_EmptiesABinaryItemAndKeepsTheItemsAroundIt()
    {
        var body = Bytes(Header, Event, "{\"type\":\"attachment\",\"length\":7,\"filename\":\"a.png\"}\n", Binary, "\n", Event);

        EnvelopeText.Decode(body).Should().Be(
            Header + Event + "{\"type\":\"attachment\",\"length\":0,\"filename\":\"a.png\"}\n\n" + Event);
    }

    [Fact]
    public void Decode_KeepsAnEventWithInvalidBytes()
    {
        var body = Bytes(Header, "{\"type\":\"event\",\"length\":11}\n", "{\"a\":\"x", new byte[] { 0, 0xFF }, "\"}\n");

        EnvelopeText.Decode(body).Should().Be(Header + "{\"type\":\"event\",\"length\":12}\n{\"a\":\"x\uFFFD\"}\n");
    }

    [Theory]
    [InlineData("{\"type\":\"attachment\",\"length\":99}\n")]
    [InlineData("{\"type\":\"attachment\",\"length\":3}\n")]
    [InlineData("{\"type\":\"attachment\",\"length\":-1}\n")]
    [InlineData("not a header\n")]
    public void Decode_MakesABrokenBinaryEnvelopeStorable(string itemHeader)
    {
        string text = EnvelopeText.Decode(Bytes(Header, itemHeader, Binary));

        text.Should().StartWith(Header + itemHeader).And.NotContain("\0");
    }
}
