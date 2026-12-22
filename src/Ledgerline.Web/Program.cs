using System.Globalization;
using System.Net;
using Ledgerline.Modules;
using Ledgerline.Modules.Iam;
using Ledgerline.Web.Features.Foundation;
using Ledgerline.Web.Features.Gl;
using Ledgerline.Web.Features.Iam;
using Ledgerline.Web.Features.Reporting;
using Ledgerline.Web.Features.Finance;
using Ledgerline.Web.Features.Trade;
using Ledgerline.Web.Features.SupplyChain;
using Ledgerline.Web.Features.Operations;
using Ledgerline.Web.Shared;
using Ledgerline.Web.Shell;
using Microsoft.AspNetCore.HttpOverrides;
using MudBlazor;
using MudBlazor.Services;

var builder = WebApplication.CreateBuilder(args);

var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(port))
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    var proxies = builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>();
    if (proxies is { Length: > 0 })
    {
        foreach (var raw in proxies)
        {
            if (IPAddress.TryParse(raw, out var ip))
                options.KnownProxies.Add(ip);
        }
    }
    var networks = builder.Configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>();
    if (networks is { Length: > 0 })
    {
        foreach (var raw in networks)
        {
            if (System.Net.IPNetwork.TryParse(raw, out var net))
                options.KnownIPNetworks.Add(net);
        }
    }
    if (proxies is not { Length: > 0 } && networks is not { Length: > 0 })
    {
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    }
});

builder.Services.AddResponseCompression(opts => opts.EnableForHttps = true);
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddMudServices(config =>
{
    config.SnackbarConfiguration.PositionClass = Defaults.Classes.Position.BottomRight;
    config.SnackbarConfiguration.VisibleStateDuration = 3000;
});
builder.Services.AddTransient<MudLocalizer, MudLocalizerL>();
builder.Services.AddLedgerlineCoreAndModules(builder.Configuration);
builder.Services.AddSingleton<INavContributor, GlNav>();
builder.Services.AddSingleton<INavContributor, FoundationNav>();
builder.Services.AddSingleton<INavContributor, IamNav>();
builder.Services.AddSingleton<INavContributor, ReportingNav>();
builder.Services.AddSingleton<INavContributor, FinanceNav>();
builder.Services.AddSingleton<INavContributor, TradeNav>();
builder.Services.AddSingleton<INavContributor, SupplyChainNav>();
builder.Services.AddSingleton<INavContributor, OperationsNav>();
builder.Services.AddSingleton<NavRegistry>();
builder.Services.AddScoped<SessionState>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var iam = scope.ServiceProvider.GetRequiredService<IamService>();
    await iam.EnsureInitializedAsync();
    await DemoBookOperationalSeeder.EnsureDemoOperationalDataAsync(scope.ServiceProvider);
}

app.UseForwardedHeaders();
app.UseResponseCompression();

if (!app.Environment.IsDevelopment())
    app.UseExceptionHandler("/Error", createScopeForErrors: true);

app.Use(async (ctx, next) =>
{
    var lang = ctx.Request.Cookies["ll.lang"] == "zh" ? "zh" : "en";
    var ci = CultureInfo.GetCultureInfo(lang);
    CultureInfo.CurrentCulture = ci;
    CultureInfo.CurrentUICulture = ci;
    await next();
});

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.UseDomainErrorHandling();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.UseStaticFiles();
app.MapStaticAssets();
if (app.Environment.IsDevelopment()) app.MapOpenApi();
app.MapLedgerlineApi();
app.MapUiAuthEndpoints();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();
