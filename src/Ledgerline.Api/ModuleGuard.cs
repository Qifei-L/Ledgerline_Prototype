using System.Text.RegularExpressions;
using Ledgerline.Application.Platform;
using Ledgerline.Prototypes.GeneralLedger;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Ledgerline.Api;

/// 模块开关 at the API: a request to the routes of a module the book has turned off is refused (400) before it reaches
/// the endpoint. Posting is also refused in the domain (GlBook), so this only stops the module's own pages of data early.
static class ModuleGuard
{
    /// /api/books/{bookId}/{segment}/...
    static readonly Dictionary<string, BookModule> BookScoped = new(StringComparer.OrdinalIgnoreCase)
    {
        ["mfg"] = BookModule.Manufacturing, ["service"] = BookModule.Service, ["wms"] = BookModule.Warehouse,
        ["fixed-assets"] = BookModule.FixedAssets, ["projects"] = BookModule.Projects, ["resources"] = BookModule.Projects,
        ["approvals"] = BookModule.Approvals, ["trade-ext"] = BookModule.Trade, ["bank"] = BookModule.BankRec,
    };

    /// /api/{segment}/... (the book from X-Book-Id / X-Book-Code or the query).
    static readonly Dictionary<string, BookModule> Legacy = new(StringComparer.OrdinalIgnoreCase)
    {
        ["orders"] = BookModule.Trade, ["price-lines"] = BookModule.Trade, ["receipts"] = BookModule.Trade, ["shipments"] = BookModule.Trade,
        ["credit-memos"] = BookModule.Trade, ["debit-notes"] = BookModule.Trade, ["return-orders"] = BookModule.Trade,
        ["return-receipts"] = BookModule.Trade, ["return-shipments"] = BookModule.Trade,
        ["boms"] = BookModule.Manufacturing, ["assemblies"] = BookModule.Manufacturing,
        ["phys-counts"] = BookModule.Inventory, ["item-charges"] = BookModule.Inventory, ["inventory"] = BookModule.Inventory,
        ["bank-reconciliations"] = BookModule.BankRec,
    };

    static readonly Regex BookPath = new(@"^/api/books/(\d+)/([^/]+)", RegexOptions.Compiled);
    static readonly Regex ApiPath = new(@"^/api/([^/]+)", RegexOptions.Compiled);

    public static async Task Check(HttpContext http, Func<Task> next)
    {
        var path = http.Request.Path.Value ?? "";
        int? bookId = null;
        BookModule? module = null;
        if (BookPath.Match(path) is { Success: true } b)
        {
            bookId = int.Parse(b.Groups[1].Value);
            if (BookScoped.TryGetValue(b.Groups[2].Value, out var m)) module = m;
        }
        else if (ApiPath.Match(path) is { Success: true } a && Legacy.TryGetValue(a.Groups[1].Value, out var m))
            module = m;

        if (module is { } mod)
        {
            var books = http.RequestServices.GetRequiredService<MultiBookManager>();
            GlBook? gl = null;
            // A book that can't be resolved here is left to the endpoint, which reports it in its own words.
            try { gl = bookId is { } id ? books.GetLiveBook(id) : books.ResolveBook(PlatformHttp.ReadBookId(http), PlatformHttp.ReadBookCode(http)).Book; }
            catch (Exception) { gl = null; }
            if (gl != null)
            {
                bool on;
                lock (gl) on = gl.M.ModuleOn(mod);
                if (!on)
                {
                    http.Response.StatusCode = StatusCodes.Status400BadRequest;
                    await http.Response.WriteAsJsonAsync(new { error = $"本账套没有启用「{mod.Text()}」模块（在设置 · 模块开关里打开）", code = "module_off" });
                    return;
                }
            }
        }
        await next();
    }
}
