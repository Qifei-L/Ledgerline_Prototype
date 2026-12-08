using Ledgerline.Application.Ai;
using Ledgerline.Application.Banking;
using Ledgerline.Application.BcConfig;
using Ledgerline.Application.Books;
using Ledgerline.Application.Files;
using Ledgerline.Application.FixedAssets;
using Ledgerline.Application.Governance;
using Ledgerline.Application.Inventory;
using Ledgerline.Application.Manufacturing;
using Ledgerline.Application.Platform;
using Ledgerline.Application.Projects;
using Ledgerline.Application.Query;
using Ledgerline.Application.Reporting;
using Ledgerline.Application.Service;
using Ledgerline.Application.TradeExt;
using Ledgerline.Application.Wms;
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
using Ledgerline.Infrastructure.Templates;
using Ledgerline.Infrastructure.TradeExt;
using Ledgerline.Infrastructure.Upgrades;
using Ledgerline.Infrastructure.Wms;
using Ledgerline.Prototypes.Demo;
using Ledgerline.Prototypes.GeneralLedger;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Ledgerline.Infrastructure;

public static class DependencyInjection
{
    /// Registers the layered Ledgerline ERP stack (Domain + Application + Platform Auth/Multi-Book/RBAC/Preferences + Storage).
    public static IServiceCollection AddLedgerlineCore(
        this IServiceCollection services,
        string? dataDirectory = null,
        IConfiguration? configuration = null)
    {
        // Book & accounting core
        services.AddSingleton<IBookStore>(_ => new JsonBookStore(dataDirectory));
        services.AddSingleton<ICompanyCatalog, BuiltInCompanyCatalog>();
        services.AddSingleton<GlBook>();
        services.AddSingleton<IBookSession, BookSession>();

        // Platform options (JWT + Auth enforcement + Runtime Config)
        if (configuration != null)
        {
            services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
            services.Configure<PlatformOptions>(configuration.GetSection(PlatformOptions.SectionName));
            services.Configure<LedgerlineRuntimeOptions>(configuration.GetSection(LedgerlineRuntimeOptions.SectionName));
        }
        else
        {
            services.Configure<JwtOptions>(_ => { });
            services.Configure<PlatformOptions>(_ => { });
            services.Configure<LedgerlineRuntimeOptions>(opts =>
            {
                if (!string.IsNullOrWhiteSpace(dataDirectory))
                    opts.DataDirectory = dataDirectory;
            });
        }

        // Security & token services
        services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        services.AddSingleton<IJwtTokenService, JwtTokenService>();

        // Platform stores (in-memory implementations; swap to PostgreSQL repositories later without changing Domain/Application)
        services.AddSingleton<IBookRegistryStore, InMemoryBookRegistryStore>();
        services.AddSingleton<IUserStore, InMemoryUserStore>();
        services.AddSingleton<IRoleStore, InMemoryRoleStore>();
        services.AddSingleton<IMembershipStore, InMemoryMembershipStore>();
        services.AddSingleton<IRefreshTokenStore, InMemoryRefreshTokenStore>();
        services.AddSingleton<IUserPreferenceStore, InMemoryUserPreferenceStore>();
        services.AddSingleton<IAuthAuditStore, InMemoryAuthAuditStore>();

        // Platform application services
        services.AddSingleton<AccessControlService>();
        services.AddSingleton<MultiBookManager>();
        services.AddSingleton<UserPreferenceService>();
        services.AddSingleton<AuthService>();
        services.AddSingleton<PlatformSeeder>();
        services.AddSingleton<BcConfigService>();
        services.AddSingleton<IUserPostingWindowProvider>(sp => sp.GetRequiredService<BcConfigService>());
        services.AddSingleton<IBookPrePostValidator>(sp => sp.GetRequiredService<BcConfigService>());
        services.AddSingleton<BookCommandExecutor>();
        // BC 设置服务给统一入口提供过账前校验，自己又经统一入口读写：延迟取入口，免得构造时互相等。
        services.AddSingleton(sp => new Lazy<BookCommandExecutor>(sp.GetRequiredService<BookCommandExecutor>));
        // 界面的登录会话（每个 Blazor 连接一份）
        services.AddScoped<UserSession>();
        // 各模块的应用层：界面和 API 都从这里读写
        services.AddSingleton<InventoryApp>();
        services.AddSingleton<Ledgerline.Application.Trade.TradeApp>();
        services.AddSingleton<Ledgerline.Application.Trade.NotesApp>();
        services.AddSingleton<Ledgerline.Application.Ledger.LedgerApp>();
        services.AddSingleton<Ledgerline.Application.Ledger.SetupApp>();
        services.AddSingleton<Ledgerline.Application.Ledger.AnalysisApp>();
        services.AddSingleton<Ledgerline.Application.Ledger.TaxApp>();
        services.AddSingleton<Ledgerline.Application.Ledger.FinanceApp>();
        services.AddSingleton<Ledgerline.Application.Ledger.PartyCardApp>();
        services.AddSingleton<Ledgerline.Application.Ledger.FinReportApp>();
        services.AddSingleton<Ledgerline.Application.Ledger.FeatureSwitchApp>();

        // P0 Governance (No. Series + Approval Workflow)
        services.AddSingleton<INoSeriesStore, InMemoryNoSeriesStore>();
        services.AddSingleton<IApprovalStore, InMemoryApprovalStore>();
        services.AddSingleton<NumberingService>();
        services.AddSingleton<ApprovalService>();
        services.AddSingleton<GovernanceApp>();
        services.AddSingleton<InfraGovernanceApp>();
        services.AddSingleton<Ledgerline.Application.Reporting.PrintApp>();
        services.AddSingleton<DomainEventsApp>();
        services.AddSingleton(sp => ActivatorUtilities.CreateInstance<InfraRuntimeApp>(
            sp, sp.GetRequiredService<IOptions<LedgerlineRuntimeOptions>>().Value));

        // P0 Banking (MT940 / OFX / CAMT.053 / CSV Import + Auto-Match)
        services.AddSingleton<IBankImportStore, InMemoryBankImportStore>();
        services.AddSingleton<IPaymentMatchStore, InMemoryPaymentMatchStore>();
        services.AddSingleton<BankImportAndMatchService>();

        // P0 Fixed Assets (FA Books, Depreciation, Reclassification, Insurance, Disposal)
        services.AddSingleton<IFixedAssetStore, InMemoryFixedAssetStore>();
        services.AddSingleton<FixedAssetService>();

        // P0 Files, Document History & Standard Reporting Export (supports Memory or LocalDisk blob backend)
        services.AddSingleton<IBlobStorage>(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<LedgerlineRuntimeOptions>>().Value;
            return opts.BlobMode == BlobBackendMode.LocalDisk
                ? new LocalDiskBlobStorage(opts.BlobDirectory)
                : new InMemoryBlobStorage();
        });
        services.AddSingleton<IFileAttachmentStore, InMemoryFileAttachmentStore>();
        services.AddSingleton<IDocumentHistoryStore, InMemoryDocumentHistoryStore>();
        services.AddSingleton<FileCenterService>();
        services.AddSingleton<DocumentHistoryService>();
        services.AddSingleton<StandardReportService>();

