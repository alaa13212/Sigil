using System.Text.Json;

namespace Sigil.Cli;

/// <summary>The server <c>sigil login</c> connected to.</summary>
/// <param name="FromBrowser">Whether the token was made for this login, so that nothing else uses it.</param>
internal sealed record Settings(string Url, string Token, bool FromBrowser = false);

/// <summary>Keeps the settings in a file only its owner can read.</summary>
internal sealed class SettingsStore(string path)
{
    public string Path => path;

    public static string DefaultPath() => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "sigil", "config.json");

    public Settings? Load()
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(path), CliJson.Shared.Settings);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new CliException($"Cannot read {path}: {ex.Message}\nRun 'sigil logout' and then 'sigil login' to replace it.");
        }
    }

    public void Save(Settings settings)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);

            // The profile folder of Windows is already private to the user
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

            // Replacing the file gives it these permissions even when it was there before
            var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
            using (var stream = new FileStream(temporary, options))
                JsonSerializer.Serialize(stream, settings, CliJson.Shared.Settings);
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CliException($"Cannot write {path}: {ex.Message}");
        }
    }

    /// <returns>Whether there was something to delete.</returns>
    public bool Delete()
    {
        if (!File.Exists(path)) return false;

        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CliException($"Cannot delete {path}: {ex.Message}");
        }
    }
}
