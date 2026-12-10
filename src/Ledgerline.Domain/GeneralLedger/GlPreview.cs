namespace Ledgerline.Domain.GeneralLedger;

/// What a posting would append, without keeping it (preview posting).
public record PostingPreview(List<GlEntry> Entries, List<VatEntry> Vat, List<Ile> Iles, string? Error, string What)
{
    /// Customer / vendor detailed entries, bank ledger entries.
    public List<DtlEntry> Dtl { get; init; } = [];
    public List<CvEntry> Cv { get; init; } = [];
    public List<BankEntry> Bank { get; init; } = [];
    /// Value entries, withholding tax entries: the lookup-entries style preview needs every table (the same as lookup entries after posting).
    public List<ValueEntry> Values { get; init; } = [];
    public List<WhtEntry> Wht { get; init; } = [];
}

public partial class GlBook
{
    /// Above 0 while a DryRun is running: posting skips what the rollback can't cut back (writing a document's typed
    /// parallel currency rates into the rate table).
    int _dryRuns;

    /// Above 0 while DryRunForTotals runs: stock checks (lot / serial on hand, prevent negative inventory) don't stop the posting,
    /// a shortage is taken as untracked stock. Only for working out a document's totals; real posting and preview posting check as usual.
    int _stockFree;
    internal bool StockChecksOff => _stockFree > 0;

    /// Trial posting used to work out document totals: the same as DryRun, except that insufficient stock is not an error (totals do not depend on stock; amounts and tax are still worked out; stock problems are left to posting).
    public PostingPreview DryRunForTotals(string what, Func<object?> post)
    {
        _stockFree++;
        try { return DryRun(what, post); }
        finally { _stockFree--; }
    }

    /// Trial run of a posting that also changes its own document, draft or order in place (status, posted document numbers,
    /// delivered / invoiced quantities, counted quantities): DryRun cuts back only what the ledger appended or recorded with Touch,
    /// so the record is copied first and every property put back afterwards (the same copy-and-restore the order posting uses on
    /// failure). No change-log lines are written while it runs. With no record (number not found) it is a plain DryRun, whose
    /// posting then reports the missing record as the error.
    public PostingPreview DryRunKeeping<T>(string what, T? record, Func<object?> post) where T : class
    {
        if (record == null) return DryRun(what, post);
        var before = System.Text.Json.JsonSerializer.Serialize(record);
        var quiet = M.Quiet;
        M.Quiet = true;
        try { return DryRun(what, post); }
        finally
        {
            M.Quiet = quiet;
            var back = System.Text.Json.JsonSerializer.Deserialize<T>(before)!;
            foreach (var p in typeof(T).GetProperties())
                if (p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0
                    && !p.IsDefined(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), true))
                    p.SetValue(record, p.GetValue(back));
        }
    }

    /// Run a posting, collect what it appended, then cut everything back (lists, number series, indexes, changed records).
    public PostingPreview DryRun(string what, Func<object?> post)
    {
        var mark = MarkNow();
        _dryRuns++;
        string? error = null;
        List<GlEntry> entries = [];
        List<VatEntry> vat = [];
        List<Ile> iles = [];
        List<CvEntry> cv = [];
        List<DtlEntry> dtl = [];
        List<BankEntry> bank = [];
        List<ValueEntry> values = [];
        List<WhtEntry> wht = [];
        _depth++;
        using var _ = Money.Scope(M.Company.AmountDecimals);
        Exception? failed = null;
        try
        {
            post();
        }
        catch (Exception e) when (e is ArgumentException or Ledgerline.Domain.Platform.DomainException)
        {
            error = e.Message;
        }
        catch (Exception e)
        {
            failed = e;   // Other exceptions are still thrown outward; if the cleanup below fails by itself it must not cover it (see RollbackQuietly)
            throw;
        }
        finally
        {
            try
            {
                entries = Entries.After(mark.Counts[1]).ToList();
                vat = VatEntries.After(mark.Counts[5]).Select(v => v.Copy()).ToList();
                iles = Iles.After(mark.Counts[2]).ToList();
                cv = CvEntries.After(mark.Counts[6]).ToList();
                dtl = DtlEntries.After(mark.Counts[7]).ToList();
                bank = BankEntries.After(mark.Counts[8]).ToList();
                values = Values.After(mark.Counts[3]).ToList();
                wht = WhtEntries.After(mark.Counts[9]).ToList();
                Rollback(mark, true);
            }
            catch when (failed != null) { }
            _depth--;
            _dryRuns--;
            if (_depth == 0) _undo.Clear();
        }
        return new PostingPreview(entries, vat, iles, error, what) { Cv = cv, Dtl = dtl, Bank = bank, Values = values, Wht = wht };
    }

    /// Preview the credit memo / reversal of a posted document, dated on the document date or, outside the allowed period, the first open day.
    public PostingPreview PreviewCorrection(GlDoc orig)
    {
        var date = InRange(orig.Date) ? orig.Date : FirstOpenDate();
        var kind = orig.Kind switch { GlKind.SalesInvoice => L.T("Sales credit"), GlKind.PurchaseInvoice => L.T("Purchase credit"), _ => L.T("Reversal document") };
        return DryRun(L.T("{1} of {0} (posting date {2:yyyy-MM-dd})", orig.No, kind, date), () => GlOps.Reverse(this, orig.No, new ReverseReq(date)));
    }
}
