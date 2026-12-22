using Ledgerline.Core.Events;
using Ledgerline.Core.Persistence;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Approval;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gateway;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Iam;
using Ledgerline.Modules.Journals;
using Ledgerline.Modules.Notifications;
using Ledgerline.Modules.Tax;
using Ledgerline.Modules.Bank;
using Ledgerline.Modules.Assets;
using Ledgerline.Modules.Inventory;
using Ledgerline.Modules.Pricing;
using Ledgerline.Modules.Wms;
using Ledgerline.Modules.Sales;
using Ledgerline.Modules.Purchases;
using Ledgerline.Modules.Resources;
using Ledgerline.Modules.Projects;
using Ledgerline.Modules.Mfg;
using Ledgerline.Modules.Service;
using Ledgerline.Modules.PaymentRecon;
using Ledgerline.Modules.Reporting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Ledgerline.Modules;

public static class ModuleRegistration
{
    private sealed class DapperDateOnlyTypeHandler : Dapper.SqlMapper.TypeHandler<DateOnly>
    {
        public override void SetValue(System.Data.IDbDataParameter parameter, DateOnly value)
        {
            parameter.DbType = System.Data.DbType.Date;
            parameter.Value = value;
        }

        public override DateOnly Parse(object value) => value switch
        {
            DateOnly d => d,
            DateTime dt => DateOnly.FromDateTime(dt),
            string s => DateOnly.Parse(s),
            _ => DateOnly.FromDateTime(Convert.ToDateTime(value))
        };
    }

    static ModuleRegistration()
    {
        Dapper.SqlMapper.AddTypeHandler(new DapperDateOnlyTypeHandler());
    }


