namespace Sigil.Cli;

/// <summary>What the commands use of the machine they run on.</summary>
internal sealed class CliEnvironment
{
    public required TextWriter Output { get; init; }
    public required TextWriter Error { get; init; }
    public required HttpMessageHandler Http { get; init; }
    public required SettingsStore Settings { get; init; }

    /// <summary>Reads an environment variable.</summary>
    public required Func<string, string?> Variable { get; init; }

    /// <summary>Asks for a value. The second argument tells whether it is a secret, which is not shown.</summary>
    public required Func<string, bool, string?> Prompt { get; init; }

    /// <summary>Whether the input comes from a file or another program, so nobody is there to answer.</summary>
    public bool InputRedirected { get; init; }

    /// <summary>Opens a page in the browser, if this machine has one to show.</summary>
    public required Action<Uri> OpenBrowser { get; init; }

    public string MachineName { get; init; } = "";

    /// <summary>Columns of the terminal, or <c>null</c> when the output goes to a file or another program.</summary>
    public int? Width { get; init; }

    public TimeProvider Time { get; init; } = TimeProvider.System;
}

/// <summary>A failure to report to the user as it is, without a stack trace.</summary>
internal sealed class CliException(string message) : Exception(message);
