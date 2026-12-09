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
using Ledgerline.Infrastructure.Banking;
using Ledgerline.Infrastructure.Files;
using Ledgerline.Infrastructure.FixedAssets;
using Ledgerline.Infrastructure.Governance;
using Ledgerline.Infrastructure.IO;
using Ledgerline.Infrastructure.Logging;
using Ledgerline.Infrastructure.Mail;
using Ledgerline.Infrastructure.Operations;
using Ledgerline.Infrastructure.Persistence;
using Ledgerline.Infrastructure.Platform;
using Ledgerline.Infrastructure.Projects;
using Ledgerline.Infrastructure.Runtime;
using Ledgerline.Infrastructure.TradeExt;
using Ledgerline.Infrastructure.Upgrades;
using Ledgerline.Infrastructure.Wms;
using Ledgerline.Prototypes.GeneralLedger;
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
        services.AddSingleton<IBookRegistryStore, InMemoryBookRegistryStore>();
        services.AddSingleton<IUserStore, InMemoryUserStore>();
        services.AddSingleton<IRoleStore, InMemoryRoleStore>();
        services.AddSingleton<IMembershipStore, InMemoryMembershipStore>();
        services.AddSingleton<IRefreshTokenStore, InMemoryRefreshTokenStore>();
        services.AddSingleton<IUserPreferenceStore, InMemoryUserPreferenceStore>();
        services.AddSingleton<IAuthAuditStore, InMemoryAuthAuditStore>();
        services.AddSingleton<IOrgStore, InMemoryOrgStore>();
        services.AddSingleton<IApiTokenStore, InMemoryApiTokenStore>();
        services.AddSingleton<ISyncDeviceStore, InMemorySyncDeviceStore>();
        services.AddSingleton<IJobQueueStore, InMemoryJobQueueStore>();

        // 账套库：账本本身 + 各业务模块的账套内存储
        services.AddSingleton<IBookStore>(_ => new JsonBookStore(dataDirectory));
        services.AddSingleton<INoSeriesStore, InMemoryNoSeriesStore>();
        services.AddSingleton<IApprovalStore, InMemoryApprovalStore>();
        services.AddSingleton<IBankImportStore, InMemoryBankImportStore>();
        services.AddSingleton<IPaymentMatchStore, InMemoryPaymentMatchStore>();
        services.AddSingleton<IFixedAssetStore, InMemoryFixedAssetStore>();
        services.AddSingleton<IFileAttachmentStore, InMemoryFileAttachmentStore>();
        services.AddSingleton<IDocumentHistoryStore, InMemoryDocumentHistoryStore>();
        services.AddSingleton<ITradeExtStore, InMemoryTradeExtStore>();
        services.AddSingleton<IWmsStore, InMemoryWmsStore>();
        services.AddSingleton<IProjectAndResourceStore, InMemoryProjectAndResourceStore>();
        services.AddSingleton<IManufacturingStore, InMemoryManufacturingStore>();
        services.AddSingleton<IServiceManagementStore, InMemoryServiceManagementStore>();

        // Security & token services
        services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        services.AddSingleton<IJwtTokenService, JwtTokenService>();

        // Files blob backend (Memory or LocalDisk)
        services.AddSingleton<IBlobStorage>(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<LedgerlineRuntimeOptions>>().Value;
            return opts.BlobMode == BlobBackendMode.LocalDisk
                ? new LocalDiskBlobStorage(opts.BlobDirectory)
                : new InMemoryBlobStorage();
        });

        // Exchange rate sources
        services.AddSingleton<IRateSourceProvider, NbcRateSourceProvider>();
        services.AddSingleton<IRateSourceProvider, EcbRateSourceProvider>();
        services.AddSingleton<IRateSourceProvider, BotRateSourceProvider>();
        services.AddSingleton<IRateSourceProvider, PbocRateSourceProvider>();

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
        services.AddSingleton<IRuntimeLogStore, InMemoryRuntimeLogStore>();
        services.AddSingleton<ILoggerProvider, DailyRollingFileLoggerProvider>();

        // Mail & PDF
        services.AddSingleton<InMemoryOutboxMailSender>();
        services.AddSingleton<IMailSender, SmtpMailSender>();
        services.AddSingleton<IPdfRenderer, HtmlAndHeadlessPdfRenderer>();

        // Notifications, Retention Policies, Webhooks & Telemetry
        services.AddSingleton<INotificationService, InMemoryNotificationService>();
        services.AddSingleton<IRetentionPolicyService, InMemoryRetentionPolicyService>();
        services.AddSingleton<IWebhookService, InMemoryWebhookService>();
        services.AddSingleton<ITelemetryCollector, InMemoryTelemetryCollector>();

        return services;
    }
}
