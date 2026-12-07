using Ledgerline.Api;
using Ledgerline.Infrastructure;
using Ledgerline.Web.Components;
using Radzen;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddRadzenComponents();

// Layered Ledgerline ERP core (Domain + Application + Infrastructure)
builder.Services.AddLedgerlineCore();
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping);

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.UseAntiforgery();
app.MapStaticAssets();
app.MapLedgerlineApi();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
