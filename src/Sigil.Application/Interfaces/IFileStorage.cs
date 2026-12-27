namespace Sigil.Application.Interfaces;

/// <summary>Keeps files outside of the database, on the local disk or in an S3-compatible service.</summary>
public interface IFileStorage
{
    /// <summary>Stores a file, and replaces the one with the same key.</summary>
    /// <param name="key">Path of the file, with <c>/</c> between its parts. Made by Sigil, never from text a client sent.</param>
    /// <param name="content">A stream that can seek.</param>
    Task SaveAsync(string key, Stream content, CancellationToken ct = default);

    /// <summary>Opens a file for reading, or returns <c>null</c> when there is none.</summary>
    Task<Stream?> OpenAsync(string key, CancellationToken ct = default);

    /// <summary>Deletes a file. Does nothing when there is none.</summary>
    Task DeleteAsync(string key, CancellationToken ct = default);
}
