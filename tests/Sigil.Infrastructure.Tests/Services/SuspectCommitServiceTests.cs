using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.SourceCode;
using Sigil.Application.Models.SourceMaps;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Services;
using Sigil.Infrastructure.Tests.Fixtures;
using Sigil.Infrastructure.Tests.Persistence;

namespace Sigil.Infrastructure.Tests.Services;

[Collection(DbCollection)]
public class SuspectCommitServiceTests(TestDatabaseFixture fixture)
{
    private static readonly DateTime Start = new(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly TokenEncryptionService _encryption = new(new EphemeralDataProtectionProvider());
    private readonly ISourceCodeClient _host = Substitute.For<ISourceCodeClient>();
    private readonly ISourceMapResolver _sourceMaps = Substitute.For<ISourceMapResolver>();

    [Fact]
    public async Task Find_NamesTheCommitsOfTheReleaseThatTouchedTheStackTrace()
    {
        await using var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        var (issue, _) = await CreateAsync(ctx, "/build/src/Cart.cs", "/build/src/Outer.cs");
        Changes(["src/Cart.cs", "src/Outer.cs", "README.md"], ["new1", "new2"]);
        CommitsOf("src/Cart.cs", "new2", "old");
        CommitsOf("src/Outer.cs", "new1", "new2");

        var found = await Service(ctx).FindAsync(issue.Id);

        (found.FromRelease, found.ToRelease).Should().Be(("shop@1.0.0", "shop@1.1.0"));
        // Where it was thrown comes first, each commit once, and nothing that was there before
        found.Commits.Select(c => (c.Sha, c.File)).Should().Equal(("new2", "src/Cart.cs"), ("new1", "src/Outer.cs"));
        found.Commits[0].Message.Should().Be("Message of new2");
    }

    [Fact]
    public async Task Find_SkipsAReleaseThatNothingEverRan()
    {
        await using var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        var (issue, _) = await CreateAsync(ctx, "/build/src/Cart.cs");
        var announced = await TestHelper.CreateReleaseAsync(ctx, issue.ProjectId, "shop@1.0.5", firstSeen: Start.AddDays(4));
        (announced.Package, announced.AwaitsFirstEvent) = ("shop", true);
        await ctx.SaveChangesAsync();
        _host.GetChangesAsync(Arg.Any<ResolvedRepository>(), "1.0.5", "1.1.0").Returns(new RepositoryChanges(["README.md"], new HashSet<string> { "new9" }));
        Changes(["src/Cart.cs"], ["new1"]);
        CommitsOf("src/Cart.cs", "new1");

        (await Service(ctx).FindAsync(issue.Id)).FromRelease.Should().Be("shop@1.0.0");
    }

    [Fact]
    public async Task Find_FollowsTheSourceMap()
    {
        await using var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        var (issue, release) = await CreateAsync(ctx, "/assets/app.min.js");
        _sourceMaps.ResolveAsync(release.Id, "/assets/app.min.js", 7, 0).Returns(new ResolvedFrame("webpack://shop/./src/cart.ts", 3, 1, "pay"));
        Changes(["src/cart.ts"], ["new1"]);
        CommitsOf("src/cart.ts", "new1");

        (await Service(ctx).FindAsync(issue.Id)).Commits.Should().ContainSingle(c => c.File == "src/cart.ts" && c.Function == "pay");
    }

    [Fact]
    public async Task Find_LooksAtTheReleaseAnIssueCameBackWith()
    {
        await using var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        var (issue, _) = await CreateAsync(ctx, "/build/src/Cart.cs");
        var later = await TestHelper.CreateReleaseAsync(ctx, issue.ProjectId, "shop@1.2.0", firstSeen: Start.AddDays(9));
        later.Package = "shop";
        issue.CameBackAt = DateTime.UtcNow.AddHours(1);
        var again = await TestHelper.CreateEventAsync(ctx, issue.ProjectId, issue.Id, Start.AddDays(9), releaseId: later.Id);
        again.ReceivedAt = issue.CameBackAt.Value;
        ctx.StackFrames.Add(new StackFrame { EventId = again.Id, Filename = "/build/src/Cart.cs", LineNumber = 7, InApp = true });
        await ctx.SaveChangesAsync();
        _host.GetChangesAsync(Arg.Any<ResolvedRepository>(), "1.1.0", "1.2.0").Returns(new RepositoryChanges(["src/Cart.cs"], new HashSet<string> { "new3" }));
        CommitsOf("src/Cart.cs", "new3");

        var found = await Service(ctx).FindAsync(issue.Id);

        (found.FromRelease, found.ToRelease).Should().Be(("shop@1.1.0", "shop@1.2.0"));
    }

    [Fact]
    public async Task Find_SaysNothingOnceTheFirstEventIsGone()
    {
        await using var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        var (issue, _) = await CreateAsync(ctx, "/build/src/Cart.cs");
        issue.FirstSeen = Start;
        await ctx.SaveChangesAsync();
        Changes(["src/Cart.cs"], ["new1"]);
        CommitsOf("src/Cart.cs", "new1");

        (await Service(ctx).FindAsync(issue.Id)).Should().Be(SuspectCommitsResponse.None);
    }

    [Fact]
    public async Task Find_SurvivesAHostThatIsDown()
    {
        await using var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        var (issue, _) = await CreateAsync(ctx, "/build/src/Cart.cs");
        _host.GetCommitAsync(Arg.Any<ResolvedRepository>(), Arg.Any<string>()).Returns<Task<CommitInfo?>>(_ => throw new HttpRequestException("down"));

        (await Service(ctx).FindAsync(issue.Id)).Should().Be(SuspectCommitsResponse.None);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private SuspectCommitService Service(SigilDbContext ctx) => new(
        ctx, new LinkedRepositories(ctx, _encryption, [_host]), _sourceMaps, new MemoryCache(new MemoryCacheOptions()), NullLogger<SuspectCommitService>.Instance);

    /// <summary>A project with two releases, and an issue that came with the second one. The first file is where it was thrown.</summary>
    private async Task<(Issue Issue, Release Release)> CreateAsync(SigilDbContext ctx, params string[] files)
    {
        _host.ProviderType.Returns(ProviderType.GitHub);
        // The repository has plain tags only
        _host.GetCommitAsync(Arg.Any<ResolvedRepository>(), Arg.Is<string>(r => r.StartsWith("1."))).Returns(c => new CommitInfo(c.ArgAt<string>(1), null, null, null, null, null));

        var project = await TestHelper.CreateProjectAsync(ctx);
        var provider = new SourceCodeProvider
        {
            Name = $"P{Guid.NewGuid():N}", Type = ProviderType.GitHub, BaseUrl = "https://github.com", EncryptedAccessToken = _encryption.Encrypt("t"), CreatedAt = Start, CreatedByUserId = Guid.NewGuid(),
        };
        ctx.SourceCodeProviders.Add(provider);
        await ctx.SaveChangesAsync();
        ctx.ProjectRepositories.Add(new ProjectRepository { ProjectId = project.Id, ProviderId = provider.Id, RepositoryOwner = "acme", RepositoryName = "shop" });
        (await TestHelper.CreateReleaseAsync(ctx, project.Id, "shop@1.0.0", firstSeen: Start)).Package = "shop";
        var release = await TestHelper.CreateReleaseAsync(ctx, project.Id, "shop@1.1.0", firstSeen: Start.AddDays(5));
        release.Package = "shop";
        (await TestHelper.CreateReleaseAsync(ctx, project.Id, "other@9", firstSeen: Start.AddDays(4))).Package = "other";

        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        issue.FirstSeen = Start.AddDays(5);
        var first = await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id, Start.AddDays(5), releaseId: release.Id);
        foreach (string file in files)
        {
            ctx.StackFrames.Add(new StackFrame { EventId = first.Id, Filename = file, LineNumber = 7, InApp = true });
            await ctx.SaveChangesAsync();
        }

        return (issue, release);
    }

    private void Changes(List<string> files, HashSet<string> shas) =>
        _host.GetChangesAsync(Arg.Any<ResolvedRepository>(), "1.0.0", "1.1.0").Returns(new RepositoryChanges(files, shas));

    private void CommitsOf(string file, params string[] shas) =>
        _host.GetCommitsOfFileAsync(Arg.Any<ResolvedRepository>(), Arg.Any<string>(), file)
            .Returns(shas.Select(s => new CommitInfo(s, $"Message of {s}\n\nMore", "Ada", null, Start, $"https://example.test/{s}")).ToList());
}
