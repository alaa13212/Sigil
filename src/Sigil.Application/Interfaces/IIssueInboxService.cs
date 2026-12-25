using Sigil.Application.Models.Issues;

namespace Sigil.Application.Interfaces;

/// <summary>Open issues that need attention, in the projects the current user can see.</summary>
public interface IIssueInboxService
{
    Task<IssueInboxResponse> GetInboxAsync(IssueInboxQuery query);
}
