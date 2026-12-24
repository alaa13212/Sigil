using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Infrastructure.Persistence;

namespace Sigil.Infrastructure.Tests.Fixtures;

/// <summary>Sees every project in the database, like an administrator.</summary>
internal sealed class EveryProjectAccessService(SigilDbContext dbContext) : IProjectAccessService
{
    public Task<List<int>> GetVisibleProjectIdsAsync() => dbContext.Projects.Select(p => p.Id).ToListAsync();

    public Task<List<int>> FilterVisibleIssuesAsync(IReadOnlyCollection<int> issueIds) => Task.FromResult(issueIds.ToList());
}
