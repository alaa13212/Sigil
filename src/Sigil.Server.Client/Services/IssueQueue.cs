namespace Sigil.Server.Client.Services;

/// <summary>
/// Remembers the issue list the user last looked at, so an open issue can lead to its neighbours and back to the
/// same filters.
/// </summary>
public sealed class IssueQueue
{
    private int _projectId;
    private string _listUrl = "";
    private IReadOnlyList<int> _issueIds = [];
    private int _offset;
    private int _total;

    /// <summary>Records one page of an issue list.</summary>
    /// <param name="projectId">Project the list belongs to.</param>
    /// <param name="listUrl">Address of the list, filters and page included.</param>
    /// <param name="issueIds">Issues of the page, in the order shown.</param>
    /// <param name="offset">Issues on the pages before this one.</param>
    /// <param name="total">Issues on every page.</param>
    public void Record(int projectId, string listUrl, IReadOnlyList<int> issueIds, int offset, int total)
    {
        _projectId = projectId;
        _listUrl = listUrl;
        _issueIds = issueIds;
        _offset = offset;
        _total = total;
    }

    /// <summary>The list to go back to from an issue of <paramref name="projectId"/>.</summary>
    public string ListUrl(int projectId) =>
        projectId == _projectId ? _listUrl : $"/projects/{projectId}/issues";

    /// <summary>Where an issue stands in the recorded page, or <c>null</c> when it is not on it.</summary>
    public IssueQueuePosition? Find(int projectId, int issueId)
    {
        if (projectId != _projectId) return null;

        for (var i = 0; i < _issueIds.Count; i++)
            if (_issueIds[i] == issueId)
                return new IssueQueuePosition(
                    _offset + i + 1,
                    _total,
                    i > 0 ? _issueIds[i - 1] : null,
                    i < _issueIds.Count - 1 ? _issueIds[i + 1] : null);

        return null;
    }
}

/// <param name="Number">Position in the whole list, starting at one.</param>
/// <param name="Total">Issues in the whole list.</param>
/// <param name="PreviousId">Issue above it, if any.</param>
/// <param name="NextId">Issue below it, if any.</param>
public sealed record IssueQueuePosition(int Number, int Total, int? PreviousId, int? NextId);
