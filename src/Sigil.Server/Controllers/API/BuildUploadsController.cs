using System.Globalization;
using System.IO.Compression;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Uploads;
using Sigil.Server.Auditing;
using Sigil.Server.Controllers.Filters;

namespace Sigil.Server.Controllers.API;

/// <summary>
/// The part of the API of Sentry that <c>sentry-cli</c> and the build plugins use. Its answers have the names these tools
/// expect. The organization in an address is ignored, as Sigil has none.
/// </summary>
[ApiController]
[AllowAnonymous]
[UploadAuthorize]
[Route("api/0")]
public class BuildUploadsController(IBuildUploadService uploads, IDebugFileStore debugFiles) : ControllerBase
{
    private const string NotLogged = "A build uploads its output, with a token whose creation is in the log.";
    private const int MaxRequestSize = 32 * 1024 * 1024;
    private const int MaxChunksPerRequest = 64;
    private const long MaxArchiveSize = 256L * 1024 * 1024;
    private const long MaxFileSize = 2L * 1024 * 1024 * 1024;

    /// <summary>Length of the column.</summary>
    private const int MaxReleaseLength = 200;

    private static readonly string[] Accepted = ["release_files", "artifact_bundles", "artifact_bundles_v2"];

    private static readonly string[] AcceptedDebugFiles = ["debug_files", "pdbs", "portablepdbs", "sources", "bcsymbolmaps", "il2cpp", "proguard"];

    private const string NoSymbolicator = "This Sigil cannot use debug files, as it has no Symbolicator. Its README says how to add it.";

    private UploadProject Project => (UploadProject)HttpContext.Items[typeof(UploadProject)]!;

    // ── Who am I ──────────────────────────────────────────────────────────────

    /// <summary>What <c>sentry-cli info</c> asks.</summary>
    [HttpGet("")]
    public IActionResult Info() => Ok(new { version = "0", user = (object?)null, auth = new { scopes = new[] { "project:releases", "org:ci" } } });

    [HttpGet("organizations/{organization}")]
    public IActionResult Organization(string organization) => Ok(new { id = "1", slug = organization, name = organization });

    [HttpGet("projects/{organization}/{project}")]
    public IActionResult GetProject(string organization, string project) => Ok(new { id = Project.Id.ToString(), slug = Project.Slug, name = Project.Name });

    // ── Files ─────────────────────────────────────────────────────────────────

    [HttpGet("organizations/{organization}/chunk-upload")]
    public IActionResult UploadOptions(string organization) => Ok(new
    {
        url = $"{Request.Scheme}://{Request.Host}{Request.PathBase}/api/0/organizations/{Uri.EscapeDataString(organization)}/chunk-upload/",
        chunkSize = UploadLimits.ChunkSize,
        chunksPerRequest = MaxChunksPerRequest,
        maxFileSize = MaxFileSize,
        maxRequestSize = MaxRequestSize,
        concurrency = 4,
        hashAlgorithm = "sha1",
        compression = new[] { "gzip" },
        accept = debugFiles.IsEnabled ? [.. Accepted, .. AcceptedDebugFiles] : Accepted,
    });

    /// <summary>Takes parts of files. The name of each is the SHA-1 of its content before compression.</summary>
    [HttpPost("organizations/{organization}/chunk-upload")]
    [NotAudited(NotLogged)]
    [RequestSizeLimit(MaxRequestSize + 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestSize + 1024 * 1024)]
    public async Task<IActionResult> UploadChunks(string organization, CancellationToken ct)
    {
        if (!Request.HasFormContentType) return Problem("Send the chunks as a form with files.");

        var form = await Request.ReadFormAsync(ct);
        if (form.Files.Count > MaxChunksPerRequest) return Problem($"One request takes up to {MaxChunksPerRequest} chunks.");

        foreach (var file in form.Files)
        {
            await using var content = file.OpenReadStream();
            await using var chunk = file.Name == "file_gzip" ? new GZipStream(content, CompressionMode.Decompress) : content;
            try
            {
                if (!await uploads.SaveChunkAsync(Project.Id, file.FileName.ToLowerInvariant(), chunk, ct))
                    return Problem("The content of a chunk does not have the checksum that is its name, or it is too large.");
            }
            catch (InvalidDataException)
            {
                return Problem("A chunk is not compressed with gzip, although it says so.");
            }
        }

        return Ok(new { });
    }

    public sealed record AssembleBundleRequest(string Checksum, List<string>? Chunks, List<string>? Projects, string? Version);

    /// <summary>Puts an archive of source maps together. Is asked first to learn which chunks are missing.</summary>
    [HttpPost("organizations/{organization}/artifactbundle/assemble")]
    [NotAudited(NotLogged)]
    public async Task<IActionResult> AssembleBundle(string organization, AssembleBundleRequest request, CancellationToken ct)
    {
        if (request.Projects?.Find(p => !UploadAuthorizeAttribute.IsNamed(Project, p)) is { } other)
            return UploadAuthorizeAttribute.WrongProject(Project, other);
        if (request.Version?.Length > MaxReleaseLength) return ReleaseTooLong();

        string? release = string.IsNullOrWhiteSpace(request.Version) ? null : request.Version;
        var result = await uploads.AssembleSourceMapsAsync(Project.Id, new AssembleRequest(request.Checksum, request.Chunks ?? []), release, ct);
        return Ok(Answer(result));
    }

    public sealed record AssembleDebugFileRequest(string Name, [property: JsonPropertyName("debug_id")] string? DebugId, List<string>? Chunks);

