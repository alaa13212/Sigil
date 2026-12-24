using System.Text;

namespace Sigil.Cli;

/// <summary>
/// Writes text for a person. What an event says comes from whoever caused it, so everything written passes through
/// <see cref="Clean"/>, and nothing in it can control the terminal.
/// </summary>
internal sealed class Screen(TextWriter output, int? width, DateTime now)
{
    private const string Gap = "  ";

    public void Line(string text = "") => output.WriteLine(Clean(text));

    /// <summary>Writes a heading and a line per item, or nothing without items.</summary>
    public void Section(string heading, IEnumerable<string> lines)
    {
        var any = false;
        foreach (var line in lines)
        {
            if (!any)
            {
                Line();
                Line(heading);
                any = true;
            }

            Line("  " + line.ReplaceLineEndings("\n  "));
        }
    }

    /// <summary>Writes aligned names and values, without those that have no value.</summary>
    public void Fields(params (string Name, string? Value)[] fields)
    {
        var known = fields.Where(f => !string.IsNullOrWhiteSpace(f.Value)).ToList();
        if (known.Count == 0) return;

        var nameWidth = known.Max(f => f.Name.Length) + 1;
        foreach (var (name, value) in known)
            Line($"{(name + ":").PadRight(nameWidth)} {OneLine(value!)}");
    }

    /// <summary>Writes a table. The last column takes the rest of the line, so the longest text belongs there.</summary>
    public void Table(string[] header, IEnumerable<string?[]> rows)
    {
        var lines = rows.Select(row => row.Select(cell => OneLine(cell ?? "")).ToArray()).Prepend(header).ToList();
        var widths = Enumerable.Range(0, header.Length - 1).Select(column => lines.Max(line => line[column].Length)).ToArray();
        var lastWidth = width - widths.Sum(w => w + Gap.Length) - 1;

        foreach (var line in lines)
        {
            var text = new StringBuilder();
            for (var column = 0; column < widths.Length; column++)
                text.Append(line[column].PadRight(widths[column])).Append(Gap);
            text.Append(lastWidth is { } max ? Shorten(line[^1], Math.Max(max, 20)) : line[^1]);
            Line(text.ToString().TrimEnd());
        }
    }

    public string Ago(DateTime time)
    {
        var age = now - Utc(time);
        return age switch
        {
            { TotalMinutes: < 1 } => "just now",
            { TotalHours: < 1 } => $"{(int)age.TotalMinutes}m ago",
            { TotalDays: < 1 } => $"{(int)age.TotalHours}h ago",
            _ => $"{(int)age.TotalDays}d ago",
        };
    }

    public string Moment(DateTime time) => $"{Utc(time):yyyy-MM-dd HH:mm:ss} UTC ({Ago(time)})";

    public static string OneLine(string text) =>
        string.Join(' ', Clean(text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Removes the control characters except line breaks and tabs, and those that reorder the text around them.</summary>
    public static string Clean(string text)
    {
        if (!text.Any(IsUnsafe)) return text;

        return string.Concat(text.Where(c => !IsUnsafe(c)));
    }

    private static bool IsUnsafe(char c) =>
        (char.IsControl(c) && c is not ('\n' or '\t')) || c is (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069');

    private static string Shorten(string text, int max)
    {
        if (text.Length <= max) return text;

        // Half of a surrogate pair is no character
        var end = char.IsHighSurrogate(text[max - 2]) ? max - 2 : max - 1;
        return text[..end] + "…";
    }

    private static DateTime Utc(DateTime time) =>
        time.Kind == DateTimeKind.Local ? time.ToUniversalTime() : DateTime.SpecifyKind(time, DateTimeKind.Utc);
}
