using System.Text.RegularExpressions;

namespace Sigil.Application.Services.Scrubbing;

/// <summary>Finds the numbers of payment cards. Checks the issuer and the check digit, so that other long numbers stay.</summary>
internal static partial class CardNumbers
{
    public static string Replace(string text, string replacement) =>
        Candidate().Replace(text, match => IsCardNumber(match.ValueSpan) ? replacement : match.Value);

    public static bool IsCardNumber(ReadOnlySpan<char> text)
    {
        Span<char> digits = stackalloc char[19];
        var count = 0;
        foreach (char c in text)
        {
            if (c is ' ' or '-') continue;
            if (!char.IsAsciiDigit(c) || count == digits.Length) return false;
            digits[count++] = c;
        }

        return count >= 14 && HasIssuer(digits[..count]) && HasCheckDigit(digits[..count]);
    }

    private static bool HasIssuer(ReadOnlySpan<char> digits)
    {
        int prefix = int.Parse(digits[..4]);
        return digits.Length switch
        {
            14 => prefix is (>= 3000 and <= 3059) or (>= 3600 and <= 3699) or (>= 3800 and <= 3999), // Diners Club
            15 => prefix / 100 is 34 or 37, // American Express
            16 => prefix is (>= 4000 and <= 4999) // Visa
                or (>= 5100 and <= 5599) or (>= 2221 and <= 2720) // Mastercard
                or 6011 or (>= 6440 and <= 6599) // Discover
                or (>= 3528 and <= 3589), // JCB
            19 => prefix is >= 4000 and <= 4999,
            _ => false,
        };
    }

    private static bool HasCheckDigit(ReadOnlySpan<char> digits)
    {
        var sum = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            int digit = digits[^(i + 1)] - '0';
            if (i % 2 == 1) digit = digit > 4 ? digit * 2 - 9 : digit * 2;
            sum += digit;
        }

        return sum % 10 == 0;
    }

    [GeneratedRegex(@"(?<![\w.\-])\d(?:[ \-]?\d){13,18}(?![\w\-]|\.\d)", RegexOptions.CultureInvariant)]
    private static partial Regex Candidate();
}
