using Sigil.Application.Models.Uploads;
using Sigil.Application.Models.Alerts;
using Sigil.Application.Models.AutoTags;
using Sigil.Application.Models.Filters;
using Sigil.Application.Models.Issues;
using Sigil.Application.Models.IssueTrackers;
using Sigil.Application.Models.MergeSets;
using Sigil.Application.Models.NormalizationRules;
using Sigil.Application.Models.Projects;
using Sigil.Application.Models.Scrubbing;
using Sigil.Application.Models.Shared;
using Sigil.Application.Models.SourceCode;
using Sigil.Application.Models.Teams;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Server.Controllers.API;

namespace Sigil.Server.Tests.Access;

/// <summary>A request to an endpoint about one project or team, and the lowest role that may send it.</summary>
/// <param name="Endpoint">HTTP method and route template, as the server lists them.</param>
public sealed record EndpointCase(string Endpoint, Caller Lowest, Func<Scene, string> Path, Func<Scene, object?>? Body = null)
{
    public HttpMethod Method => HttpMethod.Parse(Endpoint[..Endpoint.IndexOf(' ')]);
}

/// <summary>Every endpoint that checks a project or team permission. A test fails while one is missing here.</summary>
public static class EndpointCases
{
    public const int NobodyId = 999_999_999;

