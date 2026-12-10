using Ledgerline.Api;
using Ledgerline.Prototypes.Composition;
using Ledgerline.Prototypes.Components;
using Ledgerline.Prototypes.Components.Shared;
using MudBlazor.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddMudServices();
builder.Services.AddScoped<Ledgerline.Prototypes.Components.Shared.DocNavPopup>();
// The only entry through which pages read and write the book (through the unified entry: permissions, lock, saving, audit).
builder.Services.AddScoped<Ledgerline.Prototypes.Components.Shared.UiBook>();
// Text for MudBlazor's own chrome (data grid, pagers) follows the chosen language.
builder.Services.AddTransient<MudBlazor.MudLocalizer, Ledgerline.Prototypes.Components.Shared.MudLocalizerL>();

// Layered Ledgerline ERP core (Domain + Application + Infrastructure)
builder.Services.AddLedgerlineCore();
// Sign-in: pages use a cookie, while the API (/api, or requests with an Authorization header) still only accepts tokens, so a cookie cannot open the API.
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddAuthentication(o => o.DefaultScheme = UiAuth.Pick)
    .AddPolicyScheme(UiAuth.Pick, null, o => o.ForwardDefaultSelector = ctx =>
        ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Headers.ContainsKey("Authorization")
            ? Ledgerline.Api.Platform.LedgerlineAuthSchemes.Bearer : UiAuth.Cookie)
    .AddCookie(UiAuth.Cookie, o =>
    {
        o.Cookie.Name = "ll.ui";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.LoginPath = "/login";
        o.ExpireTimeSpan = TimeSpan.FromHours(12);
        o.SlidingExpiration = true;
        o.Events.OnValidatePrincipal = UiAuth.Validate;
    });
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping);

var app = builder.Build();
if (!app.Environment.IsDevelopment()) app.UseExceptionHandler("/Error", createScopeForErrors: true);
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
UiLang.Add(app);   // request localization first: every later step (API messages, pages) runs in the chosen language
app.UseLedgerlinePlatform();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapLedgerlineApi();
UiAuth.Map(app);
UiLang.Map(app);
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();
