using System.Text.RegularExpressions;

namespace Sigil.Application.Services;

/// <summary>
/// The parts of the module and function of a frame in .NET or on the JVM. Its module is the full name of a type, and the
/// compiler puts the body of an async method into a type of its own: <c>Shop.Orders+&lt;PayAsync&gt;d__7</c> and <c>MoveNext</c>.
/// </summary>
/// <param name="Type">Type without its namespace.</param>
/// <param name="Namespace">Namespace or package, or <c>null</c> when there is none.</param>
/// <param name="Method">Method the developer wrote.</param>
public sealed partial record ModuleTypeName(string Type, string? Namespace, string? Method)
{
    public static ModuleTypeName Of(string module, string? function)
    {
        var method = function;
        var generated = Generated().Match(module);
        if (generated.Success)
        {
            module = module[..generated.Index];
            if (function == "MoveNext" && generated.Groups["method"].Value is { Length: > 0 } written) method = written;
        }

        var separator = module.LastIndexOf('.');
        return new ModuleTypeName(
            Arity().Replace(module[(separator + 1)..], ""),
            separator > 0 ? module[..separator] : null,
            method);
    }

    [GeneratedRegex(@"\+<(?<method>\w*)>.*$")]
    private static partial Regex Generated();

    [GeneratedRegex(@"`\d+(?:\[.*\])?")]
    private static partial Regex Arity();
}
