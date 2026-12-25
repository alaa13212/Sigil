using Sigil.Application.Models.SourceCode;
using Sigil.Domain.Entities;

namespace Sigil.Application.Interfaces;

public interface ISourceCodeClient
{
    ProviderType ProviderType { get; }

    Task<SourceContextLines?> GetSourceContextAsync(
        ResolvedRepository repo,
        string filePath,
        int lineNumber,
        string? commitSha,
        int contextLines = 5);

    Task<CommitInfo?> GetCommitAsync(ResolvedRepository repo, string commitSha);

    /// <summary>What <paramref name="to"/> has and <paramref name="from"/> does not. Both are commits or tags.</summary>
    /// <returns><c>null</c> if the host cannot compare them.</returns>
    Task<RepositoryChanges?> GetChangesAsync(ResolvedRepository repo, string from, string to);

    /// <summary>The latest commits up to <paramref name="to"/> that changed a file, newest first.</summary>
    Task<List<CommitInfo>> GetCommitsOfFileAsync(ResolvedRepository repo, string to, string path);
}

public record SourceContextLines(List<SourceLine> Lines, string ResolvedPath);
