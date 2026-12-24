using Sigil.Application.Interfaces;

namespace Sigil.Infrastructure.Tests.Fixtures;

/// <summary>Resolves a fixed set of visible project ids.</summary>
public sealed class StubProjectAccessService(params int[] projectIds) : IProjectAccessService
{
    private readonly List<int> _projectIds = [.. projectIds];

    /// <summary>Every issue counts as visible: which ones are is covered by the tests of the real service.</summary>
    public Task<List<int>> FilterVisibleIssuesAsync(IReadOnlyCollection<int> issueIds) => Task.FromResult(issueIds.ToList());

    public Task<List<int>> GetVisibleProjectIdsAsync() => Task.FromResult(_projectIds);
}
