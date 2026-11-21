using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Ledgerline.Prototypes.Components.Shared;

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

    /// Native pages the desktop draws itself (not from a description): menu path → page id.
    static readonly Dictionary<string, (string Id, string Title, string En)> Native = new()
    {
        ["/gl/items"] = ("inv.items", "商品", "Items"),
    };

    /// A description that only places a native page in the menu: { "native": true, "path": "/gl/items", ... } → that native page.
    static (string Id, string Title, string En)? NativeOf(JsonObject json) =>
        json["native"] is JsonValue v && v.TryGetValue<bool>(out var b) && b && json["path"]?.GetValue<string>() is { } path && Native.TryGetValue(path, out var n) ? n : null;

    /// Modules whose desktop menu keeps the web prototype's PageMap items (准备中 ones too) when pages also place themselves
    /// there with `menu`; any other module with a `menu` page gets its menu from those pages alone.
    static readonly HashSet<string> KeepPageMap = ["设置"];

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

    /// Modules → groups → items, in the menu order of the web prototype; items without a description yet are listed as not ready.
    static object Nav()
    {
        var byPath = new Dictionary<string, (string Id, JsonObject Json, string Version)>();
        var versions = new Dictionary<string, string>();
        foreach (var id in AllIds())
        {
            if (Get(id) is not { } d) continue;
            versions[id] = d.Version;
            if (d.Json["path"]?.GetValue<string>() is { } path) byPath[path] = (id, d.Json, d.Version);
        }
        object Item(PageInfo p)
        {
            if (byPath.TryGetValue(p.Path, out var d) && NativeOf(d.Json) == null)
                return new { page = d.Id, title = d.Json["title"]?.GetValue<string>() ?? p.Name, bcName = d.Json["bcName"]?.GetValue<string>() ?? p.En, ready = true, native = false };
            if (Native.TryGetValue(p.Path, out var n)) return new { page = n.Id, title = n.Title, bcName = n.En, ready = true, native = true };
            return new { page = "todo:" + p.Path, title = p.Name, bcName = p.En, ready = false, native = false };
        }
        // Pages that place themselves in the menu ("menu": { module, group, groupOrder, order }). A module with any of
        // them gets its desktop menu from these alone, so a rebuilt module does not mix with the web prototype's list.
        int Num(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : 0;
        var placed = AllIds().Select(id => (Id: id, D: Get(id))).Where(x => x.D?.Json["menu"] is JsonObject)
            .Select(x => (x.Id, Json: x.D!.Value.Json, Menu: (JsonObject)x.D!.Value.Json["menu"]!))
            .Select(x => (x.Id, x.Json, Module: x.Menu["module"]?.GetValue<string>() ?? "", Group: x.Menu["group"]?.GetValue<string>() ?? "",
                GroupOrder: Num(x.Menu["groupOrder"]), Order: Num(x.Menu["order"])))
            .Where(x => x.Module != "").ToList();
        object Placed((string Id, JsonObject Json, string Module, string Group, int GroupOrder, int Order) x) => NativeOf(x.Json) is { } n
            // A native stub ("native": true, path, title, bcName, menu): the page the desktop draws itself, placed like any other.
            ? new { page = n.Id, title = x.Json["title"]?.GetValue<string>() ?? n.Title, bcName = x.Json["bcName"]?.GetValue<string>() ?? n.En, ready = true, native = true }
            : new { page = x.Id, title = x.Json["title"]?.GetValue<string>() ?? x.Id, bcName = x.Json["bcName"]?.GetValue<string>() ?? "", ready = true, native = false };
        object[] Groups(string m)
        {
            var mine = placed.Where(x => x.Module == m).ToList();
            if (mine.Count == 0)
                return PageMap.All.Where(p => p.Module == m).GroupBy(p => p.Group).Select(g => new { title = g.Key, items = g.Select(Item).ToArray() }).ToArray<object>();
            // A module that keeps its PageMap menu (KeepPageMap): those groups and items first, in PageMap order; placed pages
            // join a group of the same title (after its items) or add groups after them. Every other module: placed pages only.
            var placedPaths = mine.Select(x => x.Json["path"]?.GetValue<string>()).ToHashSet();
            var groups = KeepPageMap.Contains(m)
                ? PageMap.All.Where(p => p.Module == m && !placedPaths.Contains(p.Path)).GroupBy(p => p.Group).Select(g => (Title: g.Key, Items: g.Select(Item).ToList())).ToList()
                : [];
            foreach (var g in mine.GroupBy(x => x.Group).OrderBy(g => g.Min(x => x.GroupOrder)).ThenBy(g => g.Key))
            {
                var items = g.OrderBy(x => x.Order).ThenBy(x => x.Id).Select(Placed).ToList();
                var at = groups.FindIndex(x => x.Title == g.Key);
                if (at >= 0) groups[at].Items.AddRange(items);
                else groups.Add((g.Key, items));
            }
            return groups.Select(g => new { title = g.Title, items = g.Items.ToArray() }).ToArray<object>();
        }
        // 首页: the AI 助手 the desktop draws itself (first, the page it opens at start; it shows the role center home.role-center
        // beside the chat), then any pages placed there.
        var homeItems = new object[] { new { page = "home.chat", title = "AI 助手", bcName = "Copilot", ready = true, native = true } }
            .Concat(placed.Where(x => x.Module == "首页").OrderBy(x => x.GroupOrder).ThenBy(x => x.Order).ThenBy(x => x.Id).Select(Placed)).ToArray();
        var home = new { key = "首页", title = "首页", groups = new[] { new { title = "", items = homeItems } } };
        var modules = PageMap.Modules.Select(m => new { key = m, title = m, groups = Groups(m) });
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
            try { return Results.Ok(Nav()); }
            catch (Exception e) when (e is ArgumentException or System.Text.Json.JsonException) { return Results.BadRequest(new { error = e.Message }); }
        });
        ui.MapGet("/pages/{id}", (HttpContext ctx, string id) =>
        {
            try
            {
                if (Get(id) is not { } d) return Results.NotFound(new { error = $"没有这个页面：{id}" });
                ctx.Response.Headers.ETag = $"\"{d.Version}\"";
                if (ctx.Request.Headers.IfNoneMatch.ToString() == $"\"{d.Version}\"") return Results.StatusCode(304);
                return Results.Text(d.Json.ToJsonString(Relaxed),"application/json; charset=utf-8");
            }
            catch (Exception e) when (e is ArgumentException or System.Text.Json.JsonException) { return Results.BadRequest(new { error = $"页面描述 {id} 读不懂：{e.Message}" }); }
        });
        ui.MapGet("/data/{source}", (GlBook gl, HttpContext ctx, string source) => UiData.Serve(gl, source, ctx.Request.Query));
    }
}
