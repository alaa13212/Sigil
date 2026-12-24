using Sigil.Application.Interfaces;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Cache;

internal class EventUserCache(ICacheManager cacheManager) : IEventUserCache
{
    private string Category => this.Category();

    public bool TryGet(int projectId, string identifier, out EventUser? user) =>
        cacheManager.TryGet(Category, $"{projectId}:{identifier}", out user);

    public void Set(EventUser user) =>
        cacheManager.Set(Category, $"{user.ProjectId}:{user.UniqueIdentifier}", user);
}
