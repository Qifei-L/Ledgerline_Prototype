using Ledgerline.Prototypes.GeneralLedger;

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
    public static List<NavRow> Rows(GlBook gl, string docNo, DateTime? date)
    {
        bool On(DateTime d) => date == null || d.Date == date.Value.Date;
        var q = Uri.EscapeDataString(docNo);
        var dq = date == null ? "" : $"&date={date:yyyy-MM-dd}";
        var iles = gl.Iles.Where(e => e.DocNo == docNo && On(e.Date)).Select(e => e.No).ToHashSet();
        // Each Href is a list page path; the desktop links a row only when a page description has that path (UiPages.PageOfHref),
        // so 明细客户 / 银行 / 增值税 / 预扣税 show their counts without a link until those pages exist.
        var rows = new List<NavRow>
        {
            new("总账分录", gl.Entries.Count(e => e.DocNo == docNo && On(e.Date)),
                $"/gl/entries?doc={q}" + (date == null ? "" : $"&from={date:yyyy-MM-dd}&to={date:yyyy-MM-dd}")),
            new("客户分类账分录", gl.CvEntries.Count(e => e.Side == CvSide.Customer && e.DocNo == docNo && On(e.Date)), $"/ar/entries?doc={q}{dq}"),
            new("明细客户分类账分录", gl.DtlEntries.Count(e => e.Side == CvSide.Customer && e.DocNo == docNo && On(e.Date)), $"/ar/detailed?doc={q}{dq}"),
            new("供应商分类账分录", gl.CvEntries.Count(e => e.Side == CvSide.Vendor && e.DocNo == docNo && On(e.Date)), $"/ap/entries?doc={q}{dq}"),
            new("明细供应商分类账分录", gl.DtlEntries.Count(e => e.Side == CvSide.Vendor && e.DocNo == docNo && On(e.Date)), $"/ap/detailed-entries?doc={q}{dq}"),
            new("银行账户分类账分录", gl.BankEntries.Count(e => e.DocNo == docNo && On(e.Date)), $"/bank/entries?doc={q}{dq}"),
            new("增值税分录", gl.VatEntries.Count(v => v.DocNo == docNo && On(v.PostingDate)), $"/tax/entries?doc={q}"),
            new("预扣税分录", gl.WhtEntries.Count(w => w.DocNo == docNo && On(w.Date)), $"/tax/wht?doc={q}"),
            new("商品分类账分录", iles.Count, $"/gl/ile?doc={q}"),
            new("价值分录", gl.Values.Count(v => iles.Contains(v.IleNo) || (v.DocNo == docNo && On(v.Date))), $"/gl/values?doc={q}"),
        };
        return rows.Where(r => r.Count > 0).ToList();
    }
}
