using Sigil.Application.Models.SourceCode;

namespace Sigil.Application.Interfaces;

/// <summary>
/// Finds the commits that likely caused an issue: those between the release it came with and the one before that touched
/// a file of the stack trace.
/// </summary>
public interface ISuspectCommitService
{
    /// <summary>Never fails because of the source code host. It then finds nothing.</summary>
    Task<SuspectCommitsResponse> FindAsync(int issueId);
}
