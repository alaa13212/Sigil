using System.Net.Http.Json;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Issues;

namespace Sigil.Server.Client.Services;

public class ApiIssueInboxService(HttpClient http) : IIssueInboxService
{
    /// <remarks>The server answers for the signed-in user, whatever <paramref name="userId"/> is.</remarks>
    public async Task<IssueInboxResponse> GetInboxAsync(IssueInboxView view, Guid userId, int limit) =>
        await http.GetFromJsonAsync<IssueInboxResponse>($"api/inbox?view={view}&limit={limit}") ?? new IssueInboxResponse([], []);
}
