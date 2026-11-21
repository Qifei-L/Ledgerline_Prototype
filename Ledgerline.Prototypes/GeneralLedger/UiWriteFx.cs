using System.Text.Json.Serialization;

namespace Ledgerline.Prototypes.GeneralLedger;

/// Foreign currency's desktop actions (docs/ui-skeleton.md §7), on ExchAdjust.cs and AddCurrency.cs:
///   run exch-rate-adjust               { endingDate, postingDate?, documentNo?, currency? (codes, comma-separated), adjustCustomers,
///                                        adjustVendors, adjustBankAccounts ("true" / "" from the request page's toggles; absent = true) }
///                                        汇率调整 (Adjust Exchange Rates); preview supported (the same posting inside GlBook.DryRun)
///   run adjust-add-reporting-currency  { currency, documentNo? } 调整附加报告币种 (Adjust Add. Reporting Currency); preview supported:
///                                        the residual entries it appends, and the trial balance in both currencies as it would be
public static class UiWriteFx
{
    public static void Register()
    {
        UiWrite.Runs["exch-rate-adjust"] = ExchAdjust;
        UiWrite.Runs["adjust-add-reporting-currency"] = AddCurrency;
    }

    /// A run's result with extra preview tables (they are computed before the preview is rolled back).
    public class Result(string message, Func<GlBook, List<object>>? tables = null) : IPreviewExtra
    {
        public string Message { get; } = message;
        public object? Open { get; init; }
        [JsonIgnore] Func<GlBook, List<object>>? TablesOf { get; } = tables;
        public List<object> Tables(GlBook gl) => TablesOf?.Invoke(gl) ?? [];
    }

    static bool Toggle(RunReq r, string k) => !r.Params.Has(k) || r.Params.Str(k) is "true" or "1" or "是";

    static object ExchAdjust(GlBook gl, RunReq r)
    {
        var p = r.Params;
        var end = p.Date("endingDate") ?? throw new UiFieldException("endingDate", "请填结束日期（BC：Ending Date）");
        var curs = p.Str("currency") is { Length: > 0 } c ? c.Split(',', '，', ' ').Where(x => x != "").Select(x => x.ToUpperInvariant()).ToList() : null;
        var req = new ExchAdjReq(end, p.Date("postingDate"), p.Str("documentNo") is { Length: > 0 } dn ? dn : null, curs,
            Toggle(r, "adjustCustomers"), Toggle(r, "adjustVendors"), Toggle(r, "adjustBankAccounts"));
        var regs = gl.AdjustExchRates(req);
        return new Result($"已过账汇率调整（截至 {end:yyyy-MM-dd}）：{string.Join("；", regs.Select(x => $"{x.AccountType} {x.Group} {x.Currency} {x.AdjustedAmount:N2}"))}")
        {
            Open = new { page = "gl.registers", @params = new Dictionary<string, string>() }
        };
    }

    static object AddCurrency(GlBook gl, RunReq r)
    {
        var cur = r.Params.Str("currency") is { Length: > 0 } c ? c : throw new UiFieldException("currency", "请选附加报告币种");
        var res = gl.AdjustAddReportingCurrency(new AddCurrReq(cur, r.Params.Str("documentNo")));
        return new Result($"附加报告币种已设为 {res.Currency}：{res.EntriesFilled} 条总账分录填了附加币种金额，{res.ResidualEntries} 条残差分录（合计 {res.ResidualTotal:N2} {res.Currency}）",
            res.Tables)
        {
            Open = new { page = "gl.tb", @params = new Dictionary<string, string> { ["acy"] = "true" } }
        };
    }
}
