using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Prototypes.Components.Shared;

/// One row of 查找分录 (Navigate): a table, how many entries this document has in it, and the list page filtered to them.
public record NavRow(string Table, int Count, string Href)
{
    /// The table's short name for a collapsed summary: 总账, 客户, 明细客户, 增值税, 商品, 价值 ...
    public string Short => Table.Replace("分类账分录", "").Replace("账户", "").Replace("分录", "");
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
            new("总账分录", v.GlEntries.Count,
                $"/gl/entries?doc={q}" + (date == null ? "" : $"&from={date:yyyy-MM-dd}&to={date:yyyy-MM-dd}")),
            new("客户分类账分录", v.CustomerEntries.Count, $"/ar/entries?doc={q}{dq}"),
            new("明细客户分类账分录", v.CustomerDetails.Count, $"/ar/detailed?doc={q}{dq}"),
            new("供应商分类账分录", v.VendorEntries.Count, $"/ap/entries?doc={q}{dq}"),
            new("明细供应商分类账分录", v.VendorDetails.Count, $"/ap/detailed?doc={q}{dq}"),
            new("银行账户分类账分录", v.BankEntries.Count, $"/bank/entries?doc={q}{dq}"),
            new("增值税分录", v.VatEntries.Count, $"/tax/entries?doc={q}"),
            new("预扣税分录", v.WhtEntries.Count, $"/tax/wht?doc={q}"),
            new("商品分类账分录", v.Iles.Count, $"/gl/ile?doc={q}"),
            new("价值分录", v.Values.Count, $"/gl/values?doc={q}"),
        };
        return rows.Where(r => r.Count > 0).ToList();
    }
}
