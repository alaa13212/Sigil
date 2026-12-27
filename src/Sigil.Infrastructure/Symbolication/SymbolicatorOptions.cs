namespace Sigil.Infrastructure.Symbolication;

/// <summary>Where to find Symbolicator, a separate service that reads debug files. Read from the section <c>Symbolicator</c>.</summary>
internal class SymbolicatorOptions
{
    public const string Section = "Symbolicator";

    /// <summary>Address of the service. Without it, native stack traces stay as the SDK sent them.</summary>
    public string? Url { get; set; }

    /// <summary>Address at which the service finds Sigil, to fetch the debug files.</summary>
    public string SigilUrl { get; set; } = "http://sigil:8080";

    /// <summary>Asks the public symbol server of Microsoft for the libraries of Windows, which tells it their names and versions.</summary>
    public bool UseMicrosoftSymbols { get; set; }

    /// <summary>How long one event may take, before it is stored as it is.</summary>
    public int TimeoutSeconds { get; set; } = 60;

    /// <summary>Room for the debug files of one project. The oldest are deleted when it is used up.</summary>
    public int MaxDebugFilesMegabytes { get; set; } = 20 * 1024;

    public bool IsEnabled => !string.IsNullOrWhiteSpace(Url);
}
