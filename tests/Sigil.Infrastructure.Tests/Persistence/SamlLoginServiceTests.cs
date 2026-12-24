using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Saml;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Services;
using Sigil.Infrastructure.Tests.Fixtures;

namespace Sigil.Infrastructure.Tests.Persistence;

[Collection(DbCollection)]
public class SamlLoginServiceTests(TestDatabaseFixture fixture)
{
    private IServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<SigilDbContext>(o => o.UseNpgsql(fixture.ConnectionString));
        services.AddIdentity<User, IdentityRole<Guid>>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 8;
            })
            .AddEntityFrameworkStores<SigilDbContext>()
            .AddDefaultTokenProviders();
        services.AddHttpClient();
        return services.BuildServiceProvider();
    }

    private async Task<SamlConnection> CreateConnectionAsync(
        List<SamlGroupMappingRequest>? mappings = null,
        string? defaultTeam = null)
    {
        await using var scope = BuildProvider().CreateAsyncScope();
        var ctx = scope.ServiceProvider.GetRequiredService<SigilDbContext>();

        var connection = new SamlConnection
        {
            Id = Guid.NewGuid(),
            Name = $"saml_{Guid.NewGuid():N}",
            EntityId = $"https://idp.example.com/{Guid.NewGuid():N}",
            IsEnabled = true,
            EmailClaimType = "email",
            NameClaimType = "name",
            GroupsClaimType = "groups",
            DefaultTeamName = defaultTeam,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        foreach (var mapping in mappings ?? [])
        {
            connection.GroupMappings.Add(new SamlGroupMapping
            {
                Id = Guid.NewGuid(),
                GroupName = mapping.GroupName,
                TeamName = mapping.TeamName,
                Role = mapping.Role,
                GrantsGlobalAdmin = mapping.GrantsGlobalAdmin
            });
        }

        ctx.SamlConnections.Add(connection);
        await ctx.SaveChangesAsync();

        return connection;
    }

    private static SamlAssertion Assertion(string email, params string[] groups) =>
        new(new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["email"] = [email],
            ["name"] = ["Test User"],
            ["groups"] = groups
        });

    private async Task<SamlLoginResult> CompleteLoginAsync(SamlConnection connection, SamlAssertion assertion)
    {
        await using var scope = BuildProvider().CreateAsyncScope();
        var service = new SamlLoginService(
            scope.ServiceProvider.GetRequiredService<SigilDbContext>(),
            scope.ServiceProvider.GetRequiredService<UserManager<User>>(),
            scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>(),
            new DateTimeProvider());

        return await service.CompleteLoginAsync(connection.Id, assertion);
    }

    private async Task<User?> FindUserAsync(string email)
    {
        await using var scope = BuildProvider().CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        return await userManager.FindByEmailAsync(email);
    }

    private async Task ApproveAsync(Guid userId)
    {
        await using var scope = BuildProvider().CreateAsyncScope();
        var ctx = scope.ServiceProvider.GetRequiredService<SigilDbContext>();
        var user = await ctx.Users.AsTracking().FirstAsync(u => u.Id == userId);
        user.SamlStatus = SamlUserStatus.Approved;
        await ctx.SaveChangesAsync();
    }

    private async Task<List<TeamMembership>> GetMembershipsAsync(Guid userId)
    {
        await using var scope = BuildProvider().CreateAsyncScope();
        var ctx = scope.ServiceProvider.GetRequiredService<SigilDbContext>();
        return await ctx.TeamMemberships.Where(m => m.UserId == userId).ToListAsync();
    }

    private async Task<Team> GetTeamAsync(string name)
    {
        await using var scope = BuildProvider().CreateAsyncScope();
        var ctx = scope.ServiceProvider.GetRequiredService<SigilDbContext>();
        return await ctx.Teams.FirstAsync(t => t.Name == name);
    }

    [Fact]
    public async Task CompleteLoginAsync_UnknownEmail_CreatesPendingUser()
    {
        var connection = await CreateConnectionAsync();
        var email = $"new_{Guid.NewGuid():N}@example.com";

        var result = await CompleteLoginAsync(connection, Assertion(email));

        result.Status.Should().Be(SamlLoginStatus.Pending);
        result.UserId.Should().NotBeNull();

        var user = await FindUserAsync(email);
        user.Should().NotBeNull();
        user!.SamlStatus.Should().Be(SamlUserStatus.Pending);
        user.SamlConnectionId.Should().Be(connection.Id);
        user.EmailConfirmed.Should().BeTrue();
    }

    [Fact]
    public async Task CompleteLoginAsync_MissingEmailClaim_Fails()
    {
        var connection = await CreateConnectionAsync();

        var result = await CompleteLoginAsync(connection, new SamlAssertion(
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)));

        result.Status.Should().Be(SamlLoginStatus.Failed);
        result.UserId.Should().BeNull();
    }

    [Fact]
    public async Task CompleteLoginAsync_ApprovedUser_AppliesGroupMappings()
    {
        var connection = await CreateConnectionAsync(
        [
            new SamlGroupMappingRequest("engineering", "Engineering", TeamRole.Admin, true)
        ]);

        var email = $"mapped_{Guid.NewGuid():N}@example.com";

        var pending = await CompleteLoginAsync(connection, Assertion(email, "engineering"));
        pending.Status.Should().Be(SamlLoginStatus.Pending);

        await using (var scope = BuildProvider().CreateAsyncScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<SigilDbContext>();
            var user = await ctx.Users.AsTracking().FirstAsync(u => u.Id == pending.UserId);
            user.SamlStatus = SamlUserStatus.Approved;
            await ctx.SaveChangesAsync();
        }

        var approved = await CompleteLoginAsync(connection, Assertion(email, "engineering"));
        approved.Status.Should().Be(SamlLoginStatus.Approved);

        await using (var scope = BuildProvider().CreateAsyncScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<SigilDbContext>();

            var team = await ctx.Teams.FirstAsync(t => t.Name == "Engineering");
            var membership = await ctx.TeamMemberships
                .FirstAsync(m => m.UserId == pending.UserId && m.TeamId == team.Id);

            membership.Role.Should().Be(TeamRole.Admin);

            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var user = await userManager.FindByIdAsync(pending.UserId!.Value.ToString());
            (await userManager.IsInRoleAsync(user!, "Admin")).Should().BeTrue();
        }
    }

    [Fact]
    public async Task CompleteLoginAsync_UnmatchedGroup_UsesDefaultTeam()
    {
        var connection = await CreateConnectionAsync(defaultTeam: "Fallback");
        var email = $"default_{Guid.NewGuid():N}@example.com";

        var pending = await CompleteLoginAsync(connection, Assertion(email, "something-else"));
        pending.Status.Should().Be(SamlLoginStatus.Pending);

        await using (var scope = BuildProvider().CreateAsyncScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<SigilDbContext>();
            var user = await ctx.Users.AsTracking().FirstAsync(u => u.Id == pending.UserId);
            user.SamlStatus = SamlUserStatus.Approved;
            await ctx.SaveChangesAsync();
        }

        var approved = await CompleteLoginAsync(connection, Assertion(email, "something-else"));
        approved.Status.Should().Be(SamlLoginStatus.Approved);

        await using (var scope = BuildProvider().CreateAsyncScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<SigilDbContext>();

            var team = await ctx.Teams.FirstAsync(t => t.Name == "Fallback");
            var membership = await ctx.TeamMemberships
                .FirstAsync(m => m.UserId == pending.UserId && m.TeamId == team.Id);

            membership.Role.Should().Be(TeamRole.Member);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CompleteLoginAsync_OtherConnection_IsRejectedAndLeavesLinkUntouched(bool approved)
    {
        var owner = await CreateConnectionAsync();
        var other = await CreateConnectionAsync(defaultTeam: $"team_{Guid.NewGuid():N}");
        var email = $"{Guid.NewGuid():N}@example.com";

        var first = await CompleteLoginAsync(owner, Assertion(email));
        if (approved) await ApproveAsync(first.UserId!.Value);

        var result = await CompleteLoginAsync(other, Assertion(email, "admins"));

        result.Status.Should().Be(SamlLoginStatus.Rejected);
        (await GetMembershipsAsync(first.UserId!.Value)).Should().BeEmpty();

        await using var scope = BuildProvider().CreateAsyncScope();
        var user = await scope.ServiceProvider.GetRequiredService<SigilDbContext>().Users.FirstAsync(u => u.Id == first.UserId);
        user.SamlConnectionId.Should().Be(owner.Id);
        user.SamlGroups.Should().BeNull();
        user.SamlStatus.Should().Be(approved ? SamlUserStatus.Approved : SamlUserStatus.Pending);
    }

    [Fact]
    public async Task CompleteLoginAsync_ApprovedConnectionDeleted_RequiresNewApproval()
    {
        var old = await CreateConnectionAsync();
        var replacement = await CreateConnectionAsync();
        var email = $"{Guid.NewGuid():N}@example.com";
        var first = await CompleteLoginAsync(old, Assertion(email));
        await ApproveAsync(first.UserId!.Value);

        await using (var scope = BuildProvider().CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<SigilDbContext>()
                .SamlConnections.Where(c => c.Id == old.Id).ExecuteDeleteAsync();
        }

        (await CompleteLoginAsync(replacement, Assertion(email))).Status.Should().Be(SamlLoginStatus.Pending);
    }

    [Fact]
    public async Task CompleteLoginAsync_DistinguishedNameGroup_MatchesOnlyAsAWhole()
    {
        const string dn = "CN=Devs,OU=Admins,DC=example,DC=com";
        var team = $"team_{Guid.NewGuid():N}";
        var fragmentTeam = $"team_{Guid.NewGuid():N}";
        var connection = await CreateConnectionAsync(
        [
            new SamlGroupMappingRequest(dn, team),
            new SamlGroupMappingRequest("OU=Admins", fragmentTeam)
        ]);
        var email = $"{Guid.NewGuid():N}@example.com";
        var first = await CompleteLoginAsync(connection, Assertion(email, dn));
        await ApproveAsync(first.UserId!.Value);

        await CompleteLoginAsync(connection, Assertion(email, dn));

        var expected = await GetTeamAsync(team);
        (await GetMembershipsAsync(first.UserId!.Value)).Should().ContainSingle().Which.TeamId.Should().Be(expected.Id);
    }

    [Theory]
    [InlineData("groups", true)]
    [InlineData("memberOf", false)]
    public async Task CompleteLoginAsync_RolesClaim_IsOnlyAFallbackForTheDefaultClaimType(string claimType, bool grants)
    {
        var connection = await CreateConnectionAsync([new SamlGroupMappingRequest("devs", $"team_{Guid.NewGuid():N}")]);
        await using (var scope = BuildProvider().CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<SigilDbContext>().SamlConnections
                .Where(c => c.Id == connection.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.GroupsClaimType, claimType));
        }

        var assertion = new SamlAssertion(new Dictionary<string, IReadOnlyList<string>>
        {
            ["email"] = [$"{Guid.NewGuid():N}@example.com"],
            ["roles"] = ["devs"]
        });
        var first = await CompleteLoginAsync(connection, assertion);
        await ApproveAsync(first.UserId!.Value);

        await CompleteLoginAsync(connection, assertion);

        (await GetMembershipsAsync(first.UserId!.Value)).Should().HaveCount(grants ? 1 : 0);
    }

    [Fact]
    public async Task CompleteLoginAsync_RejectedUser_IsDenied()
    {
        var connection = await CreateConnectionAsync();
        var email = $"rejected_{Guid.NewGuid():N}@example.com";

        var pending = await CompleteLoginAsync(connection, Assertion(email));
        pending.Status.Should().Be(SamlLoginStatus.Pending);

        await using (var scope = BuildProvider().CreateAsyncScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<SigilDbContext>();
            var user = await ctx.Users.AsTracking().FirstAsync(u => u.Id == pending.UserId);
            user.SamlStatus = SamlUserStatus.Rejected;
            await ctx.SaveChangesAsync();
        }

        var result = await CompleteLoginAsync(connection, Assertion(email));
        result.Status.Should().Be(SamlLoginStatus.Rejected);
    }

    [Fact]
    public async Task CompleteLoginAsync_DisabledConnection_Fails()
    {
        var connection = await CreateConnectionAsync();

        await using (var scope = BuildProvider().CreateAsyncScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<SigilDbContext>();
            var stored = await ctx.SamlConnections.AsTracking().FirstAsync(c => c.Id == connection.Id);
            stored.IsEnabled = false;
            await ctx.SaveChangesAsync();
        }

        var result = await CompleteLoginAsync(connection, Assertion($"disabled_{Guid.NewGuid():N}@example.com"));
        result.Status.Should().Be(SamlLoginStatus.Failed);
    }

    [Fact]
    public async Task CompleteLoginAsync_GroupNoLongerMatches_RevokesTeamMembership()
    {
        var teamName = $"team_{Guid.NewGuid():N}";
        var connection = await CreateConnectionAsync(
        [
            new SamlGroupMappingRequest("engineering", teamName, TeamRole.Admin)
        ]);

        var email = $"revoked_{Guid.NewGuid():N}@example.com";

        var pending = await CompleteLoginAsync(connection, Assertion(email, "engineering"));
        await ApproveAsync(pending.UserId!.Value);

        var approved = await CompleteLoginAsync(connection, Assertion(email, "engineering"));
        approved.Status.Should().Be(SamlLoginStatus.Approved);

        var team = await GetTeamAsync(teamName);
        var memberships = await GetMembershipsAsync(pending.UserId!.Value);
        memberships.Should().ContainSingle(m => m.TeamId == team.Id);
        memberships.Single(m => m.TeamId == team.Id).Role.Should().Be(TeamRole.Admin);

        await CompleteLoginAsync(connection, Assertion(email));

        var after = await GetMembershipsAsync(pending.UserId!.Value);
        after.Should().NotContain(m => m.TeamId == team.Id);
    }

    [Fact]
    public async Task CompleteLoginAsync_GroupNoLongerMatches_RevokesGlobalAdmin()
    {
        var teamName = $"team_{Guid.NewGuid():N}";
        var connection = await CreateConnectionAsync(
        [
            new SamlGroupMappingRequest("engineering", teamName, TeamRole.Member, true)
        ]);

        var email = $"admin_revoked_{Guid.NewGuid():N}@example.com";

        var pending = await CompleteLoginAsync(connection, Assertion(email, "engineering"));
        await ApproveAsync(pending.UserId!.Value);

        await CompleteLoginAsync(connection, Assertion(email, "engineering"));

        await using (var scope = BuildProvider().CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var user = await userManager.FindByIdAsync(pending.UserId!.Value.ToString());
            (await userManager.IsInRoleAsync(user!, "Admin")).Should().BeTrue();
        }

        await CompleteLoginAsync(connection, Assertion(email));

        await using (var scope = BuildProvider().CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var user = await userManager.FindByIdAsync(pending.UserId!.Value.ToString());
            (await userManager.IsInRoleAsync(user!, "Admin")).Should().BeFalse();
        }
    }

    [Fact]
    public async Task CompleteLoginAsync_ManualMembership_SurvivesSamlRevocation()
    {
        var teamName = $"team_{Guid.NewGuid():N}";
        var connection = await CreateConnectionAsync(
        [
            new SamlGroupMappingRequest("engineering", teamName)
        ]);

        var email = $"manual_{Guid.NewGuid():N}@example.com";

        var pending = await CompleteLoginAsync(connection, Assertion(email, "engineering"));
        await ApproveAsync(pending.UserId!.Value);

        await using (var scope = BuildProvider().CreateAsyncScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<SigilDbContext>();
            var manualTeam = new Team { Name = teamName };
            ctx.Teams.Add(manualTeam);
            await ctx.SaveChangesAsync();

            ctx.TeamMemberships.Add(new TeamMembership
            {
                UserId = pending.UserId!.Value,
                TeamId = manualTeam.Id,
                Role = TeamRole.Member
            });
            await ctx.SaveChangesAsync();
        }

        await CompleteLoginAsync(connection, Assertion(email, "engineering"));
        await CompleteLoginAsync(connection, Assertion(email));

        var team = await GetTeamAsync(teamName);
        var memberships = await GetMembershipsAsync(pending.UserId!.Value);
        memberships.Should().ContainSingle(m => m.TeamId == team.Id);
        memberships.Single(m => m.TeamId == team.Id).SamlConnectionId.Should().BeNull();
    }

    [Fact]
    public async Task CompleteLoginAsync_LowerMappingRole_DowngradesMembership()
    {
        var teamName = $"team_{Guid.NewGuid():N}";
        var connection = await CreateConnectionAsync(
        [
            new SamlGroupMappingRequest("engineering", teamName, TeamRole.Owner)
        ]);

        var email = $"downgrade_{Guid.NewGuid():N}@example.com";

        var pending = await CompleteLoginAsync(connection, Assertion(email, "engineering"));
        await ApproveAsync(pending.UserId!.Value);

        await CompleteLoginAsync(connection, Assertion(email, "engineering"));

        var team = await GetTeamAsync(teamName);
        var memberships = await GetMembershipsAsync(pending.UserId!.Value);
        memberships.Single(m => m.TeamId == team.Id).Role.Should().Be(TeamRole.Owner);

        await using (var scope = BuildProvider().CreateAsyncScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<SigilDbContext>();
            var stored = await ctx.SamlConnections.AsTracking()
                .Include(c => c.GroupMappings)
                .FirstAsync(c => c.Id == connection.Id);
            stored.GroupMappings.First().Role = TeamRole.Member;
            await ctx.SaveChangesAsync();
        }

        await CompleteLoginAsync(connection, Assertion(email, "engineering"));

        var after = await GetMembershipsAsync(pending.UserId!.Value);
        after.Single(m => m.TeamId == team.Id).Role.Should().Be(TeamRole.Member);
    }

    [Fact]
    public async Task ReconcileConnectionAsync_MappingRemoved_RevokesAccess()
    {
        var teamName = $"team_{Guid.NewGuid():N}";
        var connection = await CreateConnectionAsync(
        [
            new SamlGroupMappingRequest("engineering", teamName, TeamRole.Member, true)
        ]);

        var email = $"mapping_removed_{Guid.NewGuid():N}@example.com";

        var pending = await CompleteLoginAsync(connection, Assertion(email, "engineering"));
        await ApproveAsync(pending.UserId!.Value);

        await CompleteLoginAsync(connection, Assertion(email, "engineering"));

        var team = await GetTeamAsync(teamName);
        (await GetMembershipsAsync(pending.UserId!.Value)).Should().Contain(m => m.TeamId == team.Id);

        await using (var scope = BuildProvider().CreateAsyncScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<SigilDbContext>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();

            var loginService = new SamlLoginService(ctx, userManager, roleManager, new DateTimeProvider());
            var connectionService = new SamlConnectionService(
                ctx,
                new DateTimeProvider(),
                Substitute.For<IAppConfigService>(),
                scope.ServiceProvider.GetRequiredService<IHttpClientFactory>(),
                loginService);

            await connectionService.UpdateConnectionAsync(connection.Id, new SamlConnectionRequest(
                connection.Name,
                connection.EntityId,
                GroupMappings: []));
        }

        (await GetMembershipsAsync(pending.UserId!.Value)).Should().NotContain(m => m.TeamId == team.Id);

        await using (var scope = BuildProvider().CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var user = await userManager.FindByIdAsync(pending.UserId!.Value.ToString());
            (await userManager.IsInRoleAsync(user!, "Admin")).Should().BeFalse();
        }
    }

    [Fact]
    public async Task RevokeConnectionAsync_RemovesGlobalAdminGrant()
    {
        var teamName = $"team_{Guid.NewGuid():N}";
        var connection = await CreateConnectionAsync(
        [
            new SamlGroupMappingRequest("engineering", teamName, TeamRole.Member, true)
        ]);

        var email = $"connection_deleted_{Guid.NewGuid():N}@example.com";

        var pending = await CompleteLoginAsync(connection, Assertion(email, "engineering"));
        await ApproveAsync(pending.UserId!.Value);

        await CompleteLoginAsync(connection, Assertion(email, "engineering"));

        await using (var scope = BuildProvider().CreateAsyncScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<SigilDbContext>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();

            var loginService = new SamlLoginService(ctx, userManager, roleManager, new DateTimeProvider());
            await loginService.RevokeConnectionAsync(connection.Id);
        }

        await using (var scope = BuildProvider().CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var user = await userManager.FindByIdAsync(pending.UserId!.Value.ToString());
            (await userManager.IsInRoleAsync(user!, "Admin")).Should().BeFalse();
        }
    }
}
