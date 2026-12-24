using Sigil.Application.Models.Issues;

namespace Sigil.Application.Interfaces;

/// <summary>Open issues that need attention, across every project the current user can see.</summary>
public interface IIssueInboxService
{
    /// <param name="view">Which issues to return.</param>
    /// <param name="userId">User whose assignments <see cref="IssueInboxView.Mine"/> covers.</param>
    /// <param name="limit">Most issues to return.</param>
    Task<IssueInboxResponse> GetInboxAsync(IssueInboxView view, Guid userId, int limit);
}
