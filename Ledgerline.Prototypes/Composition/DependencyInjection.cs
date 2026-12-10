using Ledgerline.Api.Platform;
using Ledgerline.Application.Ai;
using Ledgerline.Application.Banking;
using Ledgerline.Application.BcConfig;
using Ledgerline.Application.Bulk;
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
using Ledgerline.Application.Templates;
using Ledgerline.Application.TradeExt;
using Ledgerline.Application.Wms;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Ai;
using Ledgerline.Domain.Platform;
using Ledgerline.Infrastructure;
using Ledgerline.Infrastructure.Ai;
using Ledgerline.Infrastructure.Platform;
using Ledgerline.Application.Seeding;
using Ledgerline.Domain.GeneralLedger;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Ledgerline.Prototypes.Composition;

/// The host's assembly point: connects the domain, the application layer, the infrastructure adapters and the HTTP pipeline.
public static class DependencyInjection
{
    /// Registers the layered Ledgerline ERP stack (Domain + Application + Platform Auth/Multi-Book/RBAC/Preferences + Storage).
    public static IServiceCollection AddLedgerlineCore(
        this IServiceCollection services,
        string? dataDirectory = null,
        IConfiguration? configuration = null)
    {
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

        // Infrastructure adapters (in-memory stores, tokens, mail, PDF, logging, rate sources, ...)
        services.AddLedgerlineInfrastructure(dataDirectory);

        // Book & accounting core
        services.AddSingleton<ICompanyCatalog, BuiltInCompanyCatalog>();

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
        // The BC setup service gives the unified entry its pre-posting checks, and itself reads and writes through the unified entry: the entry is fetched lazily, so they do not wait for each other at construction.
        services.AddSingleton(sp => new Lazy<BookCommandExecutor>(sp.GetRequiredService<BookCommandExecutor>));
        // The UI's sign-in session (one per Blazor connection)
        services.AddScoped<UserSession>();
        // The application layer of each module: the UI and the API both read and write from here
        services.AddSingleton<InventoryApp>();
        services.AddSingleton<Ledgerline.Application.Trade.TradeApp>();
        services.AddSingleton<Ledgerline.Application.Trade.NotesApp>();
        services.AddSingleton<Ledgerline.Application.Ledger.LedgerApp>();
        services.AddSingleton<Ledgerline.Application.Ledger.SetupApp>();
        services.AddSingleton<Ledgerline.Application.Ledger.AnalysisApp>();
        services.AddSingleton<Ledgerline.Application.Ledger.TaxApp>();
        services.AddSingleton<Ledgerline.Application.Ledger.FinanceApp>();
        services.AddSingleton<Ledgerline.Application.Ledger.BankDocsApp>();
        services.AddSingleton<Ledgerline.Application.Ledger.DeferralApp>();
        services.AddSingleton<Ledgerline.Application.Ledger.PostedDocApp>();
        services.AddSingleton<Ledgerline.Application.Ledger.PartyCardApp>();
        services.AddSingleton<Ledgerline.Application.Ledger.FinReportApp>();
        services.AddSingleton<Ledgerline.Application.Ledger.FeatureSwitchApp>();

        // P0 Governance (No. Series + Approval Workflow)
        services.AddSingleton<NumberingService>();
        services.AddSingleton<ApprovalService>();
        // Approval is hooked onto the pre-write hook of the unified entry: for writes that declared an approval check, approval is confirmed before the command runs.
        services.AddSingleton<IBookPreWriteHook, ApprovalPreWriteHook>();
        services.AddSingleton<GovernanceApp>();
        services.AddSingleton<InfraGovernanceApp>();
        services.AddSingleton<InfraIoApp>();
        services.AddSingleton<Ledgerline.Application.Reporting.PrintApp>();
        services.AddSingleton<Ledgerline.Application.Reporting.OutputAuditApp>();
        services.AddSingleton<DomainEventsApp>();
        services.AddSingleton(sp => ActivatorUtilities.CreateInstance<InfraRuntimeApp>(
            sp, sp.GetRequiredService<IOptions<LedgerlineRuntimeOptions>>().Value));

        // P0 Banking (MT940 / OFX / CAMT.053 / CSV Import + Auto-Match)
        services.AddSingleton<BankImportAndMatchService>();

        // P0 Fixed Assets (FA Books, Depreciation, Reclassification, Insurance, Disposal)
        services.AddSingleton<FixedAssetService>();

        // P0 Files, Document History & Standard Reporting Export
        services.AddSingleton<FileCenterService>();
        services.AddSingleton<DocumentHistoryService>();
        services.AddSingleton<StandardReportService>();

        // P1 Localization (zh-CN / km-KH / en-US), Exchange Rate Sources & Starter Packs
        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<RateSourceService>();
        services.AddSingleton<StarterPackService>();

        // P1 Organizations, Personal API Tokens, Sync Devices & Background Jobs
        services.AddSingleton<OrgAndTokenService>();
        services.AddSingleton<OrgConsoleService>();
        services.AddSingleton<JobSchedulerService>();
        services.AddSingleton<IJobRunner>(sp => sp.GetRequiredService<JobSchedulerService>());

        // P1 Global Search & Unified Table Query Protocol
        services.AddSingleton<DatasetQueryService>();
        services.AddSingleton<GlobalSearchService>();

        // P1 AI, 19 Declarative Accounting Skills & MCP Dispatcher
        services.AddSingleton<AccountingSkillsService>();
        services.AddSingleton<McpDispatcherService>();
        // With Ai:Endpoint + Ai:ApiKey configured it uses the external model; without them it uses the local development answers.
        services.AddSingleton<ILlmClient>(sp =>
        {
            var config = sp.GetRequiredService<IConfiguration>();
            return ConfigurableLlmClient.IsConfiguredIn(config)
                ? new ConfigurableLlmClient(config)
                : ActivatorUtilities.CreateInstance<LocalDevLlmClient>(sp);
        });

        // P2 Advanced Trade & Procurement (Blanket, Requisition, Drop-Ship, Tiered Pricing, CopyDoc, Undo)
        services.AddSingleton<TradeExtService>();

        // P2 Advanced Warehouse WMS (Bins, Activities, Two-Step Transfer Orders, Inventory Revaluation)
        services.AddSingleton<WmsService>();

        // P2 Projects (WBS, 4 WIP Methods + G/L Bridge) & Resources (Usage, Utilization)
        services.AddSingleton<ProjectAndResourceService>();

        // P2 Manufacturing (BOM, WorkCenter, Routing, StdCost, MRP, Shopfloor, Subcontract) & After-Sales Service
        services.AddSingleton<ManufacturingService>();
        services.AddSingleton<ServiceManagementService>();

        // Backups & Residency
        services.AddSingleton<IBackupService, InMemorySnapshotBackupService>();
        services.AddSingleton<IDataResidencyService, InMemoryDataResidencyService>();

        // Email scenarios, Spreadsheet Batch Import & RapidStart Config Packages
        services.AddSingleton<IEmailService, EmailService>();
        services.AddSingleton<ISpreadsheetImporter, SpreadsheetImporter>();
        services.AddSingleton<IConfigPackageService, RapidStartConfigPackageService>();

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
