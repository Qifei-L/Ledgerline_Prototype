using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

/// Page descriptions for the Slint desktop: every page is data (UiPages/pages/{id}.json), loaded from disk on request,
/// so a page changes by editing its file — no recompile, no client release. The client caches each description by `version`.
///
/// Personalisation (designed, not built yet): a role or user stores only its differences in
/// UiPages/overrides/{role-or-user}/{pageId}.json, addressed by the `key` every column, filter, tab, field, FactBox and action has:
///   { "basedOn": "<version>", "patch": { "columns.vatRegNo": { "importance": "promoted" }, "factboxes.aging": null },
///     "order": { "columns": ["no", "name", "balance"] } }
/// The served description = base + patches in order (role, then user); `version` then hashes base and patches together.
public static class UiPages
{
    record Loaded(DateTime Stamp, JsonObject Json, string Version);

    static readonly Dictionary<string, Loaded> Cache = new();
    static string _dir = "";
    static readonly System.Text.Json.JsonSerializerOptions Relaxed = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// The menu's module order after 首页; a module a page names that is not here comes after these.
    static readonly string[] Modules = ["总账", "应收", "应付", "银行", "存货", "税务", "设置"];

    static string FileOf(string id) => Path.Combine(_dir, "pages", id + ".json");

    /// One description, re-read when its file changed. Null when there is no such page.
    public static (JsonObject Json, string Version)? Get(string id)
    {
        if (id.Any(ch => !(char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_'))) return null;
        var file = FileOf(id);
        if (!File.Exists(file)) return null;
        var stamp = File.GetLastWriteTimeUtc(file);
        lock (Cache)
        {
            if (Cache.TryGetValue(id, out var c) && c.Stamp == stamp) return (c.Json, c.Version);
            var bytes = File.ReadAllBytes(file);
            var json = JsonNode.Parse(bytes) as JsonObject ?? throw new ArgumentException($"页面描述 {id} 不是一个对象");
            var version = Convert.ToHexString(SHA256.HashData(bytes))[..12].ToLowerInvariant();
            json["id"] = id;
            json["version"] = version;
            Cache[id] = new Loaded(stamp, json, version);
            return (json, version);
        }
    }

    static IEnumerable<string> AllIds() => Directory.Exists(Path.Combine(_dir, "pages"))
        ? Directory.GetFiles(Path.Combine(_dir, "pages"), "*.json").Select(f => Path.GetFileNameWithoutExtension(f)).Order()
        : [];

    /// The page a menu path (and query) belongs to, for links between pages: "/gl/entries?doc=X" → ("gl.entries", { doc: X }).
    public static (string Page, Dictionary<string, string> Params)? PageOfHref(string href)
    {
        var (path, query) = href.Split('?', 2) is var p && p.Length == 2 ? (p[0], p[1]) : (href, "");
        foreach (var id in AllIds())
        {
            if (Get(id) is not { } d || d.Json["path"]?.GetValue<string>() != path) continue;
            var ps = query.Split('&', StringSplitOptions.RemoveEmptyEntries).Select(kv => kv.Split('=', 2))
                .ToDictionary(kv => kv[0], kv => kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : "");
            return (id, ps);
        }
        return null;
    }

    /// Modules → groups → items. The menu is the pages that place themselves in it ("menu": { module, group, groupOrder, order });
    /// a page without `menu` is reached only through links.
    static object Nav()
    {
        var versions = new Dictionary<string, string>();
        foreach (var id in AllIds())
            if (Get(id) is { } d) versions[id] = d.Version;
        int Num(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : 0;
        // "menu" is the page's home; "alsoIn" lists more places it shows (e.g. the journals under 银行 → 录入, as BC's Cash Management).
        var placed = AllIds().Select(id => (Id: id, D: Get(id))).Where(x => x.D?.Json["menu"] is JsonObject)
            .SelectMany(x => new[] { x.D!.Value.Json["menu"] }.Concat(x.D!.Value.Json["alsoIn"] as JsonArray ?? [])
                .OfType<JsonObject>().Select(m => (x.Id, Json: x.D!.Value.Json, Menu: m)))
            .Select(x => (x.Id, x.Json, Module: x.Menu["module"]?.GetValue<string>() ?? "", Group: x.Menu["group"]?.GetValue<string>() ?? "",
                GroupOrder: Num(x.Menu["groupOrder"]), Order: Num(x.Menu["order"])))
            .Where(x => x.Module != "").ToList();
        object Placed((string Id, JsonObject Json, string Module, string Group, int GroupOrder, int Order) x) =>
            new { page = x.Id, title = x.Json["title"]?.GetValue<string>() ?? x.Id, bcName = x.Json["bcName"]?.GetValue<string>() ?? "", ready = true, native = false };
        object[] Groups(string m) => placed.Where(x => x.Module == m).GroupBy(x => x.Group).OrderBy(g => g.Min(x => x.GroupOrder)).ThenBy(g => g.Key)
            .Select(g => new { title = g.Key, items = g.OrderBy(x => x.Order).ThenBy(x => x.Id).Select(Placed).ToArray() }).ToArray<object>();
        // 首页: the AI 助手 the desktop draws itself (first, the page it opens at start; it shows the role center home.role-center
        // beside the chat), then any pages placed there.
        var homeItems = new object[] { new { page = "home.chat", title = "AI 助手", bcName = "Copilot", ready = true, native = true } }
            .Concat(placed.Where(x => x.Module == "首页").OrderBy(x => x.GroupOrder).ThenBy(x => x.Order).ThenBy(x => x.Id).Select(Placed)).ToArray();
        var home = new { key = "首页", title = "首页", groups = new[] { new { title = "", items = homeItems } } };
        var modules = Modules.Concat(placed.Select(x => x.Module).Where(m => m != "首页" && !Modules.Contains(m)).Distinct())
            .Select(m => new { key = m, title = m, groups = Groups(m) }).Where(m => m.groups.Length > 0);
        return new { modules = new object[] { home }.Concat(modules), pages = versions };
    }

    public static void MapUiPages(this WebApplication app)
    {
        // The project folder when run with `dotnet run` (edit there, no rebuild); else the copy next to the exe.
        _dir = new[] { app.Environment.ContentRootPath, AppContext.BaseDirectory }.Select(d => Path.Combine(d, "UiPages"))
            .FirstOrDefault(d => Directory.Exists(Path.Combine(d, "pages"))) ?? Path.Combine(app.Environment.ContentRootPath, "UiPages");
        var ui = app.MapGroup("/api/ui");
        ui.MapGet("/nav", () =>
        {
            try { return Results.Ok(UiI18n.Nav(Nav())); }   // titles in the request's language (UiI18n.cs)
            catch (Exception e) when (e is ArgumentException or System.Text.Json.JsonException) { return Results.BadRequest(new { error = e.Message }); }
        });
        ui.MapGet("/pages/{id}", (HttpContext ctx, string id) =>
        {
            try
            {
                if (UiI18n.Page(id, Get(id)) is not { } d) return Results.NotFound(new { error = $"没有这个页面：{id}" });
                ctx.Response.Headers.ETag = $"\"{d.Version}\"";
                if (ctx.Request.Headers.IfNoneMatch.ToString() == $"\"{d.Version}\"") return Results.StatusCode(304);
                return Results.Text(d.Json.ToJsonString(Relaxed),"application/json; charset=utf-8");
            }
            catch (Exception e) when (e is ArgumentException or System.Text.Json.JsonException) { return Results.BadRequest(new { error = $"页面描述 {id} 读不懂：{e.Message}" }); }
        });
        ui.MapGet("/data/{source}", (GlBook gl, HttpContext ctx, string source) => UiData.Serve(gl, source, ctx.Request.Query));
    }
}
