namespace Sigil.Application.Services;

/// <summary>
/// The parts of a readable .NET signature such as
/// <c>async Task&lt;bool&gt; Orders.PayAsync(Order order, CancellationToken token)+(x) =&gt; { }</c>, which the SDK sends in
/// place of a method name. Written out it fills several lines, while type and method are what a reader looks for.
/// </summary>
/// <param name="Method">Type and method, such as <c>Orders.PayAsync</c>.</param>
/// <param name="Parameters">Parameter list with its parentheses.</param>
/// <param name="Nested">Name of a local function, or "lambda", when the frame is inside of one.</param>
public sealed record MethodSignature(string Method, string Parameters, string? Nested)
{
    private const string Constructor = "new";

    public string ShortName => Nested is null ? Method : $"{Method} › {Nested}";

    /// <summary>The signature in <paramref name="function"/>, or <c>null</c> when it is written in any other way.</summary>
    public static MethodSignature? Parse(string? function)
    {
        if (string.IsNullOrEmpty(function)) return null;

        var nameStart = 0;
        for (var i = 0; i < function.Length; i++)
        {
            switch (function[i])
            {
                case '<' or '[':
                    if ((i = EndOfGroup(function, i)) < 0) return null;
                    break;
                case ' ':
                    // The space of a constructor, "new Order(…)", belongs to the name
                    if (function[nameStart..i] != Constructor) nameStart = i + 1;
                    break;
                case '(' when i == nameStart:
                    // A tuple as the return type
                    if ((i = EndOfGroup(function, i)) < 0) return null;
                    break;
                case '(':
                    return Create(function, nameStart, i);
            }
        }

        return null;
    }

    /// <summary>The short name of a signature, or <paramref name="text"/> itself when it is none.</summary>
    public static string Shorten(string text) => Parse(text)?.ShortName ?? text;

    private static MethodSignature? Create(string function, int nameStart, int parametersStart)
    {
        var method = function[nameStart..parametersStart];
        var isQualified = method.Contains('.') && !method.StartsWith('.') && !method.EndsWith('.');
        if (!isQualified && !method.StartsWith($"{Constructor} ", StringComparison.Ordinal)) return null;

        var end = EndOfGroup(function, parametersStart);
        if (end < 0) return null;

        var rest = function[(end + 1)..];
        if (rest.Length > 0 && rest[0] != '+') return null;

        return new MethodSignature(method, function[parametersStart..(end + 1)], rest.Length > 0 ? NestedName(rest[1..]) : null);
    }

    private static string? NestedName(string nested)
    {
        // The body of an iterator or async method, which is the method itself
        if (nested.StartsWith("MoveNext(", StringComparison.Ordinal)) return null;
        if (nested.Contains("=>", StringComparison.Ordinal)) return "lambda";

        var end = nested.IndexOf('(');
        var name = (end < 0 ? nested : nested[..end]).Trim();
        name = name[(name.LastIndexOf(' ') + 1)..];
        return name.Length > 0 ? name : "lambda";
    }

    /// <summary>Position of the bracket that closes the one at <paramref name="start"/>, or -1 when it stays open.</summary>
    private static int EndOfGroup(string text, int start)
    {
        var depth = 0;
        for (var i = start; i < text.Length; i++)
        {
            if (text[i] is '(' or '<' or '[') depth++;
            else if (text[i] is ')' or '>' or ']' && --depth == 0) return i;
        }

        return -1;
    }
}
