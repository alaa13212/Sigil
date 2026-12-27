using System.Text.RegularExpressions;
using Sigil.Application.Models.Scrubbing;

namespace Sigil.Application.Services.Scrubbing;

/// <summary>Tells from the name of a field whether its value is a secret. Case, dashes and the like do not matter.</summary>
internal sealed class SensitiveNames
{
    private static readonly string[] Containing =
    [
        "password", "passwd", "passphrase", "passcode", "secret", "apikey", "accesskey", "accountkey", "privatekey", "encryptionkey",
        "credential", "authorization", "creditcard", "cardnumber",
    ];

    private static readonly string[] Ending = ["token", "pwd", "cookie", "cookies", "csrf", "xsrf", "sessionid", "sessid", "jwt"];
    private static readonly HashSet<string> Exact = ["auth", "bearer", "cvv", "cvv2", "cvc", "ssn"];

    private readonly bool _useDefaults;
    private readonly HashSet<string> _fields = [];
    private readonly HashSet<string> _keep;
    private readonly List<Regex> _wildcards = [];

    public SensitiveNames(ScrubbingSettings settings)
    {
        _useDefaults = settings.UseDefaults;
        _keep = settings.KeepFields.Select(Normalize).ToHashSet();
        foreach (string field in settings.Fields)
        {
            if (field.Contains('*'))
                _wildcards.Add(new Regex($"^{string.Join(".*", field.Split('*').Select(Normalize).Select(Regex.Escape))}$", RegexOptions.NonBacktracking | RegexOptions.CultureInvariant));
            else
                _fields.Add(Normalize(field));
        }
    }

    public bool IsEmpty => !_useDefaults && _fields.Count == 0 && _wildcards.Count == 0;

    public bool IsKept(string name) => _keep.Count > 0 && _keep.Contains(Normalize(name));

    public bool IsSecret(string name)
    {
        string normalized = Normalize(name);
        if (normalized.Length == 0 || _keep.Contains(normalized)) return false;
        if (_fields.Contains(normalized) || _wildcards.Any(w => w.IsMatch(normalized))) return true;

        return _useDefaults && (Exact.Contains(normalized)
            || Containing.Any(part => normalized.Contains(part, StringComparison.Ordinal))
            || Ending.Any(end => normalized.EndsWith(end, StringComparison.Ordinal)));
    }

    /// <summary>Makes <c>X-Api-Key</c>, <c>x_api_key</c> and <c>xApiKey</c> the same.</summary>
    private static string Normalize(string name) =>
        string.Create(name.Count(char.IsLetterOrDigit), name, static (span, source) =>
        {
            var index = 0;
            foreach (char c in source)
                if (char.IsLetterOrDigit(c)) span[index++] = char.ToLowerInvariant(c);
        });
}
