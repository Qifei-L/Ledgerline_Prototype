using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Prototypes.Demo;

/// One company in the database (BC: one company per country). Its starter data (chart, posting setup, VAT and WHT setup,
/// Odoo taxes, and a sample month of documents) is written when the company is first opened or reset.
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
        new("DEMO", "演示公司（中国）", "CN", "CNY", 2, 15, "", BcMaster.Basic, DemoBook.Load, new(2026, 11, 1), new(2026, 11, 30)),
        new("TH", "暹罗贸易有限公司（泰国）", "TH", "THB", 2, 15, "", ThaiBook.Basic, ThaiBook.Load, From, To),
        new("VN", "西贡贸易服务有限公司（越南）", "VN", "VND", 0, 20, "", VietnamBook.Basic, VietnamBook.Load, From, To),
        new("KH", "金边贸易有限公司（柬埔寨）", "KH", "USD", 2, 20, "KHR", CambodiaBook.Basic, CambodiaBook.Load, From, To),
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
    /// An Odoo-model line: item (its account comes from the general posting setup) and the Odoo taxes.
    public static LineReq O(string item, decimal qty, decimal price, params string[] taxes) =>
        new(item, qty, price, null, null, 0, 0, null, Taxes: taxes.ToList());

    public static GlDoc Bc(GlBook gl, string type, DateTime date, string contact, params LineReq[] lines) =>
        GlOps.Post(gl, new DocReq(type, date, contact, null, null, lines.ToList()));
    public static GlDoc Odoo(GlBook gl, string type, DateTime date, string contact, params LineReq[] lines) =>
        GlOps.Post(gl, new DocReq(type, date, contact, null, null, lines.ToList(), TaxModel: "odoo"));
    public static GlDoc Pay(GlBook gl, GlDoc invoice, DateTime date, string? bank = null) => gl.PostWhtPayment(new(invoice.No, date, bank));

    public static void Groups(BcMaster m, string kind, params (string Code, string Desc)[] groups)
    {
        foreach (var (code, desc) in groups) GlOps.PutGroup(m, new(kind, code, desc));
    }

    public static ORep B(params string[] tags) => new() { Type = "base", Percent = 100, Tags = tags.ToList() };
    public static ORep T(BcMaster m, string? acc, decimal pct, params string[] tags) =>
        new() { Type = "tax", Percent = pct, AccountId = acc == null ? null : m.AccByCode(acc), Tags = tags.ToList() };
    /// An Odoo tax whose refund repartition mirrors the invoice one with "−" tags.
    public static OTax Tax(OdooConfig c, string name, OTaxUse use, decimal amount, string group, ORep[] invoice, OAmountType type = OAmountType.Percent, bool priceInclude = false)
    {
        static string Neg(string t) => t.StartsWith('+') ? "-" + t[1..] : t;
        var refund = invoice.Select(r => new ORep { Type = r.Type, Percent = r.Percent, AccountId = r.AccountId, Tags = r.Tags.Select(Neg).ToList() }).ToList();
        var t = new OTax
        {
            Id = c.Taxes.Count + 1, Sequence = (c.Taxes.Count + 1) * 10, Name = name, Use = use, Type = type, Amount = amount, PriceInclude = priceInclude,
            TaxGroup = group, InvoiceLabel = name, Invoice = invoice.ToList(), Refund = refund
        };
        c.Taxes.Add(t);
        return t;
    }

    // VAT statement lines
    public static VatStmtLineReq V(string row, string desc, string type, string? bus, string? prod, string amount, string box = "", bool print = true) =>
        new(row, desc, "vat-entry", PostingType: type, VatBusPostingGroup: bus, VatProdPostingGroup: prod, AmountType: amount,
            CalcOppositeSign: type == "sale", Print: print, BoxNo: box);
    public static VatStmtLineReq Row(string row, string desc, string totaling, string box = "", bool opp = false, bool print = true) =>
        new(row, desc, "row", RowTotaling: totaling, CalcOppositeSign: opp, Print: print, BoxNo: box);
    public static VatStmtLineReq Text(string desc) => new(null, desc, "description");

    /// The month's VAT return: created and lines suggested, left open (release / submit are the owner's clicks).
    public static void OpenReturn(GlBook gl, string period)
    {
        gl.M.Clock = new DateTime(2026, 11, 5, 10, 0, 0);
        gl.SuggestReturnLines(gl.CreateVatReturn(period).No);
    }
}
