using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Prototypes.Components.Shared;

/// One row of Find entries (Navigate): a table, how many entries this document has in it, and the list page filtered to them.
public record NavRow(string Table, int Count, string Href)
{
    /// The table's short name for a collapsed summary: G/L, Customer, Detailed customer, VAT, Item, Value ...
    public string Short => L.Norm(Table) switch
    {
        "G/L entries" => L.T("General ledger"),
        "Customer ledger entry" => L.T("Customer"),
        "Detailed customer ledger entries" => L.T("Detailed customer"),
        "Vendor ledger entries" => L.T("Vendor"),
        "Detailed vendor ledger entries" => L.T("Detailed vendor"),
        "Bank account ledger entries" => L.T("Bank"),
        "VAT entries list" => L.T("VAT"),
        "Withholding tax entries list" => L.T("Withholding tax"),
        "Item ledger entry" => L.T("Item"),
        "Value entries" => L.T("Value"),
        _ => Table,
    };
}

public static class DocNav
{
    /// BC's Navigate for a document no. (and posting date, if given): one row per table that has entries for it.
    /// The entries come from LedgerApp.DocEntries (same document no. and date).
    public static List<NavRow> Rows(Ledgerline.Application.Ledger.DocEntriesView v, DateTime? date)
    {
        var q = Uri.EscapeDataString(v.DocNo);
        var dq = date == null ? "" : $"&date={date:yyyy-MM-dd}";
        var rows = new List<NavRow>
        {
            new(L.T("G/L entries"), v.GlEntries.Count,
                $"/gl/entries?doc={q}" + (date == null ? "" : $"&from={date:yyyy-MM-dd}&to={date:yyyy-MM-dd}")),
            new(L.T("Customer ledger entry"), v.CustomerEntries.Count, $"/ar/entries?doc={q}{dq}"),
            new(L.T("Detailed customer ledger entries"), v.CustomerDetails.Count, $"/ar/detailed?doc={q}{dq}"),
            new(L.T("Vendor ledger entries"), v.VendorEntries.Count, $"/ap/entries?doc={q}{dq}"),
            new(L.T("Detailed vendor ledger entries"), v.VendorDetails.Count, $"/ap/detailed?doc={q}{dq}"),
            new(L.T("Bank account ledger entries"), v.BankEntries.Count, $"/bank/entries?doc={q}{dq}"),
            new(L.T("VAT entries list"), v.VatEntries.Count, $"/tax/entries?doc={q}"),
            new(L.T("Withholding tax entries list"), v.WhtEntries.Count, $"/tax/wht?doc={q}"),
            new(L.T("Item ledger entry"), v.Iles.Count, $"/gl/ile?doc={q}"),
            new(L.T("Value entries"), v.Values.Count, $"/gl/values?doc={q}"),
        };
        return rows.Where(r => r.Count > 0).ToList();
    }
}
