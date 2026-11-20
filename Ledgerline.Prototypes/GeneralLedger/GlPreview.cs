namespace Ledgerline.Prototypes.GeneralLedger;

/// What a posting would append, without keeping it (BC's 预览过账).
public record PostingPreview(List<GlEntry> Entries, List<VatEntry> Vat, List<Ile> Iles, string? Error, string What);

public partial class GlBook
{
    /// Run a posting, collect what it appended, then cut everything back (lists, number series, indexes).
    /// Only for postings that append: documents, credit memos / reversals of documents, recurring runs.
    public PostingPreview DryRun(string what, Func<object?> post)
    {
        var mark = (Docs.Count, Entries.Count, Iles.Count, Values.Count, Registers.Count, VatEntries.Count);
        var seq = new Dictionary<GlKind, int>(_seq);
        var (id, txn, lastTxn) = (_id, _txn, _lastTxn);
        var runs = RecurringLines.ToDictionary(r => r, r => r.Runs.Count);
        string? error = null;
        try { post(); }
        catch (ArgumentException e) { error = e.Message; }
        var entries = Entries.Skip(mark.Item2).ToList();
        var vat = VatEntries.Skip(mark.Item6).ToList();
        var iles = Iles.Skip(mark.Item3).ToList();

        // Back to where we were.
        Docs.RemoveRange(mark.Item1, Docs.Count - mark.Item1);
        Entries.RemoveRange(mark.Item2, Entries.Count - mark.Item2);
        foreach (var list in _byItem.Values) list.RemoveAll(x => x.No > mark.Item3);
        Iles.RemoveRange(mark.Item3, Iles.Count - mark.Item3);
        Values.RemoveRange(mark.Item4, Values.Count - mark.Item4);
        Registers.RemoveRange(mark.Item5, Registers.Count - mark.Item5);
        VatEntries.RemoveRange(mark.Item6, VatEntries.Count - mark.Item6);
        _seq.Clear(); foreach (var (k, v) in seq) _seq[k] = v;
        (_id, _txn, _lastTxn) = (id, txn, lastTxn);
        foreach (var (r, n) in runs) if (r.Runs.Count > n) r.Runs.RemoveRange(n, r.Runs.Count - n);
        _version++;
        return new PostingPreview(entries, vat, iles, error, what);
    }

    /// Preview the credit memo / reversal of a posted document, dated on the document date or, outside the allowed period, its first day.
    public PostingPreview PreviewCorrection(GlDoc orig)
    {
        var date = InRange(orig.Date) ? orig.Date : AllowFrom;
        var kind = orig.Kind switch { GlKind.SalesInvoice => "销售贷项", GlKind.PurchaseInvoice => "采购贷项", _ => "冲销单" };
        return DryRun($"{orig.No} 的{kind}（过账日期 {date:yyyy-MM-dd}）", () => GlOps.Reverse(this, orig.No, new ReverseReq(date)));
    }

    /// Preview running the recurring journal on a date.
    public PostingPreview PreviewRecurring(DateTime date) =>
        DryRun($"运行定期日记账（{date:yyyy-MM-dd}）", () =>
        {
            var docs = RunRecurring(date);
            if (docs.Count == 0) throw new ArgumentException($"{date:yyyy-MM} 的定期日记账都已经运行过，没有要过账的");
            return docs;
        });

    /// Preview a general journal batch (nothing is appended: the drafts come straight from PreviewJournal).
    public PostingPreview PreviewBatch(string batch)
    {
        var b = Batch(batch);
        var errors = JournalErrors(b);
        List<GlEntry> drafts = [];
        try { drafts = PreviewJournal(batch); }
        catch (ArgumentException e) { errors.Add(e.Message); }
        return new PostingPreview(drafts, [], [], errors.Count == 0 ? null : string.Join("；", errors), $"日记账批 {JournalTemplate}/{batch}");
    }
}
