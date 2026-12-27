using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.SourceCode;
using Sigil.Application.Models.SourceMaps;
using Sigil.Domain.Extensions;
using Sigil.Infrastructure.Persistence;

namespace Sigil.Infrastructure.Services;

internal class SourceMapResolver(
    IServiceProvider serviceProvider,
    IMemoryCache cache) : ISourceMapResolver
{
    /// <summary>Lines shown before and after the line of a frame.</summary>
    private const int ContextLines = 5;

    private static readonly TimeSpan MapLifetime = TimeSpan.FromMinutes(30);

    /// <summary>Looking through the paths of a release takes long, and a page asks for every frame.</summary>
    private static readonly TimeSpan MissLifetime = TimeSpan.FromSeconds(30);

    public async Task<ResolvedFrame?> ResolveAsync(int releaseId, string filename, int line, int column)
    {
        string path = NormalizePath(filename);
        var parser = await GetAsync($"smap:{releaseId}:{path}", dbContext => FindByPathAsync(dbContext, releaseId, path), keepMiss: true);
        return parser is null ? null : Resolve(parser, line, column);
    }

    /// <summary>Finds the map of the build an event comes from. A new map is found at once, so events can be processed again right after an upload.</summary>
    public Task<SourceMapParser?> FindByDebugIdAsync(int projectId, Guid debugId) =>
        GetAsync($"smap-id:{projectId}:{debugId}", dbContext => dbContext.SourceMaps
            .Where(s => s.ProjectId == projectId && s.DebugId == debugId).OrderByDescending(s => s.UploadedAt).Select(s => s.CompressedMapData).FirstOrDefaultAsync(), keepMiss: false);

    /// <param name="line">Line in the minified file, from 1.</param>
    /// <param name="column">Column in the minified file, from 0.</param>
    public static ResolvedFrame? Resolve(SourceMapParser parser, int line, int column)
    {
        if (parser.GetOriginalPosition(line - 1, column) is not ({ } filename, var originalLine, var originalColumn, var function)) return null;

        int first = Math.Max(0, originalLine - ContextLines);
        var lines = parser.GetSourceLines(filename)?.Skip(first).Take(originalLine - first + ContextLines + 1)
            .Select((text, i) => new SourceLine(first + i + 1, text.TrimEnd('\r').Truncate(MaxLineLength))).ToList();
        return new ResolvedFrame(filename, originalLine + 1, originalColumn, function, lines);
    }

    private async Task<SourceMapParser?> GetAsync(string cacheKey, Func<SigilDbContext, Task<byte[]?>> load, bool keepMiss)
    {
        if (cache.TryGetValue(cacheKey, out SourceMapParser? parser)) return parser;

        // Use a scope to access scoped DbContext from the singleton resolver
        using var scope = serviceProvider.CreateScope();
        byte[]? data = await load(scope.ServiceProvider.GetRequiredService<SigilDbContext>());
        parser = data is null ? null : SourceMapParser.Parse(scope.ServiceProvider.GetRequiredService<ICompressionService>().DecompressToString(data));

        var options = new MemoryCacheEntryOptions().SetSize(1);
        if (parser is null && data is null && !keepMiss) return null;

        cache.Set(cacheKey, parser, parser is null ? options.SetAbsoluteExpiration(MissLifetime) : options.SetSlidingExpiration(MapLifetime));
        return parser;
    }

    private static async Task<byte[]?> FindByPathAsync(SigilDbContext dbContext, int releaseId, string path)
    {
        var maps = await dbContext.SourceMaps
            .Where(s => s.ReleaseId == releaseId)
            .OrderByDescending(s => s.UploadedAt)
            .Select(s => new { s.Id, s.MinifiedFilePath })
            .ToListAsync();

        return maps.FirstOrDefault(m => NormalizePath(m.MinifiedFilePath) == path) is { } match
            ? await dbContext.SourceMaps.Where(s => s.Id == match.Id).Select(s => s.CompressedMapData).FirstOrDefaultAsync()
            : null;
    }

    /// <summary>A minified file can be one line of a megabyte.</summary>
    private const int MaxLineLength = 500;

    private static string NormalizePath(string path)
    {
        // Strip protocol+host: https://example.com/static/js/main.js → /static/js/main.js
        if (Uri.TryCreate(path, UriKind.Absolute, out var uri))
            path = uri.PathAndQuery;

        // Normalize ~/ prefix
        if (path.StartsWith("~/"))
            path = path[1..];

        return path.TrimStart('/').ToLowerInvariant();
    }
}
