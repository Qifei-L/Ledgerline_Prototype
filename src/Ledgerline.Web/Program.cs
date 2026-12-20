using System.Globalization;
using Ledgerline.Modules;
using Ledgerline.Modules.Iam;
using Ledgerline.Web.Features.Foundation;
using Ledgerline.Web.Features.Gl;
using Ledgerline.Web.Features.Iam;
using Ledgerline.Web.Shared;
using Ledgerline.Web.Shell;
using MudBlazor;
using MudBlazor.Services;

var builder = WebApplication.CreateBuilder(args);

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
builder.Services.AddSingleton<NavRegistry>();
builder.Services.AddScoped<SessionState>();
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping);

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var iam = scope.ServiceProvider.GetRequiredService<IamService>();
    await iam.EnsureInitializedAsync();
}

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

app.UseDomainErrorHandling();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapOpenApi();
app.MapLedgerlineApi();
app.MapUiAuthEndpoints();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();
