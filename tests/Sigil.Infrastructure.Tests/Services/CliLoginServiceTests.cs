using Sigil.Application.Interfaces;
using Sigil.Application.Models.ApiTokens;
using Sigil.Application.Models.Auth;
using Sigil.Infrastructure.Services;

namespace Sigil.Infrastructure.Tests.Services;

public class CliLoginServiceTests
{
    private static readonly Guid User = Guid.NewGuid();

    private DateTime _now = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
    private readonly IApiTokenService _tokens = Substitute.For<IApiTokenService>();
    private readonly CliLoginService _service;

    public CliLoginServiceTests()
    {
        var time = Substitute.For<IDateTime>();
        time.UtcNow.Returns(_ => _now);
        _tokens.CreateAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<DateTime?>())
            .Returns(call => new ApiTokenCreatedResponse(1, call.ArgAt<string>(1), "secret", _now, call.ArgAt<DateTime?>(2)));
        _service = new CliLoginService(new CliLoginStore(time), _tokens, time);
    }

    [Fact]
    public async Task ApprovedLogin_GivesOneTokenOfTheApprover()
    {
        var login = _service.Start("laptop")!;
        (await _service.CompleteAsync(login.DeviceCode)).Status.Should().Be(CliLoginStatus.Pending);

        (await _service.DecideAsync(User, login.UserCode, true)).Should().BeTrue();
        var first = await _service.CompleteAsync(login.DeviceCode);
        var second = await _service.CompleteAsync(login.DeviceCode);

        first.Should().Be(new CompleteCliLoginResponse(CliLoginStatus.Approved, "secret", _now.AddDays(90)));
        second.Should().Be(new CompleteCliLoginResponse(CliLoginStatus.Expired));
        await _tokens.Received(1).CreateAsync(User, "Sigil CLI on laptop", _now.AddDays(90));
    }

    [Fact]
    public async Task RefusedLogin_GivesNoToken_AndCannotBeApprovedAfterwards()
    {
        var login = _service.Start("laptop")!;
        await _service.DecideAsync(User, login.UserCode, false);

        (await _service.DecideAsync(User, login.UserCode, true)).Should().BeFalse();

        (await _service.CompleteAsync(login.DeviceCode)).Should().Be(new CompleteCliLoginResponse(CliLoginStatus.Denied));
        await _tokens.DidNotReceiveWithAnyArgs().CreateAsync(default, default!);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OldLogin_IsOver_EvenWhenItWasApproved(bool approved)
    {
        var login = _service.Start("laptop")!;
        if (approved) await _service.DecideAsync(User, login.UserCode, true);

        _now += CliLoginStore.Lifetime;

        (await _service.FindAsync(login.UserCode)).Should().BeNull();
        (await _service.DecideAsync(User, login.UserCode, true)).Should().BeFalse();
        (await _service.CompleteAsync(login.DeviceCode)).Status.Should().Be(CliLoginStatus.Expired);
    }

    [Fact]
    public async Task UserCode_IsFoundHoweverItIsTyped_ButGivesNoToken()
    {
        var login = _service.Start("laptop")!;

        login.UserCode.Should().MatchRegex("^[B-DF-HJ-NP-TV-XZ]{4}-[B-DF-HJ-NP-TV-XZ]{4}$");
        (await _service.FindAsync($" {login.UserCode.Replace("-", "").ToLowerInvariant()} ")).Should().Be(new PendingCliLogin(login.UserCode, "laptop"));
        (await _service.CompleteAsync(login.UserCode)).Status.Should().Be(CliLoginStatus.Expired);
        (await _service.FindAsync("")).Should().BeNull();
    }

    [Theory]
    [InlineData(null, "an unnamed machine")]
    [InlineData(" \n\0 ", "an unnamed machine")]
    [InlineData("lap\u202Etop\r\n", "laptop")]
    public async Task ClientName_HasNothingInvisible(string? name, string shown) =>
        (await _service.FindAsync(_service.Start(name)!.UserCode))!.ClientName.Should().Be(shown);

    [Fact]
    public async Task ClientName_IsShortenedToFitTheNameOfAToken()
    {
        var login = _service.Start(new string('x', 5000))!;

        (await _service.FindAsync(login.UserCode))!.ClientName.Length.Should().BeLessThan(80);
    }

    [Fact]
    public void WaitingLogins_AreLimitedUntilTheyExpire()
    {
        for (var i = 0; i < CliLoginStore.Capacity; i++) _service.Start("x").Should().NotBeNull();
        _service.Start("x").Should().BeNull();

        _now += CliLoginStore.Lifetime;

        _service.Start("x").Should().NotBeNull();
    }
}
