using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.AuditLog;
using Sigil.Domain;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;

namespace Sigil.Infrastructure.Persistence;

/// <summary>
/// Compares rows before and after a request. Works on contexts of its own, so it neither sees nor disturbs what the
/// request left in its context.
/// </summary>
internal partial class AuditTrail(IServiceScopeFactory scopes, IDateTime dateTime) : IAuditTrail
{
    private const int MaxValueLength = 1000;

    private static readonly Dictionary<Type, string> Subjects = new()
    {
        [typeof(ApiToken)] = "API token",
        [typeof(AppConfig)] = "Instance setting",
        [typeof(AutoTagRule)] = "Auto tag",
        [typeof(CronMonitor)] = "Cron job",
        [typeof(EventFilter)] = "Inbound filter",
        [typeof(IdentityProviderConnection)] = "Single sign-on connection",
        [typeof(IdentityProviderGroupMapping)] = "Single sign-on group",
        [typeof(IdentityProviderLink)] = "Single sign-on access",
        [typeof(IssueTrackerConfig)] = "Issue tracker",
        [typeof(ProjectConfig)] = "Project setting",
        [typeof(ProjectRepository)] = "Repository",
        [typeof(SharedIssueLink)] = "Shared link",
        [typeof(SourceCodeProvider)] = "Source code connection",
        [typeof(TeamMembership)] = "Team member",
        [typeof(TextNormalizationRule)] = "Normalization rule",
        [typeof(UserPasskey)] = "Passkey",
    };

    /// <summary>For types of which most fields change by themselves or are nobody's setting.</summary>
    private static readonly Dictionary<Type, string[]> OnlyFields = new()
    {
        [typeof(User)] = [nameof(User.DisplayName), nameof(User.Email)],
        [typeof(CronMonitor)] = [nameof(CronMonitor.Environment), nameof(CronMonitor.Schedule)],
        [typeof(UserPasskey)] = [nameof(UserPasskey.DisplayName)],
        [typeof(SharedIssueLink)] = [nameof(SharedIssueLink.ExpiresAt)],
        [typeof(IdentityProviderLink)] = [nameof(IdentityProviderLink.Status), nameof(IdentityProviderLink.ConnectionId)],
    };

    /// <summary>Fields that change by themselves, or that the entry holds elsewhere.</summary>
    private static readonly HashSet<string> SkippedFields =
        ["ProjectId", "UserId", "CreatedByUserId", "CreatedAt", "UpdatedAt", "LastUsedAt", "RefreshedAt", "RefreshError"];

    private static readonly HashSet<string> SecretFields =
    [
        nameof(Project.ApiKey), nameof(ApiToken.TokenHash), nameof(AlertChannel.Config), nameof(IssueTrackerConfig.EncryptedConfig),
        nameof(SourceCodeProvider.EncryptedAccessToken), nameof(IdentityProviderConnection.EncryptedClientSecret), nameof(IdentityProviderConnection.MetadataXml),
    ];

