using System.Net;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Issues;
using Sigil.Domain.Enums;

namespace Sigil.Server.Client.Services;

/// <summary>Applies triage changes to issues and tells the user how it went.</summary>
public sealed class IssueTriage(IIssueService issueService, ToastService toasts)
{
    /// <summary>Applies <paramref name="request"/> and returns whether it succeeded.</summary>
    /// <param name="projectId">Project the issues belong to.</param>
    /// <param name="request">Change to apply.</param>
    /// <param name="outcome">What happened, in the past tense, as in "resolved".</param>
    /// <param name="undo">Reverts the change; offered to the user when given.</param>
    public async Task<bool> ApplyAsync(int projectId, BulkIssueActionRequest request, string outcome, Func<Task>? undo = null)
    {
        try
        {
            var updated = await issueService.BulkUpdateIssuesAsync(projectId, request, Guid.Empty);
            var subject = updated == 1 ? "Issue" : $"{updated} issues";
            toasts.Success($"{subject} {outcome}.", undo is null ? null : "Undo", undo);
            return true;
        }
        catch (HttpRequestException ex)
        {
            toasts.Error(ex.StatusCode switch
            {
                HttpStatusCode.Forbidden => "You do not have permission to change issues in this project.",
                HttpStatusCode.BadRequest => ex.Message,
                _ => "The change was not saved. Check your connection and try again.",
            });
            return false;
        }
    }

    public static string Outcome(IssueStatus status, IgnoreUntil? ignoreUntil = null) => status switch
    {
        IssueStatus.Open => "reopened",
        IssueStatus.Resolved => "resolved",
        IssueStatus.ResolvedInFuture => "marked as resolved in the next release",
        IssueStatus.Ignored when ignoreUntil is not null => $"ignored {ignoreUntil.Describe()}",
        IssueStatus.Ignored => "ignored",
        _ => "updated",
    };
}
