using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Issues;
using Sigil.Application.Models.Search;
using Sigil.Domain;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Persistence;

internal class SearchService(SigilDbContext dbContext, IProjectAccessService projectAccess) : ISearchService
{
    public async Task<SearchResultsResponse> SearchAsync(string query, int? projectId)
    {
        if (string.IsNullOrWhiteSpace(query))
            return new SearchResultsResponse([], [], []);

        string trimmed = query.Trim();
        List<int> projectIds = await projectAccess.GetVisibleProjectIdsAsync();
        if (projectId is { } only)
            projectIds = projectIds.Where(id => id == only).ToList();
        if (projectIds.Count == 0)
            return new SearchResultsResponse([], [], []);

        List<IssueSearchResult> issues = await SearchIssuesAsync(trimmed, projectIds);
        List<ReleaseSearchResult> releases = await SearchReleasesAsync(trimmed, projectIds);
        List<TagSearchResult> tags = await SearchTagsAsync(trimmed, projectIds);

        return new SearchResultsResponse(issues, releases, tags);
    }

    private async Task<List<IssueSearchResult>> SearchIssuesAsync(string query, List<int> projectIds)
    {
        if(query.Length < 1)
            return [];
        
        IQueryable<Issue> q = dbContext.Issues
            .MatchingText(query)
            .Where(i => projectIds.Contains(i.ProjectId))
            .Where(i => i.MergeSetId == null || i.MergeSet!.PrimaryIssueId == i.Id);

        return await q
            .OrderByRelevance(query)
            .Take(5)
            .Select(i => new IssueSearchResult(
                i.Id, i.ProjectId, IssueTitle.Display(i.Title, i.SuggestedEventMessage), i.ExceptionType,
                i.Status, i.MergeSet != null ? i.MergeSet.Level : i.Level))
            .ToListAsync();
    }

    private async Task<List<ReleaseSearchResult>> SearchReleasesAsync(string query, List<int> projectIds)
    {
        if(query.Length < 1)
            return [];
        
        IQueryable<Release> q = dbContext.Releases
            .Where(r => projectIds.Contains(r.ProjectId) && r.RawName.Contains(query));

        return await q
            .OrderByDescending(r => r.FirstSeenAt)
            .Take(3)
            .Select(r => new ReleaseSearchResult(r.Id, r.ProjectId, r.RawName))
            .ToListAsync();
    }

    private async Task<List<TagSearchResult>> SearchTagsAsync(string query, List<int> projectIds)
    {
        query = $"%{query}%";
        var q = dbContext.IssueTags
            .Where(t => projectIds.Contains(t.Issue!.ProjectId))
            .Where(t => EF.Functions.ILike(t.TagValue!.TagKey!.Key, query) || EF.Functions.ILike(t.TagValue.Value, query));

        return await q
            .GroupBy(t => new
            {
                Key = t.TagValue!.TagKey!.Key,
                Value = t.TagValue.Value,
                ProjectId = t.Issue!.ProjectId,
                ProjectName = t.Issue.Project!.Name
            })
            .OrderByDescending(g => g.Count())
            .Select(g => new TagSearchResult(g.Key.Key, g.Key.Value, g.Key.ProjectId, g.Key.ProjectName, g.Count()))
            .Take(5)
            .ToListAsync();
    }
    
    private const int MaxSuggestions = 8;

    public async Task<List<TagSuggestion>> SuggestTagsAsync(int projectId, string? key, string? prefix)
    {
        var text = EscapeLike(prefix?.Trim() ?? "");
        var tags = dbContext.IssueTags
            .Where(t => t.Issue!.ProjectId == projectId && !t.TagValue!.TagKey!.Key.StartsWith(SystemTags.Prefix));

        var names = string.IsNullOrWhiteSpace(key)
            ? tags.Where(t => EF.Functions.ILike(t.TagValue!.TagKey!.Key, text + "%", LikeEscape))
                .Select(t => new { Text = t.TagValue!.TagKey!.Key, t.IssueId })
            : tags.Where(t => EF.Functions.ILike(t.TagValue!.TagKey!.Key, EscapeLike(key), LikeEscape) &&
                              EF.Functions.ILike(t.TagValue.Value, "%" + text + "%", LikeEscape))
                .Select(t => new { Text = t.TagValue!.Value, t.IssueId });

        return await names
            .GroupBy(t => t.Text)
            .Select(g => new { Text = g.Key, Count = g.Select(t => t.IssueId).Distinct().Count() })
            .OrderByDescending(s => s.Count).ThenBy(s => s.Text)
            .Take(MaxSuggestions)
            .Select(s => new TagSuggestion(s.Text, s.Count))
            .ToListAsync();
    }

    /// <summary>Must accompany every escaped pattern: without it Npgsql turns escaping off.</summary>
    internal const string LikeEscape = "\\";

    internal static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    public static string BuildPrefixQuery(string input)
    {
        return string.Join(" & ",
            input.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(term => $"{QuoteTerm(term)}:*"));
    }

    /// <summary>Quotes a word that holds characters with a meaning in the query language, such as "(" or "&".</summary>
    private static string QuoteTerm(string term) =>
        term.All(c => char.IsLetterOrDigit(c) || c == '_')
            ? term
            : $"'{term.Replace("\\", "\\\\").Replace("'", "''")}'";
}
