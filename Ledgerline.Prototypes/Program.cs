using Ledgerline.Api;
using Ledgerline.Infrastructure;
using Ledgerline.Prototypes.Components;
using MudBlazor.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddMudServices();
builder.Services.AddScoped<Ledgerline.Prototypes.Components.Shared.DocNavPopup>();
// 页面读写账套的唯一入口（经统一入口：权限、锁、保存、审计）。
builder.Services.AddScoped<Ledgerline.Prototypes.Components.Shared.UiBook>();
// Chinese text for MudBlazor's own chrome (data grid, pagers).
builder.Services.AddTransient<MudBlazor.MudLocalizer, Ledgerline.Prototypes.Components.Shared.ZhMudLocalizer>();

// Layered Ledgerline ERP core (Domain + Application + Infrastructure)
builder.Services.AddLedgerlineCore();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping);

var app = builder.Build();
if (!app.Environment.IsDevelopment()) app.UseExceptionHandler("/Error", createScopeForErrors: true);
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseLedgerlinePlatform();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapLedgerlineApi();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();
