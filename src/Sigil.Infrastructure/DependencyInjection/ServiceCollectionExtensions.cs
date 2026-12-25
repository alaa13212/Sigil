using Sigil.Application.Models.IdentityProvider;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Sigil.Application.Interfaces;
using Sigil.Application.Models;
using Sigil.Application.Services;
using Sigil.Domain.Entities;
using Sigil.Domain.Interfaces;
using Sigil.Infrastructure.Cache;
using Sigil.Infrastructure.Parsing;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Services;
using Sigil.Infrastructure.Storage;
using Sigil.Infrastructure.Symbolication;
using Sigil.Infrastructure.Uploads;
using Sigil.Infrastructure.Workers;

namespace Sigil.Infrastructure.DependencyInjection;

[ExcludeFromCodeCoverage]
public static class ServiceCollectionExtensions
{
    public static void AddInfrastructure(this IServiceCollection services, IConfigurationManager configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        
        // Database configuration
        services.AddDbContextPool<SigilDbContext>(options =>
        {
            NpgsqlDataSourceBuilder dataSourceBuilder = new NpgsqlDataSourceBuilder(configuration.GetConnectionString("DefaultConnection"));
            dataSourceBuilder.EnableDynamicJson();
            NpgsqlDataSource dataSource = dataSourceBuilder.Build();
            
            options.UseNpgsql(dataSource);
            options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
            // Dictionaries are stored as jsonb and the search vector as tsvector, both on purpose
            options.ConfigureWarnings(warnings => warnings.Ignore(CoreEventId.AccidentalScalarCollection));
        });
        
        services.AddScoped<IDatabaseMigrator, EfDatabaseMigrator>();
        
        services.AddSingleton<IRuleEngine, RuleEngine>();
        services.AddScoped<IEventParser, SentryEventParser>();
        services.AddScoped<IEventParsingContextBuilder, EventParsingContextBuilder>();
        services.AddScoped<IEventRanker, EventRanker>();
        services.AddSingleton<IHashGenerator, DefaultHashGenerator>();
        services.AddScoped<ICompressionService, GzipCompressionService>();
        services.AddSingleton<IDateTime, DateTimeProvider>();
        services.AddScoped<EventService>();
        services.AddScoped<IEventService>(UseExisting<EventService>);
        services.AddScoped<IEventIngestionService>(UseExisting<EventService>);

        services.AddScoped<ProjectService>();
        services.AddScoped<IProjectService>(UseExisting<ProjectService>);
        services.AddScoped<IProjectEntityAccess>(UseExisting<ProjectService>);
        services.AddScoped<ProjectAccessService>();
        services.AddScoped<IProjectAccessService>(UseExisting<ProjectAccessService>);
        services.AddScoped<IUserAccessService>(UseExisting<ProjectAccessService>);
        services.AddScoped<IProjectResourceLocator, ProjectResourceLocator>();

        services.AddScoped<IssueService>();
        services.AddScoped<IIssueService>(UseExisting<IssueService>);
        services.AddScoped<IIssueIngestionService>(UseExisting<IssueService>);
        services.AddScoped<IIssueInboxService, IssueInboxService>();
        services.AddScoped<IOverviewService, OverviewService>();
        services.AddScoped<IReleaseService, ReleaseService>();
        services.AddScoped<IEventUserService, EventUserService>();
        services.AddScoped<ITagService, TagService>();
        services.AddScoped<IssueActivityService>();
        services.AddScoped<IIssueActivityService>(UseExisting<IssueActivityService>);
        services.AddScoped<IIssueActivityLogger>(UseExisting<IssueActivityService>);
        services.AddSingleton<IAppConfigService, AppConfigService>();
        services.AddSingleton<IAsyncStartupInitializer>(sp => (IAsyncStartupInitializer) sp.GetRequiredService<IAppConfigService>());
        services.AddScoped<IAppConfigEditorService, AppConfigEditorService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<ICurrentUserService, CurrentUserService>();
        services.AddScoped<IApiTokenService, ApiTokenService>();
        services.AddSingleton<IAuditTrail, AuditTrail>();
        services.AddScoped<IAuditLogService, AuditLogService>();
        services.AddSingleton<CliLoginStore>();
        services.AddScoped<CliLoginService>();
        services.AddScoped<ICliLoginService>(UseExisting<CliLoginService>);
        services.AddScoped<ICliLoginApprovalService>(UseExisting<CliLoginService>);
        services.AddScoped<IdentityProviderService>();
        services.AddScoped<IIdentityProviderService>(UseExisting<IdentityProviderService>);
        services.AddScoped<IIdentityProviderRuntimeConfigurationService>(UseExisting<IdentityProviderService>);
        services.AddScoped<IIdentityProviderLoginService, IdentityProviderLoginService>();
        services.AddHttpClient(IdentityProviderDocumentDownloader.ClientName, client => client.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(() => RestrictedHttpHandler.Create());
        services.AddHttpClient(IdentityProviderDefaults.OidcBackchannelClientName, client => client.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(() => RestrictedHttpHandler.Create());
        services.AddScoped<TeamService>();
        services.AddScoped<ITeamService>(UseExisting<TeamService>);
        services.AddScoped<ITeamRoleService>(UseExisting<TeamService>);
        services.AddScoped<ISetupService, SetupService>();
        services.AddScoped<IRawEnvelopeService, RawEnvelopeService>();
        services.AddScoped<EnvelopeReceiver>();
        services.AddScoped<IDigestionService, DigestionService>();
        services.AddScoped<IDigestionMonitorService, DigestionMonitorService>();
        services.AddScoped<IPasskeyService, PasskeyService>();
        services.AddScoped<EventFilterService>();
        services.AddScoped<IEventFilterService>(UseExisting<EventFilterService>);
        services.AddScoped<IEventFilterEngine>(UseExisting<EventFilterService>);

        services.AddScoped<AutoTagService>();
        services.AddScoped<IAutoTagService>(UseExisting<AutoTagService>);
        services.AddScoped<IAutoTagRuleSource>(UseExisting<AutoTagService>);

        services.AddScoped<NormalizationRuleService>();
        services.AddScoped<INormalizationRuleService>(UseExisting<NormalizationRuleService>);
        services.AddScoped<INormalizationRuleEngine>(UseExisting<NormalizationRuleService>);

        services.AddScoped<MergeSetService>();
        services.AddScoped<IMergeSetService>(UseExisting<MergeSetService>);
        services.AddScoped<IMergeSetAggregator>(UseExisting<MergeSetService>);
        services.AddScoped<IBookmarkService, BookmarkService>();
        services.AddScoped<AlertService>();
        services.AddScoped<IAlertService>(UseExisting<AlertService>);
        services.AddScoped<IAlertEvaluationService>(sp => sp.GetRequiredService<AlertService>());
        services.AddScoped<IAlertChannelService, AlertChannelService>();
        services.AddScoped<IReleaseHealthService, ReleaseHealthService>();
        services.AddScoped<AttachmentService>();
        services.AddScoped<IAttachmentService>(UseExisting<AttachmentService>);
        services.AddSingleton<IAttachmentLimits, AttachmentLimits>();
        services.AddFileStorage(configuration);
        services.AddScoped<CronMonitorTracker>();
        services.AddScoped<ICronMonitorService, CronMonitorService>();
        services.AddScoped<IRecommendationService, RecommendationService>();
        services.AddSingleton<IProjectConfigService, ProjectConfigService>();
        services.AddSingleton<IAsyncStartupInitializer>(sp => (IAsyncStartupInitializer) sp.GetRequiredService<IProjectConfigService>());
        services.AddScoped<IProjectConfigEditorService, ProjectConfigEditorService>();
        services.AddScoped<IProjectLimitsService, ProjectLimitsService>();
        services.AddScoped<IProjectScrubbingService, ProjectScrubbingService>();
        services.AddScoped<IProjectCorsService, ProjectCorsService>();
        services.AddScoped<ISearchService, SearchService>();
        services.AddScoped<IBadgeService, BadgeService>();
        services.AddScoped<StackTraceFilterService>();
        services.AddScoped<IStackTraceFilterService>(UseExisting<StackTraceFilterService>);
        services.AddScoped<IStackTraceFilterSource>(UseExisting<StackTraceFilterService>);
        services.AddScoped<ISharedLinkService, SharedLinkService>();
        services.AddScoped<IReingestionService, ReingestionService>();
        services.AddScoped<IssueFolder>();
        services.AddScoped<IssueIgnoreLimits>();
        services.AddSingleton<IRateLimiter, SlidingWindowRateLimiter>();
        services.AddSingleton<ISigilMetrics, SigilMetrics>();
        services.AddScoped<IMetricsQueryService, MetricsQueryService>();
        
        services.AddScoped<TokenEncryptionService>();
        services.AddScoped<LinkedRepositories>();
        services.AddScoped<ISourceCodeService, SourceCodeService>();
        services.AddScoped<ISuspectCommitService, SuspectCommitService>();
        services.AddAllImplementations<ISourceCodeClient>(lifetime: ServiceLifetime.Singleton);
        services.AddScoped<SourceMapService>();
        services.AddScoped<ISourceMapService>(UseExisting<SourceMapService>);
        services.AddSingleton<SourceMapResolver>();
        services.AddSingleton<ISourceMapResolver>(UseExisting<SourceMapResolver>);
        services.AddScoped<EventSymbolicator>();
        services.AddScoped<IStackTraceSymbolicator, JavaScriptSymbolicator>();
        services.AddScoped<IStackTraceSymbolicator, MinidumpSymbolicator>();
        services.AddScoped<IStackTraceSymbolicator, NativeSymbolicator>();
        services.AddScoped<IStackTraceSymbolicator, JvmSymbolicator>();
        services.Configure<SymbolicatorOptions>(configuration.GetSection(SymbolicatorOptions.Section));
        services.AddHttpClient(SymbolicatorClient.HttpClientName, client => client.Timeout = Timeout.InfiniteTimeSpan);
        services.AddSingleton<SymbolicatorClient>();
        services.AddSingleton<SymbolicatorAccess>();
        services.AddSingleton<ISymbolicatorAccess>(UseExisting<SymbolicatorAccess>);
        services.AddScoped<DebugFileService>();
        services.AddScoped<IDebugFileService>(UseExisting<DebugFileService>);
        services.AddScoped<IDebugFileStore>(UseExisting<DebugFileService>);
        services.AddScoped<UploadTokenService>();
        services.AddScoped<IUploadTokenService>(UseExisting<UploadTokenService>);
        services.AddScoped<IUploadAuthenticator>(UseExisting<UploadTokenService>);
        services.AddScoped<ChunkStore>();
        services.AddScoped<IBuildUploadService, BuildUploadService>();
        services.AddScoped<IIssueTrackerService, IssueTrackerService>();
        services.AddAllImplementations<IIssueTrackerClient>(lifetime: ServiceLifetime.Singleton);
        services.AddMemoryCache();
        
        services.AddAllImplementations<IStackFrameCleaner>(lifetime: ServiceLifetime.Singleton);
        services.AddSingleton<StackFrameCleanerService>();
        
        services.AddAllImplementations<IProjectAnalyzer>();
        
        services.AddHttpClient<SlackAlertSender>();
        services.AddHttpClient<WebhookAlertSender>();
        services.AddScoped<IAlertSender>(UseExisting<SlackAlertSender>);
        services.AddScoped<IAlertSender>(UseExisting<WebhookAlertSender>);
        
        services.AddIdentityServices();
        services.AddPasskeyServices();
        services.AddCaches();
        services.AddWorkers(configuration);
    }

    private static void AddFileStorage(this IServiceCollection services, IConfigurationManager configuration)
    {
        var section = configuration.GetSection(FileStorageOptions.Section);
        services.Configure<FileStorageOptions>(section);
        if (section.GetValue(nameof(FileStorageOptions.Type), FileStorageType.Local) == FileStorageType.S3)
            services.AddSingleton<IFileStorage, S3FileStorage>();
        else
            services.AddSingleton<IFileStorage, LocalFileStorage>();
    }

    private static void AddCaches(this IServiceCollection services)
    {
        services.AddSingleton<ICacheManager, CacheManager>();
        services.Configure<CacheManagerOptions>(options =>
        {
            options.Add<IProjectCache>(100, TimeSpan.FromMinutes(30));
            options.Add<IReleaseCache>(5_000, TimeSpan.FromMinutes(30));
            options.Add<ITagCache>(20_000, TimeSpan.FromMinutes(30));
            options.Add<IIssueCache>(10_000, TimeSpan.FromMinutes(30));
            options.Add<IEventUserCache>(20_000, TimeSpan.FromMinutes(5));
            options.Add<IEventFilterCache>(500, TimeSpan.FromHours(1));
            options.Add<IAutoTagRuleCache>(500, TimeSpan.FromHours(1));
            options.Add<INormalizationRuleCache>(500, TimeSpan.FromHours(1));
            options.Add<IStackTraceFilterCache>(500, TimeSpan.FromHours(1));
        });

        services.AddScoped<IProjectCache, ProjectCache>();
        services.AddScoped<IReleaseCache, ReleaseCache>();
        services.AddScoped<ITagCache, TagCache>();
        services.AddScoped<IIssueCache, IssueCache>();
        services.AddScoped<IEventUserCache, EventUserCache>();
        services.AddScoped<IEventFilterCache, EventFilterCache>();
        services.AddScoped<IAutoTagRuleCache, AutoTagRuleCache>();
        services.AddScoped<INormalizationRuleCache, NormalizationRuleCache>();
        services.AddScoped<IStackTraceFilterCache, StackTraceFilterCache>();
    }
    
    private static void AddIdentityServices(this IServiceCollection services)
    {
        services.AddIdentity<User, IdentityRole<Guid>>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 8;
            })
            .AddEntityFrameworkStores<SigilDbContext>()
            .AddClaimsPrincipalFactory<UserClaimsFactory>()
            .AddDefaultTokenProviders();
    }