    public static readonly IReadOnlyList<EndpointCase> Project =
    [
        // Projects
        InProject("GET", "", Caller.Member),
        InProject("PUT", "", Caller.TeamAdmin, _ => new UpdateProjectRequest("renamed")),
        InProject("DELETE", "", Caller.TeamOwner),
        InProject("POST", "/rotate-key", Caller.TeamAdmin),
        InProject("GET", "/config", Caller.TeamAdmin),
        new("PUT api/projects/{projectId:int}/config/{key}", Caller.TeamAdmin, s => $"api/projects/{s.ProjectId}/config/high_volume_threshold", _ => new { Value = "5" }),
        InProject("GET", "/limits", Caller.Member),
        InProject("GET", "/ingestion-problems", Caller.Member),
        InProject("GET", "/audit-log", Caller.TeamAdmin),
        InProject("GET", "/scrubbing", Caller.Member),
        InProject("PUT", "/scrubbing", Caller.TeamAdmin, _ => ScrubbingSettings.Default),
        InProject("GET", "/cors-origins", Caller.Member),
        InProject("PUT", "/cors-origins", Caller.TeamAdmin, _ => new SetCorsOriginsRequest()),

        // Issues
        InProject("GET", "/issues", Caller.Member),
        InProject("GET", "/issues/status-counts", Caller.Member),
        InProject("GET", "/issues/changes", Caller.Member),
        InProject("POST", "/issues/affected-users", Caller.Member, s => new[] { s.IssueId }),
        InProject("POST", "/issues/bulk", Caller.Member, s => new BulkIssueActionRequest([s.IssueId], Status: IssueStatus.Resolved)),
        OnIssue("GET", "id", "", Caller.Member),
        OnIssue("DELETE", "id", "", Caller.TeamAdmin),
        OnIssue("PUT", "id", "/status", Caller.Member, _ => new UpdateStatusRequest(IssueStatus.Resolved)),
        OnIssue("PUT", "id", "/priority", Caller.Member, _ => new UpdatePriorityRequest(Priority.High)),
        OnIssue("GET", "id", "/activity", Caller.Member),
        OnIssue("GET", "id", "/similar", Caller.Member),
        OnIssue("GET", "id", "/histogram", Caller.Member),
        OnIssue("GET", "id", "/bookmark", Caller.Member),
        OnIssue("POST", "id", "/bookmark", Caller.Member),
        OnIssue("POST", "issueId", "/share", Caller.Member, _ => new CreateSharedLinkRequest(null)),
        new("DELETE api/shared/{token:guid}", Caller.Member, s => $"api/shared/{s.ShareToken}"),
        OnIssue("GET", "issueId", "/external-links", Caller.Member),
        new("POST api/issues/{issueId:int}/external-links", Caller.Member, s => $"api/issues/{s.SecondIssueId}/external-links", s => new CreateExternalIssueLinkRequest(s.TrackerConfigId)),
        InProject("DELETE", "/external-links/{id:int}", Caller.Member, id: s => s.ExternalLinkId),

        // Cron jobs
        InProject("GET", "/monitors", Caller.Member),
        InProject("GET", "/monitors/{id:int}", Caller.Member, id: s => s.MonitorId),
        InProject("GET", "/monitors/{id:int}/check-ins", Caller.Member, id: s => s.MonitorId),
        InProject("DELETE", "/monitors/{id:int}", Caller.TeamAdmin, id: s => s.MonitorId),

        // Events
        InProject("GET", "/events", Caller.Member),
        InProject("GET", "/events/activity", Caller.Member),
        InProject("GET", "/events/series", Caller.Member),
        OnIssue("GET", "issueId", "/events", Caller.Member),
        OnIssue("GET", "issueId", "/events/series", Caller.Member),
        new("GET api/issues/{issueId:int}/events/{eventId:long}/adjacent", Caller.Member, s => $"api/issues/{s.IssueId}/events/{s.EventId}/adjacent"),
        new("GET api/issues/{issueId:int}/events/{eventId:long}/detail", Caller.Member, s => $"api/issues/{s.IssueId}/events/{s.EventId}/detail"),
        new("GET api/events/{id:long}", Caller.Member, s => $"api/events/{s.EventId}"),
        new("GET api/events/{id:long}/breadcrumbs", Caller.Member, s => $"api/events/{s.EventId}/breadcrumbs"),
        new("GET api/events/{eventId:long}/attachments", Caller.Member, s => $"api/events/{s.EventId}/attachments"),
        new("GET api/events/{eventId:long}/attachments/{id:long}", Caller.Member, s => $"api/events/{s.EventId}/attachments/{s.AttachmentId}"),
        new("GET api/events/{eventId:long}/attachments/{id:long}/image", Caller.Member, s => $"api/events/{s.EventId}/attachments/{s.AttachmentId}/image"),
        new("GET events/{id:long}/raw", Caller.Member, s => $"events/{s.EventId}/raw"),
        new("GET events/{id:long}/md", Caller.Member, s => $"events/{s.EventId}/md"),
        new("GET events/{id:long}/download", Caller.Member, s => $"events/{s.EventId}/download"),
        new("GET api/events/{eventId:long}/source-context", Caller.Member, s => $"api/events/{s.EventId}/source-context?filename=a.cs&line=1"),
        new("GET api/projects/{projectId:int}/commits/{commitSha}", Caller.Member, s => $"api/projects/{s.ProjectId}/commits/abc"),

        OnIssue("GET", "issueId", "/suspect-commits", Caller.Member),

        // Merge sets
        InProject("POST", "/merge-sets", Caller.Member, s => new CreateMergeSetRequest([s.IssueId, s.SecondIssueId])),
        OnMergeSet("GET", "", Caller.Member),
        OnMergeSet("POST", "/issues/bulk", Caller.Member, s => new BulkAddIssuesToMergeSetRequest([s.IssueId])),
        new("DELETE api/merge-sets/{id:int}/issues/{issueId:int}", Caller.Member, s => $"api/merge-sets/{s.MergeSetId}/issues/{s.MergedIssueId}"),
        OnMergeSet("PUT", "/primary", Caller.Member, s => new SetPrimaryRequest(s.MergedIssueId)),
        new("GET api/merge-sets/{id:int}/events/{eventId:long}/adjacent", Caller.Member, s => $"api/merge-sets/{s.MergeSetId}/events/{s.MergedEventId}/adjacent"),

        // Releases and source maps
        InProject("GET", "/releases", Caller.Member),
        new("GET api/releases/{id:int}", Caller.Member, s => $"api/releases/{s.ReleaseId}"),
        new("GET api/projects/{projectId:int}/releases/{releaseName}/sourcemaps", Caller.Member, s => $"api/projects/{s.ProjectId}/releases/{s.Marker}/sourcemaps"),
        new("POST api/projects/{projectId:int}/releases/{releaseName}/sourcemaps", Caller.TeamAdmin, s => $"api/projects/{s.ProjectId}/releases/{s.Marker}/sourcemaps", _ => SourceMapForm()),
        InProject("GET", "/source-maps", Caller.Member),
        InProject("GET", "/upload-tokens", Caller.TeamAdmin),
        InProject("POST", "/upload-tokens", Caller.TeamAdmin, _ => new CreateUploadTokenRequest("build")),
        InProject("DELETE", "/upload-tokens/{id:int}", Caller.TeamAdmin, id: s => s.UploadTokenId),
        InProject("DELETE", "/source-maps/{id:int}", Caller.TeamAdmin, id: s => s.SourceMapId),
        InProject("GET", "/debug-files", Caller.Member),
        new("DELETE api/projects/{projectId:int}/debug-files/{id:long}", Caller.TeamAdmin, s => $"api/projects/{s.ProjectId}/debug-files/{s.DebugFileId}"),

        // Search
        InProject("GET", "/tag-suggestions", Caller.Member),

        // Rules and filters
        InProject("GET", "/normalization-rules", Caller.Member),
        InProject("POST", "/normalization-rules", Caller.TeamAdmin, _ => new CreateNormalizationRuleRequest("x", "y", 1, true, null)),
        InProject("PUT", "/normalization-rules/{id:int}", Caller.TeamAdmin, _ => new UpdateNormalizationRuleRequest("x", "y", 1, true, null), s => s.NormalizationRuleId),
        InProject("DELETE", "/normalization-rules/{id:int}", Caller.TeamAdmin, id: s => s.NormalizationRuleId),
        InProject("GET", "/normalization-rules/default-updates", Caller.Member),
        InProject("POST", "/normalization-rules/default-updates", Caller.TeamAdmin, _ => new ApplyDefaultRulesRequest([])),
        InProject("GET", "/auto-tags", Caller.Member),
        InProject("POST", "/auto-tags", Caller.TeamAdmin, _ => new CreateAutoTagRuleRequest("message", FilterOperator.Equals, "a", "k", "v")),
        InProject("PUT", "/auto-tags/{id:int}", Caller.TeamAdmin, _ => new UpdateAutoTagRuleRequest("message", FilterOperator.Equals, "a", "k", "v", true, 0, null), s => s.AutoTagRuleId),
        InProject("DELETE", "/auto-tags/{id:int}", Caller.TeamAdmin, id: s => s.AutoTagRuleId),
        InProject("GET", "/filters", Caller.Member),
        InProject("POST", "/filters", Caller.TeamAdmin, _ => new CreateFilterRequest("message", FilterOperator.Equals, "a")),
        InProject("PUT", "/filters/{id:int}", Caller.TeamAdmin, _ => new UpdateFilterRequest("message", FilterOperator.Equals, "a", FilterAction.Reject, true, 0, null), s => s.FilterId),
        InProject("DELETE", "/filters/{id:int}", Caller.TeamAdmin, id: s => s.FilterId),
        InProject("GET", "/stack-trace-filters", Caller.Member),
        InProject("POST", "/stack-trace-filters", Caller.TeamAdmin, _ => new CreateStackTraceFilterRequest("function", FilterOperator.Equals, "a")),
        InProject("PUT", "/stack-trace-filters/{id:int}", Caller.TeamAdmin, _ => new UpdateStackTraceFilterRequest("function", FilterOperator.Equals, "a", true, 0, null), s => s.StackTraceFilterId),
        InProject("DELETE", "/stack-trace-filters/{id:int}", Caller.TeamAdmin, id: s => s.StackTraceFilterId),

        // Alerts
        InProject("GET", "/alert-rules", Caller.Member),
        InProject("GET", "/alert-history", Caller.Member),
        InProject("POST", "/alert-rules", Caller.TeamAdmin, s => new CreateAlertRuleRequest("rule", AlertTrigger.NewIssue, s.AlertChannelId)),
        InProject("PUT", "/alert-rules/{id:int}", Caller.TeamAdmin, s => new UpdateAlertRuleRequest("rule", AlertTrigger.NewIssue, s.AlertChannelId, null, null, null, TimeSpan.FromMinutes(5), true), s => s.AlertRuleId),
        InProject("DELETE", "/alert-rules/{id:int}", Caller.TeamAdmin, id: s => s.AlertRuleId),
        InProject("PATCH", "/alert-rules/{id:int}/toggle", Caller.TeamAdmin, _ => new ToggleRequest(false), s => s.AlertRuleId),
        InProject("POST", "/alert-rules/{id:int}/test", Caller.TeamAdmin, id: s => s.AlertRuleId),

        // Connections
        InProject("GET", "/issue-tracker-configs", Caller.Member),
        InProject("POST", "/issue-tracker-configs", Caller.TeamAdmin, _ => new CreateTrackerConfigRequest(TrackerType.Linear, "{}")),
        InProject("PUT", "/issue-tracker-configs/{id:int}", Caller.TeamAdmin, _ => new UpdateTrackerConfigRequest(null, false, null), s => s.TrackerConfigId),
        InProject("DELETE", "/issue-tracker-configs/{id:int}", Caller.TeamAdmin, id: s => s.TrackerConfigId),
        InProject("POST", "/issue-tracker-configs/{id:int}/test", Caller.TeamAdmin, id: s => s.TrackerConfigId),
        InProject("GET", "/repositories", Caller.Member),
        InProject("POST", "/repositories", Caller.TeamAdmin, s => new LinkRepositoryRequest(s.ProviderId, "o", "other", null)),
        new("DELETE api/projects/{projectId:int}/repositories/{repositoryId:int}", Caller.TeamAdmin, s => $"api/projects/{s.ProjectId}/repositories/{s.RepositoryId}"),

        // Recommendations and re-ingestion
        InProject("GET", "/recommendations", Caller.Member),
        InProject("GET", "/recommendations/count", Caller.Member),
        InProject("POST", "/recommendations/refresh", Caller.TeamAdmin),
        new("PUT api/recommendations/{id:int}/dismiss", Caller.TeamAdmin, s => $"api/recommendations/{s.RecommendationId}/dismiss"),
        InProject("GET", "/reingestion", Caller.Member),
        InProject("POST", "/reingest", Caller.TeamAdmin),
        OnIssue("POST", "issueId", "/reingest", Caller.Member),
        new("GET api/reingestion/{jobId:int}", Caller.Member, s => $"api/reingestion/{s.JobId}"),
        new("POST api/reingestion/{jobId:int}/cancel", Caller.TeamAdmin, s => $"api/reingestion/{s.JobId}/cancel"),
    ];

