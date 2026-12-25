using System.Net.Http.Json;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.SourceCode;

namespace Sigil.Server.Client.Services;

public class ApiSuspectCommitService(HttpClient http) : ISuspectCommitService
{
    public async Task<SuspectCommitsResponse> FindAsync(int issueId) =>
        await http.GetFromJsonAsync<SuspectCommitsResponse>($"api/issues/{issueId}/suspect-commits") ?? SuspectCommitsResponse.None;
}
