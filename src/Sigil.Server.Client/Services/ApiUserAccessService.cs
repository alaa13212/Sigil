using System.Net.Http.Json;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Auth;

namespace Sigil.Server.Client.Services;

public class ApiUserAccessService(HttpClient http) : IUserAccessService
{
    public async Task<UserAccess> GetAccessAsync() =>
        await http.GetFromJsonAsync<UserAccess>("api/account/access")
        ?? throw new InvalidOperationException("The permissions of the user could not be read.");
}
