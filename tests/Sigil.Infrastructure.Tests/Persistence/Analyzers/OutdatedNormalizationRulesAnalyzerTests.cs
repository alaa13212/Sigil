using Sigil.Application.Interfaces;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Persistence.Analyzers;
using Sigil.Infrastructure.Tests.Fixtures;

namespace Sigil.Infrastructure.Tests.Persistence.Analyzers;

[Collection(DbCollection)]
public class OutdatedNormalizationRulesAnalyzerTests(TestDatabaseFixture fixture)
{
    [Fact]
    public async Task Analyze_RecommendsTheUpdateUntilItIsApplied()
    {
        await using var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        var project = await TestHelper.CreateProjectAsync(ctx);
        var info = TestHelper.GetPlatformInfo(project.Platform);
        var cache = Substitute.For<INormalizationRuleCache>();
        var service = new NormalizationRuleService(ctx, cache, AnalyzerTestHelper.StubDateTime());
        var analyzer = new OutdatedNormalizationRulesAnalyzer(service);

        var before = await analyzer.AnalyzeAsync(project, info);
        var updates = await service.GetDefaultRuleUpdatesAsync(project.Id);
        await service.ApplyDefaultRuleUpdatesAsync(project.Id, new([.. updates.Select(u => u.Name)]));
        var after = await analyzer.AnalyzeAsync(project, info);

        before!.ActionUrl.Should().Be($"/projects/{project.Id}/settings/normalization");
        before.Description.Should().Contain("Duration");
        after.Should().BeNull();
        cache.Received(1).Invalidate(project.Id);
    }
}
