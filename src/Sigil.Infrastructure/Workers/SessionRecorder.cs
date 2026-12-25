using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sigil.Application.Interfaces;
using Sigil.Application.Services;
using Sigil.Domain.Extensions;
using Sigil.Infrastructure.Persistence;

namespace Sigil.Infrastructure.Workers;

/// <summary>Adds up sessions in memory and stores the totals every few seconds, so that many sessions cost one write.</summary>
internal class SessionRecorder(IServiceProvider services, IDateTime dateTime, ILogger<SessionRecorder> logger)
    : BackgroundService, ISessionRecorder
{
    private static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(10);

    /// <summary>A start further back than this comes from a wrong clock.</summary>
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

    /// <summary>Totals and users that wait for the next write. More than this is dropped, so that memory lasts while the database is away.</summary>
    private const int MaxPending = 200_000;

    private readonly Lock _lock = new();
    private Dictionary<int, Pending> _pending = [];
    private int _pendingCount;
    private long _dropped;

    public void Record(int projectId, IReadOnlyList<SessionUpdate> updates)
    {
        var now = dateTime.UtcNow;
        lock (_lock)
        {
            foreach (var update in updates)
            {
                if (_pendingCount >= MaxPending)
                {
                    _dropped++;
                    continue;
                }

                var startedAt = update.StartedAt > now || update.StartedAt < now - MaxAge ? now : update.StartedAt;
                var hour = new DateTime(startedAt.Year, startedAt.Month, startedAt.Day, startedAt.Hour, 0, 0, DateTimeKind.Utc);

                var pending = GetPending(projectId);
                pending.AddRelease(update.Release, startedAt);
                _pendingCount += pending.AddTotals((update.Release, update.Environment, hour), new Totals(update.Started, update.Crashed, update.Unhandled));
                if (update.UserId is not null)
                    _pendingCount += pending.AddUser((update.Release, update.Environment, Hash(update.UserId)), new UserState(now, update.Crashed > 0));
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(FlushInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
                await FlushAsync();
        }
        catch (OperationCanceledException)
        {
            // What was recorded since the last write is stored on the way out
        }

        await FlushAsync();
    }

    internal async Task FlushAsync()
    {
        Dictionary<int, Pending> projects;
        long dropped;
        lock (_lock)
        {
            (projects, _pending) = (_pending, []);
            (dropped, _dropped) = (_dropped, 0);
            _pendingCount = 0;
        }

        if (dropped > 0)
            logger.LogWarning("Dropped {Count} session updates, as more waited to be stored than fit in memory.", dropped);

        foreach (var (projectId, pending) in projects)
        {
            try
            {
                await StoreAsync(projectId, pending);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not store the sessions of project {ProjectId}. The next attempt includes them.", projectId);
                Restore(projectId, pending);
            }
        }
    }

    private async Task StoreAsync(int projectId, Pending pending)
    {
        using var scope = services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<SigilDbContext>();
        if (!await dbContext.Projects.AnyAsync(p => p.Id == projectId)) return;

        // Outside of the transaction, as releases are cached once they exist
        var releases = (await scope.ServiceProvider.GetRequiredService<IReleaseService>().GetOrCreateReleasesAsync(projectId, pending.Releases))
            .ToDictionary(r => r.RawName, r => r.Id);

        var totals = pending.Totals.ToList();
        var users = pending.Users.ToList();

        // Both or neither, as a failed attempt is repeated as a whole
        await using var transaction = await dbContext.Database.BeginTransactionAsync();
        await dbContext.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO "ReleaseSessions" ("ReleaseId", "Environment", "Hour", "Started", "Crashed", "Unhandled")
             SELECT * FROM unnest({totals.Select(t => releases[t.Key.Release]).ToArray()}, {totals.Select(t => t.Key.Environment).ToArray()},
                                  {totals.Select(t => t.Key.Hour).ToArray()}, {totals.Select(t => t.Value.Started).ToArray()},
                                  {totals.Select(t => t.Value.Crashed).ToArray()}, {totals.Select(t => t.Value.Unhandled).ToArray()})
             ON CONFLICT ("ReleaseId", "Environment", "Hour") DO UPDATE SET
                 "Started" = "ReleaseSessions"."Started" + EXCLUDED."Started",
                 "Crashed" = "ReleaseSessions"."Crashed" + EXCLUDED."Crashed",
                 "Unhandled" = "ReleaseSessions"."Unhandled" + EXCLUDED."Unhandled"
             """);
        if (users.Count > 0)
        {
            await dbContext.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO "ReleaseUsers" ("ReleaseId", "Environment", "UserHash", "LastSeenAt", "Crashed")
                 SELECT * FROM unnest({users.Select(u => releases[u.Key.Release]).ToArray()}, {users.Select(u => u.Key.Environment).ToArray()},
                                      {users.Select(u => u.Key.UserHash).ToArray()}, {users.Select(u => u.Value.LastSeenAt).ToArray()},
                                      {users.Select(u => u.Value.Crashed).ToArray()})
                 ON CONFLICT ("ReleaseId", "Environment", "UserHash") DO UPDATE SET
                     "LastSeenAt" = GREATEST("ReleaseUsers"."LastSeenAt", EXCLUDED."LastSeenAt"),
                     "Crashed" = "ReleaseUsers"."Crashed" OR EXCLUDED."Crashed"
                 """);
        }

        await transaction.CommitAsync();
    }

    private void Restore(int projectId, Pending failed)
    {
        lock (_lock)
        {
            var pending = GetPending(projectId);
            foreach (var (release, firstSeen) in failed.Releases) pending.AddRelease(release, firstSeen);
            foreach (var (key, totals) in failed.Totals) _pendingCount += pending.AddTotals(key, totals);
            foreach (var (key, user) in failed.Users) _pendingCount += pending.AddUser(key, user);
        }
    }

    private Pending GetPending(int projectId)
    {
        if (!_pending.TryGetValue(projectId, out var pending))
            _pending[projectId] = pending = new Pending();
        return pending;
    }

    private static long Hash(string userId) =>
        BinaryPrimitives.ReadInt64LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes(userId)));

    private readonly record struct Totals(long Started, long Crashed, long Unhandled);

    private readonly record struct UserState(DateTime LastSeenAt, bool Crashed);

    /// <summary>What waits to be stored for one project. Adding returns how many entries are new.</summary>
    private sealed class Pending
    {
        public Dictionary<string, DateTime> Releases { get; } = [];
        public Dictionary<(string Release, string Environment, DateTime Hour), Totals> Totals { get; } = [];
        public Dictionary<(string Release, string Environment, long UserHash), UserState> Users { get; } = [];

        public void AddRelease(string release, DateTime firstSeen) =>
            Releases[release] = Releases.TryGetValue(release, out var known) ? TimeMath.Earlier(known, firstSeen) : firstSeen;

        public int AddTotals((string, string, DateTime) key, Totals totals)
        {
            bool isKnown = Totals.TryGetValue(key, out var known);
            Totals[key] = new Totals(known.Started + totals.Started, known.Crashed + totals.Crashed, known.Unhandled + totals.Unhandled);
            return isKnown ? 0 : 1;
        }

        public int AddUser((string, string, long) key, UserState user)
        {
            bool isKnown = Users.TryGetValue(key, out var known);
            Users[key] = isKnown ? new UserState(TimeMath.Later(known.LastSeenAt, user.LastSeenAt), known.Crashed || user.Crashed) : user;
            return isKnown ? 0 : 1;
        }
    }
}
