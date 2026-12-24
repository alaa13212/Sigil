using System.Text;

namespace Sigil.Cli;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        // Messages of events hold any script, which the default code page of Windows cannot show
        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        // A redirect is reported instead of followed, since the token would be dropped on the way
        using var handler = new SocketsHttpHandler { AllowAutoRedirect = false };
        var app = new CliApp(new CliEnvironment
        {
            Output = Console.Out,
            Error = Console.Error,
            Http = handler,
            Settings = new SettingsStore(SettingsStore.DefaultPath()),
            Variable = Environment.GetEnvironmentVariable,
            Prompt = ConsolePrompt.Read,
            InputRedirected = Console.IsInputRedirected,
            OpenBrowser = Browser.Open,
            MachineName = Environment.MachineName,
            Width = Console.IsOutputRedirected ? null : TerminalWidth(),
        });
        return await app.RunAsync(args);
    }

    private static int? TerminalWidth()
    {
        try
        {
            return Console.WindowWidth > 0 ? Console.WindowWidth : null;
        }
        catch (IOException)
        {
            return null;
        }
    }
}
