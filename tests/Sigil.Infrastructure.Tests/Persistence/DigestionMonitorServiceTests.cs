using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Sigil.Application.Interfaces;
using Sigil.Domain.Entities;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Tests.Fixtures;
using Sigil.Infrastructure.Workers;

namespace Sigil.Infrastructure.Tests.Persistence;

[Collection(DbCollection)]
public class DigestionMonitorServiceTests(TestDatabaseFixture fixture)
{
    private static readonly DateTime Received = new(2025, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task FailureGroups_CollectEnvelopesWithTheSameError_AndAreRetriedTogether()
    {
        await using var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        var project = await TestHelper.CreateProjectAsync(ctx);
        (string? Error, int Hour)[] envelopes = [("boom", 1), ("boom", 3), ("bang", 2), (null, 4)];
        foreach (var (error, hour) in envelopes)
            ctx.RawEnvelopes.Add(new RawEnvelope { ProjectId = project.Id, RawData = "{}", ReceivedAt = Received.AddHours(hour), Error = error });
        await ctx.SaveChangesAsync();

        var signal = Substitute.For<IDigestionSignal>();
        var service = new DigestionMonitorService(ctx, Options.Create(new BatchWorkersConfig()),
            new RawEnvelopeService(ctx, Substitute.For<IDateTime>(), Substitute.For<ISigilMetrics>(), Substitute.For<IIngestionLossRecorder>(), NullLogger<RawEnvelopeService>.Instance), signal, Substitute.For<IDateTime>());

        var groups = (await service.GetFailureGroupsAsync(200)).Where(g => g.ProjectId == project.Id).ToList();
        groups.Select(g => (g.Error, g.Count)).Should().Equal(("boom", 2), ("bang", 1));
        groups[0].FirstReceivedAt.Should().Be(Received.AddHours(1));
        groups[0].LastReceivedAt.Should().Be(Received.AddHours(3));

        (await service.RetryFailureGroupAsync(project.Id, "boom")).Should().Be(2);
        signal.Received(1).Signal();
        (await service.GetFailureGroupsAsync(200)).Where(g => g.ProjectId == project.Id)
            .Should().ContainSingle().Which.Error.Should().Be("bang");
    }
}
