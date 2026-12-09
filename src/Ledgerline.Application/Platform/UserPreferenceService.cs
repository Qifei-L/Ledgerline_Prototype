using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Abstractions.ManagementStore;

namespace Ledgerline.Application.Platform;

/// Manages global user preferences and per-book user operational defaults / saved filters.
public sealed class UserPreferenceService(
    IUserPreferenceStore store,
    IBookRegistryStore books,
    AccessControlService access)
{
    public static readonly HashSet<string> SupportedLanguages = new(StringComparer.OrdinalIgnoreCase)
        { "zh-CN", "en-US", "km-KH", "th-TH", "vi-VN" };

    public static readonly HashSet<string> SupportedThemes = new(StringComparer.OrdinalIgnoreCase)
        { "standard", "dark", "material", "fluent", "software", "humanistic", "default" };

    public EffectivePreferencesView GetEffective(int userId, int? bookId = null)
    {
        access.RequireActiveUser(userId);
        var global = store.GetGlobal(userId);
        var resolvedBookId = bookId ?? global.DefaultBookId;

        BookUserPreferences? bookPrefs = null;
        BookRecord? bookRec = null;
        if (resolvedBookId is int bid && access.CanAccessBook(userId, bid))
        {
            bookRec = books.FindById(bid);
            bookPrefs = store.GetBook(userId, bid);
        }

        var effTz = string.IsNullOrWhiteSpace(global.TimeZone)
            ? bookRec?.TimeZone ?? "Asia/Shanghai"
            : global.TimeZone;
        var effLang = string.IsNullOrWhiteSpace(global.Language)
            ? bookRec?.Locale ?? "zh-CN"
            : global.Language;

        return new EffectivePreferencesView(global, bookPrefs, effTz, effLang);
    }

    public EffectivePreferencesView UpdateGlobal(int userId, UpdatePreferencesReq req, string? ip = null)
    {
        var user = access.RequireActiveUser(userId);
        var prefs = store.GetGlobal(userId);

        if (req.Language != null)
        {
            var lang = req.Language.Trim();
            if (!SupportedLanguages.Contains(lang))
                throw new ArgumentException($"不支持的界面语言：{lang}（可选：{string.Join(" / ", SupportedLanguages)}）");
            prefs.Language = lang;
        }

        if (req.Theme != null)
        {
            var theme = req.Theme.Trim().ToLowerInvariant();
            if (!SupportedThemes.Contains(theme))
                throw new ArgumentException($"不支持的主题：{theme}（可选：{string.Join(" / ", SupportedThemes)}）");
            prefs.Theme = theme;
        }

        if (req.TimeZone != null)
            prefs.TimeZone = AccessControlService.NormalizeRequired(req.TimeZone, "时区");

        if (req.DateFormat != null)
            prefs.DateFormat = AccessControlService.NormalizeRequired(req.DateFormat, "日期格式");

        if (req.NumberFormat != null)
            prefs.NumberFormat = AccessControlService.NormalizeRequired(req.NumberFormat, "数字格式");

        if (req.ClearDefaultBook)
        {
            prefs.DefaultBookId = null;
        }
        else if (req.DefaultBookId is int bid)
        {
            if (books.FindById(bid) == null) throw new NotFoundDomainException($"账套不存在：#{bid}");
            if (!access.CanAccessBook(userId, bid)) throw new ForbiddenDomainException($"当前用户无权访问账套 #{bid}");
            prefs.DefaultBookId = bid;
        }

        if (req.PageSize is int ps)
            prefs.PageSize = Math.Clamp(ps, 10, 200);

        if (req.SidebarExpanded is bool sb)
            prefs.SidebarExpanded = sb;

        if (req.CompactTables is bool ct)
            prefs.CompactTables = ct;

        if (req.PinnedRoutes != null)
            prefs.PinnedRoutes = req.PinnedRoutes
                .Where(r => !string.IsNullOrWhiteSpace(r))
                .Select(r => r.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(12)
                .ToList();

        if (req.Extra != null)
        {
            foreach (var (k, v) in req.Extra)
            {
                if (string.IsNullOrWhiteSpace(k)) continue;
                if (string.IsNullOrEmpty(v)) prefs.Extra.Remove(k.Trim());
                else prefs.Extra[k.Trim()] = v;
            }
        }

        prefs.UpdatedAtUtc = DateTime.UtcNow;
        store.SaveGlobal(prefs);
        access.Log(user, prefs.DefaultBookId, AuditAction.PrefsUpdated, user.Username,
            $"更新个人偏好（语言={prefs.Language}, 主题={prefs.Theme}, 每页={prefs.PageSize}）", true, ip);

        return GetEffective(userId, prefs.DefaultBookId);
    }

    public BookUserPreferences GetBookPreferences(int userId, int bookId)
    {
        access.RequireActiveUser(userId);
        if (!access.CanAccessBook(userId, bookId))
            throw new ForbiddenDomainException($"无权访问账套 #{bookId}");
        return store.GetBook(userId, bookId);
    }

    public BookUserPreferences UpdateBookPreferences(int userId, int bookId, UpdateBookPreferencesReq req, string? ip = null)
    {
        var user = access.RequireActiveUser(userId);
        if (!access.CanAccessBook(userId, bookId))
            throw new ForbiddenDomainException($"无权访问账套 #{bookId}");

        var prefs = store.GetBook(userId, bookId);
        if (req.DefaultLocationCode != null) prefs.DefaultLocationCode = string.IsNullOrWhiteSpace(req.DefaultLocationCode) ? null : req.DefaultLocationCode.Trim();
        if (req.DefaultDept != null) prefs.DefaultDept = string.IsNullOrWhiteSpace(req.DefaultDept) ? null : req.DefaultDept.Trim();
        if (req.DefaultProject != null) prefs.DefaultProject = string.IsNullOrWhiteSpace(req.DefaultProject) ? null : req.DefaultProject.Trim();
        if (req.LastWorkDate.HasValue) prefs.LastWorkDate = req.LastWorkDate.Value.Date;

        if (req.SavedFilters != null)
        {
            foreach (var (k, v) in req.SavedFilters)
            {
                if (string.IsNullOrWhiteSpace(k)) continue;
                if (string.IsNullOrEmpty(v)) prefs.SavedFilters.Remove(k.Trim());
                else prefs.SavedFilters[k.Trim()] = v;
            }
        }

        prefs.UpdatedAtUtc = DateTime.UtcNow;
        var saved = store.SaveBook(prefs);
        access.Log(user, bookId, AuditAction.PrefsBookUpdated, $"{user.Username}:book#{bookId}", "更新账套级操作偏好与默认维度", true, ip);
        return saved;
    }

    public EffectivePreferencesView ResetGlobal(int userId, string? ip = null)
    {
        var user = access.RequireActiveUser(userId);
        store.ResetGlobal(userId);
        access.Log(user, null, AuditAction.PrefsReset, user.Username, "重置个人偏好为默认值", true, ip);
        return GetEffective(userId);
    }
}
