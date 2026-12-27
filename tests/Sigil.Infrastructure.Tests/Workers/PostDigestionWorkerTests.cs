using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Sigil.Application.Interfaces;
using Sigil.Application.Models;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Tests.Fixtures;
using Sigil.Infrastructure.Tests.Persistence;
using Sigil.Infrastructure.Workers;

namespace Sigil.Infrastructure.Tests.Workers;

[Collection(DbCollection)]
public class PostDigestionWorkerTests(TestDatabaseFixture fixture)
{
    private readonly IAlertEvaluationService _alerts = Substitute.For<IAlertEvaluationService>();

    private async Task<int> RunAsync(int? ignoredUntilEvents)
    {
        await using var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        var project = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        issue.Status = IssueStatus.Ignored;
        issue.IgnoredAt = DateTime.UtcNow.AddMinutes(-1);
        issue.IgnoredUntilEvents = ignoredUntilEvents;
        await ctx.SaveChangesAsync();
        var evt = await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id);

        var clock = Substitute.For<IDateTime>();
        clock.UtcNow.Returns(DateTime.UtcNow);
        var worker = new PostDigestionWorker(new ServiceCollection()
            .AddScoped(_ => TestHelper.CreateContext(fixture.ConnectionString))
            .AddScoped(sp => TestHelper.CreateIgnoreLimits(sp.GetRequiredService<SigilDbContext>(), clock))
            .AddSingleton(Substitute.For<IMergeSetAggregator>())
            .AddSingleton(Substitute.For<IIssueActivityLogger>())
            .AddSingleton(_alerts)
            .BuildServiceProvider(), NullLogger<PostDigestionWorker>.Instance);

        var done = new TaskCompletionSource();
        var after = await TestHelper.CreateIssueAsync(ctx, project.Id);
        _alerts.EvaluateFrequencyAsync(Arg.Is<Issue>(i => i.Id == after.Id)).Returns(_ => { done.TrySetResult(); return Task.CompletedTask; });
        worker.TryEnqueue(Work(issue.Id, new EventIdRange(evt.Id, evt.Id)));
        worker.TryEnqueue(Work(after.Id, new EventIdRange(evt.Id, evt.Id)));

        using var cts = new CancellationTokenSource();
        var running = worker.RunAsync(cts.Token);
        await done.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await cts.CancelAsync();
        await running.ContinueWith(_ => { });
        return issue.Id;

        PostDigestionWork Work(int issueId, EventIdRange events) => new(project.Id, [issueId], [], [], [], [], new() { [issueId] = events });
    }

    [Fact]
    public async Task AnIgnoredIssue_SendsNoAlerts()
    {
        var issueId = await RunAsync(ignoredUntilEvents: 2);

        await _alerts.DidNotReceive().EvaluateNewIssueAsync(Arg.Is<Issue>(i => i.Id == issueId), Arg.Any<bool>(), Arg.Any<EventIdRange?>());
        await _alerts.DidNotReceive().EvaluateRegressionAsync(Arg.Is<Issue>(i => i.Id == issueId), Arg.Any<bool>(), Arg.Any<EventIdRange?>());
        await _alerts.DidNotReceive().EvaluateFrequencyAsync(Arg.Is<Issue>(i => i.Id == issueId));
    }

    [Fact]
    public async Task AnIssueThatReachedItsLimit_AlertsAsOneThatCameBack()
    {
        var issueId = await RunAsync(ignoredUntilEvents: 1);

        await _alerts.Received(1).EvaluateRegressionAsync(Arg.Is<Issue>(i => i.Id == issueId && i.Status == IssueStatus.Open && i.CameBackAt != null), true, Arg.Any<EventIdRange?>());
        await _alerts.Received(1).EvaluateFrequencyAsync(Arg.Is<Issue>(i => i.Id == issueId));
        await using var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        (await ctx.Issues.SingleAsync(i => i.Id == issueId)).Status.Should().Be(IssueStatus.Open);
    }
}
