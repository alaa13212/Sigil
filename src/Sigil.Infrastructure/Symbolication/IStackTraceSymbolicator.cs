using Sigil.Domain.Ingestion;

namespace Sigil.Infrastructure.Symbolication;

/// <summary>Makes the stack frames of one kind of app readable.</summary>
internal interface IStackTraceSymbolicator
{
    /// <summary>Changes the stack traces of the event where it can.</summary>
    /// <returns>Files that would be needed for the rest.</returns>
    Task<IReadOnlyList<MissingSymbol>> SymbolicateAsync(int projectId, EventTraces traces, CancellationToken ct);
}
