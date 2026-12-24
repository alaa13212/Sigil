using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Domain.Entities;
using Sigil.Domain.Ingestion;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Tests.Fixtures;

namespace Sigil.Infrastructure.Tests.Persistence;

[Collection(DbCollection)]
public class EventUserServiceTests(TestDatabaseFixture fixture)
{
    private SigilDbContext Ctx() => TestHelper.CreateContext(fixture.ConnectionString);

    private static EventUserService Create(SigilDbContext ctx)
    {
        var cache = Substitute.For<IEventUserCache>();
        cache.TryGet(Arg.Any<int>(), Arg.Any<string>(), out Arg.Any<EventUser?>()).Returns(false);
        return new EventUserService(ctx, cache);
    }

    private static ParsedEventUser User(string key, string? email = null, string? username = null) =>
        new() { UniqueIdentifier = key, Id = "42", Email = email, Username = username, Data = null };

    [Fact]
    public async Task SameUserInTwoProjects_KeepsTheDetailsApart()
    {
        await using var ctx = Ctx();
        var first = await TestHelper.CreateProjectAsync(ctx);
        var second = await TestHelper.CreateProjectAsync(ctx);
        var key = Guid.NewGuid().ToString("N");

        await Create(ctx).BulkGetOrCreateEventUsersAsync(first.Id, [User(key, email: "first@example.com")]);
        var inSecond = await Create(ctx).BulkGetOrCreateEventUsersAsync(second.Id, [User(key)]);

        inSecond.Should().ContainSingle().Which.Email.Should().BeNull();
        (await ctx.EventUsers.AsNoTracking().Where(u => u.UniqueIdentifier == key).ToListAsync())
            .Select(u => (u.ProjectId, u.Email)).Should().BeEquivalentTo([(first.Id, "first@example.com"), (second.Id, (string?)null)]);
    }

    [Fact]
    public async Task KnownUser_GetsDetailsThatWereMissingAndKeepsTheOthers()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var key = Guid.NewGuid().ToString("N");

        await Create(ctx).BulkGetOrCreateEventUsersAsync(project.Id, [User(key, username: "first")]);
        await Create(ctx).BulkGetOrCreateEventUsersAsync(project.Id, [User(key, email: "later@example.com", username: "second")]);

        var user = await ctx.EventUsers.AsNoTracking().SingleAsync(u => u.UniqueIdentifier == key);
        user.Email.Should().Be("later@example.com");
        user.Username.Should().Be("first");
    }

    [Fact]
    public async Task DeletingAProject_DeletesItsUsersAndLeavesThoseOfAnother()
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        var other = await TestHelper.CreateProjectAsync(ctx);
        var issue = await TestHelper.CreateIssueAsync(ctx, project.Id);
        var user = await TestHelper.CreateEventUserAsync(ctx, project.Id);
        var otherUser = await TestHelper.CreateEventUserAsync(ctx, other.Id);
        await TestHelper.CreateEventAsync(ctx, project.Id, issue.Id, userId: user.UniqueIdentifier);

        await ctx.Projects.Where(p => p.Id == project.Id).ExecuteDeleteAsync();

        (await ctx.EventUsers.AsNoTracking().Where(u => u.UniqueIdentifier == user.UniqueIdentifier || u.UniqueIdentifier == otherUser.UniqueIdentifier).ToListAsync())
            .Should().ContainSingle().Which.ProjectId.Should().Be(other.Id);
    }
}
