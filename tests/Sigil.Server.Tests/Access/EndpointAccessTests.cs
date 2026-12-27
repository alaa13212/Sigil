using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sigil.Server.Controllers.API;
using Sigil.Domain.Enums;
using Sigil.Application.Models.Teams;
using Sigil.Application.Interfaces;
using Sigil.Application.Authorization;
using Sigil.Domain.Entities;
using Sigil.Infrastructure.Persistence;
using Sigil.Server.Auditing;
using Sigil.Server.Authorization;
using Sigil.Server.Controllers.Filters;

namespace Sigil.Server.Tests.Access;

/// <summary>Calls every endpoint of the API as every kind of user, and lists the endpoints to find one without a rule.</summary>
[Collection(AccessCollection.Name)]
public partial class EndpointAccessTests(SigilHost host)
{
    private static readonly string[] ProjectPermissions =
    [
        SigilPermissions.CanViewProject, SigilPermissions.CanEditIssue, SigilPermissions.CanDeleteIssue,
        SigilPermissions.CanManageProject, SigilPermissions.CanDeleteProject,
    ];

    private static readonly string[] TeamPermissions = [SigilPermissions.CanViewTeam, SigilPermissions.CanManageTeam];
    private static readonly string[] AdminPermissions = [SigilPermissions.CanAccessAdmin, SigilPermissions.CanInviteUsers];
    private const string SetupPolicy = "SetupNotComplete";

    // ── What an endpoint declares ─────────────────────────────────────────────

    [Fact]
    public void EveryEndpoint_HasAnAccessRule()
    {
        var unprotected = Endpoints().Where(e =>
            !e.Is<IAllowAnonymous>() && !e.Is<EnvelopeAuthorizeAttribute>() && !e.Is<AnySignedInUserAttribute>() && e.Policies.Count == 0);

        unprotected.Select(e => e.Name).Should().BeEmpty(
            "an endpoint needs a permission, or [AnySignedInUser] with the reason why everybody may call it");
    }

    [Fact]
    public void EveryEndpointForAnySignedInUser_RequiresASession()
    {
        Endpoints().Where(e => e.Is<AnySignedInUserAttribute>())
            .Where(e => !e.Is<IAuthorizeData>() || e.Is<IAllowAnonymous>())
            .Select(e => e.Name).Should().BeEmpty();
    }

    [Fact]
    public void EveryEndpointThatWrites_IsInTheAuditLogOrSaysWhyNot()
    {
        var writing = Endpoints().Where(e => e.Method != HttpMethod.Get && e.Method != HttpMethod.Head).ToList();

        writing.Where(e => e.Is<AuditedAttribute>() == e.Is<NotAuditedAttribute>()).Select(e => e.Name).Should().BeEmpty();
        foreach (var endpoint in writing)
            endpoint.Route.Metadata.GetOrderedMetadata<AuditedAttribute>().SelectMany(a => a.Keys).Select(k => k.Split('=')[0]).Except([AuditedAttribute.Caller])
                .Except(endpoint.Route.RoutePattern.Parameters.Select(p => p.Name)).Should().BeEmpty(endpoint.Name);
    }

    [Fact]
    public void EveryPolicy_IsOneTheTestsKnow()
    {
        Endpoints().SelectMany(e => e.Policies).Distinct()
            .Except([.. ProjectPermissions, .. TeamPermissions, .. AdminPermissions, SetupPolicy])
            .Should().BeEmpty();
    }

    [Fact]
    public void EveryEndpointWithAProjectPermission_TellsWhichProjectItIsAbout()
    {
        foreach (var endpoint in Endpoints().Where(e => e.Policies.Intersect(ProjectPermissions).Any()))
        {
            var owned = endpoint.Route.Metadata.GetOrderedMetadata<OwnedByProjectAttribute>();
            var parameters = endpoint.Route.RoutePattern.Parameters.Select(p => p.Name).ToList();

            (owned.Count > 0 || parameters.Contains(SigilPermissionHandler.ProjectKey)).Should().BeTrue($"{endpoint.Name} has to name its project");
            owned.Select(o => o.RouteKey).Except(parameters).Should().BeEmpty(endpoint.Name);

            // With the project in the route, the service looks the rest up inside that project
            if (!parameters.Contains(SigilPermissionHandler.ProjectKey))
                parameters.Except(owned.Select(o => o.RouteKey)).Should().BeEmpty($"{endpoint.Name} has to say what every id belongs to");
        }
    }

