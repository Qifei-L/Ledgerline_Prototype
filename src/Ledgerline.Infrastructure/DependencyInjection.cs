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
    /// 只注册基础设施自己的适配器（内存存储、令牌、邮件、PDF、日志、汇率源等）；应用层服务由宿主组装。
    public static IServiceCollection AddLedgerlineInfrastructure(
        this IServiceCollection services,
        string? dataDirectory = null)
    {
        // 管理库：组织、用户、角色、成员、账套登记、令牌、审计、偏好、设备、任务队列
        // 存储方式由 Ledgerline:Store 选：json（默认，内存 + 文件快照，和以前一样）或 postgres（Ledgerline:Postgres:ConnectionString）。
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

        // 账套库：账本本身 + 各业务模块的账套内存储
        services.AddSingleton<IBookStore>(sp =>
        {
            if (StoreMode.IsDirect(sp) && int.TryParse(sp.GetService<Microsoft.Extensions.Configuration.IConfiguration>()?["Ledgerline:Direct:SetupCacheBooks"], out var cap) && cap > 0)
                DirectBookStore.SetupCacheBooks = cap;   // 设置缓存最多留多少个账套（默认 32）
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
        // 整本账套的生命周期（复制、重置、备份、恢复、改码、删）：postgres 模式带上所有模块表，其余模式什么都不做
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

        // 平台里原来放在服务内存里的状态：备份、数据驻留、开发发件箱（运行日志在下面的运行时部分）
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

        // Files blob backend (Memory or LocalDisk); postgres 模式下"Memory"换成账套库里的 file_blob 表，LocalDisk 照旧
        services.AddSingleton<IBlobStorage>(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<LedgerlineRuntimeOptions>>().Value;
            if (opts.BlobMode == BlobBackendMode.LocalDisk)
                return new LocalDiskBlobStorage(opts.BlobDirectory);
            return StoreMode.IsPostgres(sp)
                ? new PostgresBlobStorage(sp.GetRequiredService<PgDatabase>())
                : new InMemoryBlobStorage();
        });

        // 汇率源：加一个来源 = Platform/BuiltInRateSourceProviders.cs 里写一个类 + 这里注册一行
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
        // 遥测：请求路径只更新内存；postgres 模式下后台每 60 秒把状态写进管理库、启动时读回来（TelemetryFlushWorker）
        services.AddStore<ITelemetryStore, InMemoryTelemetryStore, PostgresTelemetryStore>();
        services.AddSingleton<InMemoryTelemetryCollector>();
        services.AddSingleton<ITelemetryCollector>(sp => sp.GetRequiredService<InMemoryTelemetryCollector>());
        services.AddHostedService<TelemetryFlushWorker>();

        return services;
    }
}
