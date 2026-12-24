using System.Globalization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Sigil.Application.DependencyInjection;
using Sigil.Server.Client.Auth;
using Sigil.Server.Client.DependencyInjection;
using Sigil.Server.Client.Services;

// Force invariant culture to ensure Gregorian calendar and consistent date formatting
// regardless of the browser's locale (prevents Hijri/other calendar rendering)
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.UseDefaultServiceProvider(options => options.ValidateOnBuild = true);

builder.Services.AddAuthorizationCore();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<CookieAuthenticationStateProvider>();
builder.Services.AddScoped<AuthenticationStateProvider>(sp => sp.GetRequiredService<CookieAuthenticationStateProvider>());

builder.Services.AddScoped(sp => new HttpClient(new RefusalLog.Handler(sp.GetRequiredService<RefusalLog>()))
{
    BaseAddress = new Uri(builder.HostEnvironment.BaseAddress),
});

builder.Services.AddApplicationClient();
builder.Services.AddInfrastructure();

await builder.Build().RunAsync();
