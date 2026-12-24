using System.Text.RegularExpressions;

namespace Sigil.Application.Services;

/// <summary>
/// Recognizes the frames of logging libraries. An event that was logged starts its trace inside of one, which says
/// how it was reported but not where it comes from.
/// </summary>
public static partial class LoggingFrames
{
    /// <summary>What <see cref="Domain.Ingestion.ParsedEvent.Culprit"/> puts between the module and the function.</summary>
    private const string CulpritSeparator = " in ";

    /// <summary>Namespaces, packages and modules, each of which also covers what is below it.</summary>
    private static readonly string[] Modules =
    [
        // .NET
        "Microsoft.Extensions.Logging", "Microsoft.EntityFrameworkCore.Diagnostics", "Serilog", "NLog", "log4net", "Sentry",
        // Java and Kotlin
        "java.util.logging", "org.slf4j", "ch.qos.logback", "org.apache.logging", "org.apache.log4j", "org.apache.commons.logging",
        "org.jboss.logging", "io.sentry", "timber.log", "android.util.Log",
        // Python
        "logging", "loguru", "structlog", "sentry_sdk",
        // PHP
        "Monolog", @"Illuminate\Log", @"Psr\Log",
        // Go
        "log", "go.uber.org/zap", "github.com/sirupsen/logrus", "github.com/rs/zerolog", "github.com/getsentry/sentry-go",
        // JavaScript
        "winston", "pino", "bunyan", "log4js", "loglevel", "@sentry",
    ];

    private static readonly string[] JavaScriptPackages = ["winston", "pino", "bunyan", "log4js", "loglevel", "@sentry"];

    public static bool IsLogging(string? module, string? filename = null, string? function = null)
    {
        if (!string.IsNullOrEmpty(module))
        {
            if (Modules.Any(library => Covers(library, module))) return true;
        }
        else if (!string.IsNullOrEmpty(function) && DotNetLoggingFunction().IsMatch(function))
        {
            return true;
        }

        if (string.IsNullOrEmpty(filename)) return false;

        var path = filename.Replace('\\', '/');
        return JavaScriptPackages.Any(package => path.Contains($"node_modules/{package}/", StringComparison.Ordinal));
    }

    /// <summary>The culprit to show for one that was stored, or <c>null</c> when it only names a logging library.</summary>
    public static string? DisplayCulprit(string? culprit)
    {
        if (string.IsNullOrEmpty(culprit)) return null;

        var separator = culprit.IndexOf(CulpritSeparator, StringComparison.Ordinal);
        if (separator < 0) return culprit;

        // Without a module, the function stands on its own
        if (separator == 0)
            return culprit[CulpritSeparator.Length..] is { Length: > 0 } function && !IsLogging(null, null, function) ? function : null;

        return IsLogging(culprit[..separator]) ? null : AssemblyIdentity().Replace(culprit, "");
    }

    /// <summary>
    /// The .NET SDK can send a readable signature such as <c>void Logger.Log&lt;TState&gt;(LogLevel logLevel, …)</c> with
    /// neither module nor file. An application may have a <c>Logger</c> of its own, so only signatures of
    /// Microsoft.Extensions.Logging and Entity Framework Core count.
    /// </summary>
    [GeneratedRegex(@"^[^(]*?(?:^|\s)(?:Logger\.Log<TState>\(LogLevel |LoggerExtensions\.Log\w*\(ILogger |LoggerMessage\.|(?:Relational|Core)\w*Logger(?:Extensions)?\.|EventDefinition<[^>]*>\.Log<|<>c__DisplayClass\w+(?:<[^>]*>)?\.<Define\w*>g__Log\|)")]
    private static partial Regex DotNetLoggingFunction();

    /// <summary>Name, version, culture and key of the .NET assembly behind a type.</summary>
    [GeneratedRegex(@"(?:, [^,]+)?, Version=[^,]+, Culture=[^,]+, PublicKeyToken=\w+")]
    private static partial Regex AssemblyIdentity();

    private static bool Covers(string library, string module) =>
        module.StartsWith(library, StringComparison.Ordinal)
        && (module.Length == library.Length || !char.IsLetterOrDigit(module[library.Length]) && module[library.Length] is not ('_' or '-'));
}
