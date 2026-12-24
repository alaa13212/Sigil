using System.ComponentModel;
using System.Diagnostics;

namespace Sigil.Cli;

internal static class Browser
{
    /// <summary>Opens the page in the default browser. The address is also printed, so a failure needs no message.</summary>
    public static void Open(Uri page)
    {
        if (!HasScreen()) return;

        try
        {
            using var _ = Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
        }
    }

    private static bool HasScreen()
    {
        // The browser would open on the machine at the other end
        if (IsSet("SSH_CONNECTION") || IsSet("SSH_CLIENT")) return false;

        // Without a desktop, Linux may start a browser that takes over the terminal
        return !OperatingSystem.IsLinux() || IsSet("DISPLAY") || IsSet("WAYLAND_DISPLAY");
    }

    private static bool IsSet(string variable) => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(variable));
}
