using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Ai;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Banking;
using Ledgerline.Domain.Files;
using Ledgerline.Domain.FixedAssets;
using Ledgerline.Domain.Manufacturing;
using Ledgerline.Domain.Numbering;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Projects;
using Ledgerline.Domain.Service;
using Ledgerline.Domain.TradeExt;
using Ledgerline.Domain.Wms;
using Ledgerline.Infrastructure.Ai;
using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.Abstractions.ManagementStore;
using Ledgerline.Infrastructure.BookStore;
using Ledgerline.Infrastructure.ManagementStore;
using Ledgerline.Infrastructure.Governance;
using Ledgerline.Infrastructure.IO;
using Ledgerline.Infrastructure.Logging;
using Ledgerline.Infrastructure.Mail;
using Ledgerline.Infrastructure.Platform;
using Ledgerline.Infrastructure.Postgres;
using Ledgerline.Infrastructure.Runtime;
using Ledgerline.Infrastructure.Upgrades;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Ledgerline.Infrastructure;

public static class DependencyInjection
{
    /// Registers only the infrastructure's own adapters (in-memory stores, tokens, mail, PDF, logging, rate sources etc.); application layer services are assembled by the host.
    public static IServiceCollection AddLedgerlineInfrastructure(
        this IServiceCollection services,
        string? dataDirectory = null)
    {
        // Management database: organizations, users, roles, members, book registry, tokens, audit, preferences, devices, job queue
        // The storage mode is chosen by Ledgerline:Store: json (default, memory + file snapshot, as before) or postgres (Ledgerline:Postgres:ConnectionString).
        services.AddSingleton(sp => new PgDatabase(sp));
        services.AddSingleton<PgAppSettings>();
        services.AddStore<IBookRegistryStore, InMemoryBookRegistryStore, PostgresBookRegistryStore>();
        services.AddStore<IUserStore, InMemoryUserStore, PostgresUserStore>();
        services.AddStore<IRoleStore, InMemoryRoleStore, PostgresRoleStore>();
        services.AddStore<IMembershipStore, InMemoryMembershipStore, PostgresMembershipStore>();
        services.AddStore<IRefreshTokenStore, InMemoryRefreshTokenStore, PostgresRefreshTokenStore>();
        services.AddStore<IUserPreferenceStore, InMemoryUserPreferenceStore, PostgresUserPreferenceStore>();
        services.AddStore<IAuthAuditStore, InMemoryAuthAuditStore, PostgresAuthAuditStore>();
        services.AddStore<IOrgStore, InMemoryOrgStore, PostgresOrgStore>();
        services.AddStore<IApiTokenStore, InMemoryApiTokenStore, PostgresApiTokenStore>();
        services.AddStore<ISyncDeviceStore, InMemorySyncDeviceStore, PostgresSyncDeviceStore>();
        services.AddStore<IJobQueueStore, InMemoryJobQueueStore, PostgresJobQueueStore>();

        // Book database: the ledger itself + the in-book stores of each business module
        services.AddSingleton<IBookStore>(sp =>
        {
            if (StoreMode.IsDirect(sp) && int.TryParse(sp.GetService<Microsoft.Extensions.Configuration.IConfiguration>()?["Ledgerline:Direct:SetupCacheBooks"], out var cap) && cap > 0)
                DirectBookStore.SetupCacheBooks = cap;   // How many books the setup cache keeps at most (default 32)
            return StoreMode.IsDirect(sp)
                ? new DirectBookStore(sp.GetRequiredService<PgDatabase>(), sp.GetRequiredService<PgAppSettings>(), "current_company")
                : StoreMode.IsPostgres(sp)
                    ? new PostgresBookStore(sp.GetRequiredService<PgDatabase>(), sp.GetRequiredService<PgAppSettings>(), "current_company")
                    : new JsonBookStore(dataDirectory);
        });
        services.AddSingleton<IBookStoreFactory>(sp => StoreMode.IsDirect(sp)
            ? new DirectBookStoreFactory(sp.GetRequiredService<PgDatabase>())
            : StoreMode.IsPostgres(sp)
                ? new PostgresBookStoreFactory(sp.GetRequiredService<PgDatabase>())
                : new NoBookStoreFactory());
        // The lifecycle of a whole book (copy, reset, backup, restore, change code, delete): postgres mode brings all module tables, other modes do nothing
        services.AddSingleton<IBookLifecycleStore>(sp => StoreMode.IsPostgres(sp)
            ? new PostgresBookLifecycle(sp.GetRequiredService<PgDatabase>(), sp.GetRequiredService<IBlobStorage>())
            : new NoBookLifecycleStore());
        services.AddStore<INoSeriesStore,InMemoryNoSeriesStore, PostgresNoSeriesStore>();
        services.AddStore<IApprovalStore, InMemoryApprovalStore, PostgresApprovalStore>();
        services.AddStore<IBankImportStore, InMemoryBankImportStore, PostgresBankImportStore>();
        services.AddStore<IPaymentMatchStore, InMemoryPaymentMatchStore, PostgresPaymentMatchStore>();
        services.AddStore<IFixedAssetStore, InMemoryFixedAssetStore, PostgresFixedAssetStore>();
        services.AddStore<IFileAttachmentStore, InMemoryFileAttachmentStore, PostgresFileAttachmentStore>();
        services.AddStore<IDocumentHistoryStore, InMemoryDocumentHistoryStore, PostgresDocumentHistoryStore>();
        services.AddStore<ITradeExtStore, InMemoryTradeExtStore, PostgresTradeExtStore>();
        services.AddStore<IWmsStore, InMemoryWmsStore, PostgresWmsStore>();
        services.AddStore<IProjectAndResourceStore, InMemoryProjectAndResourceStore, PostgresProjectAndResourceStore>();
        services.AddStore<IManufacturingStore, InMemoryManufacturingStore, PostgresManufacturingStore>();
        services.AddStore<IServiceManagementStore, InMemoryServiceManagementStore, PostgresServiceManagementStore>();

        // State that the platform used to keep in service memory: backups, data residency, the development outbox (the runtime log is in the runtime part below)
        services.AddStore<IBackupStore, InMemoryBackupStore, PostgresBackupStore>();
        services.AddStore<IResidencyStore, InMemoryResidencyStore, PostgresResidencyStore>();
        services.AddStore<IOutboxMailStore, MemoryOutboxMailStore, PostgresOutboxMailStore>();
        services.AddStore<INotificationStore, InMemoryNotificationStore, PostgresNotificationStore>();
        services.AddStore<IRetentionPolicyStore, InMemoryRetentionPolicyStore, PostgresRetentionPolicyStore>();
        services.AddStore<IRetentionPurgeStore, InMemoryRetentionPurgeStore, PostgresRetentionPurgeStore>();
        services.AddStore<IWebhookStore, InMemoryWebhookStore, PostgresWebhookStore>();
        services.AddStore<ISecretVaultStore, InMemorySecretVaultStore, PostgresSecretVaultStore>();
        services.AddStore<IEmailStore, InMemoryEmailStore, PostgresEmailStore>();
        services.AddStore<IMcpTicketStore, InMemoryMcpTicketStore, PostgresMcpTicketStore>();
        services.AddStore<IBcConfigStore, InMemoryBcConfigStore, PostgresBcConfigStore>();

        // Security & token services
        services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        services.AddSingleton<IJwtTokenService, JwtTokenService>();

        // Files blob backend (Memory or LocalDisk); in postgres mode "Memory" is replaced by the file_blob table in the book database, LocalDisk as before
        services.AddSingleton<IBlobStorage>(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<LedgerlineRuntimeOptions>>().Value;
            if (opts.BlobMode == BlobBackendMode.LocalDisk)
                return new LocalDiskBlobStorage(opts.BlobDirectory);
            return StoreMode.IsPostgres(sp)
                ? new PostgresBlobStorage(sp.GetRequiredService<PgDatabase>())
                : new InMemoryBlobStorage();
        });

