using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Core.Application.Common.Interfaces;
using Core.Application.Common.Interfaces.Notifications;
using Core.Application.Common.Interfaces.Repositories;
using Core.Application.Common.Limits;
using Core.Application.Common.Options;
using Core.Infrastructure.Events;
using Core.Infrastructure.Notifications;
using Core.Infrastructure.Webhooks;
using Core.Infrastructure.Audit;
using Core.Infrastructure.FileStorage;
using Core.Infrastructure.Identity;
using Core.Infrastructure.Persistence;
using Core.Infrastructure.BackgroundJobs;
using Core.Infrastructure.Persistence.Repositories;
using Core.Infrastructure.Services;

namespace Core.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("CoreDb");

        services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();

        services.AddScoped<ICurrentUserService, CurrentUserService>();
        services.AddScoped<ICallerContextService, CallerContextService>();
        services.AddScoped<ISessionWorkspaceResolver, SessionWorkspaceResolver>();
        services.AddScoped<AuditableEntityInterceptor>();

        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IWorkspaceRepository, WorkspaceRepository>();
        services.AddScoped<IWorkspaceMembershipRepository, WorkspaceMembershipRepository>();
        services.AddScoped<IFeatureSwitchRepository, FeatureSwitchRepository>();

        // Redis cache for permission names and feature-switch rows. No connection string = no cache
        // (every read goes to PostgreSQL), which is also what the test suite runs with.
        services.Configure<Caching.RedisCacheOptions>(configuration.GetSection(Caching.RedisCacheOptions.SectionName));
        if (!string.IsNullOrWhiteSpace(configuration[$"{Caching.RedisCacheOptions.SectionName}:ConnectionString"]))
            services.AddSingleton<IAuthCache, Caching.RedisAuthCache>();
        else
            services.AddSingleton<IAuthCache, Caching.NoOpAuthCache>();
        services.AddScoped<IFeatureGate, FeatureGate>();
        services.AddScoped<IWorkspaceInviteRepository, WorkspaceInviteRepository>();
        services.AddScoped<IApiKeyRepository, ApiKeyRepository>();
        services.AddScoped<IExternalLoginRepository, ExternalLoginRepository>();
        services.AddScoped<IPushDeviceRepository, PushDeviceRepository>();
        services.AddScoped<IPushDeliveryService, PushDeliveryService>();
        // Google sign-in (Phase 9): empty GoogleSignIn:ClientId = off. The ClientId is public, not a secret.
        services.Configure<GoogleSignInOptions>(configuration.GetSection(GoogleSignInOptions.SectionName));
        services.AddSingleton<IGoogleTokenValidator, GoogleTokenValidator>();
        services.AddScoped<IApiKeyService, ApiKeyService>();
        services.AddScoped<IRoleRepository, RoleRepository>();
        services.AddScoped<IPermissionRepository, PermissionRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddScoped<IRecoveryCodeRepository, RecoveryCodeRepository>();
        services.AddScoped<IConsumedMfaChallengeRepository, ConsumedMfaChallengeRepository>();
        services.AddScoped<IEmailVerificationTokenRepository, EmailVerificationTokenRepository>();
        services.AddScoped<IPhoneVerificationCodeRepository, PhoneVerificationCodeRepository>();
        services.AddScoped<IChannelLimitsProvider, ChannelLimitsProvider>();
        services.AddScoped<IResendTemplateCatalog, ResendTemplateCatalog>();
        services.AddScoped<IPasswordResetCodeRepository, PasswordResetCodeRepository>();
        services.AddScoped<IMfaResetRequestRepository, MfaResetRequestRepository>();
        services.AddScoped<IMfaOneTimeCodeRepository, MfaOneTimeCodeRepository>();
        services.AddScoped<IUserQueryRepository, UserQueryRepository>();
        services.AddScoped<IActivityLogRepository, ActivityLogRepository>();
        services.AddScoped<IActivityLogService, ActivityLogService>();
        services.AddScoped<IUserActivityGroupRepository, UserActivityGroupRepository>();
        services.AddScoped<IAppIntegrationRepository, AppIntegrationRepository>();
        services.AddScoped<IAppIntegrationSecretProtector, AppIntegrationSecretProtector>();
        services.AddScoped<IAppIntegrationSettingsProvider, AppIntegrationSettingsProvider>();
        services.AddScoped<INotificationRepository, NotificationRepository>();
        services.AddScoped<INotificationQueryRepository, NotificationQueryRepository>();
        services.AddScoped<INotificationPusher, NullNotificationPusher>();
        services.AddScoped<ISessionRevocationSignal, NullSessionRevocationSignal>();
        services.AddScoped<ITicketRepository, TicketRepository>();
        services.AddScoped<IChangelogRepository, ChangelogRepository>();
        services.AddScoped<IAppSettingsRepository, AppSettingsRepository>();
        services.AddScoped<IInstallationSettingsWriter, InstallationSettingsWriter>();
        services.AddScoped<IMfaChannelSettingsWriter, MfaChannelSettingsWriter>();
        services.AddScoped<IAssistantGrantRepository, AssistantGrantRepository>();
        services.AddScoped<IUserActivityTimelineService, UserActivityTimelineService>();

        // Background jobs engine (Hangfire itself, the server and the SignalR publisher are wired in Core.Api).
        // IJobRunEventPublisher defaults to the no-op publisher; Core.Api overrides it after this call.
        services.AddScoped<IJobExecutionContextAccessor, AmbientJobExecutionContextAccessor>();
        services.AddScoped<IJobRunEventPublisher, NullJobRunEventPublisher>();
        services.AddScoped<IJobCronService, JobCronService>();
        services.AddScoped<IJobRunner, TrackedJobExecutor>();
        services.AddScoped<StarterRecurringJobs>();
        services.AddScoped<IJobScheduler, HangfireJobScheduler>();
        services.AddScoped<IJobScheduleSynchronizer, JobScheduleSynchronizer>();
        services.AddScoped<IJobRepository, JobRepository>();

        // Outbound webhooks (Plan.md Phase 14): subscriptions + delivery outbox in PostgreSQL, delivered by the job engine.
        services.Configure<WebhookOptions>(configuration.GetSection(WebhookOptions.SectionName));
        services.AddScoped<IWebhookRepository, WebhookRepository>();
        services.AddScoped<IWebhookSecretProtector, WebhookSecretProtector>();
        services.AddScoped<IWebhookUrlGuard, WebhookUrlGuard>();
        services.AddScoped<IWebhookEventPublisher, WebhookEventPublisher>();
        services.AddScoped<IWebhookDeliveryProcessor, WebhookDeliveryProcessor>();
        services.AddScoped<IWebhookDeliveryScheduler, HangfireWebhookDeliveryScheduler>();
        services.AddScoped<WebhookJobs>();
        // Singleton: owns the pooled, SSRF-guarded HttpClient.
        services.AddSingleton<IWebhookSender, WebhookSender>();

        // WhatsApp notification outbox (Plan.md Phase 10): rows in PostgreSQL, sent (retried, dead-lettered) by the job engine.
        services.Configure<NotificationOutboxOptions>(configuration.GetSection(NotificationOutboxOptions.SectionName));
        services.Configure<MfaResetOptions>(configuration.GetSection(MfaResetOptions.SectionName));
        services.AddScoped<INotificationOutboxProcessor, NotificationOutboxProcessor>();
        services.AddScoped<INotificationOutboxScheduler, HangfireNotificationOutboxScheduler>();
        services.AddScoped<NotificationOutboxJobs>();

        // Direct media upload (R2 presigned URLs).
        services.AddScoped<IMediaAssetRepository, MediaAssetRepository>();
        services.Configure<MediaOptions>(configuration.GetSection(MediaOptions.SectionName));

        // Domain event outbox: rows in OutboxEvents, run by the tracked DomainOutboxDispatch job. Handlers register as IOutboxEventHandler.
        services.Configure<DomainOutboxOptions>(configuration.GetSection(DomainOutboxOptions.SectionName));
        services.AddScoped<IDomainOutboxProcessor, DomainOutboxProcessor>();

        services.AddDbContext<CoreDbContext>((sp, options) =>
        {
            options.UseNpgsql(connectionString, npgsqlOptions =>
                npgsqlOptions
                    .MigrationsAssembly(typeof(CoreDbContext).Assembly.FullName)
                    // Transient connection drops are retried; no code opens a manual transaction.
                    .EnableRetryOnFailure(maxRetryCount: 3)
                    .CommandTimeout(30));
            options.AddInterceptors(sp.GetRequiredService<AuditableEntityInterceptor>());
        });

        services.Configure<RetentionOptions>(configuration.GetSection(RetentionOptions.SectionName));
        services.AddHostedService<DataRetentionService>();

        // Run logs are flushed from a background loop while the run's own DbContext is busy, so the executor
        // creates short-lived contexts from this factory (no interceptors: job rows are plain entities).
        services.AddSingleton<IDbContextFactory<CoreDbContext>>(_ => new JobLogDbContextFactory(connectionString!));

        services.AddScoped<IApplicationDbContext>(
            sp => sp.GetRequiredService<CoreDbContext>());

        services.AddScoped<IJwtTokenProvider, JwtTokenProvider>();
        // Singleton: JWT validation reads the revocation cutoff on every request and the
        // value is cached in memory for a few seconds — never a per-request DB read.
        services.AddSingleton<IAccessTokenCutoff, AccessTokenCutoff>();
        services.AddScoped<IRefreshTokenGenerator, RefreshTokenGenerator>();
        services.AddScoped<ITokenHasher, TokenHasher>();
        services.AddScoped<IPasswordHasher, PasswordHasher>();
        services.AddScoped<ITokenIssuanceService, TokenIssuanceService>();
        services.AddHttpClient();

        if ((configuration["Email:Provider"] ?? "Logging").Equals("Resend", StringComparison.OrdinalIgnoreCase))
            services.AddScoped<IEmailSender, ResendEmailSender>();
        else
            services.AddScoped<IEmailSender, LoggingEmailSender>();

        if ((configuration["Sms:Provider"] ?? "Logging").Equals("Twilio", StringComparison.OrdinalIgnoreCase))
            services.AddScoped<ISmsSender, TwilioSmsSender>();
        else
            services.AddScoped<ISmsSender, LoggingSmsSender>();

        if ((configuration["WhatsApp:Provider"] ?? "Logging").Equals("Twilio", StringComparison.OrdinalIgnoreCase))
            services.AddScoped<IWhatsAppSender, TwilioWhatsAppSender>();
        else
            services.AddScoped<IWhatsAppSender, LoggingWhatsAppSender>();

        if ((configuration["Push:Provider"] ?? "Logging").Equals("Firebase", StringComparison.OrdinalIgnoreCase))
            services.AddScoped<IPushNotificationSender, FirebasePushSender>();
        else
            services.AddScoped<IPushNotificationSender, LoggingPushNotificationSender>();
        services.AddScoped<INotificationStrategy, EmailNotificationStrategy>();
        services.AddScoped<INotificationStrategy, SmsNotificationStrategy>();
        services.AddScoped<INotificationStrategy, WhatsAppNotificationStrategy>();
        services.AddScoped<INotificationStrategy, PushNotificationStrategy>();
        services.AddScoped<INotificationDispatcher, NotificationDispatcher>();
        services.AddScoped<ITotpService, TotpService>();
        services.AddScoped<IRecoveryCodeIssuer, RecoveryCodeIssuer>();
        services.AddScoped<ITotpSecretProtector, TotpSecretProtector>();
        services.AddScoped<IMfaChallengeTokenService, MfaChallengeTokenService>();
        services.AddScoped<ISecurityAlertDispatcher, SecurityAlertDispatcher>();

        // The keys protect TOTP seeds and integration secrets. Stored beside the data they protect they
        // are worthless in a DB dump, so when a certificate is configured the key ring is encrypted with it.
        // Keys live in the database (shared by every host that uses this DB). The application name is fixed:
        // by default it is the content-root path, so running the API from another folder would isolate the
        // protectors and make already-stored integration/TOTP secrets unreadable.
        // Configurable via DataProtection:ApplicationName so a deployment can pin its own value.
        var dataProtection = services.AddDataProtection()
            .SetApplicationName(configuration["DataProtection:ApplicationName"] ?? "Core.Api")
            .PersistKeysToDbContext<CoreDbContext>();
        var certPath = configuration["DataProtection:CertificatePath"];
        if (!string.IsNullOrWhiteSpace(certPath))
        {
            var cert = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12FromFile(
                certPath, configuration["DataProtection:CertificatePassword"]);
            dataProtection.ProtectKeysWithCertificate(cert);
        }

        services.AddScoped<IImageProcessor, ImageProcessor>();

        var storageProvider = configuration["FileStorage:Provider"] ?? "Local";
        if (storageProvider.Equals("Cloudflare", StringComparison.OrdinalIgnoreCase))
        {
            services.AddScoped<IFileStorageService, CloudflareFileStorageService>();
            services.AddScoped<IMediaStorage, CloudflareFileStorageService>();
        }
        else
        {
            services.AddScoped<IFileStorageService, LocalFileStorageService>();
            services.AddScoped<IMediaStorage, UnavailableMediaStorage>();
        }

        return services;
    }
}
