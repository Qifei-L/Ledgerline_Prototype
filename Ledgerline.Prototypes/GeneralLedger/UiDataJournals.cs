using Microsoft.Extensions.Primitives;

namespace Ledgerline.Prototypes.GeneralLedger;

/// The general journal pages' reads: journal-lines?template=&batch= (the batch's lines as journal-batch-lines plus the fields only the
/// general journal shows), general-journal-batches, and the line editors' lookups journal-accounts and journal-apply-docs.
public static partial class UiData
{
    public static void RegisterJournals()
    {
        Sources["journal-lines"] = JournalLines;
        Sources["general-journal-batches"] = GeneralJournalBatches;
        Sources["journal-accounts"] = JournalAccounts;
        Sources["journal-apply-docs"] = JournalApplyDocs;
    }

    static IQueryCollection Query(params (string Key, string? Value)[] kv) =>
        new QueryCollection(kv.Where(x => x.Value != null).ToDictionary(x => x.Key, x => new StringValues(x.Value)));

    /// The lines of a batch as the journal pages read them (journal-batch-lines, plus the general journal's extra fields).
    // Through the registered source, so wrappers (UiDataWht.cs: 预扣税额 / 实付金额) answer writes too.
    public static object JournalLinesOf(GlBook gl, string template, string batch) => Sources["journal-lines"](gl, Query(("template", template), ("batch", batch)));

    /// journal-lines?template=&batch=: journal-batch-lines plus 一般过账类型 and the line's fields the desktop edits as the book keeps them.
    static object JournalLines(GlBook gl, IQueryCollection q)
    {
        var r = (Row)JournalBatchLines(gl, q);
        var template = Str(q, "template")!;
        var b = Str(q, "batch") is { } name ? gl.Batches.FirstOrDefault(x => x.Name == name && x.Template == template) : gl.Batches.FirstOrDefault(x => x.Template == template);
        var byNo = (b?.Lines ?? []).ToDictionary(l => l.LineNo);
        foreach (var row in (List<Row>)r["rows"]!)
            if (row["lineNo"] is int n && byNo.TryGetValue(n, out var l))
                row["genPostingType"] = l.GenPostingType?.Text();
        return r;
    }

    /// general-journal-batches: the batches of the template 一般 (the batch filter's options).
    static object GeneralJournalBatches(GlBook gl, IQueryCollection q) => BatchesOf(gl, q, GlBook.JournalTemplate);

    /// journal-accounts?type=总账科目|客户|供应商|银行账户: what a journal line's account no. can be (posting G/L accounts only).
    static object JournalAccounts(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        IEnumerable<Row> rows = JnlAccTypeText.Parse(Str(q, "type")) switch
        {
            JnlAccType.GL => m.Accounts.Where(a => gl.InfoOf(a.Id).Type == AccType.Posting).Select(a => R(("no", a.Code), ("name", a.Name))),
            JnlAccType.Customer => m.Contacts.Where(c => c.IsCustomer).Select(c => R(("no", c.Cust.No), ("name", c.Name))),
            JnlAccType.Vendor => m.Contacts.Where(c => c.IsVendor).Select(c => R(("no", c.Vend.No), ("name", c.Name))),
            _ => m.BankAccounts.Select(x => R(("no", x.Code), ("name", $"{x.Name}{(x.Currency == "" ? "" : $"（{x.Currency}）")}")))
        };
        return List(rows, q, ["no", "name"]);
    }

    /// journal-apply-docs?accountType=&accountNo=: the open entries of a journal line's customer / vendor (核销单据编号's options).
    static object JournalApplyDocs(GlBook gl, IQueryCollection q)
    {
        var t = JnlAccTypeText.Parse(Str(q, "accountType"));
        if (t is not (JnlAccType.Customer or JnlAccType.Vendor) || Str(q, "accountNo") is not { } no) return List([], q, ["documentNo"]);
        var cust = t == JnlAccType.Customer;
        var c = gl.M.Contacts.FirstOrDefault(x => (cust ? x.IsCustomer : x.IsVendor) && ((cust ? x.Cust.No : x.Vend.No) == no || x.Name == no));
        if (c == null) return List([], q, ["documentNo"]);
        var rows = gl.CvOf(cust ? CvSide.Customer : CvSide.Vendor).Where(e => e.ContactId == c.Id && e.Open)
            .Select(e => R(("documentNo", e.DocNo), ("label", $"{e.DocType.Text()} {D(e.Date)} 剩余 {e.Remaining:N2} {(e.Currency == "" ? "" : e.Currency)}".TrimEnd())));
        return List(rows, q, ["documentNo", "label"]);
    }
}
