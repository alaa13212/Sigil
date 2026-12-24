using System.Text;

namespace Sigil.Cli;

internal static class ConsolePrompt
{
    /// <summary>Asks on the terminal, or reads the next line of a redirected input.</summary>
    public static string? Read(string label, bool secret)
    {
        if (Console.IsInputRedirected) return Console.In.ReadLine();

        // On the error stream, so it shows even when the output is redirected
        Console.Error.Write($"{label}: ");
        if (!secret) return Console.ReadLine();

        var value = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) break;

            if (key.Key == ConsoleKey.Backspace)
            {
                if (value.Length > 0) value.Length--;
            }
            else if (!char.IsControl(key.KeyChar))
            {
                value.Append(key.KeyChar);
            }
        }

        Console.Error.WriteLine();
        return value.ToString();
    }
}