        // Rate sources: adding a source = writing a class in Platform/BuiltInRateSourceProviders.cs + one registration line here
        services.AddSingleton<IRateSourceProvider, FrankfurterRateSourceProvider>();

        // Domain event bus & background job worker
        services.AddSingleton<IDomainEventBus, ChannelDomainEventBus>();
        services.AddHostedService<LedgerlineJobWorker>();

        // AI: receipt text extraction
        services.AddSingleton<ITextExtractor, HeuristicTextExtractor>();

        // Runtime & Data (Secrets, Book Clock, Embedded PG, Upgrades & Rolling Logs)
        services.AddSingleton<ISecretProvider, ChainedSecretProvider>();
        services.AddSingleton<IBookClock, BookTimeZoneClock>();
        services.AddSingleton<ISnapshotUpgradeRunner, SnapshotUpgradeRunner>();
        services.AddSingleton<IEmbeddedDatabaseManager, LocalEmbeddedPgManager>();
        services.AddSingleton<IRuntimeLogStore>(sp => StoreMode.IsPostgres(sp)
            ? ActivatorUtilities.CreateInstance<PostgresRuntimeLogStore>(sp)
            : ActivatorUtilities.CreateInstance<InMemoryRuntimeLogStore>(sp));
        services.AddSingleton<ILoggerProvider, DailyRollingFileLoggerProvider>();

        // Mail & PDF
        services.AddSingleton<InMemoryOutboxMailSender>();
        services.AddSingleton<IMailSender, SmtpMailSender>();
        services.AddSingleton<IPdfRenderer, HtmlAndHeadlessPdfRenderer>();

        // Notifications, Retention Policies, Webhooks & Telemetry
        services.AddSingleton<INotificationService, InMemoryNotificationService>();
        services.AddSingleton<IRetentionPolicyService, InMemoryRetentionPolicyService>();
        services.AddSingleton<IWebhookService, InMemoryWebhookService>();
        // Telemetry: the request path only updates memory; in postgres mode the background writes the state to the management database every 60 seconds and reads it back at startup (TelemetryFlushWorker)
        services.AddStore<ITelemetryStore, InMemoryTelemetryStore, PostgresTelemetryStore>();
        services.AddSingleton<InMemoryTelemetryCollector>();
        services.AddSingleton<ITelemetryCollector>(sp => sp.GetRequiredService<InMemoryTelemetryCollector>());
        services.AddHostedService<TelemetryFlushWorker>();

        return services;
    }
}
