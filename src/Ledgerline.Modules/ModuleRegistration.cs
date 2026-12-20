using Ledgerline.Core.Events;
using Ledgerline.Core.Persistence;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Iam;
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
    public static IServiceCollection AddLedgerlineCoreAndModules(this IServiceCollection services, IConfiguration config)
    {
        var connStr = config["Ledgerline:Postgres"]
            ?? Environment.GetEnvironmentVariable("LEDGERLINE_PG")
            ?? "Host=127.0.0.1;Port=5432;Database=ledgerline_v2;Username=postgres;Password=postgres";

        // Core Infrastructure
        services.AddSingleton(new PersistenceOptions { ConnectionString = connStr });
        services.AddSingleton(new TokenOptions
        {
            SigningKey = config["Ledgerline:SigningKey"] ?? "ledgerline-dev-signing-key-change-in-production-32bytes!"
        });
        services.AddSingleton<IPasswordHashService, Pbkdf2PasswordHashService>();
        services.AddSingleton<IEventBus, InProcessEventBus>();
        services.AddSingleton<TokenService>();

        // Modular EF Core model configurers, schema initializers & book seeders
        services.AddSingleton<IManagementModelConfigurer, IamDbConfig>();
        services.AddSingleton<IBookModelConfigurer, FoundationDbConfig>();
        services.AddSingleton<IBookModelConfigurer, GlDbConfig>();
        services.AddSingleton<IBookSchemaInitializer, GlImmutabilityInitializer>();
        services.AddSingleton<IBookDataSeeder, FoundationBookSeeder>();
        services.AddSingleton<IBookDataSeeder, GlBookSeeder>();
        services.AddSingleton<IBookContextFactory, PostgresBookContextFactory>();

        // L1 Platform Modules
        services.AddScoped<IamService>();
        services.AddScoped<FoundationService>();

        // L2 General Ledger Module
        services.AddScoped<GlSetupService>();
        services.AddScoped<GlAccountService>();
        services.AddScoped<CurrencyService>();
        services.AddScoped<DimensionService>();
        services.AddScoped<VoucherService>();
        services.AddScoped<GlReversalService>();
        services.AddScoped<GlClosingService>();
        services.AddScoped<GlReportService>();
        services.AddScoped<GlReadStore>();

        // Auth (Cookie for Blazor UI + Bearer JWT for API/AI)
        services.AddCascadingAuthenticationState();
        services.AddAuthentication(o => o.DefaultScheme = AuthSchemes.Policy)
            .AddPolicyScheme(AuthSchemes.Policy, null, o => o.ForwardDefaultSelector = ctx =>
                ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Headers.ContainsKey("Authorization")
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
        services.AddOpenApi();
        return services;
    }

    public static IEndpointRouteBuilder MapLedgerlineApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1");
        api.MapIamEndpoints();

        BookCallerResolver resolveCaller = (ctx, bookSlug, ct) =>
            ctx.RequestServices.GetRequiredService<IamService>()
                .ResolveCallerBySlugAsync(ctx.RequireUserId(), bookSlug, ct);

        var book = api.MapGroup("/books/{bookSlug}").RequireAuthorization();
        book.MapFoundationEndpoints(resolveCaller);
        book.MapGlEndpoints(resolveCaller);
        return app;
    }
}
