using Sigil.Domain.Enums;
using Sigil.Domain.Ingestion;

namespace Sigil.Application.Models.Events;

public record EventSummary(
    long Id,
    string? EventId,
    string? Message,
    Severity Level,
    DateTime Timestamp,
    string? Release,
    string? ExceptionType = null,
    string? Culprit = null,
    string? Logger = null,
    Platform Platform = Platform.Other,
    int? IssueId = null,
    EventTraits? Traits = null);

/// <summary>What tells one event of an issue from another. A value the SDK did not send is <c>null</c>.</summary>
/// <param name="User">Email, name, id or address, whichever is known first.</param>
/// <param name="Request">Method and path of the HTTP request.</param>
/// <param name="Browser">Browser with its version.</param>
/// <param name="Device">Phone, tablet or computer the application ran on.</param>
/// <param name="System">Operating system with its version.</param>
/// <param name="Transaction">What the application was doing: a screen of a mobile app, a job, or a route.</param>
/// <param name="Server">Host the application ran on.</param>
public record EventTraits(
    string? User,
    string? Environment,
    string? Request,
    string? Browser,
    string? Device = null,
    string? System = null,
    string? Transaction = null,
    string? Server = null);

public record EventDetailResponse(
    long Id,
    string? EventId,
    int IssueId,
    string? Message,
    string? ExceptionType,
    string? Culprit,
    Severity Level,
    DateTime Timestamp,
    Platform Platform,
    string? Release,
    string? Environment,
    EventUserResponse? User,
    List<StackFrameResponse> StackFrames,
    List<TagSummary> Tags,
    Dictionary<string, string>? Extra,
    List<ExceptionResponse>? Exceptions = null,
    bool HasSourceMaps = false,
    EventRequestResponse? Request = null,
    List<EventContextResponse>? Contexts = null,
    List<MissingSymbol>? MissingSymbols = null);

/// <summary>HTTP request the application was serving. Headers that carry credentials have their value hidden.</summary>
public record EventRequestResponse(
    string? Method,
    string? Url,
    string? QueryString,
    List<TagSummary> Headers,
    string? Body)
{
    /// <summary>Method and path, or <c>null</c> without a URL. The host rarely differs between the events of a project.</summary>
    public string? Line()
    {
        if (Url is null) return null;

        var path = Uri.TryCreate(Url, UriKind.Absolute, out var uri) && uri.Scheme.StartsWith("http") ? uri.AbsolutePath : Url;
        return $"{Method} {path}".Trim();
    }
}

/// <summary>A named group of values the SDK reports about its surroundings, such as "os" or "browser".</summary>
public record EventContextResponse(string Name, List<TagSummary> Values);

public record IssueEventDetailResponse(
    EventDetailResponse Event,
    List<BreadcrumbResponse> Breadcrumbs,
    EventNavigationResponse Navigation);

public record StackFrameResponse(
    string? Function,
    string? Filename,
    int? LineNumber,
    int? ColumnNumber,
    string? Module,
    bool InApp,
    string? ContextLine = null,
    string[]? PreContext = null,
    string[]? PostContext = null);

public record EventUserResponse(
    string? Username,
    string? Email,
    string? IpAddress,
    string? Identifier,
    Dictionary<string, string>? Extra);

public record BreadcrumbResponse(
    DateTime? Timestamp,
    string? Category,
    string? Message,
    string? Level,
    string? Type,
    Dictionary<string, object>? Data);

public record ExceptionResponse(
    string? Type,
    string? Value,
    string? Module,
    bool IsPrimary,
    bool IsSynthetic,
    List<StackFrameResponse> StackFrames);

public record EventNavigationResponse(long? PreviousEventId, long? NextEventId);
