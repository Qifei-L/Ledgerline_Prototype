using System.Runtime.CompilerServices;

namespace Ledgerline.Prototypes.GeneralLedger;

/// 查找分录 (gl.navigate) as tabs: one ledger's entries of a document, all of them, in a few compact columns.
///   navigate-entries?doc=&date=&ledger=gl|cust|custDtl|vend|vendDtl|bank|vat|wht|item|value
/// Every row carries `page` / `params`: the ledger's own list page filtered to the document (the row's link).
/// Registered at module load, so no other file needs to know about it.
public static partial class UiData
{
    [ModuleInitializer]
    internal static void RegisterNavEntries() => Sources["navigate-entries"] = NavigateEntries;

    static readonly Dictionary<string, string> NavLedgers = new()
    {
        ["gl"] = "总账分录", ["cust"] = "客户分类账分录", ["custDtl"] = "明细客户分类账分录", ["vend"] = "供应商分类账分录",
        ["vendDtl"] = "明细供应商分类账分录", ["bank"] = "银行账户分类账分录", ["vat"] = "增值税分录", ["wht"] = "预扣税分录",
        ["item"] = "商品分类账分录", ["value"] = "价值分录",
    };

    static object NavigateEntries(GlBook gl, IQueryCollection q)
    {
        var no = Str(q, "doc");
        var ledger = Str(q, "ledger") ?? "gl";
        if (!NavLedgers.TryGetValue(ledger, out var table)) throw new ArgumentException($"ledger 看不懂：{ledger}（{string.Join(" / ", NavLedgers.Keys)}）");
        if (no == null) return R(("total", 0), ("rows", new List<Row>()));
        var date = Date(q, "date");
        var docNo = gl.Doc(no)?.No ?? gl.Entries.FirstOrDefault(e => e.DocNo.Equals(no, StringComparison.OrdinalIgnoreCase))?.DocNo ?? no;
        bool On(DateTime d) => date == null || d.Date == date.Value.Date;
        var m = gl.M;
        string? Acc(int id) => m.Acc(id) is { } a ? CodeName(a.Code, a.Name) : null;
        string? Who(int id) => id == 0 ? null : m.ContactById(id)?.Name;
        // The row's link: the ledger's list page filtered to the document (as the counts of the old 查找分录 linked).
        var target = DocNav.Rows(gl, docNo, date).FirstOrDefault(r => r.Table == table) is { } nav ? UiPages.PageOfHref(nav.Href) : null;
        Row Link(Row r)
        {
            r["page"] = target?.Page;
            r["params"] = target?.Params;
            return r;
        }
        IEnumerable<Row> rows = ledger switch
        {
            "gl" => gl.Entries.Where(e => e.DocNo == docNo && On(e.Date)).OrderBy(e => e.No).Select(e => R(
                ("entryNo", e.No), ("date", D(e.Date)), ("account", Acc(e.AccountId)), ("memo", e.Memo), ("debit", e.Debit), ("credit", e.Credit),
                ("contact", Who(e.ContactId)))),
            "cust" or "vend" => gl.CvEntries.Where(e => e.Side == (ledger == "cust" ? CvSide.Customer : CvSide.Vendor) && e.DocNo == docNo && On(e.Date))
                .OrderBy(e => e.No).Select(e => R(
                    ("entryNo", e.No), ("date", D(e.Date)), ("docType", e.DocType.Text()), ("contact", Who(e.ContactId)), ("description", e.Description),
                    ("currencyCode", e.Currency), ("amount", e.Amount), ("remaining", e.Remaining), ("dueDate", D(e.DueDate)), ("open", e.Open ? "是" : "否"))),
            "custDtl" or "vendDtl" => gl.DtlEntries.Where(e => e.Side == (ledger == "custDtl" ? CvSide.Customer : CvSide.Vendor) && e.DocNo == docNo && On(e.Date))
                .OrderBy(e => e.No).Select(e => R(
                    ("entryNo", e.No), ("date", D(e.Date)), ("type", e.Type.Text()), ("docType", e.DocType.Text()), ("cvEntryNo", e.EntryNo),
                    ("contact", Who(e.ContactId)), ("currencyCode", e.Currency), ("amount", e.Amount), ("amountLcy", e.AmountLcy))),
            "bank" => gl.BankEntries.Where(e => e.DocNo == docNo && On(e.Date)).OrderBy(e => e.No).Select(e => R(
                ("entryNo", e.No), ("date", D(e.Date)), ("bank", e.Bank), ("description", e.Description), ("currencyCode", e.Currency),
                ("amount", e.Amount), ("amountLcy", e.AmountLcy), ("open", e.Open ? "是" : "否"))),
            "vat" => gl.VatEntries.Where(v => v.DocNo == docNo && On(v.PostingDate)).OrderBy(v => v.No).Select(v => R(
                ("entryNo", v.No), ("date", D(v.PostingDate)), ("type", v.Type.Text()), ("vatBus", v.VatBus), ("vatProd", v.VatProd),
                ("taxType", v.TaxType), ("base", v.Base), ("amount", v.Amount), ("contact", Who(v.ContactId)))),
            "wht" => gl.WhtEntries.Where(w => w.DocNo == docNo && On(w.Date)).OrderBy(w => w.No).Select(w => R(
                ("entryNo", w.No), ("date", D(w.Date)), ("invoiceNo", w.InvoiceNo), ("whtBus", w.WhtBus), ("whtProd", w.WhtProd),
                ("base", w.Base), ("percent", w.Percent), ("amount", w.Amount), ("contact", Who(w.ContactId)))),
            "item" => gl.Iles.Where(e => e.DocNo == docNo && On(e.Date)).OrderBy(e => e.No).Select(e => R(
                ("entryNo", e.No), ("date", D(e.Date)), ("itemNo", m.ItemById(e.ItemId)?.No), ("description", m.ItemById(e.ItemId)?.Name),
                ("location", m.LocName(e.LocationId)), ("quantity", e.Qty), ("lotNo", e.LotNo ?? e.SerialNo))),
            _ => ValueRows(gl, docNo, On),
        };
        var list = rows.Select(Link).ToList();
        return R(("total", list.Count), ("rows", list));
    }

    /// 价值分录: those of the document's item ledger entries, and the ones posted under its number (as DocNav counts them).
    static IEnumerable<Row> ValueRows(GlBook gl, string docNo, Func<DateTime, bool> on)
    {
        var iles = gl.Iles.Where(e => e.DocNo == docNo && on(e.Date)).Select(e => e.No).ToHashSet();
        return gl.Values.Where(v => iles.Contains(v.IleNo) || (v.DocNo == docNo && on(v.Date))).OrderBy(v => v.No).Select(v => R(
            ("entryNo", v.No), ("date", D(v.Date)), ("itemNo", gl.M.ItemById(v.ItemId)?.No), ("ileNo", v.IleNo), ("entryType", v.EntryType.Text()),
            ("expected", v.ExpectedAmount), ("actual", v.ActualAmount), ("invoicedQty", v.InvoicedQty)));
    }
}