    [Fact]
    public void EveryEndpointWithATeamPermission_NamesTheTeam()
    {
        Endpoints().Where(e => e.Policies.Intersect(TeamPermissions).Any())
            .Should().OnlyContain(e => e.Route.RoutePattern.Parameters.Any(p => p.Name == SigilPermissionHandler.TeamKey));
    }

    [Fact]
    public void EveryEndpointWithAProjectOrTeamPermission_IsCalledByTheseTests()
    {
        var checkedEndpoints = Endpoints().Where(e => e.Policies.Intersect(ProjectPermissions.Concat(TeamPermissions)).Any()).Select(e => e.Name);

        EndpointCases.Project.Select(c => c.Endpoint).Concat(EndpointCases.Team.Select(c => c.Endpoint))
            .Should().BeEquivalentTo(checkedEndpoints);
    }

    // ── What the server answers ───────────────────────────────────────────────

    public static TheoryData<string> ProjectEndpoints => new(EndpointCases.Project.Select(c => c.Endpoint));

    [Theory]
    [MemberData(nameof(ProjectEndpoints))]
    public async Task ProjectEndpoint_AnswersByRoleInTheOwningProject(string endpoint)
    {
        var request = EndpointCases.Project.Single(c => c.Endpoint == endpoint);
        var scene = await Scene.CreateAsync(host, host.TeamId);

        // From the least to the most allowed, as a request that is let through may delete what the next one is about
        foreach (var caller in Enum.GetValues<Caller>())
        {
            var response = await host.Client(caller).SendAsync(Build(request, scene));
            await AssertAnswerAsync(response, caller, request.Lowest, endpoint);
            if (response.IsSuccessStatusCode && request.Method != HttpMethod.Get)
                scene = await Scene.CreateAsync(host, host.TeamId);
        }
    }

    public static TheoryData<string> TeamEndpoints => new(EndpointCases.Team.Select(c => c.Endpoint));

    [Theory]
    [MemberData(nameof(TeamEndpoints))]
    public async Task TeamEndpoint_AnswersByRoleInTheTeam(string endpoint)
    {
        var (_, lowest, path, body) = EndpointCases.Team.Single(c => c.Endpoint == endpoint);

        foreach (var caller in Enum.GetValues<Caller>())
        {
            var teamId = await CopyTeamAsync();
            var request = new HttpRequestMessage(HttpMethod.Parse(endpoint[..endpoint.IndexOf(' ')]), string.Format(path, teamId))
            {
                Content = body is null ? null : JsonContent.Create(body),
            };

            await AssertAnswerAsync(await host.Client(caller).SendAsync(request), caller, lowest, endpoint, mustSucceed: false);
        }
    }

    /// <summary>Requests that make somebody an owner, or that take the role from one.</summary>
    [Theory]
    [InlineData("promote themselves", "PUT", Caller.TeamAdmin, TeamRole.Owner)]
    [InlineData("promote a member", "PUT", Caller.Member, TeamRole.Owner)]
    [InlineData("add an owner", "POST", Caller.WithoutTeam, TeamRole.Owner)]
    [InlineData("demote the owner", "PUT", Caller.TeamOwner, TeamRole.Member)]
    [InlineData("remove the owner", "DELETE", Caller.TeamOwner, null)]
    public async Task OwnerRole_IsOnlyChangedByOwnersAndAdministrators(string attempt, string method, Caller target, TeamRole? role)
    {
        foreach (var caller in new[] { Caller.Member, Caller.TeamAdmin, Caller.TeamOwner, Caller.Administrator })
        {
            var teamId = await CopyTeamAsync();
            var before = await RoleAsync(teamId, target);

            var response = await SendMemberRequestAsync(caller, method, teamId, target, role);

            var after = await RoleAsync(teamId, target);
            if (caller is Caller.TeamOwner or Caller.Administrator)
            {
                response.IsSuccessStatusCode.Should().BeTrue($"{caller} may {attempt}");
                after.Should().Be(role);
            }
            else
            {
                response.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{caller} may not {attempt}");
                after.Should().Be(before);
            }
        }
    }

