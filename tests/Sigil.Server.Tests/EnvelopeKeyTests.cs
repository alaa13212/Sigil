using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Persistence;
using Sigil.Server.Tests.Access;

namespace Sigil.Server.Tests;

/// <summary>SDKs send the key of a project in a header or, like the JavaScript ones, in the query string.</summary>
[Collection(AccessCollection.Name)]
public class EnvelopeKeyTests(SigilHost host)
{
    [Theory]
    [InlineData("the key", null, HttpStatusCode.Accepted)]
    [InlineData(null, "the key", HttpStatusCode.Accepted)]
    [InlineData(null, "wrong", HttpStatusCode.Unauthorized)]
    [InlineData("wrong", "the key", HttpStatusCode.Unauthorized)]
    [InlineData(null, null, HttpStatusCode.Unauthorized)]
    public async Task Envelope_IsAcceptedWithTheProjectKey(string? header, string? query, HttpStatusCode expected)
    {
        string key = Guid.NewGuid().ToString("N");
        int projectId = await CreateProjectAsync(key);

        string url = $"/api/{projectId}/envelope/?sentry_version=7";
        if (query is not null) url += $"&sentry_key={(query == "the key" ? key : query)}";
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Content = new StringContent("{}\n{\"type\":\"client_report\",\"length\":2}\n{}");
        if (header is not null)
            request.Headers.TryAddWithoutValidation("X-Sentry-Auth", $"Sentry sentry_key={(header == "the key" ? key : header)}, sentry_version=7");

        var response = await host.Client(Caller.Anonymous).SendAsync(request);

        response.StatusCode.Should().Be(expected);
    }

    private async Task<int> CreateProjectAsync(string key)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SigilDbContext>();
        var project = new Project { Name = key, ApiKey = key, Platform = Platform.JavaScript, TeamId = host.TeamId };
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        return project.Id;
    }
}
