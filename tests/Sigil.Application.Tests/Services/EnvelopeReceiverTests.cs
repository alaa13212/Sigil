using System.Text;
using Sigil.Application.Interfaces;
using Sigil.Application.Services;
using Sigil.Application.Services.Scrubbing;
using Sigil.Domain.Enums;
using Sigil.Domain.Ingestion;
using Sigil.Domain.Interfaces;

namespace Sigil.Application.Tests.Services;

public class EnvelopeReceiverTests
{
    private const string Header = "{\"event_id\":\"5d1b1a1e\"}\n";
    private const string Event = "{\"type\":\"event\",\"length\":2}\n{}\n";
    private const string Transaction = "{\"type\":\"transaction\",\"length\":2}\n{}\n";
    private static readonly DateTime Now = new(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc);

    private readonly IEventIngestionWorker _worker = Substitute.For<IEventIngestionWorker>();
    private readonly IRateLimiter _limiter = Substitute.For<IRateLimiter>();
    private readonly IProjectConfigService _projectConfig = Substitute.For<IProjectConfigService>();
    private readonly ISigilMetrics _metrics = Substitute.For<ISigilMetrics>();
    private readonly IIngestionLossRecorder _losses = Substitute.For<IIngestionLossRecorder>();
    private readonly ISessionRecorder _sessions = Substitute.For<ISessionRecorder>();
    private readonly ICheckInRecorder _checkIns = Substitute.For<ICheckInRecorder>();
    private readonly IAttachmentRecorder _attachments = Substitute.For<IAttachmentRecorder>();
    private readonly EnvelopeReceiver _receiver;

    public EnvelopeReceiverTests()
    {
        var clock = Substitute.For<IDateTime>();
        clock.UtcNow.Returns(Now);
        _projectConfig.RateLimitMaxEventsPerWindow(1).Returns(5);
        _projectConfig.Scrubber(1).Returns(EventScrubber.Default);
        _limiter.TryAcquire(1, 5).Returns(true);
        _worker.TryEnqueue(Arg.Any<IngestionJobItem>()).Returns(true);
        _receiver = new EnvelopeReceiver(_worker, _limiter, _projectConfig, _metrics, _losses, _sessions, _checkIns, _attachments, clock);
    }

    private EnvelopeReceipt Receive(params object[] parts) =>
        _receiver.Receive(1, parts.SelectMany(p => p as byte[] ?? Encoding.UTF8.GetBytes((string)p)).ToArray());

    [Fact]
    public void Receive_DropsAndCountsItemsSigilDoesNotProcess()
    {
        Receive(Header, Transaction, "{\"type\":\"new_type\"}\n{}\n").Should().Be(EnvelopeReceipt.Accepted);

        _metrics.Received(1).RecordEnvelopeItemDiscarded("transaction");
        _metrics.Received(1).RecordEnvelopeItemDiscarded("other");
        _worker.ReceivedCalls().Should().BeEmpty();
        _limiter.ReceivedCalls().Should().BeEmpty("only events count towards the event limit");
    }

    [Fact]
    public void Receive_KeepsOnlyTheEventsOfAnEnvelope()
    {
        Receive(Header, "{\"type\":\"attachment\",\"length\":3}\n", new byte[] { 0, 10, 0xFF }, "\n", Event, Event)
            .Should().Be(EnvelopeReceipt.Accepted);

        _worker.Received(1).TryEnqueue(new IngestionJobItem(1, Header + Event + Event, Now));
        _limiter.Received(1).TryAcquire(1, 5);
        _metrics.Received(1).RecordEnvelopeItemDiscarded("attachment");
    }

    [Fact]
    public void Receive_MakesAnEventStorable()
    {
        Receive(Header, "{\"type\":\"event\",\"length\":11}\n", "{\"a\":\"x", new byte[] { 0, 0xFF }, "\"}");

        _worker.Received(1).TryEnqueue(new IngestionJobItem(1, Header + "{\"type\":\"event\",\"length\":12}\n{\"a\":\"x\uFFFD\"}\n", Now));
    }

    [Fact]
    public void Receive_KeepsAnUnreadableEnvelopeForTheDigestionToReport()
    {
        Receive("not an envelope", new byte[] { 0 }).Should().Be(EnvelopeReceipt.Accepted);

        _worker.Received(1).TryEnqueue(new IngestionJobItem(1, "not an envelope", Now));
        _limiter.Received(1).TryAcquire(1, 5);
    }