        // P1 Localization (zh-CN / km-KH / en-US), Exchange Rate Sources & Starter Packs
        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<IRateSourceProvider, NbcRateSourceProvider>();
        services.AddSingleton<IRateSourceProvider, EcbRateSourceProvider>();
        services.AddSingleton<IRateSourceProvider, BotRateSourceProvider>();
        services.AddSingleton<IRateSourceProvider, PbocRateSourceProvider>();
        services.AddSingleton<RateSourceService>();
        services.AddSingleton<StarterPackService>();

        // P1 Organizations, Personal API Tokens, Sync Devices, Domain Event Bus & Background Jobs
        services.AddSingleton<IOrgStore, InMemoryOrgStore>();
        services.AddSingleton<IApiTokenStore, InMemoryApiTokenStore>();
        services.AddSingleton<ISyncDeviceStore, InMemorySyncDeviceStore>();
        services.AddSingleton<IJobQueueStore, InMemoryJobQueueStore>();
        services.AddSingleton<IDomainEventBus, ChannelDomainEventBus>();
        services.AddSingleton<OrgAndTokenService>();
        services.AddSingleton<JobSchedulerService>();
        services.AddHostedService<LedgerlineJobWorker>();

        // P1 Global Search & Unified Table Query Protocol
        services.AddSingleton<DatasetQueryService>();
        services.AddSingleton<GlobalSearchService>();

