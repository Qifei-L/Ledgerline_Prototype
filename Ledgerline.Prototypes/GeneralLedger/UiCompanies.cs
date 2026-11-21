namespace Ledgerline.Prototypes.GeneralLedger;

// Companies and VAT returns for the desktop shell and its AI 助手 (Slint/src/main.rs, Slint/src/ai.rs):
//
//   source companies         every company (Demo/Companies.cs): code, name, country, currency, amountDecimals, open, created
//   run    company-open      params { code }: save the open book, open (or create) that company's book
//   source vat-returns       the VAT returns with their boxes (lines)
public static partial class UiData
{
    public static void RegisterCompanies()
    {
        Sources["companies"] = (gl, q) => List(Demo.Companies.All.Select(c => R(("code", c.Code), ("name", c.Name), ("country", c.Country),
            ("currency", c.Currency), ("amountDecimals", c.Decimals), ("open", c.Code == gl.Company.Code),
            ("created", c.Code == gl.Company.Code || Demo.Companies.Exists(c.Code)))), q, ["code", "name"]);
        UiWrite.Runs["company-open"] = (gl, r) =>
        {
            var code = r.Params.Str("code") is { Length: > 0 } c ? c : throw new UiFieldException("code", "请指定公司代码（code）");
            gl.OpenCompany(code);
            return new { message = $"已打开 {gl.Company.Name}", code = gl.Company.Code, name = gl.Company.Name };
        };
        Sources["vat-returns"] = (gl, q) => List(gl.VatReturns.Select(r => R(("no", r.No), ("period", r.PeriodNo), ("start", D(r.Start)), ("end", D(r.End)),
            ("statement", $"{r.Template} / {r.Statement}"), ("selection", r.Selection), ("status", r.Status.Text()),
            ("suggestedAt", r.SuggestedAt?.ToString("yyyy-MM-dd HH:mm")), ("releasedAt", r.ReleasedAt?.ToString("yyyy-MM-dd HH:mm")),
            ("submittedAt", r.SubmittedAt?.ToString("yyyy-MM-dd HH:mm")), ("currency", r.Currency == "" ? gl.Company.Currency : r.Currency), ("rate", r.Rate),
            ("rateDate", D(r.RateDate)), ("rateSource", r.RateSource == "" ? null : r.RateSource),
            ("lines", r.Lines.Select(l => R(("boxNo", l.BoxNo), ("rowNo", l.RowNo), ("description", l.Description), ("amount", l.Amount), ("amountLcy", l.AmountLcy))).ToList()))),
            q, ["no", "period", "statement"]);
    }
}
