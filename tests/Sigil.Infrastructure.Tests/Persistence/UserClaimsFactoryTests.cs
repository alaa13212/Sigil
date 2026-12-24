using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Sigil.Application.Authorization;
using Sigil.Domain.Entities;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Services;
using Sigil.Infrastructure.Tests.Fixtures;

namespace Sigil.Infrastructure.Tests.Persistence;

[Collection(DbCollection)]
public class UserClaimsFactoryTests(TestDatabaseFixture fixture)
{
    [Theory]
    [InlineData("Robin Example", "Robin Example")]
    [InlineData(" ", null)]
    public async Task CreateAsync_AddsTheDisplayNameWhenThereIsOne(string displayName, string? expected)
    {
        await using var ctx = TestHelper.CreateContext(fixture.ConnectionString);
        var user = await TestHelper.CreateUserAsync(ctx, displayName);
        user.SecurityStamp = Guid.NewGuid().ToString();
        await ctx.SaveChangesAsync();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(ctx);
        services.AddIdentityCore<User>().AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<SigilDbContext>()
            .AddClaimsPrincipalFactory<UserClaimsFactory>();
        await using var provider = services.BuildServiceProvider();

        var principal = await provider.GetRequiredService<IUserClaimsPrincipalFactory<User>>().CreateAsync(user);

        (principal.FindFirst(SigilClaims.DisplayName)?.Value).Should().Be(expected);
        principal.FindFirst(ClaimTypes.NameIdentifier)!.Value.Should().Be(user.Id.ToString());
    }
}
