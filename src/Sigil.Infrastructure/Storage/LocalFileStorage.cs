using Microsoft.Extensions.Options;
using Sigil.Application.Interfaces;

namespace Sigil.Infrastructure.Storage;

internal class LocalFileStorage(IOptions<FileStorageOptions> options) : IFileStorage
{
    private readonly string _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.Value.Path, AppContext.BaseDirectory));

    public async Task SaveAsync(string key, Stream content, CancellationToken ct = default)
    {
        string path = GetPath(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // Written beside it first, so that nobody reads half a file
        string temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await content.CopyToAsync(file, ct);
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    public Task<Stream?> OpenAsync(string key, CancellationToken ct = default)
    {
        try
        {
            return Task.FromResult<Stream?>(new FileStream(GetPath(key), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920, useAsync: true));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return Task.FromResult<Stream?>(null);
        }
    }

    public Task DeleteAsync(string key, CancellationToken ct = default)
    {
        try
        {
            File.Delete(GetPath(key));
        }
        catch (DirectoryNotFoundException)
        {
            // Nothing to delete
        }

        return Task.CompletedTask;
    }

    private string GetPath(string key)
    {
        string path = Path.GetFullPath(key, _root);
        return path.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? path
            : throw new ArgumentException("The key leads out of the storage directory.", nameof(key));
    }
}
