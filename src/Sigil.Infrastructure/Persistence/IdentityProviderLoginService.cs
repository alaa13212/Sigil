using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.IdentityProvider;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Domain.Interfaces;

namespace Sigil.Infrastructure.Persistence;

internal class IdentityProviderLoginService(
    SigilDbContext dbContext,
    UserManager<User> userManager,
    RoleManager<IdentityRole<Guid>> roleManager,
    IDateTime dateTime) : IIdentityProviderLoginService
{
    private const string AdminRoleName = "Admin";

    private static readonly string[] EmailClaimTypes =
    [
        "email",
        "mail",
        "emailAddress",
        System.Security.Claims.ClaimTypes.Email
    ];

    private static readonly string[] NameClaimTypes =
    [
        "name",
        "displayName",
        "given_name",
        System.Security.Claims.ClaimTypes.Name
    ];

    private const string DefaultGroupsClaimType = "groups";

    private static readonly string[] GroupClaimTypes =
    [
        DefaultGroupsClaimType,
        "roles",
        "group",
        "http://schemas.microsoft.com/ws/2008/06/identity/claims/roles"
    ];

    public async Task<IdentityProviderLoginResult> CompleteLoginAsync(Guid connectionId, IdentityAssertion assertion)
    {
        ArgumentNullException.ThrowIfNull(assertion);

        var connection = await dbContext.IdentityProviderConnections
            .AsTracking()
            .Include(c => c.GroupMappings)
            .FirstOrDefaultAsync(c => c.Id == connectionId);

        if (connection is null || !connection.IsEnabled)
            return new IdentityProviderLoginResult(IdentityProviderLoginStatus.Failed, null, "This sign-in connection is not available.");

        var email = GetClaim(assertion, connection.EmailClaimType, EmailClaimTypes);
        if (email is null)
            return new IdentityProviderLoginResult(IdentityProviderLoginStatus.Failed, null, "The identity provider did not return an email address.");

        var isOidc = connection.ProviderType == IdentityProviderType.Oidc;

        var nameId = isOidc
            ? GetFirstClaimValue(assertion, "sub")
            : GetFirstClaimValue(assertion, System.Security.Claims.ClaimTypes.NameIdentifier)
                ?? GetFirstClaimValue(assertion, "nameId");

        User? user = null;

        if (isOidc)
        {
            if (nameId is null)
                return new IdentityProviderLoginResult(IdentityProviderLoginStatus.Failed, null, "The identity provider did not return a subject.");

            if (assertion.Claims.TryGetValue("email_verified", out var verified)
                && verified.Any(v => string.Equals(v, "false", StringComparison.OrdinalIgnoreCase)))
                return new IdentityProviderLoginResult(IdentityProviderLoginStatus.Failed, null, "The identity provider has not verified the email address.");

            user = await dbContext.Users
                .FirstOrDefaultAsync(u => u.IdentityProviderLink!.ConnectionId == connectionId && u.IdentityProviderLink.Subject == nameId);
        }

        // A trusted connection skips the approval, for new accounts as well as for existing ones.
        var initialStatus = connection.IsTrusted
            ? IdentityProviderUserStatus.Approved
            : IdentityProviderUserStatus.Pending;

        user ??= await userManager.FindByEmailAsync(email);
        if (user is null)
        {
            var created = await CreateUserAsync(email, GetClaim(assertion, connection.NameClaimType, NameClaimTypes), nameId, connectionId, initialStatus);
            if (created is null)
                return new IdentityProviderLoginResult(IdentityProviderLoginStatus.Failed, null, "The account could not be created.");

            return await FinishLoginAsync(connection, created.Id, initialStatus, assertion);
        }

        var link = await dbContext.IdentityProviderLinks.FirstOrDefaultAsync(l => l.UserId == user.Id);

        if (link?.Status == IdentityProviderUserStatus.Rejected)
            return new IdentityProviderLoginResult(IdentityProviderLoginStatus.Rejected, user.Id, "Access to Sigil has been denied for this account.");

        // Approval is granted for one connection. Another identity provider asserting the same
        // email address must not be able to take over, or re-request, that account.
        if (link?.ConnectionId is not null && link.ConnectionId != connectionId)
            return new IdentityProviderLoginResult(IdentityProviderLoginStatus.Rejected, user.Id, "This account is linked to a different sign-in connection.");

        // An OpenID Connect subject is stable, so a different one with the same email is another person.
        if (isOidc && link?.ConnectionId == connectionId && link.Subject != nameId)
            return new IdentityProviderLoginResult(IdentityProviderLoginStatus.Rejected, user.Id, "This account is linked to a different identity.");

        if (link is null || link.Status != IdentityProviderUserStatus.Approved || link.ConnectionId is null)
        {
            await LinkUserAsync(user.Id, connectionId, nameId, initialStatus);
            return await FinishLoginAsync(connection, user.Id, initialStatus, assertion);
        }

        return await FinishLoginAsync(connection, user.Id, link.Status, assertion);
    }

    private async Task<IdentityProviderLoginResult> FinishLoginAsync(
        IdentityProviderConnection connection, Guid userId, IdentityProviderUserStatus status, IdentityAssertion assertion)
    {
        if (status != IdentityProviderUserStatus.Approved)
            return new IdentityProviderLoginResult(IdentityProviderLoginStatus.Pending, userId, "Your account is waiting for administrator approval.");

        await ApplyAccessAsync(connection, userId, GetGroups(assertion, connection));

        return new IdentityProviderLoginResult(IdentityProviderLoginStatus.Approved, userId, null);
    }

    public async Task ReconcileConnectionAsync(Guid connectionId)
    {
        var connection = await dbContext.IdentityProviderConnections
            .AsTracking()
            .Include(c => c.GroupMappings)
            .FirstOrDefaultAsync(c => c.Id == connectionId);

        if (connection is null) return;

        var links = await dbContext.IdentityProviderLinks
            .Where(l => l.ConnectionId == connectionId && l.Status == IdentityProviderUserStatus.Approved)
            .ToListAsync();

        foreach (var link in links)
            await ApplyAccessAsync(connection, link.UserId, ParseGroups(link.Groups));
    }

    public async Task RevokeConnectionAsync(Guid connectionId)
    {
        var links = await dbContext.IdentityProviderLinks
            .AsTracking()
            .Where(l => l.AdminConnectionId == connectionId)
            .ToListAsync();

        foreach (var link in links)
        {
            var user = await userManager.FindByIdAsync(link.UserId.ToString());

            if (user is not null)
                await userManager.RemoveFromRoleAsync(user, AdminRoleName);

            link.AdminConnectionId = null;
        }

        await dbContext.SaveChangesAsync();
    }

    private async Task<User?> CreateUserAsync(string email, string? displayName, string? nameId, Guid connectionId, IdentityProviderUserStatus status)
    {
        var user = new User
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            DisplayName = displayName,
            CreatedAt = dateTime.UtcNow,
            IdentityProviderLink = new IdentityProviderLink
            {
                Status = status,
                ConnectionId = connectionId,
                Subject = nameId
            }
        };

        var result = await userManager.CreateAsync(user);
        return result.Succeeded ? user : null;
    }

    private async Task LinkUserAsync(Guid userId, Guid connectionId, string? nameId, IdentityProviderUserStatus status)
    {
        var link = await dbContext.IdentityProviderLinks
            .AsTracking()
            .FirstOrDefaultAsync(l => l.UserId == userId);

        if (link is null)
        {
            link = new IdentityProviderLink { UserId = userId };
            dbContext.IdentityProviderLinks.Add(link);
        }

        link.Status = status;
        link.ConnectionId = connectionId;
        link.Subject = nameId;
        await dbContext.SaveChangesAsync();
    }

    private async Task ApplyAccessAsync(IdentityProviderConnection connection, Guid userId, IReadOnlyCollection<string> groups)
    {
        var matched = connection.GroupMappings
            .Where(m => groups.Contains(m.GroupName, StringComparer.OrdinalIgnoreCase))
            .ToList();

        var desired = new Dictionary<int, TeamRole>();

        foreach (var mapping in matched)
        {
            if (string.IsNullOrWhiteSpace(mapping.TeamName)) continue;

            var team = await GetOrCreateTeamAsync(mapping.TeamName);
            desired[team.Id] = desired.TryGetValue(team.Id, out var current) && current > mapping.Role
                ? current
                : mapping.Role;
        }

        if (matched.Count == 0 && !string.IsNullOrWhiteSpace(connection.DefaultTeamName))
        {
            var team = await GetOrCreateTeamAsync(connection.DefaultTeamName);
            desired[team.Id] = desired.TryGetValue(team.Id, out var current) && current > TeamRole.Member
                ? current
                : TeamRole.Member;
        }

        var memberships = await dbContext.TeamMemberships
            .AsTracking()
            .Where(m => m.UserId == userId)
            .ToListAsync();

        foreach (var membership in memberships.Where(m => m.IdentityProviderConnectionId == connection.Id))
        {
            if (desired.TryGetValue(membership.TeamId, out var role))
                membership.Role = role;
            else
                dbContext.TeamMemberships.Remove(membership);
        }

        foreach (var (teamId, role) in desired)
        {
            if (memberships.Any(m => m.TeamId == teamId)) continue;

            dbContext.TeamMemberships.Add(new TeamMembership
            {
                UserId = userId,
                TeamId = teamId,
                Role = role,
                IdentityProviderConnectionId = connection.Id
            });
        }

        var link = await dbContext.IdentityProviderLinks.AsTracking().FirstOrDefaultAsync(l => l.UserId == userId);
        if (link is not null)
            link.Groups = JsonSerializer.Serialize(groups);

        await dbContext.SaveChangesAsync();

        await SyncAdminRoleAsync(connection, userId, matched.Any(m => m.GrantsGlobalAdmin));
    }

    private async Task SyncAdminRoleAsync(IdentityProviderConnection connection, Guid userId, bool grantsAdmin)
    {
        var link = await dbContext.IdentityProviderLinks.AsTracking().FirstOrDefaultAsync(l => l.UserId == userId);
        if (link is null) return;

        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null) return;

        if (grantsAdmin)
        {
            if (!await roleManager.RoleExistsAsync(AdminRoleName))
                await roleManager.CreateAsync(new IdentityRole<Guid> { Name = AdminRoleName });

            if (!await userManager.IsInRoleAsync(user, AdminRoleName))
            {
                await userManager.AddToRoleAsync(user, AdminRoleName);
                link.AdminConnectionId = connection.Id;
            }
        }
        else if (link.AdminConnectionId == connection.Id)
        {
            await userManager.RemoveFromRoleAsync(user, AdminRoleName);
            link.AdminConnectionId = null;
        }

        await dbContext.SaveChangesAsync();
    }

    private async Task<Team> GetOrCreateTeamAsync(string name)
    {
        var trimmed = name.Trim();

        var team = await dbContext.Teams
            .AsTracking()
            .FirstOrDefaultAsync(t => t.Name == trimmed);

        if (team is not null) return team;

        team = new Team { Name = trimmed };
        dbContext.Teams.Add(team);
        await dbContext.SaveChangesAsync();

        return team;
    }

    private static IReadOnlyCollection<string> ParseGroups(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return [];

        try
        {
            return JsonSerializer.Deserialize<string[]>(stored) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string? GetClaim(IdentityAssertion assertion, string? configuredType, IReadOnlyCollection<string> fallbacks)
    {
        if (!string.IsNullOrWhiteSpace(configuredType))
        {
            if (TryGetValue(assertion, configuredType, out var configured) && !string.IsNullOrWhiteSpace(configured))
                return configured;
        }

        foreach (var fallback in fallbacks)
        {
            if (TryGetValue(assertion, fallback, out var value) && !string.IsNullOrWhiteSpace(value))
                return value;
        }

        return null;
    }

    private static string? GetFirstClaimValue(IdentityAssertion assertion, string claimType)
    {
        if (!assertion.Claims.TryGetValue(claimType, out var values) || values is null) return null;

        var first = values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
        return first?.Trim();
    }

    private static bool TryGetValue(IdentityAssertion assertion, string claimType, out string value)
    {
        value = string.Empty;

        if (!assertion.Claims.TryGetValue(claimType, out var values) || values is null)
            return false;

        var first = values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
        if (first is null) return false;

        value = first.Trim();
        return true;
    }

    private static IReadOnlyCollection<string> GetGroups(IdentityAssertion assertion, IdentityProviderConnection connection)
    {
        var configured = connection.GroupsClaimType;

        // The well-known alternatives only apply while the claim type is left at its default. An
        // explicitly configured claim type is the only source of groups.
        var claimTypes = string.IsNullOrWhiteSpace(configured) || configured == DefaultGroupsClaimType
            ? GroupClaimTypes
            : [configured];

        foreach (var claimType in claimTypes)
        {
            if (!assertion.Claims.TryGetValue(claimType, out var values) || values is null) continue;

            // Values are never split: distinguished names contain commas.
            var groups = values
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => v.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (groups.Count > 0) return groups;
        }

        return [];
    }
}
