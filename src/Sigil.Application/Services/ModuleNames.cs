namespace Sigil.Application.Services;

/// <summary>Compares the namespaces, packages and modules that stack frames name.</summary>
internal static class ModuleNames
{
    /// <summary>Whether <paramref name="module"/> is <paramref name="library"/> itself or something below it.</summary>
    public static bool Covers(string library, string module) =>
        module.StartsWith(library, StringComparison.Ordinal)
        && (module.Length == library.Length || !char.IsLetterOrDigit(module[library.Length]) && module[library.Length] is not ('_' or '-'));
}
