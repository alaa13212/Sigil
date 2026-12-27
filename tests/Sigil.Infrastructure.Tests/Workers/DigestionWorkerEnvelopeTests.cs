using Sigil.Infrastructure.Symbolication;
using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Sigil.Application.Interfaces;
using Sigil.Domain.Entities;
using Sigil.Domain.Ingestion;
using Sigil.Domain.Interfaces;
using Sigil.Infrastructure.Parsing;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Services;
using Sigil.Infrastructure.Tests.Fixtures;
using Sigil.Infrastructure.Tests.Persistence;
using Sigil.Infrastructure.Workers;

using Sigil.Infrastructure.Tests.Services;

namespace Sigil.Infrastructure.Tests.Workers;

[Collection(DbCollection)]
public class DigestionWorkerEnvelopeTests(TestDatabaseFixture fixture)
{
    private SigilDbContext Ctx() => TestHelper.CreateContext(fixture.ConnectionString);

    private class FixedDateTime(DateTime utcNow) : IDateTime
    {
        public DateTime UtcNow { get; } = utcNow;
    }

    /// <summary>Invokes the private batch processing of the worker.</summary>
    private static async Task ProcessBatchAsync(DigestionWorker worker, List<RawEnvelope> batch, CancellationToken ct)
    {
        MethodInfo method = typeof(DigestionWorker)
            .GetMethod("ProcessBatch", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new MissingMethodException(nameof(DigestionWorker), "ProcessBatch");

        await (Task)method.Invoke(worker, [ct, batch])!;
    }

    private (DigestionWorker Worker, IEventParser Parser) CreateWorker(SigilDbContext db, IEventParser? parser = null)
    {
        parser ??= Substitute.For<IEventParser>();

        var services = new ServiceCollection();
        services.AddScoped(_ => db);
        services.AddScoped<IRawEnvelopeService>(sp =>
            new RawEnvelopeService(sp.GetRequiredService<SigilDbContext>(), new FixedDateTime(DateTime.UtcNow), new FakeSigilMetrics(), Substitute.For<IIngestionLossRecorder>(), NullLogger<RawEnvelopeService>.Instance));
        services.AddScoped<IEventParsingContextBuilder>(_ => Substitute.For<IEventParsingContextBuilder>());
        services.AddSingleton(parser);
        services.AddScoped<IDigestionService>(_ => Substitute.For<IDigestionService>());

        var provider = services.BuildServiceProvider();

        var config = new BatchWorkersConfig
        {
            ["DigestionWorker"] = new BatchWorkerOptions { BatchSize = 50, FlushTimeout = TimeSpan.FromSeconds(1) }
        };

        var worker = new DigestionWorker(
            provider,
            Substitute.For<IDigestionSignal>(),
            Options.Create(config),
            new FixedDateTime(DateTime.UtcNow),
            new SigilMetrics(),
            NullLogger<DigestionWorker>.Instance);

        return (worker, parser);
    }

    [Fact]
    public async Task ProcessBatch_DeletesAnEnvelopeWithoutAnEvent()
    {
        // Earlier versions stored these, and a retry in the digestion monitor queues them again
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);

        var envelope = new RawEnvelope
        {
            ProjectId = project.Id,
            RawData = "{\"event_id\":\"5d1b1a1e\"}\n{\"type\":\"client_report\",\"length\":2}\n{}",
            ReceivedAt = DateTime.UtcNow,
        };
        ctx.RawEnvelopes.Add(envelope);
        await ctx.SaveChangesAsync();

        var (worker, _) = CreateWorker(ctx, new SentryEventParser([], JsonSerializerOptions.Web, new EventSymbolicator([], NullLogger<EventSymbolicator>.Instance)));
        await ProcessBatchAsync(worker, [envelope], CancellationToken.None);

        await using var verify = Ctx();
        (await verify.RawEnvelopes.AnyAsync(r => r.Id == envelope.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task ProcessBatch_ParsesAnEnvelopeThatCarriesAnEvent()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);

        var envelope = new RawEnvelope
        {
            ProjectId = project.Id,
            RawData = "{\"event_id\":\"5d1b1a20\"}\n{\"type\":\"event\",\"length\":2}\n{}",
            ReceivedAt = DateTime.UtcNow,
        };
        ctx.RawEnvelopes.Add(envelope);
        await ctx.SaveChangesAsync();

        var (worker, parser) = CreateWorker(ctx);
        parser.Parse(Arg.Any<EventParsingContext>(), Arg.Any<string>(), Arg.Any<DateTime>())
            .Returns(Task.FromResult(new List<ParsedEvent>()));

        await ProcessBatchAsync(worker, [envelope], CancellationToken.None);

        parser.ReceivedCalls().Should().NotBeEmpty("an event envelope is parsed");

        await using var verify = Ctx();
        var stored = await verify.RawEnvelopes.AsNoTracking().FirstOrDefaultAsync(r => r.Id == envelope.Id);

        stored?.Error.Should().BeNull("it did not fail");
    }
}
