using System.Net.Http.Json;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Issues;

namespace Sigil.Server.Client.Services;

public class ApiIssueInboxService(HttpClient http) : IIssueInboxService
{
    public async Task<IssueInboxResponse> GetInboxAsync(IssueInboxView view, int limit) =>
        await http.GetFromJsonAsync<IssueInboxResponse>($"api/inbox?view={view}&limit={limit}") ?? new IssueInboxResponse([], []);
}
