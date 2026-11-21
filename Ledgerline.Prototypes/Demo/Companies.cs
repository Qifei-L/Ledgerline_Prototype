using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Prototypes.Demo;

/// One company in the database (BC: one company per country). Its starter data (chart, posting setup, VAT and WHT setup with
/// repartition lines and tags, statements, and a sample month of documents) is written when the company is first opened or reset.
public record CompanyDef(string Code, string Name, string Country, string Currency, int Decimals, int VatDueDay, string ReturnCurrency,
    Func<BcMaster> Basic, Action<GlBook> Seed, DateTime AllowFrom, DateTime AllowTo)
{
    public CompanyInfo Info() => new()
    {
        Code = Code, Name = Name, Country = Country, Currency = Currency, AmountDecimals = Decimals, VatDueDay = VatDueDay, ReturnCurrency = ReturnCurrency
    };
}

public static class Companies
{
    static readonly DateTime From = new(2026, 10, 1), To = new(2026, 12, 31);

    public static readonly List<CompanyDef> All =
    [
        new("DEMO", "演示公司（中国）", "CN", "CNY", 2, 15, "", BcMaster.Basic, gl => { DemoBook.Load(gl); PartyCards.Fill(gl); FinReports.Seed(gl); PlanningDemo.Seed(gl); WarehouseDemo.Seed(gl); PurchPricingDemo.Seed(gl); }, new(2026, 11, 1), new(2026, 11, 30)),
        new("TH", "暹罗贸易有限公司（泰国）", "TH", "THB", 2, 15, "", ThaiBook.Basic, gl => { ThaiBook.Load(gl); PartyCards.Fill(gl); FinReports.Seed(gl); }, From, To),
        new("VN", "西贡贸易服务有限公司（越南）", "VN", "VND", 0, 20, "", VietnamBook.Basic, gl => { VietnamBook.Load(gl); PartyCards.Fill(gl); FinReports.Seed(gl); }, From, To),
        new("KH", "金边贸易有限公司（柬埔寨）", "KH", "USD", 2, 20, "KHR", CambodiaBook.Basic, gl => { CambodiaBook.Load(gl); PartyCards.Fill(gl); FinReports.Seed(gl); }, From, To),
    ];

    public static CompanyDef Find(string code) =>
        All.FirstOrDefault(c => c.Code.Equals(code, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"没有公司：{code}（{string.Join(" / ", All.Select(c => c.Code))}）");

    public static bool Exists(string code) => File.Exists(GlStore.FileOf(code));
}

/// Shorthand the country books share. They only call the same operations as the API.
static class Kit
{
    public static readonly DateTime Oct = new(2026, 10, 1);
    public static DateTime D(int m, int d) => new(2026, m, d);

    public static LineReq L(string item, decimal qty, decimal price, string? vatProd = null) =>
        new(item, qty, price, null, null, 0, 0, null, VatProdPostingGroup: vatProd);
    /// A sales document (sales still post directly; there is no draft path for them yet).
    public static GlDoc Bc(GlBook gl, string type, DateTime date, string contact, params LineReq[] lines) =>
        type == "sale" ? GlOps.Post(gl, new DocReq(type, date, contact, null, null, lines.ToList()))
            : throw new ArgumentException($"Bc 只开销售单据；采购用 Buy（{type}）");
    /// A purchase invoice entered as a draft, released and posted (PurchaseDocs.cs); blank location, as the country books have it.
    public static GlDoc Buy(GlBook gl, DateTime date, string vendor, params LineReq[] lines) =>
        gl.PostPurchase(new(PurchDocType.Invoice, vendor, date, lines.ToList()));
    /// A payment applied to the invoice: all that is left, or the amount given (WHT and unrealized VAT in proportion).
    public static GlDoc Pay(GlBook gl, GlDoc invoice, DateTime date, string? bank = null, decimal? amount = null) => gl.PostPayment(new(invoice.No, date, bank, amount));

    public static void Groups(BcMaster m, string kind, params (string Code, string Desc)[] groups)
    {
        foreach (var (code, desc) in groups) GlOps.PutGroup(m, new(kind, code, desc));
    }

    // Repartition lines: sale share → account; purchase share → account (null = into the line's cost: non-deductible);
    // a purchase share that waits on the unrealized account.
    public static TaxRepReq Sale(string acc, params string[] tags) => new("sale", 100, acc, tags.ToList());
    public static TaxRepReq Buy(decimal pct, string? acc, params string[] tags) => new("purchase", pct, acc, tags.ToList(), NonDeductible: acc == null);
    public static TaxRepReq BuyLater(decimal pct, string acc, params string[] tags) => new("purchase", pct, acc, tags.ToList(), Unrealized: true);

    // VAT statement lines
    public static VatStmtLineReq V(string row, string desc, string type, string? bus, string? prod, string amount, string box = "", bool print = true) =>
        new(row, desc, "vat-entry", PostingType: type, VatBusPostingGroup: bus, VatProdPostingGroup: prod, AmountType: amount,
            CalcOppositeSign: type == "sale", Print: print, BoxNo: box);
    public static VatStmtLineReq Row(string row, string desc, string totaling, string box = "", bool opp = false, bool print = true) =>
        new(row, desc, "row", RowTotaling: totaling, CalcOppositeSign: opp, Print: print, BoxNo: box);
    public static VatStmtLineReq Text(string desc) => new(null, desc, "description");
    /// 标签汇总: VAT (and WHT) entries carrying the tags; sales lines flip the sign.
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