        // P1 AI, 19 Declarative Accounting Skills, Receipt Text Extraction & MCP Dispatcher
        services.AddSingleton<AccountingSkillsService>();
        services.AddSingleton<McpDispatcherService>();
        services.AddSingleton<ILlmClient, ConfigurableLlmClient>();
        services.AddSingleton<ITextExtractor, HeuristicTextExtractor>();

        // P2 Advanced Trade & Procurement (Blanket, Requisition, Drop-Ship, Tiered Pricing, CopyDoc, Undo)
        services.AddSingleton<ITradeExtStore, InMemoryTradeExtStore>();
        services.AddSingleton<TradeExtService>();

        // P2 Advanced Warehouse WMS (Bins, Activities, Two-Step Transfer Orders, Inventory Revaluation)
        services.AddSingleton<IWmsStore, InMemoryWmsStore>();
        services.AddSingleton<WmsService>();

        // P2 Projects (WBS, 4 WIP Methods + G/L Bridge) & Resources (Usage, Utilization)
        services.AddSingleton<IProjectAndResourceStore, InMemoryProjectAndResourceStore>();
        services.AddSingleton<ProjectAndResourceService>();

        // P2 Manufacturing (BOM, WorkCenter, Routing, StdCost, MRP, Shopfloor, Subcontract) & After-Sales Service
        services.AddSingleton<IManufacturingStore, InMemoryManufacturingStore>();
        services.AddSingleton<ManufacturingService>();
        services.AddSingleton<IServiceManagementStore, InMemoryServiceManagementStore>();
        services.AddSingleton<ServiceManagementService>();

        // Infrastructure — Runtime & Data (Secrets, Book Clock, Backups, Residency, Embedded PG, Upgrades & Rolling Logs)
        services.AddSingleton<ISecretProvider, ChainedSecretProvider>();
        services.AddSingleton<IBookClock, BookTimeZoneClock>();
        services.AddSingleton<ISnapshotUpgradeRunner, SnapshotUpgradeRunner>();
        services.AddSingleton<IBackupService, InMemorySnapshotBackupService>();
        services.AddSingleton<IDataResidencyService, InMemoryDataResidencyService>();
        services.AddSingleton<IEmbeddedDatabaseManager, LocalEmbeddedPgManager>();
        services.AddSingleton<IRuntimeLogStore, InMemoryRuntimeLogStore>();
        services.AddSingleton<ILoggerProvider, DailyRollingFileLoggerProvider>();

        // Infrastructure — Mail & Scenarios, Spreadsheet Batch Import, PDF Renderer & RapidStart Config Packages
        services.AddSingleton<InMemoryOutboxMailSender>();
        services.AddSingleton<IMailSender, SmtpMailSender>();
        services.AddSingleton<IEmailService, EmailService>();
        services.AddSingleton<ISpreadsheetImporter, SpreadsheetImporter>();
        services.AddSingleton<IPdfRenderer, HtmlAndHeadlessPdfRenderer>();
        services.AddSingleton<IConfigPackageService, RapidStartConfigPackageService>();
        services.AddSingleton<InfraIoApp>();

        // Infrastructure — Notifications, Retention Policies, Webhooks & Telemetry
        services.AddSingleton<INotificationService, InMemoryNotificationService>();
        services.AddSingleton<IRetentionPolicyService, InMemoryRetentionPolicyService>();
        services.AddSingleton<IWebhookService, InMemoryWebhookService>();
        services.AddSingleton<ITelemetryCollector, InMemoryTelemetryCollector>();

        // ASP.NET Core Bearer JWT authentication + authorization
        services.AddAuthentication(LedgerlineAuthSchemes.Bearer)
            .AddScheme<AuthenticationSchemeOptions, BearerJwtAuthenticationHandler>(LedgerlineAuthSchemes.Bearer, _ => { });
        services.AddAuthorization();

        return services;
    }

    /// Initializes platform seed data, activates event subscribers & telemetry, and enables auth middleware.
    public static WebApplication UseLedgerlinePlatform(this WebApplication app)
    {
        app.Services.GetRequiredService<PlatformSeeder>().EnsureSeeded();
        // Eagerly activate DomainEventBus subscribers (Notifications + Webhooks)
        _ = app.Services.GetRequiredService<INotificationService>();
        _ = app.Services.GetRequiredService<IWebhookService>();
        app.UseLedgerlineTelemetry();
        app.UseAuthentication();
        app.UseAuthorization();
        return app;
    }
}
