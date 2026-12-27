using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Issues;
using Sigil.Application.Models.IssueTrackers;
using Sigil.Application.Models.SourceCode;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Services;

namespace Sigil.Infrastructure.Persistence;

internal class IssueTrackerService(
    SigilDbContext dbContext,
    TokenEncryptionService tokenEncryption,
    IEnumerable<IIssueTrackerClient> clients,
    IDateTime dateTime,
    IAppConfigService appConfigService,
    ISuspectCommitService suspectCommits) : IIssueTrackerService
{
    public async Task<IssueTrackerConfigResponse> AddConfigAsync(int projectId, CreateTrackerConfigRequest request)
    {
        if (await dbContext.IssueTrackerConfigs.AnyAsync(c => c.ProjectId == projectId && c.TrackerType == request.TrackerType))
            throw new InvalidOperationException($"{request.TrackerType} is already connected to this project.");

        var encrypted = tokenEncryption.Encrypt(request.ConfigJson);

        var config = new IssueTrackerConfig
        {
            ProjectId = projectId,
            TrackerType = request.TrackerType,
            EncryptedConfig = encrypted,
            Enabled = true,
            TwoWaySync = false,
            CreatedAt = dateTime.UtcNow
        };

        dbContext.IssueTrackerConfigs.Add(config);
        await dbContext.SaveChangesAsync();
        return ToResponse(config);
    }

    public async Task<List<IssueTrackerConfigResponse>> GetConfigsAsync(int projectId)
    {
        var configs = await dbContext.IssueTrackerConfigs
            .Where(c => c.ProjectId == projectId)
            .OrderBy(c => c.TrackerType)
            .ToListAsync();

        return configs.Select(ToResponse).ToList();
    }

    public async Task<bool> UpdateConfigAsync(int projectId, int configId, UpdateTrackerConfigRequest request)
    {
        var config = await dbContext.IssueTrackerConfigs.FirstOrDefaultAsync(c => c.Id == configId && c.ProjectId == projectId);
        if (config == null) return false;

        if (request.ConfigJson != null)
            config.EncryptedConfig = tokenEncryption.Encrypt(request.ConfigJson);

        if (request.Enabled.HasValue)
            config.Enabled = request.Enabled.Value;

        if (request.TwoWaySync.HasValue)
            config.TwoWaySync = request.TwoWaySync.Value;

        dbContext.IssueTrackerConfigs.Update(config);
        await dbContext.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteConfigAsync(int projectId, int configId)
    {
        var deleted = await dbContext.IssueTrackerConfigs.Where(c => c.Id == configId && c.ProjectId == projectId).ExecuteDeleteAsync();
        return deleted > 0;
    }

    public async Task<bool> TestConfigAsync(int projectId, int configId)
    {
        var config = await dbContext.IssueTrackerConfigs.FirstOrDefaultAsync(c => c.Id == configId && c.ProjectId == projectId);
        if (config == null) return false;

        var client = GetClient(config.TrackerType);
        var trackerConfig = new TrackerConfig(config.TrackerType, tokenEncryption.Decrypt(config.EncryptedConfig));

        try { return await client.TestConnectionAsync(trackerConfig); }
        catch { return false; }
    }

    public async Task<ExternalIssueLinkResponse> CreateExternalIssueAsync(int issueId, CreateExternalIssueLinkRequest request)
    {
        var issue = await dbContext.Issues
            .Select(i => new { i.Id, i.Title, i.ProjectId })
            .FirstOrDefaultAsync(i => i.Id == issueId)
            ?? throw new InvalidOperationException($"Issue {issueId} not found.");

        var trackerConfig = await dbContext.IssueTrackerConfigs
            .FirstOrDefaultAsync(c => c.Id == request.TrackerConfigId && c.ProjectId == issue.ProjectId)
            ?? throw new InvalidOperationException($"Tracker config {request.TrackerConfigId} not found.");

        // Before the tracker is asked, as a second ticket could not be stored
        if (await dbContext.ExternalIssueLinks.AnyAsync(l => l.IssueId == issueId && l.TrackerType == trackerConfig.TrackerType))
            throw new InvalidOperationException($"This issue already has a ticket in {trackerConfig.TrackerType}.");

        var title = NullIfBlank(request.Title) ?? IssueTitle.WithoutPlaceholders(issue.Title);
        var issueUrl = $"{(appConfigService.HostUrl ?? "").TrimEnd('/')}/projects/{issue.ProjectId}/issues/{issueId}";

        var client = GetClient(trackerConfig.TrackerType);
        var config = new TrackerConfig(trackerConfig.TrackerType, tokenEncryption.Decrypt(trackerConfig.EncryptedConfig));

        var ticket = new CreateExternalIssueRequest(
            title ?? $"Issue #{issueId}",
            NullIfBlank(request.Description) ?? $"Issue reported in Sigil: {title}",
            issueUrl);

        var suspects = await suspectCommits.FindAsync(issueId);
        if (suspects.Commits.Count > 0)
            ticket = ticket with { Description = $"{ticket.Description}\n\n{Describe(suspects)}" };

        var result = await client.CreateIssueAsync(config, ticket);

        var link = new ExternalIssueLink
        {
            IssueId = issueId,
            TrackerType = trackerConfig.TrackerType,
            ExternalId = result.ExternalId,
            ExternalUrl = result.ExternalUrl,
            ExternalStatus = result.InitialStatus,
            CreatedAt = dateTime.UtcNow
        };

        dbContext.ExternalIssueLinks.Add(link);
        await dbContext.SaveChangesAsync();
        return ToLinkResponse(link);
    }

    /// <summary>Plain text, as not every tracker shows Markdown.</summary>
    private static string Describe(SuspectCommitsResponse suspects) =>
        $"Likely {(suspects.Commits.Count == 1 ? "commit" : "commits")}, from the changes between {suspects.FromRelease} and {suspects.ToRelease}:\n" +
        string.Join('\n', suspects.Commits.Select(c => $"- {c.Message} ({c.AuthorName ?? "unknown author"}, {c.File}) {c.Url}"));

    public async Task<List<ExternalIssueLinkResponse>> GetLinksAsync(int issueId)
    {
        var links = await dbContext.ExternalIssueLinks
            .Where(l => l.IssueId == issueId)
            .OrderBy(l => l.TrackerType)
            .ToListAsync();

        return links.Select(ToLinkResponse).ToList();
    }

    public async Task<bool> UnlinkAsync(int projectId, int linkId)
    {
        var deleted = await dbContext.ExternalIssueLinks.Where(l => l.Id == linkId && l.Issue!.ProjectId == projectId).ExecuteDeleteAsync();
        return deleted > 0;
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private IIssueTrackerClient GetClient(TrackerType type) =>
        clients.FirstOrDefault(c => c.TrackerType == type)
        ?? throw new InvalidOperationException($"No client registered for {type}.");

    private static IssueTrackerConfigResponse ToResponse(IssueTrackerConfig c) =>
        new(c.Id, c.ProjectId, c.TrackerType, c.Enabled, c.TwoWaySync, c.CreatedAt);

    private static ExternalIssueLinkResponse ToLinkResponse(ExternalIssueLink l) =>
        new(l.Id, l.IssueId, l.TrackerType, l.ExternalId, l.ExternalUrl, l.ExternalStatus, l.CreatedAt, l.LastSyncedAt);
}
