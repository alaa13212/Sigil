using Microsoft.EntityFrameworkCore;
using Sigil.Application.Models.Releases;

namespace Sigil.Infrastructure.Persistence;

/// <summary>Reads release health from the stored session totals.</summary>
internal static class SessionHealthQuery
{
    private static readonly TimeSpan AdoptionWindow = TimeSpan.FromHours(24);

    /// <summary>A release without sessions for longer than this is not reported any more.</summary>
    private static readonly TimeSpan InUseWindow = TimeSpan.FromDays(7);

    /// <summary>Reads the health of releases across their environments. Those without sessions are left out.</summary>
    public static async Task<Dictionary<int, SessionHealth>> ReadSessionHealthAsync(this SigilDbContext dbContext, List<int> releaseIds, DateTime now)
    {
        var since = now - AdoptionWindow;
        var totals = await dbContext.ReleaseSessions
            .Where(s => releaseIds.Contains(s.ReleaseId))
            .GroupBy(s => new { s.ReleaseId, s.Release!.ProjectId })
            .Select(g => new
            {
                g.Key.ReleaseId, g.Key.ProjectId,
                Started = g.Sum(s => s.Started), Crashed = g.Sum(s => s.Crashed), Unhandled = g.Sum(s => s.Unhandled),
                Recent = g.Sum(s => s.Hour >= since ? s.Started : 0),
            })
            .ToListAsync();
        if (totals.Count == 0) return [];

        var projectIds = totals.Select(t => t.ProjectId).Distinct().ToList();
        var recent = await dbContext.ReleaseSessions
            .Where(s => projectIds.Contains(s.Release!.ProjectId) && s.Hour >= since)
            .GroupBy(s => s.Release!.ProjectId)
            .Select(g => new { ProjectId = g.Key, Started = g.Sum(s => s.Started) })
            .ToDictionaryAsync(p => p.ProjectId, p => p.Started);

        // Somebody who uses two environments counts once
        var users = await dbContext.ReleaseUsers
            .Where(u => releaseIds.Contains(u.ReleaseId))
            .GroupBy(u => u.ReleaseId)
            .Select(g => new
            {
                ReleaseId = g.Key,
                All = g.Select(u => u.UserHash).Distinct().Count(),
                Crashed = g.Where(u => u.Crashed).Select(u => u.UserHash).Distinct().Count(),
            })
            .ToDictionaryAsync(u => u.ReleaseId);

        return totals.ToDictionary(t => t.ReleaseId, t =>
        {
            var known = users.GetValueOrDefault(t.ReleaseId);
            return Create(t.Started, t.Crashed, t.Unhandled, known?.All ?? 0, known?.Crashed ?? 0, t.Recent, recent.GetValueOrDefault(t.ProjectId));
        });
    }

    /// <summary>Reads the health of one release in each of its environments, the most used first.</summary>
    public static async Task<List<EnvironmentHealth>> ReadEnvironmentHealthAsync(this SigilDbContext dbContext, int releaseId, DateTime now)
    {
        var since = now - AdoptionWindow;
        var totals = await dbContext.ReleaseSessions
            .Where(s => s.ReleaseId == releaseId)
            .GroupBy(s => s.Environment)
            .Select(g => new
            {
                Environment = g.Key,
                Started = g.Sum(s => s.Started), Crashed = g.Sum(s => s.Crashed), Unhandled = g.Sum(s => s.Unhandled),
                Recent = g.Sum(s => s.Hour >= since ? s.Started : 0),
            })
            .ToListAsync();
        if (totals.Count == 0) return [];

        var recent = await dbContext.ReleaseSessions
            .Where(s => s.Release!.ProjectId == dbContext.Releases.First(r => r.Id == releaseId).ProjectId && s.Hour >= since)
            .GroupBy(s => s.Environment)
            .Select(g => new { Environment = g.Key, Started = g.Sum(s => s.Started) })
            .ToDictionaryAsync(e => e.Environment, e => e.Started);

        var users = await dbContext.ReleaseUsers
            .Where(u => u.ReleaseId == releaseId)
            .GroupBy(u => u.Environment)
            .Select(g => new { Environment = g.Key, All = g.Count(), Crashed = g.Count(u => u.Crashed) })
            .ToDictionaryAsync(u => u.Environment);

        return totals
            .OrderByDescending(t => t.Started).ThenBy(t => t.Environment)
            .Select(t =>
            {
                var known = users.GetValueOrDefault(t.Environment);
                return new EnvironmentHealth(t.Environment,
                    Create(t.Started, t.Crashed, t.Unhandled, known?.All ?? 0, known?.Crashed ?? 0, t.Recent, recent.GetValueOrDefault(t.Environment)));
            })
            .ToList();
    }

    /// <summary>
    /// Finds the latest releases that crash clearly more often than the one before. Releases are compared within an
    /// environment and a package, as a project may ship several applications.
    /// </summary>
    public static async Task<List<CrashFreeDrop>> ReadCrashFreeDropsAsync(this SigilDbContext dbContext, List<int> projectIds, DateTime now)
    {
        var releases = await dbContext.ReleaseSessions
            .Where(s => projectIds.Contains(s.Release!.ProjectId))
            .GroupBy(s => new { s.ReleaseId, s.Environment })
            .Select(g => new
            {
                g.Key.ReleaseId, g.Key.Environment,
                Started = g.Sum(s => s.Started), Crashed = g.Sum(s => s.Crashed), LastHour = g.Max(s => s.Hour),
            })
            .Where(t => t.Started >= CrashFreeDrop.MinSessions)
            .Join(dbContext.Releases, t => t.ReleaseId, r => r.Id, (t, r) => new
            {
                r.ProjectId, ProjectName = r.Project!.Name, r.Package, r.FirstSeenAt, r.RawName,
                t.ReleaseId, t.Environment, t.Started, t.Crashed, t.LastHour,
            })
            .ToListAsync();

        var inUseSince = now - InUseWindow;
        return releases
            .GroupBy(r => (r.ProjectId, r.Package, r.Environment))
            .Select(g => g.OrderByDescending(r => r.FirstSeenAt).ThenByDescending(r => r.ReleaseId).Take(2).ToList())
            .Where(pair => pair.Count == 2 && pair[0].LastHour >= inUseSince &&
                           CrashFreeDrop.IsClear(pair[0].Started, pair[0].Crashed, pair[1].Started, pair[1].Crashed))
            .Select(pair => new CrashFreeDrop(
                pair[0].ProjectId, pair[0].ProjectName, pair[0].ReleaseId, pair[0].RawName, pair[0].Environment,
                CrashFree(pair[0].Started, pair[0].Crashed), pair[1].RawName, CrashFree(pair[1].Started, pair[1].Crashed)))
            .OrderByDescending(d => d.PreviousCrashFree - d.CrashFree)
            .ToList();
    }

    private static decimal CrashFree(long started, long crashed) => SessionHealth.Rate(crashed, Math.Max(started, crashed)) ?? 1;

    // A crash can be reported for a session whose start got lost
    private static SessionHealth Create(long started, long crashed, long unhandled, int users, int crashedUsers, long recent, long projectRecent) =>
        new(Math.Max(started, crashed + unhandled), crashed, unhandled, users, crashedUsers,
            projectRecent > 0 ? (decimal)recent / projectRecent : null);
}
