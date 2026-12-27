using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Auth;
using Sigil.Application.Models.IssueTrackers;
using Sigil.Domain;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Persistence;
using Testcontainers.PostgreSql;

namespace Sigil.Server.Tests.Access;

/// <summary>Who calls an endpoint in the access tests.</summary>
public enum Caller
{
    /// <summary>Not signed in.</summary>
    Anonymous,

    /// <summary>Signed in, but on no team.</summary>
    WithoutTeam,

    /// <summary>Owner of another team, so a high role in the wrong place.</summary>
    OtherTeam,

    Member,
    TeamAdmin,
    TeamOwner,

    /// <summary>Administrator of the instance, on no team.</summary>
    Administrator,
}

[CollectionDefinition(Name)]
public class AccessCollection : ICollectionFixture<SigilHost>
{
    public const string Name = "Access";
}

/// <summary>Runs the real server on a database of its own, with one signed-in client per <see cref="Caller"/>.</summary>
public sealed class SigilHost : IAsyncLifetime
{
    /// <summary>Set on a response once the request got past the authorization, whatever came after.</summary>
    public const string ReachedHeader = "X-Test-Reached";

    private const string Password = "Correct-horse-1";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17").Build();
    private readonly Dictionary<Caller, HttpClient> _clients = [];
    private readonly Dictionary<Caller, Guid> _userIds = [];
    private WebApplicationFactory<Program> _factory = null!;

    public int TeamId { get; private set; }
    public int OtherTeamId { get; private set; }

    public IServiceProvider Services => _factory.Services;

    public HttpClient Client(Caller caller) => _clients[caller];
    public Guid UserId(Caller caller) => _userIds[caller];

    /// <summary>Reaches the server without a session, for a program that makes its own client.</summary>
    public HttpMessageHandler CreateHandler() => _factory.Server.CreateHandler();

    /// <summary>A client without a session that presents an API token of <paramref name="caller"/>.</summary>
    public async Task<HttpClient> TokenClientAsync(Caller caller)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", await CreateTokenAsync(caller));
        return client;
    }

    public async Task<string> CreateTokenAsync(Caller caller)
    {
        using var scope = Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<IApiTokenService>().CreateAsync(UserId(caller), "script")).Token;
    }

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        await PrepareDatabaseAsync();

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Development");
            host.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = _postgres.GetConnectionString(),
                ["Logging:LogLevel:Default"] = "Error",
                ["Logging:LogLevel:Microsoft.EntityFrameworkCore"] = "Error",
            }));
            host.ConfigureTestServices(services =>
            {
                services.Configure<MvcOptions>(options => options.Filters.Add<ReachedFilter>());

                // Tickets are created without a call to a tracker
                foreach (var client in services.Where(s => s.ServiceType == typeof(IIssueTrackerClient)).ToList())
                    services.Remove(client);
                services.AddSingleton<IIssueTrackerClient, FakeTrackerClient>();
            });
        });

        await CreateCallersAsync();
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    private async Task PrepareDatabaseAsync()
    {
        var dataSource = new NpgsqlDataSourceBuilder(_postgres.GetConnectionString());
        dataSource.EnableDynamicJson();
        await using var built = dataSource.Build();
        await using var db = new SigilDbContext(new DbContextOptionsBuilder<SigilDbContext>().UseNpgsql(built).Options);
        await db.Database.MigrateAsync();

        db.AppConfigs.AddRange(
            new AppConfig { Key = AppConfigKeys.SetupComplete, Value = "true" },
            new AppConfig { Key = AppConfigKeys.HostUrl, Value = "http://localhost" });
        await db.SaveChangesAsync();
    }

    private async Task CreateCallersAsync()
    {
        using (var scope = Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SigilDbContext>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            await scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>().CreateAsync(new IdentityRole<Guid>("Admin"));

            var team = new Team { Name = "Team" };
            var otherTeam = new Team { Name = "Other team" };
            db.Teams.AddRange(team, otherTeam);
            await db.SaveChangesAsync();
            TeamId = team.Id;
            OtherTeamId = otherTeam.Id;

            foreach (var caller in Enum.GetValues<Caller>().Where(c => c != Caller.Anonymous))
            {
                var user = new User { UserName = Email(caller), Email = Email(caller), DisplayName = caller.ToString(), EmailConfirmed = true, CreatedAt = DateTime.UtcNow };
                (await users.CreateAsync(user, Password)).Succeeded.Should().BeTrue();
                _userIds[caller] = user.Id;

                if (caller == Caller.Administrator)
                    await users.AddToRoleAsync(user, "Admin");

                (int TeamId, TeamRole Role)? membership = caller switch
                {
                    Caller.OtherTeam => (OtherTeamId, TeamRole.Owner),
                    Caller.Member => (TeamId, TeamRole.Member),
                    Caller.TeamAdmin => (TeamId, TeamRole.Admin),
                    Caller.TeamOwner => (TeamId, TeamRole.Owner),
                    _ => null,
                };
                if (membership is { } m)
                    db.TeamMemberships.Add(new TeamMembership { TeamId = m.TeamId, UserId = user.Id, Role = m.Role });
            }

            await db.SaveChangesAsync();
        }

        foreach (var caller in Enum.GetValues<Caller>())
        {
            var client = CreateClient();
            if (caller != Caller.Anonymous)
                (await client.PostAsJsonAsync("api/account/login", new LoginRequest { Email = Email(caller), Password = Password })).EnsureSuccessStatusCode();
            _clients[caller] = client;
        }
    }

    private HttpClient CreateClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static string Email(Caller caller) => $"{caller}@example.test".ToLowerInvariant();

    private sealed class ReachedFilter : IResourceFilter
    {
        public void OnResourceExecuting(ResourceExecutingContext context) => context.HttpContext.Response.Headers[ReachedHeader] = "1";
        public void OnResourceExecuted(ResourceExecutedContext context) { }
    }

    private sealed class FakeTrackerClient : IIssueTrackerClient
    {
        public TrackerType TrackerType => TrackerType.GitHub;

        public Task<ExternalIssueResult> CreateIssueAsync(TrackerConfig config, CreateExternalIssueRequest request) =>
            Task.FromResult(new ExternalIssueResult("1", "https://tracker.example.test/1", "open"));

        public Task<ExternalIssueStatus?> GetStatusAsync(TrackerConfig config, string externalId) => Task.FromResult<ExternalIssueStatus?>(null);
        public Task<bool> CloseIssueAsync(TrackerConfig config, string externalId) => Task.FromResult(true);
        public Task<bool> ReopenIssueAsync(TrackerConfig config, string externalId) => Task.FromResult(true);
        public Task<bool> TestConnectionAsync(TrackerConfig config) => Task.FromResult(true);
    }
}
