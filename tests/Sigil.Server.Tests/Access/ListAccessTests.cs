using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sigil.Application.Models.Alerts;
using Sigil.Application.Models.Issues;
using Sigil.Application.Models.MergeSets;
using Sigil.Application.Models.Projects;
using Sigil.Application.Models.SourceCode;
using Sigil.Application.Models.Teams;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Persistence;
using Sigil.Server.Controllers.API;

namespace Sigil.Server.Tests.Access;

/// <summary>What an endpoint returns or accepts when the answer depends on the caller, beyond being let in.</summary>
[Collection(AccessCollection.Name)]
public class ListAccessTests(SigilHost host)
{
    private Task<Scene> SceneAsync() => Scene.CreateAsync(host, host.TeamId);

    private static async Task<string> ReadAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        response.StatusCode.Should().Be(HttpStatusCode.OK, path);
        return await response.Content.ReadAsStringAsync();
    }

    [Theory]
    [InlineData("projects/1/nope", "text/html", true)]
    [InlineData("api/nope", "text/html", false)]
    [InlineData("projects/1/nope", "application/json", false)]
    public async Task UnknownAddress_IsNotFound_AndShowsThePageOnlyToABrowser(string path, string accept, bool page)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Accept", accept);

        var response = await host.Client(Caller.Member).SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync()).Contains("<html").Should().Be(page);
    }

    // ── Lists over all projects ───────────────────────────────────────────────

    [Theory]
    [InlineData("api/projects")]
    [InlineData("api/projects/overviews")]
    [InlineData("api/inbox?limit=50")]
    [InlineData("api/search?q={0}")]
    public async Task List_OnlyNamesProjectsTheCallerCanSee(string path)
    {
        var scene = await SceneAsync();
        path = string.Format(path, scene.Marker);

        foreach (var caller in new[] { Caller.WithoutTeam, Caller.OtherTeam })
            (await ReadAsync(host.Client(caller), path)).Should().NotContain(scene.Marker, $"{caller} may not see the project");
        foreach (var caller in new[] { Caller.Member, Caller.TeamOwner, Caller.Administrator })
            (await ReadAsync(host.Client(caller), path)).Should().Contain(scene.Marker, $"{caller} may see the project");
    }

    [Fact]
    public async Task Search_InAForeignProject_FindsNothing()
    {
        var scene = await SceneAsync();
        var path = $"api/search?q={scene.Marker}&projectId={scene.ProjectId}";

        (await ReadAsync(host.Client(Caller.Member), path)).Should().Contain(scene.Marker);

        var refused = await host.Client(Caller.OtherTeam).GetAsync(path);
        (await refused.Content.ReadAsStringAsync()).Should().NotContain(scene.Marker);
    }

    [Theory]
    [InlineData("api/badges")]
    [InlineData("api/dashboard/sparklines")]
    public async Task NumbersPerProject_LeaveOutForeignProjects(string path)
    {
        var scene = await SceneAsync();

        (await ReadAsync(host.Client(Caller.OtherTeam), path)).Should().NotContain($"\"{scene.ProjectId}\"");
        (await ReadAsync(host.Client(Caller.WithoutTeam), path)).Should().NotContain($"\"{scene.ProjectId}\"");
        (await ReadAsync(host.Client(Caller.Member), path)).Should().Contain($"\"{scene.ProjectId}\"");
    }

    [Fact]
    public async Task ProjectKey_IsOnlyListedForThoseWhoManageTheProject()
    {
        var scene = await SceneAsync();

        (await ReadAsync(host.Client(Caller.Member), "api/projects")).Should().NotContain(scene.ApiKey);
        (await ReadAsync(host.Client(Caller.TeamAdmin), "api/projects")).Should().Contain(scene.ApiKey);
        (await ReadAsync(host.Client(Caller.Administrator), "api/projects")).Should().Contain(scene.ApiKey);
    }

    [Fact]
    public async Task Teams_AreTheOwnOnesUnlessAdministrator()
    {
        async Task<List<int>> TeamsOf(Caller caller) =>
            (await host.Client(caller).GetFromJsonAsync<List<TeamResponse>>("api/teams"))!.Select(t => t.Id).ToList();

        (await TeamsOf(Caller.WithoutTeam)).Should().BeEmpty();
        (await TeamsOf(Caller.OtherTeam)).Should().Contain(host.OtherTeamId).And.NotContain(host.TeamId);
        (await TeamsOf(Caller.Member)).Should().Contain(host.TeamId).And.NotContain(host.OtherTeamId);
        (await TeamsOf(Caller.Administrator)).Should().Contain([host.TeamId, host.OtherTeamId]);
    }

    [Fact]
    public async Task Bookmarks_DisappearWithTheAccess()
    {
        var team = await AddTeamAsync(Caller.WithoutTeam, TeamRole.Member);
        var scene = await Scene.CreateAsync(host, team);
        var client = host.Client(Caller.WithoutTeam);
        (await client.PostAsync($"api/issues/{scene.IssueId}/bookmark", null)).EnsureSuccessStatusCode();
        (await ReadAsync(client, "api/bookmarks")).Should().Contain(scene.Marker);

        await WithDbAsync(db => db.TeamMemberships.Where(m => m.TeamId == team).ExecuteDeleteAsync());

        (await ReadAsync(client, "api/bookmarks")).Should().NotContain(scene.Marker);
    }

    [Fact]
    public async Task BulkHistograms_LeaveOutForeignIssues()
    {
        var scene = await SceneAsync();

        async Task<List<string>> IssuesFor(Caller caller)
        {
            var response = await host.Client(caller).PostAsJsonAsync("api/issues/histogram/bulk", new[] { scene.IssueId });
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<Dictionary<string, JsonElement>>())!.Keys.ToList();
        }

        (await IssuesFor(Caller.OtherTeam)).Should().BeEmpty();
        (await IssuesFor(Caller.Member)).Should().Equal(scene.IssueId.ToString());
    }

    // ── Ids of another project inside an own one ──────────────────────────────

    public static TheoryData<string> CasesWithAnIdNextToTheProject => new(EndpointCases.Project
        .Where(c => c.Endpoint.Contains("{projectId:int}") && c.Endpoint.Count(x => x == '{') > 1)
        .Where(c => !c.Endpoint.Contains("/config/") && !c.Endpoint.Contains("/commits/") && !c.Endpoint.Contains("{releaseName}"))
        .Select(c => c.Endpoint));

    [Theory]
    [MemberData(nameof(CasesWithAnIdNextToTheProject))]
    public async Task IdOfAnotherProject_IsNotFoundInAnOwnOne(string endpoint)
    {
        var request = EndpointCases.Project.Single(c => c.Endpoint == endpoint);
        var foreign = await SceneAsync();
        var own = await Scene.CreateAsync(host, host.OtherTeamId);
        var path = request.Path(foreign).Replace($"projects/{foreign.ProjectId}/", $"projects/{own.ProjectId}/");
        var body = request.Body?.Invoke(own);

        // Owner of the project in the path, and nobody in the project that the id is from
        var response = await host.Client(Caller.OtherTeam).SendAsync(new HttpRequestMessage(request.Method, path)
        {
            Content = body switch { null => null, HttpContent content => content, _ => JsonContent.Create(body, body.GetType()) },
        });

        // A test message or connection reports that it failed instead
        response.StatusCode.Should().Be(endpoint.EndsWith("/test") ? HttpStatusCode.BadRequest : HttpStatusCode.NotFound, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task IssuesOfAnotherProject_CannotBeChangedThroughAnOwnOne()
    {
        var foreign = await SceneAsync();
        var own = await Scene.CreateAsync(host, host.OtherTeamId);
        var client = host.Client(Caller.OtherTeam);

        var requests = new Dictionary<string, HttpResponseMessage>
        {
            ["bulk"] = await client.PostAsJsonAsync($"api/projects/{own.ProjectId}/issues/bulk", new BulkIssueActionRequest([foreign.IssueId], Status: IssueStatus.Resolved)),
            ["create group"] = await client.PostAsJsonAsync($"api/projects/{own.ProjectId}/merge-sets", new CreateMergeSetRequest([own.IssueId, foreign.IssueId])),
            ["add to group"] = await client.PostAsJsonAsync($"api/merge-sets/{own.MergeSetId}/issues/bulk", new BulkAddIssuesToMergeSetRequest([foreign.IssueId])),
            ["primary of group"] = await client.PutAsJsonAsync($"api/merge-sets/{own.MergeSetId}/primary", new SetPrimaryRequest(foreign.IssueId)),
            ["ticket"] = await client.PostAsJsonAsync($"api/issues/{own.SecondIssueId}/external-links", new CreateExternalIssueLinkRequest(foreign.TrackerConfigId)),
        };

        foreach (var (name, response) in requests)
            ((int)response.StatusCode).Should().BeInRange(400, 499, name);

        var issue = await WithDbAsync(db => db.Issues.AsNoTracking().SingleAsync(i => i.Id == foreign.IssueId));
        issue.Status.Should().Be(IssueStatus.Open);
        issue.MergeSetId.Should().BeNull();
    }

    [Fact]
    public async Task AffectedUsers_LeaveOutForeignIssues()
    {
        var foreign = await SceneAsync();
        var own = await Scene.CreateAsync(host, host.OtherTeamId);

        var response = await host.Client(Caller.OtherTeam).PostAsJsonAsync($"api/projects/{own.ProjectId}/issues/affected-users", new[] { foreign.IssueId });

        (await response.Content.ReadFromJsonAsync<Dictionary<string, JsonElement>>()).Should().BeEmpty();
    }

    [Fact]
    public async Task Issue_CannotBeAssignedToSomebodyOutsideOfTheProject()
    {
        var scene = await SceneAsync();
        var client = host.Client(Caller.Member);

        (await client.PutAsJsonAsync($"api/issues/{scene.IssueId}/assign", new AssignRequest(host.UserId(Caller.OtherTeam))))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PutAsJsonAsync($"api/issues/{scene.IssueId}/assign", new AssignRequest(host.UserId(Caller.TeamAdmin))))
            .IsSuccessStatusCode.Should().BeTrue();
    }

    // ── Things that belong to the instance ────────────────────────────────────

    [Fact]
    public async Task TeamAdmin_OnlyReusesChannelsAndProvidersTheProjectHas()
    {
        var foreign = await SceneAsync();
        var own = await Scene.CreateAsync(host, host.OtherTeamId);
        var client = host.Client(Caller.OtherTeam);

        async Task<HttpStatusCode> RuleAsync(HttpClient by, int channelId) =>
            (await by.PostAsJsonAsync($"api/projects/{own.ProjectId}/alert-rules", new CreateAlertRuleRequest("Rule", AlertTrigger.NewIssue, channelId))).StatusCode;
        async Task<HttpStatusCode> RepositoryAsync(HttpClient by, int providerId) =>
            (await by.PostAsJsonAsync($"api/projects/{own.ProjectId}/repositories", new LinkRepositoryRequest(providerId, "o", Guid.NewGuid().ToString("N"), null))).StatusCode;

        (await RuleAsync(client, foreign.AlertChannelId)).Should().Be(HttpStatusCode.BadRequest);
        (await RuleAsync(client, own.AlertChannelId)).Should().Be(HttpStatusCode.Created);
        (await RuleAsync(host.Client(Caller.Administrator), foreign.AlertChannelId)).Should().Be(HttpStatusCode.Created);

        ((int)await RepositoryAsync(client, foreign.ProviderId)).Should().BeInRange(400, 403);
        ((int)await RepositoryAsync(client, own.ProviderId)).Should().BeInRange(200, 201);
        ((int)await RepositoryAsync(host.Client(Caller.Administrator), foreign.ProviderId)).Should().BeInRange(200, 201);
    }

    [Theory]
    [InlineData(Caller.WithoutTeam, true, HttpStatusCode.Forbidden)]
    [InlineData(Caller.OtherTeam, true, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Member, true, HttpStatusCode.Forbidden)]
    [InlineData(Caller.TeamAdmin, true, HttpStatusCode.Created)]
    [InlineData(Caller.TeamAdmin, false, HttpStatusCode.Forbidden)]
    [InlineData(Caller.Administrator, false, HttpStatusCode.Created)]
    public async Task CreateProject_NeedsATeamTheCallerManages(Caller caller, bool inTeam, HttpStatusCode expected)
    {
        var response = await host.Client(caller).PostAsJsonAsync("api/projects",
            new CreateProjectRequest(Guid.NewGuid().ToString("N"), Platform.CSharp, inTeam ? host.TeamId : null));

        response.StatusCode.Should().Be(expected);
    }

    [Fact]
    public async Task TeamNameInUse_IsAConflictWithAReason()
    {
        var team = await AddTeamAsync(Caller.WithoutTeam, TeamRole.Owner);
        var client = host.Client(Caller.WithoutTeam);

        foreach (var response in new[]
                 {
                     await client.PostAsJsonAsync("api/teams", new CreateTeamRequest("Other team")),
                     await client.PutAsJsonAsync($"api/teams/{team}", new CreateTeamRequest("Other team")),
                 })
        {
            response.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await response.Content.ReadAsStringAsync()).Should().Contain("already a team named");
        }

        await WithDbAsync(db => db.Teams.Where(t => t.Id == team).ExecuteDeleteAsync());
    }

    // ── Shared links and scripts ──────────────────────────────────────────────

    [Fact]
    public async Task SharedLink_OpensItsIssueWithoutAnAccountAndNothingElse()
    {
        var scene = await SceneAsync();
        var client = host.Client(Caller.Anonymous);

        (await ReadAsync(client, $"api/shared/{scene.ShareToken}")).Should().Contain(scene.Marker);
        (await ReadAsync(client, $"api/shared/{scene.ShareToken}/events/{scene.EventId}")).Should().Contain(scene.Marker);

        (await client.GetAsync($"api/shared/{scene.ShareToken}/events/{scene.MergedEventId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.GetAsync($"api/shared/{Guid.NewGuid()}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.GetAsync($"api/issues/{scene.IssueId}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ApiToken_ReadsWhatItsOwnerCanSeeAndChangesNothing()
    {
        var scene = await SceneAsync();
        var member = await host.TokenClientAsync(Caller.Member);
        var outsider = await host.TokenClientAsync(Caller.OtherTeam);
        var administrator = await host.TokenClientAsync(Caller.Administrator);

        foreach (var client in new[] { member, administrator })
        {
            (await ReadAsync(client, $"api/issues/{scene.IssueId}")).Should().Contain(scene.Marker);
            (await ReadAsync(client, $"api/projects/{scene.ProjectId}/issues")).Should().Contain(scene.Marker);
            (await ReadAsync(client, "api/projects")).Should().Contain(scene.Marker).And.NotContain(scene.ApiKey);
            (await client.PutAsJsonAsync($"api/issues/{scene.IssueId}/assign", new AssignRequest(null))).IsSuccessStatusCode.Should().BeFalse();
        }

        (await outsider.GetAsync($"api/issues/{scene.IssueId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ReadAsync(outsider, "api/projects")).Should().NotContain(scene.Marker);
        (await administrator.GetAsync("api/setup/maintenance/has-pending")).IsSuccessStatusCode.Should().BeFalse("a token never administers");
    }

    [Fact]
    public async Task Maintenance_IsForAdministratorsWhileTheRestKeepsWorking()
    {
        var scene = await SceneAsync();

        foreach (var path in new[] { "api/setup/maintenance/has-pending", "api/setup/maintenance/db-status" })
        {
            (await host.Client(Caller.Anonymous).GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await host.Client(Caller.TeamOwner).GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await host.Client(Caller.Administrator).GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        (await host.Client(Caller.Member).PostAsync("api/setup/maintenance/migrate", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // A migration that has not run yet, as after an update
        const string newest = "SELECT \"MigrationId\" FROM \"__EFMigrationsHistory\" ORDER BY \"MigrationId\" DESC LIMIT 1";
        var migration = await WithDbAsync(async db => (await db.Database.SqlQueryRaw<string>($"SELECT ({newest}) AS \"Value\"").ToListAsync())[0]);
        await WithDbAsync(db => db.Database.ExecuteSqlAsync($"UPDATE \"__EFMigrationsHistory\" SET \"MigrationId\" = {"0_" + migration} WHERE \"MigrationId\" = {migration}"));
        try
        {
            (await ReadAsync(host.Client(Caller.Administrator), "api/setup/maintenance/db-status")).Should().Contain(migration);
            (await ReadAsync(host.Client(Caller.Anonymous), "api/setup/status")).Should().NotBeEmpty();
            (await ReadAsync(host.Client(Caller.Member), $"api/issues/{scene.IssueId}")).Should().Contain(scene.Marker);
        }
        finally
        {
            await WithDbAsync(db => db.Database.ExecuteSqlAsync($"UPDATE \"__EFMigrationsHistory\" SET \"MigrationId\" = {migration} WHERE \"MigrationId\" = {"0_" + migration}"));
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private async Task<int> AddTeamAsync(Caller member, TeamRole role) => await WithDbAsync(async db =>
    {
        var team = new Team { Name = Guid.NewGuid().ToString("N") };
        db.Teams.Add(team);
        await db.SaveChangesAsync();
        db.TeamMemberships.Add(new TeamMembership { TeamId = team.Id, UserId = host.UserId(member), Role = role });
        await db.SaveChangesAsync();
        return team.Id;
    });

    private async Task<T> WithDbAsync<T>(Func<SigilDbContext, Task<T>> action)
    {
        using var scope = host.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<SigilDbContext>());
    }
}