    /// <summary>
    /// Endpoints about a team, which <c>{0}</c> stands for. The writes name a user nobody has, so they pass the
    /// check without a change to the team the other tests use.
    /// </summary>
    public static readonly IReadOnlyList<(string Endpoint, Caller Lowest, string Path, object? Body)> Team =
    [
        ("GET api/teams/{teamId:int}", Caller.Member, "api/teams/{0}", null),
        ("GET api/teams/{teamId:int}/overview", Caller.Member, "api/teams/{0}/overview", null),
        ("PUT api/teams/{teamId:int}", Caller.TeamAdmin, "api/teams/{0}", new CreateTeamRequest("Renamed team")),
        ("DELETE api/teams/{teamId:int}", Caller.TeamAdmin, "api/teams/{0}", null),
        ("POST api/teams/{teamId:int}/members", Caller.TeamAdmin, "api/teams/{0}/members", new AddTeamMemberRequest(Guid.Empty)),
        ("DELETE api/teams/{teamId:int}/members/{userId:guid}", Caller.TeamAdmin, "api/teams/{0}/members/" + Guid.Empty, null),
        ("PUT api/teams/{teamId:int}/members/{userId:guid}", Caller.TeamAdmin, "api/teams/{0}/members/" + Guid.Empty, new UpdateMemberRoleRequest(TeamRole.Member)),
    ];

    private static EndpointCase InProject(string method, string rest, Caller lowest, Func<Scene, object?>? body = null, Func<Scene, int>? id = null) =>
        new($"{method} api/projects/{{projectId:int}}{rest}", lowest, s => $"api/projects/{s.ProjectId}{rest.Replace("{id:int}", id?.Invoke(s).ToString())}", body);

    private static EndpointCase OnIssue(string method, string key, string rest, Caller lowest, Func<Scene, object?>? body = null) =>
        new($"{method} api/issues/{{{key}:int}}{rest}", lowest, s => $"api/issues/{s.IssueId}{rest}", body);

    private static EndpointCase OnMergeSet(string method, string rest, Caller lowest, Func<Scene, object?>? body = null) =>
        new($"{method} api/merge-sets/{{id:int}}{rest}", lowest, s => $"api/merge-sets/{s.MergeSetId}{rest}", body);

    private static MultipartFormDataContent SourceMapForm() => new()
    {
        { new StringContent("""{"version":3,"mappings":""}"""), "file", "app.js.map" },
        { new StringContent("other.js"), "minifiedFilePath" },
    };
}
