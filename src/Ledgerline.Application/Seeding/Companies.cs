using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Seeding;

public sealed class BuiltInCompanyCatalog : ICompanyCatalog
{
    public IReadOnlyList<CompanyDef> All => Companies.All;
    public CompanyDef Find(string code) => Companies.Find(code);
}

public static class Companies
{
    static readonly DateTime From = new(2026, 10, 1), To = new(2026, 12, 31);

    public static List<CompanyDef> All => L.Cached<List<CompanyDef>>(() => [
        new("DEMO", L.T("Demo Company (China)"), "CN", "CNY", 2, 15, BcMaster.Basic, AsSystem(gl => { DemoBook.Load(gl); PartyCards.Fill(gl); FinReports.Seed(gl); }), new(2026, 11, 1), new(2026, 11, 30),
            // the demo has bank and payment reconciliations, lots, serials, item charges and every costing method
            SetupSwitches.Sme(unrealizedVat: true, bankRec: true, invLevel: FeatureLevel.Full, tradeLevel: FeatureLevel.Full, moduleLevel: FeatureLevel.Full)),
        new("TH", L.T("Siam Trading Co., Ltd. (Thailand)"), "TH", "THB", 2, 15, ThaiBook.Basic, AsSystem(gl => { ThaiBook.Load(gl); PartyCards.Fill(gl); FinReports.Seed(gl); }), From, To,
            // the country books have reverse-charge codes (TH PP36, VN FCT, KH RC10): Standard + reverse charge
            SetupSwitches.Sme(unrealizedVat: true, moduleOn: [ModuleFeature.ReverseCharge])),
        new("VN", L.T("Saigon Trading Services Co., Ltd. (Vietnam)"), "VN", "VND", 0, 20, VietnamBook.Basic, AsSystem(gl => { VietnamBook.Load(gl); PartyCards.Fill(gl); FinReports.Seed(gl); }), From, To,
            SetupSwitches.Sme(moduleOn: [ModuleFeature.ReverseCharge])),
        new("KH", L.T("Phnom Penh Trading Co., Ltd. (Cambodia)"), "KH", "USD", 2, 20, CambodiaBook.Basic, AsSystem(gl => { CambodiaBook.Load(gl); PartyCards.Fill(gl); FinReports.Seed(gl); }), From, To,
            // KHR is a parallel currency (parallel currency on)
            SetupSwitches.Sme(moduleOn: [ModuleFeature.ReverseCharge, ModuleFeature.ParallelCurrency])),
    ]);

    /// Nobody clicks the demo data: while it is generated the operator on the ledger is recorded as "System - demo data" (a background task).
    static Action<GlBook> AsSystem(Action<GlBook> seed) => gl =>
    {
        var prev = gl.M.Actor;
        gl.M.Actor = new BookActor(null, L.T("System - demo data"), ActorChannel.Job);
        try { seed(gl); }
        finally { gl.M.Actor = prev; }
    };

    public static CompanyDef Find(string code) =>
        All.FirstOrDefault(c => c.Code.Equals(code, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException(L.T("No such company: {0} ({1})", code, string.Join(" / ", All.Select(c => c.Code))));
}

/// Shorthand the country books share. They only call the same operations as the API.
static class Kit
{
    public static readonly DateTime Oct = new(2026, 10, 1);
    public static DateTime D(int m, int d) => new(2026, m, d);

    public static LineReq Ln(string item, decimal qty, decimal price, string? tax = null) =>
        new(item, qty, price, tax, null, 0, 0, null);
    /// Purchase documents carry a vendor invoice no. (the SME template turns External document no. required on for purchases).
    public static GlDoc Bc(GlBook gl, string type, DateTime date, string contact, params LineReq[] lines) =>
        GlOps.Post(gl, new DocReq(type, date, contact, gl.M.Locations.FirstOrDefault()?.Name, null, lines.ToList(),
            ExternalDocNo: type.StartsWith("purchase", StringComparison.Ordinal) ? $"INV-{date:yyMMdd}-{gl.Docs.Count + 1}" : null));
    /// A payment applied to the invoice: all that is left, or the amount given (WHT and unrealized VAT in proportion).
    public static GlDoc Pay(GlBook gl, GlDoc invoice, DateTime date, string? bank = null, decimal? amount = null) => gl.PostPayment(new(invoice.No, date, bank, amount));

    public static void Groups(BcMaster m, string kind, params (string Code, string Desc)[] groups)
    {
        foreach (var (code, desc) in groups) GlOps.PutGroup(m, new(kind, code, desc));
    }

    // Repartition lines: sale share → account; purchase share → account (null = into the line's cost: non-deductible);
    // a purchase share that waits on the unrealized account.
    public static TaxRepReq Sale(string acc, params string[] tags) => new(TaxUse.Sale, 100, acc, tags.ToList());
    public static TaxRepReq Buy(decimal pct, string? acc, params string[] tags) => new(TaxUse.Purchase, pct, acc, tags.ToList(), NonDeductible: acc == null);
    public static TaxRepReq BuyLater(decimal pct, string acc, params string[] tags) => new(TaxUse.Purchase, pct, acc, tags.ToList(), Unrealized: true);

    // VAT statement lines
    public static VatStmtLineReq Row(string row, string desc, string totaling, string box = "", bool opp = false, bool print = true) =>
        new(row, desc, "row", RowTotaling: totaling, CalcOppositeSign: opp, Print: print, BoxNo: box);
    public static VatStmtLineReq Text(string desc) => new(null, desc, "description");
    /// Tag totals: VAT (and WHT) entries carrying the tags; sales lines flip the sign.
    public static VatStmtLineReq Tag(string row, string desc, string tags, string amount, string? type, string box = "", bool print = true) =>
        new(row, desc, "tag", PostingType: type, AmountType: amount, CalcOppositeSign: type == "sale", Print: print, BoxNo: box, Tags: tags);
    public static VatStmtLineReq F(string row, string desc, string formula, string box = "", bool print = true) =>
        new(row, desc, "formula", Print: print, BoxNo: box, Formula: formula);
    public static VatStmtLineReq Carry(string row, string desc, string fromBox, string box = "") =>
        new(row, desc, "carry-forward", BoxNo: box, CarryBox: fromBox);

    /// The month's VAT return: created and lines suggested, left open (release / submit are the owner's clicks).
    public static void OpenReturn(GlBook gl, string period)
    {
        gl.M.Clock = new DateTime(2026, 11, 5, 10, 0, 0);
        gl.SuggestReturnLines(gl.CreateVatReturn(period).No);
    }
}