    private static void AddPasskeyServices(this IServiceCollection services)
    {
        services.AddSingleton<PasskeyChallengeStore>();
    }

    private static void AddWorkers(this IServiceCollection services, IConfigurationManager configuration)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddHostedService<WorkersHost>();
        services.AddSingleton<IDigestionSignal, DigestionSignal>();
        services.AddWorker<IEventIngestionWorker, EventIngestionWorker>();
        
        services.AddSingleton<DigestionWorker>();
        services.AddSingleton<IWorker>(UseExisting<DigestionWorker>);
        
        services.AddSingleton<PostDigestionWorker>();
        services.AddSingleton<IWorker<PostDigestionWork>>(UseExisting<PostDigestionWorker>);
        services.AddSingleton<IWorker>(UseExisting<PostDigestionWorker>);

        services.AddSingleton<IWorker, IgnoreExpiryWorker>();

        services.AddSingleton<AttachmentRecorder>();
        services.AddSingleton<IAttachmentRecorder>(UseExisting<AttachmentRecorder>);
        services.AddSingleton<IWorker>(UseExisting<AttachmentRecorder>);

        services.AddSingleton<CronMonitorWorker>();
        services.AddSingleton<ICheckInRecorder>(UseExisting<CronMonitorWorker>);
        services.AddSingleton<IWorker>(UseExisting<CronMonitorWorker>);