    private static readonly MethodInfo LoadMethod = typeof(AuditTrail).GetMethod(nameof(LoadAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    public async Task<AuditSnapshot> TakeSnapshotAsync(AuditScope scope)
    {
        await using var services = scopes.CreateAsyncScope();
        return await TakeSnapshotAsync(services.ServiceProvider.GetRequiredService<SigilDbContext>(), scope);
    }

    public async Task RecordChangesAsync(Guid userId, AuditSnapshot before, string? onlyId = null)
    {
        await using var services = scopes.CreateAsyncScope();
        var db = services.ServiceProvider.GetRequiredService<SigilDbContext>();
        var after = await TakeSnapshotAsync(db, before.Scope);

        var changed = Compare(before.Rows, after.Rows, onlyId).ToList();
        if (changed.Count == 0) return;

        string subject = SubjectOf(before.Scope.Entity);
        string userName = await UserNameAsync(db, userId);
        db.AuditLog.AddRange(changed.Select(c => new AuditLogEntry
        {
            Timestamp = dateTime.UtcNow,
            UserId = userId,
            UserName = userName,
            Action = c.Action,
            Subject = subject,
            SubjectName = c.Row.Name,
            ProjectId = c.Row.ProjectId,
            ProjectName = c.Row.ProjectName,
            Changes = c.Changes,
        }));
        await db.SaveChangesAsync();
    }

    public async Task RecordAsync(Guid userId, AuditAction action, string subject, string subjectName)
    {
        await using var services = scopes.CreateAsyncScope();
        var db = services.ServiceProvider.GetRequiredService<SigilDbContext>();
        db.AuditLog.Add(new AuditLogEntry
        {
            Timestamp = dateTime.UtcNow,
            UserId = userId,
            UserName = await UserNameAsync(db, userId),
            Action = action,
            Subject = subject,
            SubjectName = Shorten(subjectName, AuditLogEntry.MaxNameLength),
        });
        await db.SaveChangesAsync();
    }

    // ── Compare ───────────────────────────────────────────────────────────────

    private static IEnumerable<(AuditAction Action, AuditedRow Row, List<AuditChange> Changes)> Compare(
        IReadOnlyDictionary<string, AuditedRow> before, IReadOnlyDictionary<string, AuditedRow> after, string? onlyId)
    {
        var deleted = before.Where(b => !after.ContainsKey(b.Key) && Matches(b.Key)).Select(b => b.Value).ToList();
        foreach (var (id, row) in after.Where(a => Matches(a.Key)))
        {
            if (before.TryGetValue(id, out var old))
            {
                var changes = Differences(old, row);
                if (changes.Count > 0) yield return (AuditAction.Changed, row, changes);
            }
            // Some lists are saved by writing all of their rows again
            else if (deleted.FirstOrDefault(d => d.Name == row.Name) is { } replaced)
            {
                deleted.Remove(replaced);
                var changes = Differences(replaced, row);
                if (changes.Count > 0) yield return (AuditAction.Changed, row, changes);
            }
            else
            {
                yield return (AuditAction.Created, row, Differences(null, row));
            }
        }

        foreach (var row in deleted)
            yield return (AuditAction.Deleted, row, Differences(row, null));

        bool Matches(string id) => onlyId is null || onlyId == id;
    }

    private static List<AuditChange> Differences(AuditedRow? before, AuditedRow? after) =>
        (after ?? before)!.Values.Keys
            .Select(field => (Field: field, Before: before?.Values.GetValueOrDefault(field), After: after?.Values.GetValueOrDefault(field)))
            .Where(c => c.Before != c.After)
            // Of a new or deleted row, its secrets are no news and its name is in the entry already
            .Where(c => before is not null && after is not null || (!(after ?? before)!.Secrets.Contains(c.Field) && (c.After ?? c.Before) != (after ?? before)!.Name))
            .Select(c => (after ?? before)!.Secrets.Contains(c.Field)
                ? new AuditChange(c.Field, null, null)
                : new AuditChange(c.Field, Shorten(c.Before, MaxValueLength), Shorten(c.After, MaxValueLength)))
            .ToList();

    // ── Read ──────────────────────────────────────────────────────────────────

    private static async Task<AuditSnapshot> TakeSnapshotAsync(SigilDbContext db, AuditScope scope)
    {
        var type = db.Model.FindEntityType(scope.Entity) ?? throw new InvalidOperationException($"{scope.Entity.Name} is not stored");
        var entities = await (Task<IReadOnlyList<object>>)LoadMethod.MakeGenericMethod(scope.Entity).Invoke(null, [db, type, scope.Keys])!;

        var names = new Dictionary<(IEntityType, object), string?>();
        var rows = new Dictionary<string, AuditedRow>();
        foreach (object entity in entities)
            rows[string.Join('/', type.FindPrimaryKey()!.Properties.Select(p => Text(p.GetGetter().GetClrValue(entity))))] = await DescribeAsync(db, type, entity, names);
        return new AuditSnapshot(scope, rows);
    }

    private static async Task<IReadOnlyList<object>> LoadAsync<T>(SigilDbContext db, IEntityType type, IReadOnlyDictionary<string, string> keys) where T : class
    {
        var query = db.Set<T>().AsNoTracking();
        foreach (var (name, value) in keys)
        {
            var property = type.FindProperty(name) ?? throw new InvalidOperationException($"{typeof(T).Name} has no {name}");
            var row = Expression.Parameter(typeof(T));
            object? converted = TypeDescriptor.GetConverter(property.ClrType).ConvertFromInvariantString(value);
            query = query.Where(Expression.Lambda<Func<T, bool>>(
                Expression.Equal(Expression.Property(row, property.PropertyInfo!), Expression.Constant(converted, property.ClrType)), row));
        }

        return await query.ToListAsync();
    }

    private static async Task<AuditedRow> DescribeAsync(SigilDbContext db, IEntityType type, object entity, Dictionary<(IEntityType, object), string?> names)
    {
        var values = new Dictionary<string, string?>();
        var secrets = new HashSet<string>();
        var only = OnlyFields.GetValueOrDefault(type.ClrType);
        foreach (var property in type.GetProperties().Where(p => p.PropertyInfo is not null && !p.IsPrimaryKey()))
        {
            if (only is null ? SkippedFields.Contains(property.Name) : !only.Contains(property.Name)) continue;

            object? value = property.GetGetter().GetClrValue(entity);
            string field = Words(property.Name);
            if (property.GetContainingForeignKeys().FirstOrDefault(k => k.Properties.Count == 1) is { } reference)
            {
                field = Words(IdSuffix().Replace(property.Name, ""));
                values[field] = value is null ? null : await NameAsync(db, reference.PrincipalEntityType, value, names) ?? Text(value);
            }
            else
            {
                values[field] = Text(value);
            }

            if (SecretFields.Contains(property.Name) || entity is AppConfig { Key: AppConfigKeys.MetricsToken }) secrets.Add(field);
        }

        if (entity is User user)
            values["Administrator"] = Text(await db.UserRoles.AnyAsync(r => r.UserId == user.Id && db.Roles.Any(x => x.Id == r.RoleId && x.Name == "Admin")));

        int? projectId = entity switch
        {
            Project project => project.Id,
            SharedIssueLink link => await db.Issues.Where(i => i.Id == link.IssueId).Select(i => (int?)i.ProjectId).FirstOrDefaultAsync(),
            _ => type.FindProperty("ProjectId")?.GetGetter().GetClrValue(entity) as int?,
        };
        string? projectName = projectId is null ? null : await NameAsync(db, db.Model.FindEntityType(typeof(Project))!, projectId.Value, names);
        return new AuditedRow(Shorten(await NameAsync(db, entity, names), AuditLogEntry.MaxNameLength), projectId, projectName, values, secrets);
    }

    private static async Task<string> NameAsync(SigilDbContext db, object entity, Dictionary<(IEntityType, object), string?> names)
    {
        return entity switch
        {
            User u => UserName(u),
            Project p => p.Name,
            Team t => t.Name,
            AlertRule r => r.Name,
            AlertChannel c => c.Name,
            SourceCodeProvider p => p.Name,
            ApiToken t => t.Name,
            UploadToken t => t.Name,
            IdentityProviderConnection c => c.DisplayName ?? c.Name,
            IdentityProviderGroupMapping m => m.GroupName,
            AppConfig c => c.Key,
            ProjectConfig c => c.Key,
            UserPasskey p => p.DisplayName,
            CronMonitor m => m.Slug,
            IssueTrackerConfig c => c.TrackerType.ToString(),
            ProjectRepository r => $"{r.RepositoryOwner}/{r.RepositoryName}",
            EventFilter f => $"{f.Field} {Words(f.Operator.ToString()).ToLowerInvariant()} {f.Value}",
            StackTraceFilter f => $"{f.Field} {Words(f.Operator.ToString()).ToLowerInvariant()} {f.Value}",
            AutoTagRule r => $"{r.TagKey}: {r.TagValue}",
            TextNormalizationRule r => r.Pattern,
            SharedIssueLink l => $"Issue {l.IssueId}",
            TeamMembership m => $"{await ReferenceAsync(typeof(User), m.UserId)} in {await ReferenceAsync(typeof(Team), m.TeamId)}",
            IdentityProviderLink l => await ReferenceAsync(typeof(User), l.UserId),
            _ => entity.GetType().Name,
        };

        async Task<string> ReferenceAsync(Type type, object id) => await NameAsync(db, db.Model.FindEntityType(type)!, id, names) ?? Text(id)!;
    }

    private static async Task<string?> NameAsync(SigilDbContext db, IEntityType type, object id, Dictionary<(IEntityType, object), string?> names)
    {
        if (names.TryGetValue((type, id), out string? name)) return name;

        object? entity = await db.FindAsync(type.ClrType, id);
        if (entity is not null)
        {
            name = await NameAsync(db, entity, names);
            db.Entry(entity).State = EntityState.Detached;
        }

        return names[(type, id)] = name;
    }

    private static async Task<string> UserNameAsync(SigilDbContext db, Guid userId) =>
        await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId) is { } user ? Shorten(UserName(user), AuditLogEntry.MaxNameLength) : "Unknown";

    // ── Words ─────────────────────────────────────────────────────────────────

    private static string UserName(User user) =>
        string.IsNullOrWhiteSpace(user.DisplayName) || user.DisplayName == user.Email ? user.Email ?? user.Id.ToString() : $"{user.DisplayName} ({user.Email})";

    private static string SubjectOf(Type type) => Subjects.GetValueOrDefault(type) ?? Words(type.Name);

    private static string? Text(object? value) => value switch
    {
        null => null,
        string text => text,
        bool flag => flag ? "yes" : "no",
        Enum => Words(value.ToString()!),
        DateTime time => time.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        IEnumerable => JsonSerializer.Serialize(value),
        _ => value.ToString(),
    };

    /// <summary>Turns <c>MinSeverity</c> into "Min severity".</summary>
    private static string Words(string name)
    {
        string words = WordStart().Replace(name, " $1").ToLowerInvariant();
        return words.StartsWith("api ", StringComparison.Ordinal) ? "API " + words[4..] : char.ToUpperInvariant(words[0]) + words[1..];
    }

    private static string Shorten(string? text, int length) => text is null ? null! : text.Length <= length ? text : text[..(length - 1)] + "…";

    [GeneratedRegex("(?<=[a-z0-9])([A-Z])")]
    private static partial Regex WordStart();

    [GeneratedRegex("Id$")]
    private static partial Regex IdSuffix();
}
