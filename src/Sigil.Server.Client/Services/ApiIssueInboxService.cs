using System.Net.Http.Json;
using System.Web;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Issues;

namespace Sigil.Server.Client.Services;

public class ApiIssueInboxService(HttpClient http) : IIssueInboxService
{
    public async Task<IssueInboxResponse> GetInboxAsync(IssueInboxQuery query)
    {
        var qs = HttpUtility.ParseQueryString(string.Empty);
        qs["view"] = query.View.ToString();
        qs["limit"] = query.Limit.ToString();
        if (query.ProjectId is { } projectId) qs["projectId"] = projectId.ToString();
        if (query.TeamId is { } teamId) qs["teamId"] = teamId.ToString();

        return await http.GetFromJsonAsync<IssueInboxResponse>($"api/inbox?{qs}") ?? new IssueInboxResponse([], [], [], []);
    }
}
