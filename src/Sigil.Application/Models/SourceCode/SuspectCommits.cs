namespace Sigil.Application.Models.SourceCode;

/// <summary>Commits that may have caused an issue, the likeliest first.</summary>
/// <param name="FromRelease">Last release without the issue, or <c>null</c> if the releases cannot be compared.</param>
/// <param name="ToRelease">Release the issue came with.</param>
public record SuspectCommitsResponse(string? FromRelease, string? ToRelease, List<SuspectCommit> Commits)
{
    public static readonly SuspectCommitsResponse None = new(null, null, []);
}

/// <param name="File">The changed file that is in the stack trace.</param>
/// <param name="Function">What the stack trace names in that file.</param>
public record SuspectCommit(string Sha, string? Message, string? AuthorName, DateTime? CommittedAt, string? Url, string File, string? Function);

/// <summary>What changed between two versions of a repository.</summary>
public record RepositoryChanges(IReadOnlyList<string> Files, IReadOnlySet<string> CommitShas);