    private static string NormalizePostgresConnectionString(string raw)
    {
        if (!raw.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) &&
            !raw.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
            return raw;

        var uri = new Uri(raw);
        var userInfo = uri.UserInfo.Split(':', 2);
        var builder = new Npgsql.NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = uri.AbsolutePath.TrimStart('/'),
            Username = userInfo.Length > 0 ? Uri.UnescapeDataString(userInfo[0]) : string.Empty,
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : string.Empty,
            Pooling = true
        };
        return builder.ConnectionString;
    }

    public static IServiceCollection AddLedgerlineCoreAndModules(this IServiceCollection services, IConfiguration config)
    {
        var rawConnStr = config["Ledgerline:Postgres"]
            ?? Environment.GetEnvironmentVariable("LEDGERLINE_PG")
            ?? Environment.GetEnvironmentVariable("DATABASE_PRIVATE_URL")
            ?? Environment.GetEnvironmentVariable("DATABASE_URL")
            ?? "Host=127.0.0.1;Port=5432;Database=ledgerline_v2;Username=postgres;Password=postgres";
        var connStr = NormalizePostgresConnectionString(rawConnStr);

        // Core Infrastructure
        services.AddSingleton(new PersistenceOptions { ConnectionString = connStr });
        var configuredSigningKey = config["Ledgerline:SigningKey"] ?? Environment.GetEnvironmentVariable("LEDGERLINE_SIGNING_KEY");
        if (string.IsNullOrWhiteSpace(configuredSigningKey))
        {
            var aspEnv = config["ASPNETCORE_ENVIRONMENT"] ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
            if (string.Equals(aspEnv, "Production", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Ledgerline:SigningKey / LEDGERLINE_SIGNING_KEY must be set in Production.");
            configuredSigningKey = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        }
        services.AddSingleton(new TokenOptions { SigningKey = configuredSigningKey });
        services.AddHttpClient();
        services.AddSingleton<IPasswordHashService, Pbkdf2PasswordHashService>();
        services.AddSingleton<IEventBus, InProcessEventBus>();
        services.AddSingleton<TokenService>();

        // Modular EF Core model configurers, schema initializers & book seeders
        services.AddSingleton<IManagementModelConfigurer, IamDbConfig>();
        services.AddSingleton<IManagementModelConfigurer, IamApiKeyDbConfig>();
        services.AddSingleton<IManagementModelConfigurer, GatewayManagementDbConfig>();
        services.AddSingleton<IBookModelConfigurer, ApprovalDbConfig>();
        services.AddSingleton<IBookModelConfigurer, ApprovalExtendedDbConfig>();
        services.AddSingleton<IBookModelConfigurer, FoundationDbConfig>();
        services.AddSingleton<IBookModelConfigurer, FoundationParityDbConfig>();
        services.AddSingleton<IBookModelConfigurer, PlatformToolsDbConfig>();
        services.AddSingleton<IBookModelConfigurer, TradeSetupDbConfig>();
        services.AddSingleton<IBookModelConfigurer, PlatformCollaborationDbConfig>();
        services.AddSingleton<IBookModelConfigurer, RustSetupParityDbConfig>();
        services.AddSingleton<IBookModelConfigurer, GlDbConfig>();
        services.AddSingleton<IBookModelConfigurer, GlDeferralDbConfig>();
        services.AddSingleton<IBookModelConfigurer, GlAnalysisDbConfig>();
        services.AddSingleton<IBookModelConfigurer, GlExtendedDbConfig>();
        services.AddSingleton<IBookModelConfigurer, JournalsDbConfig>();
        services.AddSingleton<IBookModelConfigurer, TaxDbConfig>();
        services.AddSingleton<IBookModelConfigurer, TaxExtendedDbConfig>();
        services.AddSingleton<IBookModelConfigurer, TaxParityDbConfig>();
        services.AddSingleton<IBookModelConfigurer, BankDbConfig>();
        services.AddSingleton<IBookModelConfigurer, AssetsDbConfig>();
        services.AddSingleton<IBookModelConfigurer, AssetsExtendedDbConfig>();
        services.AddSingleton<IBookModelConfigurer, InventoryDbConfig>();
        services.AddSingleton<IBookModelConfigurer, InventoryCatalogDbConfig>();
        services.AddSingleton<IBookModelConfigurer, InventoryMasterExtDbConfig>();
        services.AddSingleton<IBookModelConfigurer, PricingDbConfig>();
        services.AddSingleton<IBookModelConfigurer, WmsDbConfig>();
        services.AddSingleton<IBookModelConfigurer, SalesDbConfig>();
        services.AddSingleton<IBookModelConfigurer, SalesTradeExtDbConfig>();
        services.AddSingleton<IBookModelConfigurer, SalesAdvancedDbConfig>();
        services.AddSingleton<IBookModelConfigurer, SalesPartnerAndArDbConfig>();
        services.AddSingleton<IBookModelConfigurer, SalesMasterExtDbConfig>();
        services.AddSingleton<IBookModelConfigurer, PurchasesDbConfig>();
        services.AddSingleton<IBookModelConfigurer, PurchasesTradeExtDbConfig>();
        services.AddSingleton<IBookModelConfigurer, PurchasesAdvancedDbConfig>();
        services.AddSingleton<IBookModelConfigurer, PurchasesPartnerAndApDbConfig>();
        services.AddSingleton<IBookModelConfigurer, PurchasesMasterExtDbConfig>();
        services.AddSingleton<IBookModelConfigurer, ResourcesDbConfig>();
        services.AddSingleton<IBookModelConfigurer, ProjectsDbConfig>();
        services.AddSingleton<IBookModelConfigurer, ProjectsPostingGroupDbConfig>();
        services.AddSingleton<IBookModelConfigurer, MfgDbConfig>();
        services.AddSingleton<IBookModelConfigurer, MfgAssemblyDbConfig>();
        services.AddSingleton<IBookModelConfigurer, ServiceDbConfig>();
        services.AddSingleton<IBookModelConfigurer, PaymentReconDbConfig>();
        services.AddSingleton<IBookSchemaInitializer, GlImmutabilityInitializer>();
        services.AddSingleton<IBookDataSeeder, FoundationBookSeeder>();
        services.AddSingleton<IBookDataSeeder, RustSetupBookSeeder>();
        services.AddSingleton<IBookDataSeeder, GlBookSeeder>();
        services.AddSingleton<IBookContextFactory, PostgresBookContextFactory>();

        // L1 Platform Modules
        services.AddScoped<IamService>();
        services.AddScoped<IamApiKeyService>();
        services.AddScoped<IApiKeyValidator>(sp => sp.GetRequiredService<IamApiKeyService>());
        services.AddSingleton<GatewayService>();
        services.AddScoped<ApprovalService>();
        services.AddScoped<ApprovalExtendedService>();
        services.AddScoped<FoundationService>();
        services.AddScoped<FoundationParityService>();
        services.AddScoped<PlatformToolsService>();
        services.AddScoped<TradeSetupService>();
        services.AddScoped<PlatformCollaborationService>();
        services.AddScoped<RustSetupParityService>();

        // L2-L5 Modules
        services.AddScoped<GlSetupService>();
        services.AddScoped<GlAccountService>();
        services.AddScoped<CurrencyService>();
        services.AddScoped<DimensionService>();
        services.AddScoped<VoucherService>();
        services.AddScoped<JournalsParityService>();
        services.AddScoped<GlDeferralService>();
        services.AddScoped<GlAnalysisService>();
        services.AddScoped<GlExtendedService>();
        services.AddScoped<TaxService>();
        services.AddScoped<TaxExtendedService>();
        services.AddScoped<TaxParityService>();
        services.AddScoped<BankService>();
        services.AddScoped<BankParityService>();
        services.AddScoped<AssetsService>();
        services.AddScoped<AssetsExtendedService>();
        services.AddScoped<InventoryService>();
        services.AddScoped<InventoryCatalogAndAnalyticsService>();
        services.AddScoped<InventoryParityService>();
        services.AddScoped<InventoryMasterExtService>();
        services.AddScoped<PricingService>();
        services.AddScoped<WmsService>();
        services.AddScoped<WmsOptimizationService>();
        services.AddScoped<SalesService>();
        services.AddScoped<SalesTradeExtService>();
        services.AddScoped<SalesAdvancedService>();
        services.AddScoped<SalesPartnerAndArService>();
        services.AddScoped<SalesParityService>();
        services.AddScoped<SalesMasterExtService>();
        services.AddScoped<PurchasesService>();
        services.AddScoped<PurchasesTradeExtService>();
        services.AddScoped<PurchasesAdvancedService>();
        services.AddScoped<PurchasesPartnerAndApService>();
        services.AddScoped<PurchasesParityService>();
        services.AddScoped<PurchasesMasterExtService>();
        services.AddScoped<ResourcesService>();
        services.AddScoped<ProjectsService>();
        services.AddScoped<ProjectsAnalyticsAndBillingService>();
        services.AddScoped<ProjectsPostingGroupService>();
        services.AddScoped<MfgService>();
        services.AddScoped<MfgPlanningService>();
        services.AddScoped<MfgAssemblyService>();
        services.AddScoped<ServiceManagementService>();
        services.AddScoped<ServiceOperationsExtService>();
        services.AddScoped<PaymentReconService>();
        services.AddScoped<ReportingService>();
        services.AddScoped<ExtendedSqlReportingService>();
        services.AddScoped<ReportingParityService>();
        services.AddScoped<FindEntriesAuditService>();
        services.AddScoped<BulkAndConfigService>();
        services.AddScoped<PostingGroupBootstrapService>();
        services.AddScoped<GlobalSearchService>();
        services.AddScoped<GlClosingService>();
        services.AddScoped<GlOperationsService>();
        services.AddScoped<GlReportService>();
        services.AddScoped<GlReadStore>();

        // Auth (Cookie for Blazor UI + Bearer JWT / API Key for API/AI)
        services.AddCascadingAuthenticationState();
        services.AddAuthentication(o => o.DefaultScheme = AuthSchemes.Policy)
            .AddPolicyScheme(AuthSchemes.Policy, null, o => o.ForwardDefaultSelector = ctx =>
                ctx.Request.Path.StartsWithSegments("/api") ||
                ctx.Request.Headers.ContainsKey("Authorization") ||
                ctx.Request.Headers.ContainsKey("X-Api-Key")
                    ? AuthSchemes.Bearer
                    : AuthSchemes.Cookie)
            .AddScheme<AuthenticationSchemeOptions, BearerAuthHandler>(AuthSchemes.Bearer, null)
            .AddCookie(AuthSchemes.Cookie, o =>
            {
                o.Cookie.Name = "ll.ui";
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Lax;
                o.LoginPath = "/login";
                o.ExpireTimeSpan = TimeSpan.FromHours(12);
                o.SlidingExpiration = true;
            });

        services.AddAuthorization();
        services.ConfigureHttpJsonOptions(o => o.SerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles);
        services.AddOpenApi();
        return services;
    }

    public static IEndpointRouteBuilder MapLedgerlineApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1");
        api.MapIamEndpoints();
        api.MapIamApiKeyEndpoints();
        api.MapNotificationsEndpoints();
        api.MapGatewayEndpoints();

        BookCallerResolver resolveCaller = async (ctx, bookSlug, ct) =>
            (await ctx.RequestServices.GetRequiredService<IamService>()
                .ResolveCallerBySlugAsync(ctx.RequireUserId(), bookSlug, ct)) is var caller
            && string.Equals(ctx.User.FindFirst("read_only")?.Value, "true", StringComparison.OrdinalIgnoreCase)
                ? caller with { ReadOnly = true }
                : caller;

        var book = api.MapGroup("/books/{bookSlug}").RequireAuthorization();
        book.MapApprovalEndpoints((ctx, slug, ct) => resolveCaller(ctx, slug, ct));
        book.MapApprovalExtendedEndpoints((ctx, slug, ct) => resolveCaller(ctx, slug, ct));
        book.MapFoundationEndpoints(resolveCaller);
        book.MapFoundationParityEndpoints(resolveCaller);
        book.MapPlatformToolsEndpoints(resolveCaller);
        book.MapTradeSetupEndpoints(resolveCaller);
        book.MapPlatformCollaborationEndpoints(resolveCaller);
        book.MapRustSetupParityEndpoints(resolveCaller);
        book.MapGlEndpoints(resolveCaller);
        book.MapGlDeferralEndpoints(resolveCaller);
        book.MapGlAnalysisEndpoints(resolveCaller);
        book.MapGlExtendedEndpoints(resolveCaller);
        book.MapJournalsEndpoints(resolveCaller);
        book.MapJournalsParityEndpoints(resolveCaller);
        book.MapTaxEndpoints(resolveCaller);
        book.MapTaxExtendedEndpoints(resolveCaller);
        book.MapTaxParityEndpoints(resolveCaller);
        book.MapBankEndpoints(resolveCaller);
        book.MapBankParityEndpoints(resolveCaller);
        book.MapAssetsEndpoints(resolveCaller);
        book.MapAssetsExtendedEndpoints(resolveCaller);
        book.MapInventoryEndpoints(resolveCaller);
        book.MapInventoryCatalogAndAnalyticsEndpoints(resolveCaller);
        book.MapInventoryParityEndpoints(resolveCaller);
        book.MapInventoryMasterExtEndpoints(resolveCaller);
        book.MapPricingEndpoints(resolveCaller);
        book.MapWmsEndpoints(resolveCaller);
        book.MapWmsAdvancedEndpoints(resolveCaller);
        book.MapSalesEndpoints(resolveCaller);
        book.MapSalesTradeExtEndpoints(resolveCaller);
        book.MapSalesAdvancedEndpoints(resolveCaller);
        book.MapSalesPartnerAndArEndpoints(resolveCaller);
        book.MapSalesParityEndpoints(resolveCaller);
        book.MapSalesMasterExtEndpoints(resolveCaller);
        book.MapPurchasesEndpoints(resolveCaller);
        book.MapPurchasesTradeExtEndpoints(resolveCaller);
        book.MapPurchasesAdvancedEndpoints(resolveCaller);
        book.MapPurchasesPartnerAndApEndpoints(resolveCaller);
        book.MapPurchasesParityEndpoints(resolveCaller);
        book.MapPurchasesMasterExtEndpoints(resolveCaller);
        book.MapResourcesEndpoints(resolveCaller);
        book.MapProjectsEndpoints(resolveCaller);
        book.MapProjectsAdvancedEndpoints(resolveCaller);
        book.MapProjectsPostingGroupEndpoints(resolveCaller);
        book.MapMfgEndpoints(resolveCaller);
        book.MapMfgAdvancedEndpoints(resolveCaller);
        book.MapMfgAssemblyEndpoints(resolveCaller);
        book.MapServiceEndpoints(resolveCaller);
        book.MapServiceAdvancedEndpoints(resolveCaller);
        book.MapPaymentReconEndpoints(resolveCaller);
        book.MapReportingEndpoints(resolveCaller);
        book.MapExtendedSqlReportingEndpoints(resolveCaller);
        book.MapReportingParityEndpoints(resolveCaller);
        book.MapBulkAndConfigEndpoints(resolveCaller);
        book.MapPostingGroupBootstrapEndpoints(resolveCaller);
        book.MapGlobalSearchEndpoints(resolveCaller);
        return app;
    }
}
