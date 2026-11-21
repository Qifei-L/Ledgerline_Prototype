using Ledgerline.Prototypes.GeneralLedger;

// The backend of the Slint desktop: page descriptions, data, writes and runs under /api/ui (docs/api.md).
var builder = WebApplication.CreateBuilder(args);

// The open company's book, kept in memory and saved to data/book*.json after every write (GlStore).
builder.Services.AddSingleton<GlBook>();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping);

var app = builder.Build();
app.MapUiApi();
app.MapUiI18n();   // the request's UI language and translated page descriptions (UiI18n.cs)
app.MapUiPages();
app.MapUiWrite();
app.Run();
