using System.Text.Json;
using Ledgerline.Domain.Platform;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Application.Platform;

/// Loads JSON accounting starter packs (ifrs-en, kh-sme-en) from Assets/StarterPacks and applies missing accounts to a GlBook.
public sealed class StarterPackService
{
    readonly MultiBookManager _books;
    readonly AccessControlService _access;
    readonly Lazy<IReadOnlyDictionary<string, LoadedPack>> _packs;

    public StarterPackService(MultiBookManager books, AccessControlService access)
    {
        _books = books;
        _access = access;
        _packs = new Lazy<IReadOnlyDictionary<string, LoadedPack>>(LoadAllPacks, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public IReadOnlyList<StarterPackSummary> ListPacks() =>
        _packs.Value.Values
            .Select(p => p.Detail.Summary)
            .OrderBy(s => s.Code, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public StarterPackDetail GetPack(string code) => ResolvePack(code).Detail;

    public StarterPackApplyResult ApplyToBook(int actorUserId, int bookId, string packCode)
    {
        var actor = _access.RequireActiveUser(actorUserId);
        _access.RequirePermission(actorUserId, bookId, Permissions.GlCoaManage);

        var rec = _books.FindRecord(bookId)
            ?? throw new NotFoundDomainException($"账套不存在：#{bookId}");

        var pack = ResolvePack(packCode);
        var gl = _books.GetLiveBook(bookId);

        var addedCodes = new List<string>();
        int skipped = 0;

        lock (gl)
        {
            var existingCodes = gl.M.Accounts
                .Select(a => a.Code)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var acc in pack.Accounts)
            {
                if (string.IsNullOrWhiteSpace(acc.Code) || existingCodes.Contains(acc.Code))
                {
                    skipped++;
                    continue;
                }

                GlOps.AddAccount(gl.M, new AccountReq(acc.Code, acc.Name));
                existingCodes.Add(acc.Code);
                addedCodes.Add(acc.Code);
            }

            // 模块开关: the pack's default_modules are on, every other switchable module off (总账、税务、应收应付、银行 always on).
            if (pack.Modules is { } on)
                foreach (var m in Enum.GetValues<BookModule>())
                    gl.M.SetModule(m, on.Contains(m));

            gl.Save();
        }

        _access.Log(
            actor,
            bookId,
            "starter_pack.applied",
            pack.Detail.Summary.Code,
            $"将模板包 {pack.Detail.Summary.Code}（{pack.Detail.Summary.Name}）应用至账套 {rec.Code}：新增科目 {addedCodes.Count}，跳过已存在 {skipped}" +
            (pack.Modules is { } mods ? $"；启用模块：{string.Join("、", mods.Select(m => m.Text()))}" : ""),
            true,
            null);

        return new StarterPackApplyResult(
            rec.Id,
            rec.Code,
            pack.Detail.Summary.Code,
            pack.Detail.Summary.Name,
            addedCodes.Count,
            skipped,
            addedCodes,
            DateTime.UtcNow);
    }

    LoadedPack ResolvePack(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
            throw new ArgumentException("请指定模板包代码（如 ifrs-en / kh-sme-en）");

        var key = code.Trim();
        if (!_packs.Value.TryGetValue(key, out var pack))
            throw new NotFoundDomainException($"找不到账套模板包：{code}");

        return pack;
    }

    static IReadOnlyDictionary<string, LoadedPack> LoadAllPacks()
    {
        var map = new Dictionary<string, LoadedPack>(StringComparer.OrdinalIgnoreCase);

        foreach (var (fallbackCode, rawJson) in ReadPackJsonFiles())
        {
            var parsed = ParsePack(fallbackCode, rawJson);
            map[parsed.Detail.Summary.Code] = parsed;
        }

        return map;
    }

    static LoadedPack ParsePack(string fallbackCode, string rawJson)
    {
        using var doc = JsonDocument.Parse(rawJson);
        var root = doc.RootElement;

        var code = GetString(root, "code") ?? fallbackCode;
        var name = GetString(root, "name") ?? code;
        var country = GetString(root, "country") ?? "INTL";
        var description = GetString(root, "description") ?? "";

        var currency = "USD";
        var accounts = new List<PackAccount>();

        if (root.TryGetProperty("gl", out var glEl) && glEl.ValueKind == JsonValueKind.Object)
        {
            if (glEl.TryGetProperty("base_currency", out var bcEl) && bcEl.ValueKind == JsonValueKind.Object)
                currency = GetString(bcEl, "code") ?? currency;

            if (glEl.TryGetProperty("accounts", out var accsEl) && accsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in accsEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var accCode = GetString(item, "code")?.Trim();
                    var accName = GetString(item, "name")?.Trim();
                    if (!string.IsNullOrEmpty(accCode))
                        accounts.Add(new PackAccount(accCode, string.IsNullOrEmpty(accName) ? accCode : accName));
                }
            }
        }

        var taxCount = 0;
        if (root.TryGetProperty("tax", out var taxEl) && taxEl.ValueKind == JsonValueKind.Object)
        {
            if (taxEl.TryGetProperty("vat_rates", out var vatEl) && vatEl.ValueKind == JsonValueKind.Array)
                taxCount += vatEl.GetArrayLength();
            if (taxEl.TryGetProperty("wht_rates", out var whtEl) && whtEl.ValueKind == JsonValueKind.Array)
                taxCount += whtEl.GetArrayLength();
        }

        var summary = new StarterPackSummary(
            code,
            name,
            country,
            currency,
            accounts.Count,
            taxCount,
            description);

        // default_modules: gl / ar_ap / bank / tax are the core; the others name switchable modules.
        HashSet<BookModule>? modules = null;
        if (root.TryGetProperty("default_modules", out var modsEl) && modsEl.ValueKind == JsonValueKind.Array)
        {
            modules = [];
            foreach (var el in modsEl.EnumerateArray())
                if (el.ValueKind == JsonValueKind.String && PackModule(el.GetString()!) is { } m) modules.Add(m);
        }

        return new LoadedPack(new StarterPackDetail(summary, rawJson), accounts, modules);
    }

    static BookModule? PackModule(string code) => code.Trim().ToLowerInvariant() switch
    {
        "trade" or "sales" or "purchases" => BookModule.Trade,
        "inventory" => BookModule.Inventory,
        "manufacturing" or "mfg" or "assembly" => BookModule.Manufacturing,
        "service" => BookModule.Service,
        "warehouse" or "wms" => BookModule.Warehouse,
        "fixed_assets" or "fa" => BookModule.FixedAssets,
        "projects" or "jobs" or "resources" => BookModule.Projects,
        "approvals" => BookModule.Approvals,
        "bank_rec" or "bank_reconciliation" => BookModule.BankRec,
        _ => null
    };

    static string? GetString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()
            : null;

    static IEnumerable<(string FallbackCode, string RawJson)> ReadPackJsonFiles()
    {
        var dir = LocalizationService.ResolveAssetsDirectory("StarterPacks");
        if (dir != null)
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.json", SearchOption.TopDirectoryOnly)
                         .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var code = Path.GetFileNameWithoutExtension(file);
                yield return (code, File.ReadAllText(file));
            }
            yield break;
        }

        var asm = typeof(StarterPackService).Assembly;
        foreach (var resName in asm.GetManifestResourceNames()
                     .Where(n => n.Contains(".StarterPacks.", StringComparison.OrdinalIgnoreCase) &&
                                 n.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            using var stream = asm.GetManifestResourceStream(resName);
            if (stream == null) continue;
            using var reader = new StreamReader(stream);
            var json = reader.ReadToEnd();
            var marker = ".StarterPacks.";
            var idx = resName.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            var fileName = idx >= 0 ? resName[(idx + marker.Length)..] : resName;
            yield return (Path.GetFileNameWithoutExtension(fileName), json);
        }
    }

    sealed record PackAccount(string Code, string Name);
    sealed record LoadedPack(StarterPackDetail Detail, IReadOnlyList<PackAccount> Accounts, HashSet<BookModule>? Modules);
}
