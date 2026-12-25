using System.Text.RegularExpressions;
using Sigil.Domain.Enums;

namespace Sigil.Infrastructure.Services;

/// <summary>Finds the file of a repository that a stack frame is about, whatever directory it was built in.</summary>
internal static partial class FrameFiles
{
    /// <summary>The path of a frame, with the package in front for languages whose frames only name the file.</summary>
    public static string? PathOf(string? filename, string? module, Platform platform)
    {
        if (string.IsNullOrWhiteSpace(filename)) return null;

        string path = Scheme().Replace(filename.Replace('\\', '/'), "");
        int query = path.IndexOfAny(['?', '#']);
        if (query > 0) path = path[..query];
        path = string.Join('/', path.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(part => part is not ("." or ".." or "~")));

        if (platform is Platform.Java && !path.Contains('/') && module?.LastIndexOf('.') is > 0 and var end)
            path = $"{module[..end].Replace('.', '/')}/{path}";
        return path.Length == 0 ? null : path;
    }

    /// <summary>
    /// The file with the longest common end. The directories have to agree too, as there are many files called index.js.
    /// </summary>
    public static string? FindIn(IEnumerable<string> files, string path)
    {
        string[] wanted = path.Split('/');
        return files
            .Select(file => (File: file, Parts: file.Split('/')))
            .Select(f => (f.File, f.Parts, Common: CommonEnd(f.Parts, wanted)))
            .Where(f => f.Common >= 2 || (f.Common == 1 && (f.Parts.Length == 1 || wanted.Length == 1)))
            .OrderByDescending(f => f.Common).ThenBy(f => f.File.Length)
            .Select(f => f.File)
            .FirstOrDefault();
    }

    private static int CommonEnd(string[] a, string[] b)
    {
        var count = 0;
        while (count < a.Length && count < b.Length && string.Equals(a[^(count + 1)], b[^(count + 1)], StringComparison.OrdinalIgnoreCase)) count++;
        return count;
    }

    /// <summary>A protocol with its host or bundle, as in <c>webpack://shop/</c>, or a drive letter.</summary>
    [GeneratedRegex("^(?:[a-z][a-z0-9+.-]*://[^/]*/|[a-z]:/)", RegexOptions.IgnoreCase)]
    private static partial Regex Scheme();
}
