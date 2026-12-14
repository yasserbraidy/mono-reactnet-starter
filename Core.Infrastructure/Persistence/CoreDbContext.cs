using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Core.Application.Common.Interfaces;
using Core.Domain.Events;
using Core.Domain.Media;
using Core.Domain.Activity;
using Core.Domain.Audit;
using Core.Domain.Changelog;
using Core.Domain.Features;
using Core.Domain.Identity;
using Core.Domain.Jobs;
using Core.Domain.Notifications;
using Core.Domain.Tickets;
using Core.Domain.Webhooks;

namespace Core.Infrastructure.Persistence;

public sealed class CoreDbContext : DbContext, IApplicationDbContext, IDataProtectionKeyContext
{
    public CoreDbContext(DbContextOptions<CoreDbContext> options) : base(options)
    {
    }

    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public DbSet<User> Users => Set<User>();
    public DbSet<MfaSettings> MfaSettings => Set<MfaSettings>();
    public DbSet<NotificationSettings> NotificationSettings => Set<NotificationSettings>();
    public DbSet<Address> Addresses => Set<Address>();
    public DbSet<SocialLink> SocialLinks => Set<SocialLink>();
    public DbSet<PhoneNumber> PhoneNumbers => Set<PhoneNumber>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<Workspace> Workspaces => Set<Workspace>();
    public DbSet<WorkspaceMembership> WorkspaceMemberships => Set<WorkspaceMembership>();
    public DbSet<AssistantGrant> AssistantGrants => Set<AssistantGrant>();
    public DbSet<WorkspaceInvite> WorkspaceInvites => Set<WorkspaceInvite>();
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
    public DbSet<ExternalLogin> ExternalLogins => Set<ExternalLogin>();
    public DbSet<PushDevice> PushDevices => Set<PushDevice>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<RecoveryCode> RecoveryCodes => Set<RecoveryCode>();
    public DbSet<EmailVerificationToken> EmailVerificationTokens => Set<EmailVerificationToken>();
    public DbSet<PasswordResetCode> PasswordResetCodes => Set<PasswordResetCode>();
    public DbSet<MfaResetRequest> MfaResetRequests => Set<MfaResetRequest>();
    public DbSet<PhoneVerificationCode> PhoneVerificationCodes => Set<PhoneVerificationCode>();
    public DbSet<MfaOneTimeCode> MfaOneTimeCodes => Set<MfaOneTimeCode>();
    public DbSet<ConsumedMfaChallenge> ConsumedMfaChallenges => Set<ConsumedMfaChallenge>();
    public DbSet<ActivityLog> ActivityLogs => Set<ActivityLog>();
    public DbSet<AppIntegration> AppIntegrations => Set<AppIntegration>();
    public DbSet<UserActivityGroup> UserActivityGroups => Set<UserActivityGroup>();
    public DbSet<UserActivityEvent> UserActivityEvents => Set<UserActivityEvent>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationRecipient> NotificationRecipients => Set<NotificationRecipient>();
    public DbSet<UserNotification> UserNotifications => Set<UserNotification>();
    public DbSet<NotificationOutboxMessage> NotificationOutboxMessages => Set<NotificationOutboxMessage>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketComment> TicketComments => Set<TicketComment>();
    public DbSet<AppSettings> AppSettings => Set<AppSettings>();
    public DbSet<ChangelogRelease> ChangelogReleases => Set<ChangelogRelease>();
    public DbSet<ChangelogEntry> ChangelogEntries => Set<ChangelogEntry>();
    public DbSet<FeatureSwitch> FeatureSwitches => Set<FeatureSwitch>();
    public DbSet<JobDefinition> JobDefinitions => Set<JobDefinition>();
    public DbSet<JobRun> JobRuns => Set<JobRun>();
    public DbSet<JobRunLog> JobRunLogs => Set<JobRunLog>();
    public DbSet<WebhookSubscription> WebhookSubscriptions => Set<WebhookSubscription>();
    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();
    public DbSet<WebhookDeliveryAttempt> WebhookDeliveryAttempts => Set<WebhookDeliveryAttempt>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<MediaAsset> MediaAssets => Set<MediaAsset>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Case-insensitive text for Users.Email.
        modelBuilder.HasPostgresExtension("citext");

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CoreDbContext).Assembly);

        SeedData(modelBuilder);
    }

    private static void SeedData(ModelBuilder modelBuilder)
    {
        // IMPORTANT: Keep existing seed IDs stable.
        var adminRoleId      = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var userRoleId       = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var defaultWorkspaceId  = Guid.Parse("00000000-0000-0000-0000-000000000010");
        var seedCreatedAt    = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

        // Default workspace
        modelBuilder.Entity<Workspace>().HasData(
            new Workspace
            {
                Id = defaultWorkspaceId,
                Name = "Default Organization",
                CreatedAt = seedCreatedAt,
                CreatedBy = "System"
            });

        // Roles — no seeded SuperAdmin role any more (Phase 19 finishing pass, batch A1):
        // platform operators are Users.IsPlatformAdmin = true instead of a Level-0 role, so
        // role_level = 0 can never be minted or assigned again.
        modelBuilder.Entity<Role>().HasData(
            new Role { Id = adminRoleId,      Name = "Admin",      Description = "Full access administrator", Level = 1, WorkspaceId = null, CreatedAt = seedCreatedAt, CreatedBy = "System" },
            new Role { Id = userRoleId,       Name = "User",       Description = "Standard user", Level = 2, WorkspaceId = null, CreatedAt = seedCreatedAt, CreatedBy = "System" });

        // Permissions
        modelBuilder.Entity<Permission>().HasData(
            PermissionCatalog.All.Select(p => new Permission { Id = p.Id, Name = p.Name, Description = p.Description, CreatedAt = seedCreatedAt, CreatedBy = "System" }));

        // Role permissions
        // users.force-add is deliberately NOT granted to the Admin role: only platform admins (who hold every catalog
        // permission) or a role the platform admin grants it to may create accounts directly in multi mode.
        var adminPermissionIds = PermissionCatalog.All.Where(p => p.Id != PermissionCatalog.Ids.UsersForceAdd).Select(p => p.Id).ToList();
        modelBuilder.Entity<RolePermission>().HasData(
            adminPermissionIds.Select(id => new RolePermission { RoleId = adminRoleId, PermissionId = id }));

        modelBuilder.Entity<RolePermission>().HasData(
            new RolePermission { RoleId = userRoleId, PermissionId = PermissionCatalog.Ids.ChangelogRead });

        // ── Seed system user (for activity group seeding) ─────────────────────────
        var seedUserId = Guid.Parse("00000000-0000-0000-0000-000000000099");
        modelBuilder.Entity<User>().HasData(new User
        {
            Id = seedUserId,
            Email = "seed@system.local",
            FirstName = "Seed",
            LastName = "User",
            PasswordHash = "seed-placeholder",
            LastWorkspaceId = defaultWorkspaceId,
            IsActive = true,
            IsDeleted = false,
            CreatedAt = seedCreatedAt,
            CreatedBy = "System"
        });

        // MfaSettings is its own table now — the seed user's row is seeded separately,
        // keyed by UserId (both its PK and its FK back to Users.Id).
        modelBuilder.Entity<MfaSettings>().HasData(new MfaSettings
        {
            UserId = seedUserId,
            IsTotpMfaEnabled = false,
            TotpSecretEncrypted = null,
            TotpEnabledAt = null,
            PreferredMfaChannel = MfaChannel.Totp,
            IsEmailMfaEnabled = false,
            IsSmsMfaEnabled = false,
            IsWhatsAppMfaEnabled = false,
            IsPushMfaEnabled = false,
            DevicePushToken = null
        });

        // Same shared-key one-to-one pattern as MfaSettings above.
        modelBuilder.Entity<NotificationSettings>().HasData(new NotificationSettings
        {
            UserId = seedUserId,
            Desktop = true,
            UnreadMessageBadge = true,
            Email = "[\"newsAndUpdate\"]",
            NotifyMeAbout = "allActivity"
        });

        // ── User activity groups (20 for seed user) ───────────────────────────────
        SeedUserActivityGroups(modelBuilder, seedUserId, seedCreatedAt);

        // ── App settings singleton — RequireEmailVerification defaults OFF: the starter ships
        //    with a logging-only email sender and no verification UI, so a fresh project has no
        //    way to verify anyone and every IRequireVerifiedEmail command would be dead-locked.
        //    Each project flips it ON via platform-admin PUT /api/v1/settings once a real email
        //    provider and the verify-email screens exist. MfaFeatureEnabled stays ON (TOTP needs
        //    no external provider; dispatch-channel MFA simply can't complete setup until one is
        //    configured). No redeploy required for either. See Plan.md, Resolved Decisions Log, item 18.
        //    Fully qualified below — "AppSettings" as a bare identifier binds to the DbSet
        //    property on this class, not the domain type, since they share the same name.
        modelBuilder.Entity<Core.Domain.Identity.AppSettings>().HasData(new Core.Domain.Identity.AppSettings
        {
            Id = Core.Domain.Identity.AppSettings.SingletonId,
            RequireEmailVerification = false,
            MfaFeatureEnabled = true,
            MfaTotpEnabled = true,
            MfaEmailEnabled = true,
            MfaSmsEnabled = true,
            MfaWhatsAppEnabled = true,
            MfaPushEnabled = true,
            CreatedAt = seedCreatedAt,
            CreatedBy = "System"
        });

        // ── Changelog (demo releases, newest first — matches a typical release history) ────
        SeedChangelog(modelBuilder, seedCreatedAt);
    }

    private static void SeedChangelog(ModelBuilder modelBuilder, DateTimeOffset seedCreatedAt)
    {
        var releases = new[]
        {
            (
                Id: Guid.Parse("00000000-0000-0000-0000-000000001210"),
                Version: "1.3.10",
                ReleasedAt: new DateTimeOffset(2026, 4, 20, 0, 0, 0, TimeSpan.Zero),
                Entries: new[]
                {
                    (Type: ChangelogEntryType.Fixed, Description: "Dependency vulnerabilities")
                }
            ),
            (
                Id: Guid.Parse("00000000-0000-0000-0000-000000001209"),
                Version: "1.3.9",
                ReleasedAt: new DateTimeOffset(2026, 2, 28, 0, 0, 0, TimeSpan.Zero),
                Entries: new[]
                {
                    (Type: ChangelogEntryType.Fixed, Description: "Dependency vulnerabilities")
                }
            ),
            (
                Id: Guid.Parse("00000000-0000-0000-0000-000000001208"),
                Version: "1.3.8",
                ReleasedAt: new DateTimeOffset(2026, 1, 25, 0, 0, 0, TimeSpan.Zero),
                Entries: new[]
                {
                    (Type: ChangelogEntryType.Fixed, Description: "Input group z-index issue"),
                    (Type: ChangelogEntryType.Added, Description: "Carousel component")
                }
            ),
            (
                Id: Guid.Parse("00000000-0000-0000-0000-000000001207"),
                Version: "1.3.7",
                ReleasedAt: new DateTimeOffset(2025, 12, 1, 0, 0, 0, TimeSpan.Zero),
                Entries: new[]
                {
                    (Type: ChangelogEntryType.Fixed, Description: "/ route not redirect automatically."),
                    (Type: ChangelogEntryType.Fixed, Description: "RichTextEditor onBlur issue in IssueBody")
                }
            ),
            (
                Id: Guid.Parse("00000000-0000-0000-0000-000000001206"),
                Version: "1.3.6",
                ReleasedAt: new DateTimeOffset(2025, 10, 30, 0, 0, 0, TimeSpan.Zero),
                Entries: new[]
                {
                    (Type: ChangelogEntryType.Fixed, Description: "Type issue in useInfiniteScroll hook."),
                    (Type: ChangelogEntryType.Fixed, Description: "Order of public route & protected route."),
                    (Type: ChangelogEntryType.Fixed, Description: "npm dependencies vulnerability.")
                }
            ),
            (
                Id: Guid.Parse("00000000-0000-0000-0000-000000001205"),
                Version: "1.3.5",
                ReleasedAt: new DateTimeOffset(2025, 9, 29, 0, 0, 0, TimeSpan.Zero),
                Entries: new[]
                {
                    (Type: ChangelogEntryType.Fixed, Description: "Slider incorrectly working in rtl."),
                    (Type: ChangelogEntryType.Fixed, Description: "SideNav menu border incorrectly aligned in rtl."),
                    (Type: ChangelogEntryType.Fixed, Description: "Landing page side nav closed immediately after opening in mobile view."),
                    (Type: ChangelogEntryType.Fixed, Description: "AI chat history gets cleared when closing the history panel in mobile view"),
                    (Type: ChangelogEntryType.Added, Description: "'lockView' prop to Datepicker & Calendar component to prevent view switching")
                }
            )
        };

        for (var r = 0; r < releases.Length; r++)
        {
            var release = releases[r];
            modelBuilder.Entity<ChangelogRelease>().HasData(new ChangelogRelease
            {
                Id = release.Id,
                Version = release.Version,
                ReleasedAt = release.ReleasedAt,
                CreatedAt = seedCreatedAt,
                CreatedBy = "System"
            });

            for (var e = 0; e < release.Entries.Length; e++)
            {
                var entry = release.Entries[e];
                modelBuilder.Entity<ChangelogEntry>().HasData(new ChangelogEntry
                {
                    Id = Guid.Parse($"00000000-0000-0000-0000-0000000013{r:D1}{e:D1}"),
                    ChangelogReleaseId = release.Id,
                    Type = entry.Type,
                    Description = entry.Description,
                    SortOrder = e
                });
            }
        }
    }

    private static void SeedUserActivityGroups(ModelBuilder modelBuilder, Guid userId, DateTimeOffset seedAt)
    {
        var baseTs = 1751404800L; // 2025-07-01 00:00:00 UTC
        var eventTypes = new[] { "UPDATE-TICKET", "COMMENT", "COMMENT-MENTION", "ASSIGN-TICKET", "ADD-TAGS-TO-TICKET", "CREATE-TICKET" };

        for (var i = 0; i < 20; i++)
        {
            var groupId = Guid.Parse($"00000000-0000-0000-0000-0000000030{i:D2}");
            var groupDate = baseTs - (i * 86400L);

            modelBuilder.Entity<UserActivityGroup>().HasData(
                new UserActivityGroup { Id = groupId, UserId = userId, Date = groupDate });

            var evtCount = (i % 3) + 1;
            for (var j = 0; j < evtCount; j++)
            {
                var evtId = Guid.Parse($"00000000-0000-0000-0000-0000003{i:D2}{j:D3}");
                modelBuilder.Entity<UserActivityEvent>().HasData(new UserActivityEvent
                {
                    Id       = evtId,
                    GroupId  = groupId,
                    Type     = eventTypes[(i + j) % eventTypes.Length],
                    DateTime = groupDate + (j * 3600L),
                    Status   = j % 2,
                    Ticket   = j % 2 == 0 ? $"TICKET-{i + 1}" : null,
                    Comment  = j == 1 ? $"Comment on group {i + 1}" : null,
                    Tags     = null,
                    Files    = null
                });
            }
        }
    }

}
