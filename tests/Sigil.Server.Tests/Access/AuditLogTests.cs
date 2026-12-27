using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Alerts;
using Sigil.Application.Models.AuditLog;
using Sigil.Application.Models.Auth;
using Sigil.Application.Models.Filters;
using Sigil.Application.Models.Scrubbing;
using Sigil.Application.Models.Teams;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Persistence;
using Sigil.Server.Auditing;
using Sigil.Server.Controllers.API;

namespace Sigil.Server.Tests.Access;

/// <summary>What the audit log says after a request.</summary>
[Collection(AccessCollection.Name)]
public class AuditLogTests(SigilHost host)
{
    [Fact]
    public async Task Rule_IsRecordedFromCreationToDeletion()
    {
        var (projectId, client) = (await ProjectAsync(), host.Client(Caller.TeamAdmin));
        var created = await SendAsync(client, HttpMethod.Post, $"api/projects/{projectId}/filters", new CreateFilterRequest("message", FilterOperator.Equals, "a"));
        int id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        var same = new UpdateFilterRequest("message", FilterOperator.Equals, "b", FilterAction.Reject, true, 0, null);
        await SendAsync(client, HttpMethod.Put, $"api/projects/{projectId}/filters/{id}", same);
        await SendAsync(client, HttpMethod.Put, $"api/projects/{projectId}/filters/{id}", same);
        await SendAsync(client, HttpMethod.Delete, $"api/projects/{projectId}/filters/{id}");

        var entries = await EntriesAsync(e => e.ProjectId == projectId);

        entries.Select(e => (e.Action, e.SubjectName)).Should().Equal(
            (AuditAction.Created, "message equals a"), (AuditAction.Changed, "message equals b"), (AuditAction.Deleted, "message equals b"));
        entries.Should().OnlyContain(e => e.Subject == "Inbound filter" && e.UserId == host.UserId(Caller.TeamAdmin) && e.UserName.StartsWith("TeamAdmin") && e.ProjectName == "Audited");
        entries[1].Changes.Should().Equal(new AuditChange("Value", "a", "b"));
    }

    [Fact]
    public async Task NewKey_IsRecordedWithoutTheKey()
    {
        int projectId = await ProjectAsync();

        await SendAsync(host.Client(Caller.TeamAdmin), HttpMethod.Post, $"api/projects/{projectId}/rotate-key");

        (await EntriesAsync(e => e.ProjectId == projectId)).Should().ContainSingle()
            .Which.Changes.Should().Equal(new AuditChange("API key", null, null));
    }

    [Fact]
    public async Task UploadToken_IsRecordedByItsName()
    {
        int projectId = await ProjectAsync();

        await SendAsync(host.Client(Caller.TeamAdmin), HttpMethod.Post, $"api/projects/{projectId}/upload-tokens", new { name = "Release pipeline" });

        (await EntriesAsync(e => e.ProjectId == projectId)).Should().ContainSingle().Which.SubjectName.Should().Be("Release pipeline");
    }

    [Fact]
    public async Task ChannelWithASecretAddress_IsRecordedWithoutIt()
    {
        string name = $"Channel {Guid.NewGuid():N}";

        await SendAsync(host.Client(Caller.Administrator), HttpMethod.Post, "api/alert-channels", new CreateAlertChannelRequest(name, AlertChannelType.Webhook, """{"url":"https://hooks.example.test/secret"}"""));

        var entry = (await EntriesAsync(e => e.SubjectName == name)).Should().ContainSingle().Subject;
        JsonSerializer.Serialize(entry).Should().NotContain("hooks.example.test");
        entry.Changes.Should().Equal(new AuditChange("Type", null, "Webhook"));
    }

    [Fact]
    public async Task ProjectSetting_ShowsBothValues()
    {
        int projectId = await ProjectAsync();

        await SendAsync(host.Client(Caller.TeamAdmin), HttpMethod.Put, $"api/projects/{projectId}/scrubbing", new ScrubbingSettings(false, ["city"], [], []));

        var entry = (await EntriesAsync(e => e.ProjectId == projectId)).Should().ContainSingle().Subject;
        entry.SubjectName.Should().Be("scrubbing");
        entry.Changes.Should().ContainSingle().Which.After.Should().Contain("city");
    }

