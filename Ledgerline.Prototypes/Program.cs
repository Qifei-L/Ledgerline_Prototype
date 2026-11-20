using Ledgerline.Prototypes.Components;
using Ledgerline.Prototypes.InventoryBuckets;
using MudBlazor.Services;
using Ledgerline.Prototypes.GeneralLedger;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddMudServices();
// One in-memory book for everyone; restarting the app reseeds it.
builder.Services.AddSingleton<Book>();
// The append-only G/L, fed through the local API below.
builder.Services.AddSingleton<Ledgerline.Prototypes.GeneralLedger.GlBook>();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping);

var app = builder.Build();
if (!app.Environment.IsDevelopment()) app.UseExceptionHandler("/Error", createScopeForErrors: true);
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();
app.MapStaticAssets();
app.MapGlApi();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();
