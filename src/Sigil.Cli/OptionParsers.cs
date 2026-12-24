using System.CommandLine;
using System.CommandLine.Parsing;
using System.Globalization;

namespace Sigil.Cli;

/// <summary>Options whose values are written differently on a command line than in code.</summary>
internal static class OptionParsers
{
    /// <summary>An option that accepts one of the words of <paramref name="choices"/>, in any case.</summary>
    /// <returns>An option whose value is the one the server knows the word by.</returns>
    public static Option<string?> Choice(string name, string description, params (string Word, string Value)[] choices)
    {
        var words = string.Join(", ", choices.Select(c => c.Word));
        var option = new Option<string?>(name)
        {
            Description = $"{description}: {words}",
            HelpName = name.TrimStart('-'),
            CustomParser = result =>
            {
                var word = result.Tokens[0].Value;
                foreach (var choice in choices)
                    if (string.Equals(choice.Word, word, StringComparison.OrdinalIgnoreCase)) return choice.Value;

                result.AddError($"'{word}' is not a value of {name}. Use one of: {words}.");
                return null;
            },
        };
        option.CompletionSources.Add(choices.Select(c => c.Word).ToArray());
        return option;
    }

    /// <summary>An option that accepts an age such as <c>24h</c>, or a date with or without a time.</summary>
    /// <param name="endOfDay">Whether a date without a time means its last moment instead of its first.</param>
    public static Option<DateTimeOffset?> Moment(string name, string description, TimeProvider time, bool endOfDay) => new(name)
    {
        Description = $"{description}: an age such as 30m, 24h, 7d or 2w, or a date in UTC such as 2026-01-31 or 2026-01-31T08:00",
        HelpName = "when",
        CustomParser = result =>
        {
            var text = result.Tokens[0].Value;
            if (ParseMoment(text, time.GetUtcNow(), endOfDay) is { } moment) return moment;

            result.AddError($"'{text}' is not a time for {name}. Use an age such as 24h or 7d, or a date such as 2026-01-31.");
            return null;
        },
    };

    public static Option<int> Range(string name, string description, int defaultValue, int min, int max)
    {
        var option = new Option<int>(name) { Description = description, HelpName = "n", DefaultValueFactory = _ => defaultValue };
        option.Validators.Add(result =>
        {
            // A value that is no number has an error of its own
            if (result.Tokens.Count == 1 && int.TryParse(result.Tokens[0].Value, out var value) && (value < min || value > max))
                result.AddError(max == int.MaxValue ? $"{name} must be at least {min}." : $"{name} must be from {min} to {max}.");
        });
        return option;
    }

    internal static DateTimeOffset? ParseMoment(string text, DateTimeOffset now, bool endOfDay)
    {
        if (text.Length > 1 && int.TryParse(text.AsSpan(0, text.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var amount))
        {
            double? days = char.ToLowerInvariant(text[^1]) switch
            {
                'm' => amount / 1440d,
                'h' => amount / 24d,
                'd' => amount,
                'w' => amount * 7d,
                _ => null,
            };
            if (days is { } age) return age <= (now - DateTimeOffset.UnixEpoch).TotalDays ? now.AddDays(-age) : null;
        }

        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return new DateTimeOffset(date.ToDateTime(endOfDay ? TimeOnly.MaxValue : TimeOnly.MinValue), TimeSpan.Zero);

        string[] formats = ["yyyy-MM-ddTHH:mmK", "yyyy-MM-ddTHH:mm:ssK", "yyyy-MM-ddTHH:mm:ss.FFFFFFFK", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss"];
        return DateTimeOffset.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var moment)
            ? moment
            : null;
    }
}
