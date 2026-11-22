using Ledgerline.Prototypes.GeneralLedger;

// The backend of the Slint desktop: page descriptions, data, writes and runs under /api/ui (docs/api.md).
var builder = WebApplication.CreateBuilder(args);

// The open company's book, kept in memory and saved to data/book*.json after every write (GlStore).
builder.Services.AddSingleton<GlBook>();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping);

var app = builder.Build();

// The web front end (Web/, built with `npm run build`): served at /, any other path that is not a file or an API gets
// index.html (the page routes live in the browser).
var web = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "..", "Web", "dist"));
if (Directory.Exists(web))
{
    var files = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(web);
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
    app.UseStaticFiles(new StaticFileOptions { FileProvider = files });
    app.MapFallbackToFile("{*path:nonfile:regex(^(?!api/).*$)}", "index.html", new StaticFileOptions
    {
        FileProvider = files,
        // The page itself is never cached, so a new build shows on a plain refresh (its assets have hashed names).
        OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache",
    });
}

app.MapUiApi();
app.MapUiI18n();   // the request's UI language and translated page descriptions (UiI18n.cs)
app.MapUiPages();
app.MapUiWrite();
app.Run();
