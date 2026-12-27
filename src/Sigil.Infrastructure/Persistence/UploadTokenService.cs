using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Uploads;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Persistence;

internal partial class UploadTokenService(SigilDbContext dbContext, IDateTime dateTime) : IUploadTokenService, IUploadAuthenticator
{
    /// <summary>Tells the token apart from an API token, for people and for secret scanners.</summary>
    private const string TokenPrefix = "sigilup_";

    /// <summary>A build asks many times in a row, which needs no write each time.</summary>
    private static readonly TimeSpan LastUsedPrecision = TimeSpan.FromMinutes(1);

    public Task<List<UploadTokenSummary>> ListAsync(int projectId) =>
        dbContext.UploadTokens
            .Where(t => t.ProjectId == projectId)
            .OrderByDescending(t => t.CreatedAt)
            .Select(t => new UploadTokenSummary(t.Id, t.Name, t.CreatedAt, t.LastUsedAt))
            .ToListAsync();

    public async Task<UploadTokenCreated> CreateAsync(int projectId, string name)
    {
        string token = TokenPrefix + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var entity = new UploadToken { ProjectId = projectId, Name = name.Trim(), TokenHash = Hash(token), CreatedAt = dateTime.UtcNow };
        dbContext.UploadTokens.Add(entity);
        await dbContext.SaveChangesAsync();
        return new UploadTokenCreated(entity.Id, entity.Name, token);
    }

    public async Task<bool> DeleteAsync(int projectId, int tokenId) =>
        await dbContext.UploadTokens.Where(t => t.Id == tokenId && t.ProjectId == projectId).ExecuteDeleteAsync() > 0;

    public async Task<UploadProject?> AuthenticateAsync(string token)
    {
        if (!token.StartsWith(TokenPrefix, StringComparison.Ordinal)) return null;

        string hash = Hash(token);
        var found = await dbContext.UploadTokens.Where(t => t.TokenHash == hash).Select(t => new { t.Id, t.LastUsedAt, t.ProjectId, t.Project!.Name }).FirstOrDefaultAsync();
        if (found is null) return null;

        var now = dateTime.UtcNow;
        if (found.LastUsedAt is null || now - found.LastUsedAt > LastUsedPrecision)
            await dbContext.UploadTokens.Where(t => t.Id == found.Id).ExecuteUpdateAsync(s => s.SetProperty(t => t.LastUsedAt, now));
        return new UploadProject(found.ProjectId, found.Name, Slug(found.Name));
    }

    private static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string Slug(string name) => NotInSlug().Replace(name.ToLowerInvariant(), "-").Trim('-');

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NotInSlug();
}
