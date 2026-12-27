using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.SourceCode;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Persistence;

namespace Sigil.Infrastructure.Services;

internal class SuspectCommitService(
    SigilDbContext dbContext,
    LinkedRepositories repositories,
    ISourceMapResolver sourceMaps,
    IMemoryCache cache,
    ILogger<SuspectCommitService> logger) : ISuspectCommitService
{
    private const int MaxSuspects = 3;
    private const int MaxFiles = 5;
    private const int MaxFrames = 15;

    /// <summary>A release may come from a branch the repository does not have, so a few before are tried.</summary>
    private const int MaxEarlierReleases = 3;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan CacheTime = TimeSpan.FromHours(1);

    public async Task<SuspectCommitsResponse> FindAsync(int issueId)
    {
        var issue = await dbContext.Issues.Where(i => i.Id == issueId).Select(i => new { i.ProjectId, i.FirstSeen, i.CameBackAt }).FirstOrDefaultAsync();
        if (issue is null) return SuspectCommitsResponse.None;

        string cacheKey = $"suspects:{issueId}:{issue.CameBackAt?.Ticks}";
        if (cache.TryGetValue(cacheKey, out SuspectCommitsResponse? cached)) return cached!;

        var linked = await repositories.GetAsync(issue.ProjectId);
        if (linked.Count == 0) return SuspectCommitsResponse.None;

        // The event the issue started with. Of one that came back, the event it came back with
        var events = dbContext.Events.Where(e => e.IssueId == issueId);
        var first = await (issue.CameBackAt is { } cameBackAt
                ? events.Where(e => e.ReceivedAt >= cameBackAt).OrderBy(e => e.ReceivedAt)
                : events.Where(e => e.Timestamp <= issue.FirstSeen).OrderBy(e => e.Timestamp))
            .Select(e => new { e.Id, e.Platform, e.Release })
            .FirstOrDefaultAsync();
        // The retention may have deleted it, and a later event says nothing about when the issue started
        if (first?.Release is not { } release) return SuspectCommitsResponse.None;

        var frames = await ReadFramesAsync(first.Id, release.Id, first.Platform);
        var earlier = await dbContext.Releases
            .Where(r => r.ProjectId == issue.ProjectId && r.Package == release.Package && !r.AwaitsFirstEvent && r.FirstSeenAt < release.FirstSeenAt)
            .OrderByDescending(r => r.FirstSeenAt)
            .Take(MaxEarlierReleases)
            .ToListAsync();
        if (frames.Count == 0 || earlier.Count == 0) return SuspectCommitsResponse.None;

        try
        {
            var result = await CompareAsync(linked, earlier, release, frames).WaitAsync(Patience);
            cache.Set(cacheKey, result, CacheTime);
            return result;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or TimeoutException or System.Text.Json.JsonException)
        {
            logger.LogWarning(ex, "The source code host did not answer, so issue {IssueId} has no suspect commits.", issueId);
            return SuspectCommitsResponse.None;
        }
    }

    private sealed record Frame(string Path, string? Function);

    /// <summary>Frames of the project's own code, from where the error was thrown outwards, which is how they are stored.</summary>
    private async Task<List<Frame>> ReadFramesAsync(long eventId, int releaseId, Platform platform)
    {
        var stored = await dbContext.StackFrames.Where(f => f.EventId == eventId && f.InApp).OrderBy(f => f.Id).Take(MaxFrames).ToListAsync();
        var frames = new List<Frame>();
        foreach (var frame in stored)
        {
            var original = frame is { Filename: { } filename, LineNumber: { } line }
                ? await sourceMaps.ResolveAsync(releaseId, filename, line, Math.Max(0, (frame.ColumnNumber ?? 1) - 1))
                : null;
            if (FrameFiles.PathOf(original?.OriginalFilename ?? frame.Filename, frame.Module, platform) is { } path)
                frames.Add(new Frame(path, original?.OriginalFunction ?? frame.Function));
        }

        return frames;
    }

    private async Task<SuspectCommitsResponse> CompareAsync(List<ResolvedRepository> linked, List<Release> earlier, Release release, List<Frame> frames)
    {
        foreach (var repository in linked)
        {
            var client = repositories.ClientFor(repository.ProviderType);
            if (await FindRefAsync(client, repository, release) is not { } to) continue;

            foreach (var previous in earlier)
            {
                if (await FindRefAsync(client, repository, previous) is not { } from || from == to) continue;
                if (await client.GetChangesAsync(repository, from, to) is not { } changes) continue;

                var suspects = await FindSuspectsAsync(client, repository, to, changes, frames);
                if (suspects.Count > 0) return new SuspectCommitsResponse(previous.RawName, release.RawName, suspects);
                break;
            }
        }

        return SuspectCommitsResponse.None;
    }

    private static async Task<List<SuspectCommit>> FindSuspectsAsync(
        ISourceCodeClient client, ResolvedRepository repository, string to, RepositoryChanges changes, List<Frame> frames)
    {
        var suspects = new List<SuspectCommit>();
        var files = frames
            .Select(f => (Frame: f, File: FrameFiles.FindIn(changes.Files, f.Path)))
            .Where(f => f.File is not null)
            .DistinctBy(f => f.File)
            .Take(MaxFiles);
        foreach (var (frame, file) in files)
        {
            var commits = await client.GetCommitsOfFileAsync(repository, to, file!);
            suspects.AddRange(commits
                .Where(c => changes.CommitShas.Contains(c.Sha) && suspects.All(s => s.Sha != c.Sha))
                .Select(c => new SuspectCommit(c.Sha, FirstLine(c.Message), c.AuthorName, c.CommittedAt, c.Url, file!, frame.Function)));
            if (suspects.Count >= MaxSuspects) break;
        }

        return suspects.Take(MaxSuspects).ToList();
    }

    /// <summary>The commit or tag of a release. Tags are written in many ways.</summary>
    private static async Task<string?> FindRefAsync(ISourceCodeClient client, ResolvedRepository repository, Release release)
    {
        string version = release.RawName.Split('@')[^1];
        string plain = version.Split('+')[0];
        foreach (string candidate in new[] { release.CommitSha, version, $"v{version}", plain, $"v{plain}", release.RawName }.OfType<string>().Distinct())
            if (await client.GetCommitAsync(repository, Uri.EscapeDataString(candidate)) is not null)
                return candidate;
        return null;
    }

    private static string? FirstLine(string? message) => message?.Trim().Split('\n')[0].Trim();
}
