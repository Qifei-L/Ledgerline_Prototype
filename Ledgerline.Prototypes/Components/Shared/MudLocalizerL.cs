using System.Text.Json;
using Ledgerline.Domain.Common;
using Microsoft.Extensions.Localization;
using MudBlazor;

namespace Ledgerline.Prototypes.Components.Shared;

/// Text for MudBlazor's own chrome (data grid filters, column menus, pagers, close buttons).
/// English is MudBlazor's built-in text; Chinese comes from the embedded Resources/mud-zh.json (key = MudBlazor resource key).
/// Keys MudBlazor asks for that are not there fall back to its English.
public class MudLocalizerL : MudLocalizer
{
    static readonly Lazy<Dictionary<string, string>> Zh = new(() =>
    {
        using var s = typeof(MudLocalizerL).Assembly.GetManifestResourceStream("Ledgerline.Prototypes.Resources.mud-zh.json");
        return s == null ? new() : JsonSerializer.Deserialize<Dictionary<string, string>>(s) ?? new();
    });

    public override LocalizedString this[string key] =>
        L.IsChinese && Zh.Value.TryGetValue(key, out var v) ? new LocalizedString(key, v) : new LocalizedString(key, key, resourceNotFound: true);

    public override LocalizedString this[string key, params object[] arguments] =>
        L.IsChinese && Zh.Value.TryGetValue(key, out var v) ? new LocalizedString(key, string.Format(v, arguments)) : new LocalizedString(key, key, resourceNotFound: true);
}