        services.AddSingleton<RecommendationAnalysisWorker>();
        services.AddSingleton<IWorker>(UseExisting<RecommendationAnalysisWorker>);

        services.AddSingleton<ReingestionWorker>();
        services.AddSingleton<IWorker<ReingestionWork>>(UseExisting<ReingestionWorker>);
        services.AddSingleton<IWorker>(UseExisting<ReingestionWorker>);

        services.AddSingleton<IngestionLossRecorder>();
        services.AddSingleton<IIngestionLossRecorder>(UseExisting<IngestionLossRecorder>);
        services.AddHostedService(UseExisting<IngestionLossRecorder>);

        services.AddSingleton<SessionRecorder>();
        services.AddSingleton<ISessionRecorder>(UseExisting<SessionRecorder>);
        services.AddHostedService(UseExisting<SessionRecorder>);

        services.AddHostedService<RetentionWorker>();
        services.AddHostedService<IssueTrackerSyncWorker>();

        services.Configure<BatchWorkersConfig>(configuration.GetSection("BatchWorkers"));
    }

    private static void AddWorker<TInterface, TImplementation>(this IServiceCollection services)
        where TInterface : class
        where TImplementation : class, TInterface, IWorker
    {
        services.AddSingleton<TInterface, TImplementation>();
        services.AddSingleton<IWorker>(sp => (IWorker) UseExisting<TInterface>(sp));
    }


    private static IServiceCollection AddAllImplementations<TService>(this IServiceCollection services, Assembly? searchAssembly = null, ServiceLifetime lifetime = ServiceLifetime.Scoped)
    {
        return services.AddAllImplementations(typeof(TService), searchAssembly, lifetime);
    }

    private static IServiceCollection AddAllImplementations(this IServiceCollection services, Type serviceType, Assembly? searchAssembly = null, ServiceLifetime lifetime = ServiceLifetime.Scoped)
    {
        if (searchAssembly == null)
            searchAssembly = typeof(AssemblyMarker).Assembly;

        IEnumerable<Type> implementations = searchAssembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && type.IsAssignableTo(serviceType));

        foreach (var implementation in implementations)
        {
            services.Add(new ServiceDescriptor(serviceType, implementation, lifetime));
        }
        return services;
    }

    private static T UseExisting<T>(IServiceProvider sp) where T : notnull => sp.GetRequiredService<T>();
}