    /// <summary>Puts debug files together, each named by the SHA-1 of its content.</summary>
    [HttpPost("projects/{organization}/{project}/files/difs/assemble")]
    [NotAudited(NotLogged)]
    public async Task<IActionResult> AssembleDebugFiles(string organization, Dictionary<string, AssembleDebugFileRequest> files, CancellationToken ct)
    {
        if (!debugFiles.IsEnabled) return Problem(NoSymbolicator);

        var answers = new Dictionary<string, object>();
        foreach (var (checksum, file) in files)
        {
            var (result, stored) = await debugFiles.AssembleAsync(Project.Id, new DebugFileUpload(file.Name, file.DebugId, new AssembleRequest(checksum, file.Chunks ?? [])), ct);
            answers[checksum] = new
            {
                state = StateOf(result),
                missingChunks = result.Missing,
                detail = result.Problem,
                dif = stored is null ? null : Describe(stored, checksum),
            };
        }

        return Ok(answers);
    }

    /// <summary>Takes ProGuard mappings, which come in a zip file and not in chunks.</summary>
    [HttpPost("projects/{organization}/{project}/files/dsyms")]
    [NotAudited(NotLogged)]
    [RequestSizeLimit(MaxArchiveSize)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxArchiveSize)]
    public async Task<IActionResult> UploadProguardMappings(string organization, CancellationToken ct)
    {
        if (!debugFiles.IsEnabled) return Problem(NoSymbolicator);
        if (!Request.HasFormContentType || (await Request.ReadFormAsync(ct)).Files is not [var file, ..]) return Problem("Send the zip archive as a form with a file.");

        await using var archive = file.OpenReadStream();
        var (stored, problem) = await debugFiles.StoreProguardArchiveAsync(Project.Id, archive, ct);
        return problem is null ? Ok(stored.Select(f => Describe(f, ""))) : Problem(problem);
    }

    /// <summary>Would tie a mapping to a release. Events name theirs by its debug ID, so there is nothing to do.</summary>
    [HttpPost("projects/{organization}/{project}/files/proguard-artifact-releases")]
    [NotAudited(NotLogged)]
    public IActionResult TieMapping(string organization) => StatusCode(StatusCodes.Status201Created, new { });

    private static object Describe(DebugFileInfo file, string checksum) => new
    {
        id = file.Id.ToString(CultureInfo.InvariantCulture),
        uuid = file.DebugId,
        debugId = file.DebugId,
        objectName = file.Name,
        cpuName = "any",
        sha1 = checksum,
        size = file.Size,
        symbolType = file.SymbolType,
        dateCreated = file.UploadedAt,
        data = new { },
    };

    private static string StateOf(AssembleResult result) => result.State switch { AssembleState.Done => "ok", AssembleState.MissingChunks => "not_found", _ => "error" };

    private static object Answer(AssembleResult result) => new
    {
        state = StateOf(result),
        missingChunks = result.Missing,
        detail = result.Problem,
    };

    // ── Releases ──────────────────────────────────────────────────────────────

    public sealed record ReleaseRequest(string? Version, List<string>? Projects);

    [HttpPost("organizations/{organization}/releases")]
    [HttpPost("projects/{organization}/{project}/releases")]
    [NotAudited(NotLogged)]
    public Task<IActionResult> CreateRelease(string organization, ReleaseRequest request) => AnnounceAsync(request.Version, request.Projects);

    /// <summary>Tools call this to finish a release or to add its commits. Sigil finds both out by itself, so only the name matters.</summary>
    [HttpPut("organizations/{organization}/releases/{version}")]
    [HttpPut("projects/{organization}/{project}/releases/{version}")]
    [NotAudited(NotLogged)]
    public Task<IActionResult> UpdateRelease(string organization, string version, ReleaseRequest? request) => AnnounceAsync(Uri.UnescapeDataString(version), request?.Projects);

    [HttpPost("organizations/{organization}/releases/{version}/deploys")]
    [NotAudited(NotLogged)]
    public IActionResult Deploy(string organization, string version) => StatusCode(StatusCodes.Status201Created, new { id = "1", environment = "production" });

    /// <summary>Repositories are linked in the settings of a project, so there is none to choose commits of.</summary>
    [HttpGet("organizations/{organization}/repos")]
    public IActionResult Repositories(string organization) => Ok(Array.Empty<object>());

    [HttpGet("organizations/{organization}/releases/{version}/previous-with-commits")]
    public IActionResult PreviousRelease(string organization, string version) => Ok(new { });

    private async Task<IActionResult> AnnounceAsync(string? version, List<string>? projects)
    {
        if (string.IsNullOrWhiteSpace(version)) return Problem("The release needs a version.");
        if (version.Length > MaxReleaseLength) return ReleaseTooLong();
        if (projects?.Find(p => !UploadAuthorizeAttribute.IsNamed(Project, p)) is { } other) return UploadAuthorizeAttribute.WrongProject(Project, other);

        await uploads.CreateReleaseAsync(Project.Id, version);
        return StatusCode(HttpMethods.IsPost(Request.Method) ? StatusCodes.Status201Created : StatusCodes.Status200OK, new
        {
            version,
            shortVersion = version,
            url = (string?)null,
            dateCreated = DateTime.UtcNow,
            dateReleased = (DateTime?)null,
            lastEvent = (DateTime?)null,
            newGroups = 0,
            projects = new[] { new { slug = Project.Slug, name = Project.Name } },
        });
    }

    private BadRequestObjectResult ReleaseTooLong() => Problem($"The name of a release has up to {MaxReleaseLength} characters.");

    private new static BadRequestObjectResult Problem(string detail) => new(new { detail });
}
