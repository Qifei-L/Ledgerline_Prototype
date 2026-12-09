using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Abstractions;

/// Starter definition for a company book (country, currency, chart setup, and seed routine).
public record CompanyDef(
    string Code,
    string Name,
    string Country,
    string Currency,
    int Decimals,
    int VatDueDay,
    string ReturnCurrency,
    Func<BcMaster> Basic,
    Action<GlBook> Seed,
    DateTime AllowFrom,
    DateTime AllowTo,
    Action<BcMaster>? Setups = null)
{
    /// Setups: the template's switch values (总账 / 销售 / 采购 / 存货设置, modules), written when the book is made.
    public CompanyInfo Info() => new()
    {
        Code = Code,
        Name = Name,
        Country = Country,
        Currency = Currency,
        AmountDecimals = Decimals,
        VatDueDay = VatDueDay,
        ReturnCurrency = ReturnCurrency
    };
}

/// Port providing available company starter definitions to the domain book.
public interface ICompanyCatalog
{
    IReadOnlyList<CompanyDef> All { get; }
    CompanyDef Find(string code);
}

/// Minimal empty catalog used when constructing an isolated domain book in unit tests.
public sealed class BasicCompanyCatalog : ICompanyCatalog
{
    static readonly CompanyDef DefaultCompany = new(
        "DEMO",
        "Default Company",
        "US",
        "USD",
        2,
        20,
        "",
        BcMaster.Basic,
        _ => { },
        new DateTime(2026, 1, 1),
        new DateTime(2026, 12, 31));

    public IReadOnlyList<CompanyDef> All { get; } = [DefaultCompany];

    public CompanyDef Find(string code) =>
        All.FirstOrDefault(c => c.Code.Equals(code, StringComparison.OrdinalIgnoreCase)) ?? DefaultCompany;
}
