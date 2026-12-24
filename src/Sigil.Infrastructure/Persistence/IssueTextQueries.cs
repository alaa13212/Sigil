using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Persistence;

internal static class IssueTextQueries
{
    /// <summary>
    /// Issues that contain every word of <paramref name="text"/>. The full-text index splits a name such as
    /// "System.TimeoutException" at none of its parts, so a word also matches anywhere inside the visible text.
    /// </summary>
    public static IQueryable<Issue> MatchingText(this IQueryable<Issue> issues, string text)
    {
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var prefix = SearchService.BuildPrefixQuery(word);
            var pattern = $"%{SearchService.EscapeLike(word)}%";
            issues = issues.Where(i =>
                EF.Property<NpgsqlTsVector>(i, "SearchVector").Matches(EF.Functions.ToTsQuery("simple", prefix)) ||
                (i.ExceptionType != null && EF.Functions.ILike(i.ExceptionType, pattern, SearchService.LikeEscape)) ||
                (i.Title != null && EF.Functions.ILike(i.Title, pattern, SearchService.LikeEscape)) ||
                (i.SuggestedEventMessage != null && EF.Functions.ILike(i.SuggestedEventMessage, pattern, SearchService.LikeEscape)) ||
                (i.Culprit != null && EF.Functions.ILike(i.Culprit, pattern, SearchService.LikeEscape)));
        }

        return issues;
    }

    /// <summary>Best full-text match first, then the most recent.</summary>
    public static IQueryable<Issue> OrderByRelevance(this IQueryable<Issue> issues, string text)
    {
        var prefixQuery = SearchService.BuildPrefixQuery(text);
        // ReSharper disable once EntityFramework.ClientSideDbFunctionCall
        return issues
            .OrderByDescending(i => EF.Property<NpgsqlTsVector>(i, "SearchVector").Rank(EF.Functions.ToTsQuery("simple", prefixQuery)))
            .ThenByDescending(i => i.LastSeen);
    }
}
