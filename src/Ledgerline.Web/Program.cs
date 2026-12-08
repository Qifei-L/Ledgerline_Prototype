using Ledgerline.Api;
using Ledgerline.Infrastructure;
using Ledgerline.Web.Components;
using Ledgerline.Web.Services;
using Radzen;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddRadzenComponents();

// Layered Ledgerline ERP core (Domain + Application + Platform Auth/JWT/RBAC/Multi-Book/Preferences + Storage)
builder.Services.AddLedgerlineCore(configuration: builder.Configuration);
builder.Services.AddScoped<WebSessionState>();
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping);

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.UseLedgerlinePlatform();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapLedgerlineApi();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
