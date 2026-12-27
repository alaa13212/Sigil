using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Domain.Ingestion;

namespace Sigil.Infrastructure.Persistence;

internal partial class ReleaseService(SigilDbContext dbContext, IReleaseCache releaseCache) : IReleaseService
{
    /// <summary>Length of the column of the version.</summary>
    private const int MaxVersionLength = 50;

    public Task<List<Release>> BulkGetOrCreateReleasesAsync(int projectId, List<ParsedEvent> parsedEvents) =>
        GetOrCreateReleasesAsync(projectId, parsedEvents
            .Where(e => e.Release != null)
            .GroupBy(e => e.Release!)
            .ToDictionary(g => g.Key, g => g.Min(e => e.Timestamp)));

    public async Task<List<Release>> GetOrCreateReleasesAsync(int projectId, IReadOnlyDictionary<string, DateTime> firstSeen)
    {
        var (results, misses) = releaseCache.TryGetMany(firstSeen.Keys,
            rawValue => releaseCache.TryGet(projectId, rawValue, out Release? cached) ? cached : null);
        if (misses.Count == 0) return results;

        var fromDb = await FindAsync(projectId, misses);
        var created = new List<string>();
        foreach (var announced in fromDb.Where(r => r.AwaitsFirstEvent))
        {
            announced.AwaitsFirstEvent = false;
            announced.FirstSeenAt = firstSeen[announced.RawName];
            if (await dbContext.Releases.Where(r => r.Id == announced.Id && r.AwaitsFirstEvent).ExecuteUpdateAsync(s => s
                    .SetProperty(r => r.AwaitsFirstEvent, false)
                    .SetProperty(r => r.FirstSeenAt, announced.FirstSeenAt)) > 0)
                created.Add(announced.RawName);
        }

        var missing = misses.Except(fromDb.Select(r => r.RawName)).ToList();
        if (missing.Count > 0)
        {
            foreach (string rawValue in missing)
            {
                if (await TryCreateAsync(projectId, rawValue, firstSeen[rawValue], awaitsFirstEvent: false))
                    created.Add(rawValue);
            }

            fromDb.AddRange(await FindAsync(projectId, missing));
        }

        if (created.Count > 0)
        {
            // A new release has shipped — auto-transition "resolved in next release" issues to Resolved.
            // They keep the release, as events of clients that did not update yet do not open them again.
            var newReleaseIds = fromDb.Where(r => created.Contains(r.RawName)).Select(r => r.Id).ToList();
            await dbContext.Issues
                .Where(i => i.ProjectId == projectId &&
                            i.Status == IssueStatus.ResolvedInFuture &&
                            (i.ResolvedInReleaseId == null || !newReleaseIds.Contains(i.ResolvedInReleaseId.Value)))
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, IssueStatus.Resolved));
        }

        foreach (Release release in fromDb)
            releaseCache.Set(projectId, release);

        results.AddRange(fromDb);
        return results;
    }

    public async Task<Release> AnnounceReleaseAsync(int projectId, string rawName, DateTime now)
    {
        await TryCreateAsync(projectId, rawName, now, awaitsFirstEvent: true);
        return (await FindAsync(projectId, [rawName])).Single();
    }

    public Task<Dictionary<int, DateTime>> GetFirstSeenAsync(IReadOnlyCollection<int> releaseIds) =>
        dbContext.Releases.Where(r => releaseIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.FirstSeenAt);

    private Task<List<Release>> FindAsync(int projectId, List<string> rawNames) =>
        dbContext.Releases.AsNoTracking().Where(r => r.ProjectId == projectId && rawNames.Contains(r.RawName)).ToListAsync();

    /// <summary>Creates a release, unless the events or the sessions that arrive at the same time already did.</summary>
    private async Task<bool> TryCreateAsync(int projectId, string rawValue, DateTime firstSeen, bool awaitsFirstEvent)
    {
        (string? package, string? version, int? build, string? commitSha) = ParseReleaseComponents(rawValue);

        return await dbContext.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO "Releases" ("ProjectId", "RawName", "FirstSeenAt", "Package", "SemanticVersion", "Build", "CommitSha", "AwaitsFirstEvent")
             VALUES ({projectId}, {rawValue}, {firstSeen}, {package}, {version}, {build}, {commitSha}, {awaitsFirstEvent})
             ON CONFLICT ("ProjectId", "RawName") DO NOTHING
             """) > 0;
    }

    private static (string? package, string? version, int? build, string? commitSha) ParseReleaseComponents(string rawValue)
    {
        string? package = null;
        string? version = null;
        int? build = null;
        string? commitSha = null;

        var packageMatch = PackageRegex().Match(rawValue);
        if (packageMatch.Success)
        {
            package = packageMatch.Groups["package"].Value;
        }

        var semVerMatch = SemVerRegex().Match(rawValue);
        if (semVerMatch is { Success: true, Length: <= MaxVersionLength })
        {
            version = semVerMatch.Value;
        }

        var buildMatch = BuildNumberRegex().Match(rawValue);
        if (buildMatch.Success && int.TryParse(buildMatch.Groups["build"].Value, out var buildNum))
        {
            build = buildNum;
        }

        var commitMatch = CommitShaRegex().Match(rawValue);
        if (commitMatch.Success)
        {
            commitSha = commitMatch.Value;
        }

        return (package, version, build, commitSha);
    }

    [GeneratedRegex(@"^(?<package>[^@]+)@", RegexOptions.Compiled)]
    private static partial Regex PackageRegex();

    [GeneratedRegex(@"\d+\.\d+\.\d+(?:-[\w.-]+)?(?:\+[\w.-]+)?", RegexOptions.Compiled)]
    private static partial Regex SemVerRegex();

    [GeneratedRegex(@"build[:\s]+(?<build>\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex BuildNumberRegex();

    [GeneratedRegex(@"[0-9a-f]{7,40}", RegexOptions.Compiled)]
    private static partial Regex CommitShaRegex();
}
