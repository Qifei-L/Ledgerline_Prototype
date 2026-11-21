namespace Ledgerline.Prototypes.GeneralLedger;

/// What a posting would append, without keeping it (BC's 预览过账).
public record PostingPreview(List<GlEntry> Entries, List<VatEntry> Vat, List<Ile> Iles, string? Error, string What)
{
    /// Customer / vendor detailed entries, bank ledger entries.
    public List<DtlEntry> Dtl { get; init; } = [];
    public List<CvEntry> Cv { get; init; } = [];
    public List<BankEntry> Bank { get; init; } = [];
    /// Warehouse entries (Warehouse.cs).
    public List<WhseEntry> Whse { get; init; } = [];
}

public partial class GlBook
{
    /// Run a posting, collect what it appended, then cut everything back (lists, number series, indexes, changed records).
    public PostingPreview DryRun(string what, Func<object?> post)
    {
        var mark = MarkNow();
        var runs = RecurringLines.ToDictionary(r => r, r => r.Runs.Count);
        string? error = null;
        _depth++;
        try { post(); }
        catch (ArgumentException e) { error = e.Message; }
        var entries = Entries.Skip(mark.Counts[1]).ToList();
        var vat = VatEntries.Skip(mark.Counts[5]).Select(v => v.Copy()).ToList();
        var iles = Iles.Skip(mark.Counts[2]).ToList();
        var cv = CvEntries.Skip(mark.Counts[6]).ToList();
        var dtl = DtlEntries.Skip(mark.Counts[7]).ToList();
        var bank = BankEntries.Skip(mark.Counts[8]).ToList();
        var whse = Whse.Entries.Skip(mark.Counts[15]).ToList();
        Rollback(mark, true);
        _depth--;
        if (_depth == 0) _undo.Clear();
        foreach (var (r, n) in runs) if (r.Runs.Count > n) r.Runs.RemoveRange(n, r.Runs.Count - n);
        return new PostingPreview(entries, vat, iles, error, what) { Cv = cv, Dtl = dtl, Bank = bank, Whse = whse };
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

    /// Preview a journal batch: what posting it would append (ledger entries, applications, gains / losses), nothing kept.
    public PostingPreview PreviewBatch(string batch)
    {
        var b = Batch(batch);
        var errors = JournalErrors(b);
        if (errors.Count == 0) return DryRun($"日记账批 {b.Template}/{batch}", () => PostJournal(batch));
        List<GlEntry> drafts = [];
        try { drafts = PreviewJournal(batch); }
        catch (ArgumentException e) { errors.Add(e.Message); }
        return new PostingPreview(drafts, [], [], string.Join("；", errors), $"日记账批 {b.Template}/{batch}");
    }
}
