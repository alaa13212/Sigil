using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Auth;
using Sigil.Application.Models.IdentityProvider;
using Sigil.Server.Client.Components;

namespace Sigil.Server.Tests;

public class NavigationGuardTests
{
    [Fact]
    public async Task SignedOutUser_CanStartSingleSignOnFromLogin()
    {
        string target = $"{IdentityProviderDefaults.LoginPath}/{Guid.NewGuid()}?returnUrl=%2F";

        (await NavigateFromLogin(target)).Should().Equal(target);
    }

    [Fact]
    public async Task SignedOutUser_IsSentToLoginFromProtectedPage()
    {
        (await NavigateFromLogin("/projects/1/issues")).Should().Equal("/login?returnUrl=%2Fprojects%2F1%2Fissues");
    }

    private static async Task<List<string>> NavigateFromLogin(string target)
    {
        var setup = Substitute.For<ISetupService>();
        setup.GetSetupStatusAsync().Returns(new SetupStatus(IsComplete: true));
        var navigation = new GuardedNavigationManager();

        await using var services = new ServiceCollection()
            .AddSingleton(setup)
            .AddSingleton<NavigationManager>(navigation)
            .AddSingleton<AuthenticationStateProvider>(new SignedOutProvider())
            .BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, NullLoggerFactory.Instance);

        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            await renderer.RenderComponentAsync<NavigationGuard>();
            navigation.NavigateTo(target, forceLoad: true);
            await navigation.Pending;
        });

        return navigation.Completed;
    }

    /// Like the WebAssembly one, asks the location changing handlers for a forced load as well.
    private sealed class GuardedNavigationManager : NavigationManager
    {
        public List<string> Completed { get; } = [];
        public Task Pending { get; private set; } = Task.CompletedTask;

        public GuardedNavigationManager() => Initialize("https://sigil.test/", "https://sigil.test/login");

        protected override void NavigateToCore(string uri, NavigationOptions options) => Pending = NavigateAsync(uri);

        protected override void SetNavigationLockState(bool value) { }

        private async Task NavigateAsync(string uri)
        {
            if (await NotifyLocationChangingAsync(uri, null, false))
                Completed.Add(uri);
        }
    }

    private sealed class SignedOutProvider : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity())));
    }
}