    [Theory]
    [InlineData("PUT", Caller.Member, TeamRole.Admin)]
    [InlineData("PUT", Caller.TeamAdmin, TeamRole.Member)]
    [InlineData("POST", Caller.WithoutTeam, TeamRole.Admin)]
    [InlineData("DELETE", Caller.Member, null)]
    [InlineData("DELETE", Caller.TeamAdmin, null)]
    public async Task TeamAdmin_StillManagesEverybodyBelowTheOwner(string method, Caller target, TeamRole? role)
    {
        var teamId = await CopyTeamAsync();

        var response = await SendMemberRequestAsync(Caller.TeamAdmin, method, teamId, target, role);

        response.IsSuccessStatusCode.Should().BeTrue();
        (await RoleAsync(teamId, target)).Should().Be(role);
    }

    [Fact]
    public async Task AdminEndpoint_IsRefusedToEverybodyElse()
    {
        var endpoints = Endpoints().Where(e => e.Policies.Intersect(AdminPermissions).Any() && !e.Is<IAllowAnonymous>()).ToList();
        endpoints.Should().NotBeEmpty();

        foreach (var endpoint in endpoints)
        {
            foreach (var caller in Enum.GetValues<Caller>().Where(c => c != Caller.Administrator))
            {
                var response = await host.Client(caller).SendAsync(new HttpRequestMessage(endpoint.Method, endpoint.SamplePath()));

                response.StatusCode.Should().Be(caller == Caller.Anonymous ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden, $"{endpoint.Name} as {caller}");
            }
        }
    }

