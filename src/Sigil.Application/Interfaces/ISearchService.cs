using Sigil.Application.Models.Search;

namespace Sigil.Application.Interfaces;

public interface ISearchService
{
    Task<SearchResultsResponse> SearchAsync(string query, int? projectId);

    /// <summary>
    /// Completes a <c>key:value</c> filter from the tags of a project: keys that start with <paramref name="prefix"/>
    /// or, when <paramref name="key"/> is given, values of that key that contain it. Most used first.
    /// </summary>
    Task<List<TagSuggestion>> SuggestTagsAsync(int projectId, string? key, string? prefix);
}
