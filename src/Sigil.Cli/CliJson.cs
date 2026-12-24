using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sigil.Application.Models;
using Sigil.Application.Models.Auth;
using Sigil.Application.Models.Events;
using Sigil.Application.Models.Issues;
using Sigil.Application.Models.Projects;
using Sigil.Application.Models.Releases;
using Sigil.Domain.Enums;

namespace Sigil.Cli;

/// <summary>A project without its ingestion key, which a token never receives.</summary>
internal sealed record ProjectItem(int Id, string Name, Platform Platform);

/// <param name="Event">The event a link names, or else a representative one. <c>null</c> when it is no longer stored.</param>
internal sealed record IssueView(IssueDetailResponse Issue, EventDetailResponse? Event);

internal sealed record EventView(EventDetailResponse Event, List<BreadcrumbResponse> Breadcrumbs);

internal sealed record ApiError(string? Error);

/// <summary>
/// Reads the answers of the server and writes the <c>--json</c> output. The server sends an enum as a number, which
/// is read as such and written as its name.
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true, WriteIndented = true)]
[JsonSerializable(typeof(Settings))]
[JsonSerializable(typeof(ApiError))]
[JsonSerializable(typeof(UserInfo))]
[JsonSerializable(typeof(StartCliLoginRequest))]
[JsonSerializable(typeof(StartCliLoginResponse))]
[JsonSerializable(typeof(CompleteCliLoginRequest))]
[JsonSerializable(typeof(CompleteCliLoginResponse))]
[JsonSerializable(typeof(RevokeCliTokenRequest))]
[JsonSerializable(typeof(List<ProjectResponse>))]
[JsonSerializable(typeof(List<ProjectItem>))]
[JsonSerializable(typeof(PagedResponse<IssueSummary>))]
[JsonSerializable(typeof(PagedResponse<EventSummary>))]
[JsonSerializable(typeof(PagedResponse<ReleaseHealthSummary>))]
[JsonSerializable(typeof(ReleaseDetailResponse))]
[JsonSerializable(typeof(IssueView))]
[JsonSerializable(typeof(EventView))]
[JsonSerializable(typeof(JsonElement))]
internal sealed partial class CliJson : JsonSerializerContext
{
    // Created on first use, since Default is not there yet while the static fields are set
    private static readonly Lazy<CliJson> Readable = new(() => new CliJson(new JsonSerializerOptions(Default!.Options)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    }));

    /// <summary>Keeps text in other scripts readable. Control characters are still escaped.</summary>
    public static CliJson Shared => Readable.Value;
}