    [Fact]
    public void Receive_RefusesAnEventOverTheLimit()
    {
        _limiter.TryAcquire(1, 5).Returns(false);

        Receive(Header, Event).Should().Be(EnvelopeReceipt.RateLimited);
        Receive(Header, Transaction).Should().Be(EnvelopeReceipt.Accepted);
        _losses.Received(1).Record(1, IngestionLossReason.RateLimited);
        _worker.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public void Receive_ReportsAFullQueue()
    {
        _worker.TryEnqueue(Arg.Any<IngestionJobItem>()).Returns(false);

        Receive(Header, Event).Should().Be(EnvelopeReceipt.QueueFull);
        _losses.Received(1).Record(1, IngestionLossReason.QueueFull);
    }

    [Fact]
    public void Receive_RecordsSessions_EvenWhenTheEventBesideThemIsRefused()
    {
        _limiter.TryAcquire(1, 5).Returns(false);

        Receive(Header, "{\"type\":\"session\"}\n",
            "{\"init\":true,\"started\":\"2026-12-25T00:00:00Z\",\"attrs\":{\"release\":\"app@1\"}}\n", Event).Should().Be(EnvelopeReceipt.RateLimited);

        _sessions.Received(1).Record(1, Arg.Is<IReadOnlyList<SessionUpdate>>(u => u.Single().Release == "app@1"));
        _metrics.DidNotReceiveWithAnyArgs().RecordEnvelopeItemDiscarded(default!);
    }

    [Fact]
    public void Receive_RemovesSensitiveDataBeforeItIsStored()
    {
        Receive(Header, "{\"type\":\"event\"}\n{\"extra\":{\"password\":\"hunter2\"}}\n");
        Receive("no envelope, password=hunter2");

        _worker.Received(2).TryEnqueue(Arg.Is<IngestionJobItem>(i => !i.RawEnvelope.Contains("hunter2") && i.RawEnvelope.Contains("[Filtered]")));
    }

    [Fact]
    public void Receive_RecordsTheFilesOfAnEvent()
    {
        _attachments.Record(1, Arg.Any<AttachmentUpload>(), Now).Returns(true);

        Receive(Header, Event, "{\"type\":\"attachment\",\"length\":3,\"filename\":\"C:\\\\logs\\\\a.bin\",\"content_type\":\"text/plain\",\"attachment_type\":\"event.view_hierarchy\"}\n",
            new byte[] { 0, 10, 0xFF }, "\n");

        _attachments.Received(1).Record(1, Arg.Is<AttachmentUpload>(a =>
            a.EventId == "5d1b1a1e" && a.Name == "a.bin" && a.ContentType == "text/plain" && a.Kind == AttachmentKind.ViewHierarchy && a.Content.Length == 3), Now);
        _metrics.DidNotReceiveWithAnyArgs().RecordEnvelopeItemDiscarded(default!);
    }

    [Fact]
    public void Receive_DropsTheFilesOfARefusedEvent()
    {
        _limiter.TryAcquire(1, 5).Returns(false);

        Receive(Header, Event, "{\"type\":\"attachment\",\"length\":1}\n", "a\n").Should().Be(EnvelopeReceipt.RateLimited);

        _attachments.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public void Receive_DropsAFileWithoutAnEventId()
    {
        Receive("{}\n", "{\"type\":\"attachment\",\"length\":1}\n", "a\n").Should().Be(EnvelopeReceipt.Accepted);

        _attachments.ReceivedCalls().Should().BeEmpty();
        _metrics.Received(1).RecordEnvelopeItemDiscarded("attachment");
    }

    [Fact]
    public void Receive_RecordsCheckIns()
    {
        _checkIns.Record(1, Arg.Any<CheckInUpdate>()).Returns(true);

        Receive(Header, "{\"type\":\"check_in\"}\n{\"monitor_slug\":\"nightly\",\"status\":\"ok\"}\n").Should().Be(EnvelopeReceipt.Accepted);

        _checkIns.Received(1).Record(1, Arg.Is<CheckInUpdate>(u => u.Slug == "nightly"));
        _metrics.DidNotReceiveWithAnyArgs().RecordEnvelopeItemDiscarded(default!);
    }

    [Fact]
    public void Receive_RecordsWhatTheSdkLost()
    {
        Receive(Header, "{\"type\":\"client_report\"}\n{\"discarded_events\":[{\"reason\":\"network_error\",\"category\":\"error\",\"quantity\":7}]}\n");

        _losses.Received(1).Record(1, IngestionLossReason.SdkNotSent, 7);
    }

    [Fact]
    public void Receive_CountsAnUnreadableSessionAsDiscarded()
    {
        Receive(Header, "{\"type\":\"session\"}\n{}\n").Should().Be(EnvelopeReceipt.Accepted);

        _metrics.Received(1).RecordEnvelopeItemDiscarded("session");
        _sessions.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public void Minidump_MakesTheEventWaitForItsStackTrace()
    {
        const string header = "{\"event_id\":\"5d1b1a1e-0000-0000-0000-000000000001\"}\n";
        const string dump = "{\"type\":\"attachment\",\"length\":4,\"filename\":\"a.dmp\",\"attachment_type\":\"event.minidump\"}\nMDMP\n";
        var jobs = new List<IngestionJobItem>();
        _worker.TryEnqueue(Arg.Do<IngestionJobItem>(jobs.Add)).Returns(true);

        Receive(header, "{\"type\":\"event\",\"length\":15}\n{\"release\":\"a\"}\n", dump);
        Receive(header, dump);

        jobs.Should().HaveCount(2).And.OnlyContain(j => j.RawEnvelope.Contains("\"mechanism\":{\"type\":\"minidump\""));
        jobs[0].RawEnvelope.Should().Contain("\"release\":\"a\"");
        jobs[1].RawEnvelope.Should().Contain("\"event_id\":\"5d1b1a1e000000000000000000000001\"");
        _attachments.Received(2).Record(1, Arg.Is<AttachmentUpload>(a => a.Kind == AttachmentKind.Minidump && a.EventId == "5d1b1a1e000000000000000000000001"), Now);
    }
}
