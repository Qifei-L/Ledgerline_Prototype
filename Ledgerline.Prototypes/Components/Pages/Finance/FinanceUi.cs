using Ledgerline.Domain.GeneralLedger;
using Microsoft.AspNetCore.Components;

namespace Ledgerline.Prototypes.Components.Pages.Finance;

/// Shared bits of the receivables, payables, bank and currency pages: which side a page is on, links, amounts.
public static class Ui
{
    /// /ap/... pages are the vendor side, /ar/... the customer side.
    public static CvSide SideOf(string uri) => new Uri(uri).AbsolutePath.StartsWith("/ap") ? CvSide.Vendor : CvSide.Customer;
    public static string Root(CvSide s) => s == CvSide.Customer ? "/ar" : "/ap";
    public static string PartyPath(CvSide s) => s == CvSide.Customer ? "/ar/customers" : "/ap/vendors";
    public static string EntryLink(CvSide s, int no) => $"{Root(s)}/entries/{no}";
    /// The permission needed to read the details of this side (receivable / payable), same as the API.
    public static string ReadPerm(CvSide s) => s == CvSide.Customer ? Ledgerline.Domain.Platform.Permissions.ArRead : Ledgerline.Domain.Platform.Permissions.ApRead;
    /// "C00010 East China Machinery": the customer / vendor No. and name, for filter chips and breadcrumbs.
    public static string PartyLabel(Contact c, CvSide s) => $"{(s == CvSide.Customer ? c.Cust.No : c.Vend.No)} {c.Name}".Trim();
    public static string Amt(decimal v) => v.ToString("N" + Money.Decimals);
    /// An amount in a currency, with that currency's decimals (from FinanceApp.CurrencyDecimals).
    public static string Amt(IReadOnlyDictionary<string, int> decimals, string cur, decimal v) => v.ToString("N" + decimals[cur]);
    public static string Cur(string c) => c == "" ? "" : c;
    public static string D(DateTime? d) => d?.ToString("yyyy-MM-dd") ?? "";

    /// The posted document of a ledger entry (a sales / purchase document, a payment, a journal), if it has one.
    /// The document numbers and ids come from LedgerApp.DocRefs.
    public static string? DocHref(Ledgerline.Application.Ledger.DocRefsView refs, string docNo, int docId = 0) =>
        refs.Find(docNo, docId) is int id ? $"/gl/doc/{id}" : null;

    public static RenderFragment Link(string? href, string text) => b =>
    {
        if (href == null) { b.AddContent(0, text); return; }
        b.OpenComponent<MudBlazor.MudLink>(0);
        b.AddAttribute(1, "Href", href);
        b.AddAttribute(2, "ChildContent", (RenderFragment)(c => c.AddContent(0, text)));
        b.CloseComponent();
    };
}
