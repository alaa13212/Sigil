namespace Sigil.Domain.Ingestion;

/// <summary>A file of the app whose stack frames stay unreadable, as nobody uploaded what makes them readable.</summary>
/// <param name="File">Name of the file, such as <c>app.js</c> or <c>libgame.so</c>.</param>
/// <param name="DebugId">Id the uploaded file has to have.</param>
/// <param name="Kind">What has to be uploaded.</param>
public record MissingSymbol(string File, string DebugId, SymbolKind Kind);

/// <summary>What makes the stack frames of a file readable. The numbers are stored.</summary>
public enum SymbolKind
{
    SourceMap = 0,
    ProguardMapping = 1,
    DebugFile = 2,

    /// <summary>No file: the service that reads them did not answer.</summary>
    Service = 3,
}
