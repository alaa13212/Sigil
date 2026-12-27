using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Sigil.Application.Interfaces;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Persistence;

namespace Sigil.Server.Tests.Access;

/// <summary>What an upload token opens, and what it does not.</summary>
[Collection(AccessCollection.Name)]
public class BuildUploadTests(SigilHost host)
{
    private async Task<(int ProjectId, HttpClient Client)> BuildAsync(string projectName = "My Shop")
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SigilDbContext>();
        var project = new Project { Name = projectName, ApiKey = Guid.NewGuid().ToString("N"), Platform = Platform.JavaScript, TeamId = host.TeamId };
        db.Add(project);
        await db.SaveChangesAsync();
        var created = await scope.ServiceProvider.GetRequiredService<IUploadTokenService>().CreateAsync(project.Id, "build");
        return (project.Id, ClientWith(created.Token));
    }

    private HttpClient ClientWith(string? token)
    {
        var client = new HttpClient(host.CreateHandler()) { BaseAddress = new Uri("http://localhost") };
        if (token is not null) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    [Fact]
    public async Task Token_UploadsToItsProjectOnly()
    {
        var (projectId, client) = await BuildAsync();

        foreach (string name in new[] { projectId.ToString(), "my-shop", "My-Shop" })
            (await client.PostAsJsonAsync($"api/0/projects/any/{name}/releases/", new { version = "shop@1" })).StatusCode.Should().Be(HttpStatusCode.Created);

        var refused = await client.PostAsJsonAsync($"api/0/projects/any/{projectId + 1}/releases/", new { version = "shop@1" });
        refused.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString().Should().Contain("my-shop");
        (await client.PostAsJsonAsync("api/0/organizations/any/artifactbundle/assemble/", new { checksum = new string('a', 40), chunks = new[] { new string('a', 40) }, projects = new[] { "other" } }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Token_OpensNothingElse()
    {
        var (projectId, client) = await BuildAsync();

        (await client.GetAsync($"api/projects/{projectId}")).IsSuccessStatusCode.Should().BeFalse();
        (await client.GetAsync($"api/projects/{projectId}/upload-tokens")).IsSuccessStatusCode.Should().BeFalse();
        (await client.PostAsJsonAsync($"api/projects/{projectId}/upload-tokens", new { name = "more" })).IsSuccessStatusCode.Should().BeFalse();
    }

    [Fact]
    public async Task OtherTokens_DoNotUpload()
    {
        foreach (string? token in new[] { null, "sigilup_wrong", await host.CreateTokenAsync(Caller.Administrator) })
            (await ClientWith(token).GetAsync("api/0/organizations/any/chunk-upload/")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // The session of a person is no upload token either, so no other page can make a browser upload something
        (await host.Client(Caller.Administrator).PostAsJsonAsync("api/0/organizations/any/releases/", new { version = "x" })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task DeletedToken_StopsWorking()
    {
        var (projectId, client) = await BuildAsync();
        (await client.GetAsync("api/0/")).StatusCode.Should().Be(HttpStatusCode.OK);

        var admin = host.Client(Caller.TeamAdmin);
        var token = (await admin.GetFromJsonAsync<JsonElement>($"api/projects/{projectId}/upload-tokens"))[0];
        token.GetProperty("lastUsedAt").ValueKind.Should().Be(JsonValueKind.String);
        token.TryGetProperty("tokenHash", out _).Should().BeFalse();
        (await admin.DeleteAsync($"api/projects/{projectId}/upload-tokens/{token.GetProperty("id").GetInt32()}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await client.GetAsync("api/0/")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task DebugFiles_GoToSymbolicatorOnly()
    {
        var (projectId, build) = await BuildAsync();
        var access = host.Services.GetRequiredService<ISymbolicatorAccess>();
        string files = $"api/symbolicator/{projectId}/files?debug_id={Guid.NewGuid()}";

        (await ClientWith(access.TokenFor(projectId)).GetAsync(files)).StatusCode.Should().Be(HttpStatusCode.OK);
        foreach (var client in new[] { ClientWith(access.TokenFor(projectId + 1)), ClientWith(null), build, host.Client(Caller.Administrator) })
            (await client.GetAsync(files)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Minidump_NeedsTheKeyOfTheProject()
    {
        var (projectId, _) = await BuildAsync();
        using var scope = host.Services.CreateScope();
        string key = (await scope.ServiceProvider.GetRequiredService<SigilDbContext>().Projects.FindAsync(projectId))!.ApiKey;
        MultipartFormDataContent Form(string content) => new() { { new ByteArrayContent(System.Text.Encoding.ASCII.GetBytes(content)), "upload_file_minidump", "a.dmp" } };

        (await ClientWith(null).PostAsync($"api/{projectId}/minidump/?sentry_key=wrong", Form("MDMP"))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await ClientWith(null).PostAsync($"api/{projectId}/minidump/?sentry_key={key}", Form("text"))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var taken = await ClientWith(null).PostAsync($"api/{projectId}/minidump/?sentry_key={key}", Form("MDMP"));
        taken.StatusCode.Should().Be(HttpStatusCode.OK);
        Guid.TryParse(await taken.Content.ReadAsStringAsync(), out _).Should().BeTrue();
    }
}
