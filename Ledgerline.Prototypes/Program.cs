using Ledgerline.Prototypes.Components;
using MudBlazor.Services;
using Ledgerline.Prototypes.GeneralLedger;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddMudServices();
// Chinese text for MudBlazor's own chrome (data grid, pagers).
builder.Services.AddTransient<MudBlazor.MudLocalizer, Ledgerline.Prototypes.Components.Shared.ZhMudLocalizer>();
// One in-memory book for everyone; restarting the app reseeds it.

// The append-only G/L, fed through the local API below.
builder.Services.AddSingleton<Ledgerline.Prototypes.GeneralLedger.GlBook>();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping);

var app = builder.Build();
if (!app.Environment.IsDevelopment()) app.UseExceptionHandler("/Error", createScopeForErrors: true);
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();
app.MapStaticAssets();
app.MapGlApi();
app.MapInventoryCostApi();
app.MapFinanceApi();
app.MapPartyCardApi();
app.MapUiApi();
app.MapUiPages();
app.MapUiWrite();
app.MapFinReportApi();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();
