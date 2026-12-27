using Microsoft.Extensions.DependencyInjection;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Scrubbing;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Services;
using Sigil.Infrastructure.Tests.Fixtures;

namespace Sigil.Infrastructure.Tests.Persistence;

[Collection(DbCollection)]
public class ProjectScrubbingServiceTests(TestDatabaseFixture fixture)
{
    [Fact]
    public async Task Set_AppliesToTheNextEventOfTheProject()
    {
        await using var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        var project = await TestHelper.CreateProjectAsync(ctx);
        var provider = new ServiceCollection().AddScoped(_ => TestHelper.CreateContext(fixture.ConnectionString)).BuildServiceProvider();
        var config = new ProjectConfigService(provider);
        var service = new ProjectScrubbingService(new ProjectConfigEditorService(ctx, config, new DateTimeProvider()));
        const string json = """{"extra":{"password":"x","city":"y"}}""";
        config.Scrubber(project.Id).ScrubEvent(json).Should().Contain("\"city\":\"y\"").And.NotContain("\"x\"");

        var saved = await service.SetAsync(project.Id, new ScrubbingSettings(false, [" city ", "city", ""], [], []));

        saved.Fields.Should().Equal("city");
        (await service.GetAsync(project.Id)).Should().BeEquivalentTo(saved);
        config.Scrubber(project.Id).ScrubEvent(json).Should().Be("""{"extra":{"password":"x","city":"[Filtered]"}}""");
    }

    [Fact]
    public async Task Set_RefusesEntriesItCannotUse()
    {
        var service = new ProjectScrubbingService(Substitute.For<IProjectConfigEditorService>());

        foreach (var settings in new[]
                 {
                     new ScrubbingSettings(true, ["--"], [], []), new ScrubbingSettings(true, [], ["a*"], []), new ScrubbingSettings(true, [], [], ["("]),
                 })
            await FluentActions.Awaiting(() => service.SetAsync(1, settings)).Should().ThrowAsync<InvalidOperationException>();
    }
}
