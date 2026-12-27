using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.SourceCode;
using Sigil.Domain.Entities;
using Sigil.Infrastructure.Persistence;

namespace Sigil.Infrastructure.Services;

/// <summary>The repositories of a project, ready to ask their host.</summary>
internal class LinkedRepositories(SigilDbContext dbContext, TokenEncryptionService tokenEncryption, IEnumerable<ISourceCodeClient> clients)
{
    public async Task<List<ResolvedRepository>> GetAsync(int projectId)
    {
        var repositories = await dbContext.ProjectRepositories
            .Include(r => r.Provider)
            .Where(r => r.ProjectId == projectId)
            .OrderBy(r => r.Id)
            .ToListAsync();
        return repositories.Select(r => new ResolvedRepository(
            r.RepositoryOwner, r.RepositoryName, r.DefaultBranch, r.Provider!.BaseUrl, tokenEncryption.Decrypt(r.Provider.EncryptedAccessToken), r.Provider.Type)).ToList();
    }

    public ISourceCodeClient ClientFor(ProviderType type) =>
        clients.FirstOrDefault(c => c.ProviderType == type) ?? throw new InvalidOperationException($"No source code client registered for {type}.");
}
