using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Prototypes.Demo;

/// One company in the database (BC: one company per country). Its starter data (chart, posting setup, VAT and WHT setup with
/// repartition lines and tags, statements, parties, items) is written when the company is first opened or reset; it holds master data
/// and setup only, no business data.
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

    /// The company that opens on a fresh start (no data/company.txt).
    public const string Default = "KH";

    public static readonly List<CompanyDef> All =
    [
        new("KH", "金边贸易有限公司（柬埔寨）", "KH", "USD", 2, 20, "KHR", CambodiaBook.Basic, gl =>
        {
            CambodiaBook.Load(gl);
            PartyCards.Fill(gl);
            FinReports.Seed(gl);
            PlanningDemo.Seed(gl);
            WarehouseDemo.Seed(gl);
            PurchPricingDemo.Seed(gl);
            // Other seed files hook in here, one line each (Demo/TaxGroupsDemo.cs, Demo/WhtDemo.cs).
            TaxGroupsDemo.SeedKh(gl);
            WhtDemo.Seed(gl);
        }, From, To),
    ];

    public static CompanyDef Find(string code) =>
        All.FirstOrDefault(c => c.Code.Equals(code, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"没有公司：{code}（{string.Join(" / ", All.Select(c => c.Code))}）");

    public static bool Exists(string code) => File.Exists(GlStore.FileOf(code));
}

/// Shorthand the company books share. They only call the same operations as the setup writes.
static class Kit
{
    public static void Groups(BcMaster m, string kind, params (string Code, string Desc)[] groups)
    {
        foreach (var (code, desc) in groups) GlOps.PutGroup(m, new(kind, code, desc));
    }

    // Repartition lines: sale share → account; purchase share → account (null = into the line's cost: non-deductible).
    public static TaxRepReq Sale(string acc, params string[] tags) => new("sale", 100, acc, tags.ToList());
    public static TaxRepReq Buy(decimal pct, string? acc, params string[] tags) => new("purchase", pct, acc, tags.ToList(), NonDeductible: acc == null);

    // VAT statement lines
    public static VatStmtLineReq Text(string desc) => new(null, desc, "description");
    /// 标签汇总: VAT (and WHT) entries carrying the tags; sales lines flip the sign.
    public static VatStmtLineReq Tag(string row, string desc, string tags, string amount, string? type, string box = "", bool print = true) =>
        new(row, desc, "tag", PostingType: type, AmountType: amount, CalcOppositeSign: type == "sale", Print: print, BoxNo: box, Tags: tags);
    public static VatStmtLineReq F(string row, string desc, string formula, string box = "", bool print = true) =>
        new(row, desc, "formula", Print: print, BoxNo: box, Formula: formula);
    public static VatStmtLineReq Carry(string row, string desc, string fromBox, string box = "") =>
        new(row, desc, "carry-forward", BoxNo: box, CarryBox: fromBox);
}