    [Fact]
    public async Task Access_IsRecorded()
    {
        var client = host.Client(Caller.Administrator);
        var team = new Team { Name = $"Team {Guid.NewGuid():N}" };
        await SaveAsync(team);
        var member = host.UserId(Caller.WithoutTeam);
        await SendAsync(client, HttpMethod.Post, $"api/teams/{team.Id}/members", new AddTeamMemberRequest(member));
        await SendAsync(client, HttpMethod.Put, $"api/teams/{team.Id}/members/{member}", new UpdateMemberRoleRequest(TeamRole.Admin));
        await SendAsync(client, HttpMethod.Delete, $"api/teams/{team.Id}/members/{member}");
        string email = $"{Guid.NewGuid():N}@example.test";
        await SendAsync(client, HttpMethod.Post, "api/account/invite", new InviteRequest(email, null));
        var invited = await UserIdAsync(email);
        await SendAsync(client, HttpMethod.Put, $"api/account/users/{invited}/admin", new { isAdmin = true });

        var membership = await EntriesAsync(e => e.SubjectName.EndsWith($"in {team.Name}"));
        membership.Select(e => e.Action).Should().Equal(AuditAction.Created, AuditAction.Changed, AuditAction.Deleted);
        membership[1].Changes.Should().Equal(new AuditChange("Role", "Member", "Admin"));

        var account = await EntriesAsync(e => e.Subject == "User" && e.SubjectName == email);
        account.Select(e => e.Action).Should().Equal(AuditAction.Created, AuditAction.Changed);
        account[1].Changes.Should().Equal(new AuditChange("Administrator", "no", "yes"));
    }

    [Fact]
    public async Task DeletedProject_KeepsItsEntries()
    {
        int projectId = await ProjectAsync();

        await SendAsync(host.Client(Caller.Administrator), HttpMethod.Delete, $"api/projects/{projectId}");

        (await EntriesAsync(e => e.ProjectId == projectId)).Should().ContainSingle(e => e.Action == AuditAction.Deleted && e.ProjectName == "Audited");
    }

    [Fact]
    public async Task RefusedRequest_LeavesNoEntry()
    {
        int projectId = await ProjectAsync();

        (await host.Client(Caller.Member).PostAsync($"api/projects/{projectId}/rotate-key", null)).IsSuccessStatusCode.Should().BeFalse();

        (await EntriesAsync(e => e.ProjectId == projectId)).Should().BeEmpty();
    }

    [Fact]
    public async Task List_FindsEntriesByNameAndStaysInTheProject()
    {
        var (projectId, otherId, client) = (await ProjectAsync(), await ProjectAsync(), host.Client(Caller.TeamAdmin));
        foreach (int id in new[] { projectId, otherId })
            await SendAsync(client, HttpMethod.Post, $"api/projects/{id}/filters", new CreateFilterRequest("message", FilterOperator.Equals, $"Needle{id}"));

        async Task<int> CountAsync(string search) =>
            (await client.GetFromJsonAsync<JsonElement>($"api/projects/{projectId}/audit-log?search={search}")).GetProperty("totalCount").GetInt32();

        (await CountAsync("needle")).Should().Be(1);
        (await CountAsync($"needle{otherId}")).Should().Be(0);
        (await CountAsync("inbound")).Should().Be(1);
    }

    /// <summary>A wrong key would only show once somebody calls the endpoint.</summary>
    [Fact]
    public async Task EveryAuditedEndpoint_CanReadItsRows()
    {
        var audited = host.Services.GetServices<EndpointDataSource>().SelectMany(s => s.Endpoints).SelectMany(e => e.Metadata.GetOrderedMetadata<AuditedAttribute>()).ToList();
        audited.Should().NotBeEmpty();
        var trail = host.Services.GetRequiredService<IAuditTrail>();

        foreach (var attribute in audited)
        {
            var keys = attribute.PropertyNames.ToDictionary(name => name, name => attribute.Entity.GetProperty(name)?.PropertyType is { } type && type == typeof(int) ? "0" : Guid.Empty.ToString());
            await FluentActions.Awaiting(() => trail.TakeSnapshotAsync(new AuditScope(attribute.Entity, keys))).Should().NotThrowAsync($"{attribute.Entity.Name} by {string.Join(", ", keys.Keys)}");
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object? body = null)
    {
        var response = await client.SendAsync(new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body, body.GetType()) });
        response.IsSuccessStatusCode.Should().BeTrue($"{method} {path} gave {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return response;
    }

    private async Task<int> ProjectAsync()
    {
        var project = new Project { Name = "Audited", ApiKey = Guid.NewGuid().ToString("N"), Platform = Platform.CSharp, TeamId = host.TeamId };
        await SaveAsync(project);
        return project.Id;
    }

    private async Task SaveAsync(object entity)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SigilDbContext>();
        db.Add(entity);
        await db.SaveChangesAsync();
    }

    private async Task<Guid> UserIdAsync(string email)
    {
        using var scope = host.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<SigilDbContext>().Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
    }

    private async Task<List<AuditLogEntry>> EntriesAsync(System.Linq.Expressions.Expression<Func<AuditLogEntry, bool>> filter)
    {
        using var scope = host.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<SigilDbContext>().AuditLog.Where(filter).OrderBy(e => e.Id).ToListAsync();
    }
}
