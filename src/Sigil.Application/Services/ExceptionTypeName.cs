namespace Sigil.Application.Services;

/// <summary>
/// Shortens the type of an exception for a list. The end of the name tells exceptions apart, and it is the part that a
/// narrow column cuts off: <c>Microsoft.IdentityModel.Protocols.OpenIdConnect.OpenIdConnectProtocolException</c>.
/// </summary>
public static class ExceptionTypeName
{
    /// <summary>Names that say nothing without their namespace.</summary>
    private static readonly HashSet<string> Generic = new(StringComparer.OrdinalIgnoreCase) { "Exception", "Error", "Fault", "Failure" };

    /// <summary>The type without its namespace, package or module. A name in any other form is returned as it is.</summary>
    public static string Short(string type)
    {
        if (type.Any(char.IsWhiteSpace) || type.StartsWith('*')) return type;

        // Type arguments have namespaces of their own
        var end = type.IndexOfAny(['<', '[', '(']);
        var head = end < 0 ? type : type[..end];

        var start = head.LastIndexOfAny(['.', '\\', ':', '/']) + 1;
        if (start == 0 || start == head.Length) return type;

        var name = head[start..];
        return !char.IsLetter(name[0]) && name[0] != '_' || Generic.Contains(name) ? type : type[start..];
    }
}
