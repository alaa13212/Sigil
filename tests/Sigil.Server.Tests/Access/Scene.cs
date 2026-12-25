using Microsoft.Extensions.DependencyInjection;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.IssueTrackers;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Services;

namespace Sigil.Server.Tests.Access;

/// <summary>A new project with one of everything in it, so a test can change or delete what it wants.</summary>
public sealed record Scene
{
    public required int ProjectId { get; init; }
    public required string ApiKey { get; init; }

    /// <summary>Text that only occurs in this scene: in the title of its issue, its release and a tag value.</summary>
    public required string Marker { get; init; }

    /// <summary>An issue on its own.</summary>
    public required int IssueId { get; init; }
    public required int SecondIssueId { get; init; }
    public required long EventId { get; init; }
    public required int ReleaseId { get; init; }

    /// <summary>A group of three issues.</summary>
    public required int MergeSetId { get; init; }
    public required int MergedIssueId { get; init; }
    public required long MergedEventId { get; init; }

    public required int JobId { get; init; }
    public required int RecommendationId { get; init; }
    public required Guid ShareToken { get; init; }
    public required int NormalizationRuleId { get; init; }
    public required int AutoTagRuleId { get; init; }
    public required int FilterId { get; init; }
    public required int StackTraceFilterId { get; init; }
    public required int AlertRuleId { get; init; }
    public required int AlertChannelId { get; init; }
    public required int TrackerConfigId { get; init; }
    public required int ExternalLinkId { get; init; }
    public required int RepositoryId { get; init; }
    public required int ProviderId { get; init; }
    public required long AttachmentId { get; init; }
    public required int MonitorId { get; init; }
    public required int SourceMapId { get; init; }
    public required int UploadTokenId { get; init; }
    public required long DebugFileId { get; init; }

    private static async Task<string> StoreFileAsync(IServiceScope scope)
    {
        var key = $"tests/{Guid.NewGuid():N}";
        await scope.ServiceProvider.GetRequiredService<IFileStorage>().SaveAsync(key, new MemoryStream([0x89, 0x50, 0x4E, 0x47, 0]));
        return key;
    }

    public static async Task<Scene> CreateAsync(SigilHost host, int teamId)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SigilDbContext>();
        var compression = scope.ServiceProvider.GetRequiredService<ICompressionService>();
        var author = host.UserId(Caller.TeamOwner);
        var marker = "m" + Guid.NewGuid().ToString("N");
        var now = DateTime.UtcNow;

        async Task<T> AddAsync<T>(T entity) where T : class
        {
            db.Add(entity);
            await db.SaveChangesAsync();
            return entity;
        }

        var project = await AddAsync(new Project { Name = marker, Platform = Platform.CSharp, ApiKey = Guid.NewGuid().ToString("N"), TeamId = teamId });
        scope.ServiceProvider.GetRequiredService<IProjectCache>().InvalidateList();
        var release = await AddAsync(new Release { ProjectId = project.Id, RawName = marker, FirstSeenAt = now });

        async Task<Issue> AddIssueAsync(string title)
        {
            var issue = await AddAsync(new Issue
            {
                ProjectId = project.Id, Title = title, ExceptionType = "TestException", Fingerprint = Guid.NewGuid().ToString("N"),
                FirstSeen = now, LastSeen = now, LastChangedAt = now, OccurrenceCount = 1, Level = Severity.Error,
            });
            await AddAsync(new IssueActivity { IssueId = issue.Id, Action = IssueActivityAction.Created, Timestamp = now });
            return issue;
        }

