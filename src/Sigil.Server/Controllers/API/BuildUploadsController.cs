using System.IO.Compression;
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
public class BuildUploadsController(IBuildUploadService uploads) : ControllerBase
{
    private const string NotLogged = "A build uploads its output, with a token whose creation is in the log.";
    private const int MaxRequestSize = 32 * 1024 * 1024;
    private const int MaxChunksPerRequest = 64;
    private const long MaxFileSize = 2L * 1024 * 1024 * 1024;

    /// <summary>Length of the column.</summary>
    private const int MaxReleaseLength = 200;

    private static readonly string[] Accepted = ["release_files", "artifact_bundles", "artifact_bundles_v2"];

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
        accept = Accepted,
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

    private static object Answer(AssembleResult result) => new
    {
        state = result.State switch { AssembleState.Done => "ok", AssembleState.MissingChunks => "not_found", _ => "error" },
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