    [Fact]
    public async Task EndpointForAnySignedInUser_IsRefusedWithoutASession()
    {
        foreach (var endpoint in Endpoints().Where(e => e.Is<AnySignedInUserAttribute>() && e.Name.Contains(" api/")))
        {
            var response = await host.Client(Caller.Anonymous).SendAsync(new HttpRequestMessage(endpoint.Method, endpoint.SamplePath()));

            response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, endpoint.Name);
        }
    }

    [Fact]
    public async Task ResourceThatDoesNotExist_IsAnsweredLikeOneOfAnotherTeam()
    {
        var scene = await Scene.CreateAsync(host, host.TeamId);

        foreach (var kind in new[] { "issues", "events", "releases", "merge-sets", "reingestion" })
        {
            var hidden = kind switch
            {
                "issues" => scene.IssueId,
                "events" => scene.EventId,
                "releases" => scene.ReleaseId,
                "merge-sets" => scene.MergeSetId,
                _ => scene.JobId,
            };
            var refused = await host.Client(Caller.OtherTeam).GetAsync($"api/{kind}/{hidden}");
            var missing = await host.Client(Caller.OtherTeam).GetAsync($"api/{kind}/{EndpointCases.NobodyId}");

            refused.StatusCode.Should().Be(HttpStatusCode.NotFound);
            missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await refused.Content.ReadAsStringAsync()).Should().Be(await missing.Content.ReadAsStringAsync());
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static HttpRequestMessage Build(EndpointCase request, Scene scene)
    {
        var body = request.Body?.Invoke(scene);
        return new HttpRequestMessage(request.Method, request.Path(scene))
        {
            Content = body switch { null => null, HttpContent content => content, _ => JsonContent.Create(body, body.GetType()) },
        };
    }

    /// <summary>Requests that are let through but answered without a result, as nothing real is behind them.</summary>
    private static readonly string[] WithoutResult =
    [
        "GET api/events/{eventId:long}/source-context",          // the repository does not exist
        "GET api/projects/{projectId:int}/commits/{commitSha}",
        "POST api/projects/{projectId:int}/alert-rules/{id:int}/test", // nobody listens at the webhook
        "POST api/projects/{projectId:int}/reingest",            // a job is waiting already
        "POST api/issues/{issueId:int}/reingest",
    ];

    private static async Task AssertAnswerAsync(HttpResponseMessage response, Caller caller, Caller lowest, string endpoint, bool mustSucceed = true)
    {
        var because = $"{endpoint} as {caller} gave {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}";
        var reached = response.Headers.Contains(SigilHost.ReachedHeader);

        switch (caller)
        {
            case Caller.Anonymous:
                // A page outside of the API sends the reader to sign in
                response.StatusCode.Should().Be(endpoint.Contains(" api/") ? HttpStatusCode.Unauthorized : HttpStatusCode.Redirect, because);
                break;
            case Caller.WithoutTeam or Caller.OtherTeam:
                response.StatusCode.Should().Be(HttpStatusCode.NotFound, because);
                break;
            default:
                if (caller < lowest)
                {
                    response.StatusCode.Should().Be(HttpStatusCode.Forbidden, because);
                    break;
                }

                reached.Should().BeTrue(because);
                if (mustSucceed && !WithoutResult.Contains(endpoint))
                    response.IsSuccessStatusCode.Should().BeTrue(because);
                return;
        }

        reached.Should().BeFalse(because);
    }

    private async Task<HttpResponseMessage> SendMemberRequestAsync(Caller caller, string method, int teamId, Caller target, TeamRole? role)
    {
        var members = $"api/teams/{teamId}/members";
        return await host.Client(caller).SendAsync(method switch
        {
            "POST" => new HttpRequestMessage(HttpMethod.Post, members) { Content = JsonContent.Create(new AddTeamMemberRequest(host.UserId(target), role!.Value)) },
            "PUT" => new HttpRequestMessage(HttpMethod.Put, $"{members}/{host.UserId(target)}") { Content = JsonContent.Create(new UpdateMemberRoleRequest(role!.Value)) },
            _ => new HttpRequestMessage(HttpMethod.Delete, $"{members}/{host.UserId(target)}"),
        });
    }

    private async Task<TeamRole?> RoleAsync(int teamId, Caller member)
    {
        using var scope = host.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ITeamRoleService>().GetUserRoleForTeamAsync(host.UserId(member), teamId);
    }

    /// <summary>A team with the same members as the one of the tests, for a request that may delete it.</summary>
    private async Task<int> CopyTeamAsync()
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SigilDbContext>();
        var members = await db.TeamMemberships.Where(m => m.TeamId == host.TeamId).ToListAsync();

        var team = new Team { Name = $"Copy {Guid.NewGuid():N}" };
        db.Teams.Add(team);
        await db.SaveChangesAsync();
        db.TeamMemberships.AddRange(members.Select(m => new TeamMembership { TeamId = team.Id, UserId = m.UserId, Role = m.Role }));
        await db.SaveChangesAsync();
        return team.Id;
    }

    private List<ApiEndpoint> Endpoints() =>
        host.Services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<ControllerActionDescriptor>() is not null)
            .DistinctBy(e => (e.RoutePattern.RawText, e.Metadata.GetMetadata<ControllerActionDescriptor>()!.Id))
            .Select(e => new ApiEndpoint(e))
            .ToList();

    private sealed partial record ApiEndpoint(RouteEndpoint Route)
    {
        public HttpMethod Method { get; } = HttpMethod.Parse(Route.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods[0]);
        public string Name => $"{Method} {Route.RoutePattern.RawText!.TrimStart('/')}";

        public IReadOnlyList<string> Policies { get; } =
            Route.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy).OfType<string>().Distinct().ToList();

        public bool Is<T>() where T : class => Route.Metadata.GetMetadata<T>() is not null
            || Route.Metadata.GetMetadata<ControllerActionDescriptor>()!.FilterDescriptors.Any(f => f.Filter is T);

        /// <summary>A path that matches the route and names nothing that exists.</summary>
        public string SamplePath() => RouteParameter().Replace(Route.RoutePattern.RawText!.TrimStart('/'),
            m => m.Value.Contains(":guid") ? Guid.Empty.ToString() : EndpointCases.NobodyId.ToString());

        [GeneratedRegex(@"\{[^}]+\}")]
        private static partial Regex RouteParameter();
    }
}
