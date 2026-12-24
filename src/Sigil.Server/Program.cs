using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Sigil.Application.Authorization;
using Sigil.Application.DependencyInjection;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Auth;
using Sigil.Infrastructure.DependencyInjection;
using Sigil.Server.Auth;
using Sigil.Server.Auth.IdentityProviders;
using Sigil.Server.Authorization;
using Sigil.Server.Components;
using Sigil.Server.Middleware;

// Force invariant culture to ensure Gregorian calendar and consistent date formatting
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseDefaultServiceProvider(options => options.ValidateOnBuild = true);

// Add services to the container.
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
    });

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents()
    .AddInteractiveWebAssemblyComponents();

builder.Services.AddHttpContextAccessor();
builder.Services.AddRequestDecompression();
builder.Services.AddSingleton(new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
});

// Core services
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

// Authentication & Authorization (must come after AddInfrastructure which registers Identity)
int sessionDays = builder.Configuration.GetValue("Auth:SessionDays", 30);
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan = TimeSpan.FromDays(sessionDays);
    options.SlidingExpiration = true;
    options.LoginPath = "/login";
    options.LogoutPath = "/logout";
    options.Events.OnValidatePrincipal = async context =>
    {
        try
        {
            await SecurityStampValidator.ValidatePrincipalAsync(context);
        }
        catch
        {
            context.RejectPrincipal();
        }
    };
    options.Events.OnRedirectToLogin = context =>
    {
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }
        context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }
        context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };
});

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("SetupNotComplete", policy =>
        policy.AddRequirements(new SetupNotCompleteRequirement()));

    // Project-scoped
    options.AddPolicy(SigilPermissions.CanViewProject,
        p => p.AddRequirements(new SigilPermissionRequirement(SigilPermissions.CanViewProject)));
    options.AddPolicy(SigilPermissions.CanEditIssue,
        p => p.AddRequirements(new SigilPermissionRequirement(SigilPermissions.CanEditIssue)));
    options.AddPolicy(SigilPermissions.CanDeleteIssue,
        p => p.AddRequirements(new SigilPermissionRequirement(SigilPermissions.CanDeleteIssue)));
    options.AddPolicy(SigilPermissions.CanManageProject,
        p => p.AddRequirements(new SigilPermissionRequirement(SigilPermissions.CanManageProject)));
    options.AddPolicy(SigilPermissions.CanDeleteProject,
        p => p.AddRequirements(new SigilPermissionRequirement(SigilPermissions.CanDeleteProject)));

    // Team-scoped
    options.AddPolicy(SigilPermissions.CanViewTeam,
        p => p.AddRequirements(new SigilPermissionRequirement(SigilPermissions.CanViewTeam)));
    options.AddPolicy(SigilPermissions.CanManageTeam,
        p => p.AddRequirements(new SigilPermissionRequirement(SigilPermissions.CanManageTeam)));

    // Admin
    options.AddPolicy(SigilPermissions.CanAccessAdmin,
        p => p.AddRequirements(new SigilPermissionRequirement(SigilPermissions.CanAccessAdmin)));
    options.AddPolicy(SigilPermissions.CanInviteUsers,
        p => p.AddRequirements(new SigilPermissionRequirement(SigilPermissions.CanInviteUsers)));
});
builder.Services.AddScoped<IAuthorizationHandler, SetupNotCompleteHandler>();
builder.Services.AddScoped<IAuthorizationHandler, SigilPermissionHandler>();
builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, HiddenResourceResultHandler>();
builder.Services.AddScoped<AuthenticationStateProvider, PersistingServerAuthenticationStateProvider>();
builder.Services.AddCascadingAuthenticationState();

// Authentication dispatch: API tokens for read-only API calls, UI cookie everywhere else
builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = ApiTokenAuthenticationPolicy.SchemeName;
    options.DefaultChallengeScheme = ApiTokenAuthenticationPolicy.SchemeName;
})
.AddPolicyScheme(ApiTokenAuthenticationPolicy.SchemeName, "Sigil API token or cookie", options =>
{
    options.ForwardDefaultSelector = ApiTokenAuthenticationPolicy.SelectScheme;
})
.AddScheme<ApiTokenAuthenticationOptions, ApiTokenAuthenticationHandler>(ApiTokenAuthenticationHandler.SchemeName, _ => { })
.AddExternalIdentityProviders();

builder.Services.AddHealthChecks();

var app = builder.Build();


// Load all configs into memory before accepting requests
await using (AsyncServiceScope scope = app.Services.CreateAsyncScope())
{
    var migrator = scope.ServiceProvider.GetRequiredService<IDatabaseMigrator>();
    DbConnectionStatus status = await migrator.CheckConnectionAsync();

    // A new installation has an empty database until the setup wizard creates the tables, which also loads the configs
    if (status == DbConnectionStatus.Connected && (await migrator.GetAppliedMigrationsAsync()).Count > 0)
    {
        foreach (IAsyncStartupInitializer service in scope.ServiceProvider.GetServices<IAsyncStartupInitializer>())
        {
            await service.InitializeAsync();
        }
    }
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseWebAssemblyDebugging();
}
else
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
    
    ForwardedHeadersOptions forwardedHeadersOptions = new ForwardedHeadersOptions
    {
        ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
    };

    forwardedHeadersOptions.KnownIPNetworks.Clear();
    forwardedHeadersOptions.KnownProxies.Clear();
    app.UseForwardedHeaders(forwardedHeadersOptions);
    app.UseHttpsRedirection();
    
}

// An address that no page has. The API and asset requests keep their plain answers.
app.UseStatusCodePagesWithReExecute("/not-found");
app.Use((context, next) =>
{
    var isPage = HttpMethods.IsGet(context.Request.Method)
        && context.Request.Headers.Accept.ToString().Contains("text/html")
        && !context.Request.Path.StartsWithSegments("/api");
    if (!isPage && context.Features.Get<IStatusCodePagesFeature>() is { } statusCodePages)
        statusCodePages.Enabled = false;

    return next(context);
});

app.UseMiddleware<ProjectCorsMiddleware>();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.UseRequestDecompression();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(typeof(Sigil.Server.Client._Imports).Assembly);

app.MapControllers();
app.MapHealthChecks("/health");

app.Run();