        async Task<CapturedEvent> AddEventAsync(Issue issue)
        {
            var e = await AddAsync(new CapturedEvent
            {
                ProjectId = project.Id, IssueId = issue.Id, ReleaseId = release.Id, EventId = Guid.NewGuid().ToString("N"),
                Message = issue.Title, ExceptionType = issue.ExceptionType, Level = Severity.Error, Platform = Platform.CSharp,
                Timestamp = now, ReceivedAt = now, RawCompressedJson = compression.CompressString("{}"),
            });
            await AddAsync(new EventBucket { IssueId = issue.Id, BucketStart = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, DateTimeKind.Utc), Count = 1 });
            return e;
        }

        var issue = await AddIssueAsync($"{marker} first");
        var second = await AddIssueAsync($"{marker} second");
        var @event = await AddEventAsync(issue);
        issue.SuggestedEventId = @event.Id;
        db.Update(issue);
        await db.SaveChangesAsync();

        var merged = new[] { await AddIssueAsync("merged"), await AddIssueAsync("merged"), await AddIssueAsync("merged") };
        var mergedEvent = await AddEventAsync(merged[1]);
        var mergeSet = await AddAsync(new MergeSet { ProjectId = project.Id, PrimaryIssueId = merged[0].Id, CreatedAt = now, FirstSeen = now, LastSeen = now, OccurrenceCount = 3, Level = Severity.Error });
        foreach (var member in merged)
        {
            member.MergeSetId = mergeSet.Id;
            db.Update(member);
        }
        await db.SaveChangesAsync();

        var key = await AddAsync(new TagKey { Key = $"key-{marker}" });
        var value = await AddAsync(new TagValue { TagKeyId = key.Id, Value = marker });
        await AddAsync(new IssueTag { IssueId = issue.Id, TagValueId = value.Id, OccurrenceCount = 1, FirstSeen = now, LastSeen = now });

        var channel = await AddAsync(new AlertChannel { Name = marker, Type = AlertChannelType.Webhook, Config = """{"url":"http://127.0.0.1:9/"}""", CreatedAt = now });
        var provider = await AddAsync(new SourceCodeProvider { Name = marker, Type = ProviderType.GitHub, BaseUrl = "https://code.example.test", EncryptedAccessToken = scope.ServiceProvider.GetRequiredService<TokenEncryptionService>().Encrypt("x"), CreatedAt = now, CreatedByUserId = host.UserId(Caller.Administrator) });
        var tracker = await scope.ServiceProvider.GetRequiredService<IIssueTrackerService>().AddConfigAsync(project.Id, new CreateTrackerConfigRequest(TrackerType.GitHub, "{}"));

        return new Scene
        {
            ProjectId = project.Id,
            ApiKey = project.ApiKey,
            Marker = marker,
            IssueId = issue.Id,
            SecondIssueId = second.Id,
            AttachmentId = (await AddAsync(new EventAttachment { ProjectId = project.Id, EventId = @event.EventId, Name = "a.txt", StorageKey = await StoreFileAsync(scope), Size = 5, ReceivedAt = now })).Id,
            MonitorId = (await AddAsync(new CronMonitor { ProjectId = project.Id, Slug = "job", Environment = "production", CreatedAt = now })).Id,
            EventId = @event.Id,
            ReleaseId = release.Id,
            MergeSetId = mergeSet.Id,
            MergedIssueId = merged[1].Id,
            MergedEventId = mergedEvent.Id,
            JobId = (await AddAsync(new ReingestionJob { ProjectId = project.Id, Status = ReingestionJobStatus.Pending, CreatedAt = now })).Id,
            RecommendationId = (await AddAsync(new ProjectRecommendation { ProjectId = project.Id, AnalyzerId = "test", Title = "Title", Description = "Description", DetectedAt = now })).Id,
            ShareToken = (await AddAsync(new SharedIssueLink { Token = Guid.NewGuid(), IssueId = issue.Id, CreatedByUserId = author, CreatedAt = now, ExpiresAt = now.AddDays(1) })).Token,
            NormalizationRuleId = (await AddAsync(new TextNormalizationRule { ProjectId = project.Id, Pattern = "a", Replacement = "b", CreatedAt = now })).Id,
            AutoTagRuleId = (await AddAsync(new AutoTagRule { ProjectId = project.Id, Field = "message", Value = "a", TagKey = "k", TagValue = "v", CreatedAt = now })).Id,
            FilterId = (await AddAsync(new EventFilter { ProjectId = project.Id, Field = "message", Value = "a", CreatedAt = now })).Id,
            StackTraceFilterId = (await AddAsync(new StackTraceFilter { ProjectId = project.Id, Field = "function", Value = "a", CreatedAt = now })).Id,
            AlertRuleId = (await AddAsync(new AlertRule { ProjectId = project.Id, Name = "rule", AlertChannelId = channel.Id, CreatedAt = now })).Id,
            AlertChannelId = channel.Id,
            TrackerConfigId = tracker.Id,
            ExternalLinkId = (await AddAsync(new ExternalIssueLink { IssueId = issue.Id, TrackerType = TrackerType.GitHub, ExternalId = "7", ExternalUrl = "https://tracker.example.test/7", CreatedAt = now })).Id,
            RepositoryId = (await AddAsync(new ProjectRepository { ProjectId = project.Id, ProviderId = provider.Id, RepositoryOwner = "o", RepositoryName = "n" })).Id,
            ProviderId = provider.Id,
            UploadTokenId = (await AddAsync(new UploadToken { ProjectId = project.Id, Name = marker, TokenHash = Guid.NewGuid().ToString("N"), CreatedAt = now })).Id,
            DebugFileId = (await AddAsync(new DebugFile { ProjectId = project.Id, Name = marker, DebugId = Guid.NewGuid().ToString(), Checksum = "", StorageKey = $"debug-files/{Guid.NewGuid():N}", UploadedAt = now })).Id,
            SourceMapId = (await AddAsync(new SourceMap { ProjectId = project.Id, ReleaseId = release.Id, MinifiedFilePath = "app.js", CompressedMapData = [], UploadedAt = now })).Id,
        };
    }
}
