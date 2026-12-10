namespace Ledgerline.Domain.GeneralLedger;

/// What a posting would append, without keeping it (预览过账).
public record PostingPreview(List<GlEntry> Entries, List<VatEntry> Vat, List<Ile> Iles, string? Error, string What)
{
    /// Customer / vendor detailed entries, bank ledger entries.
    public List<DtlEntry> Dtl { get; init; } = [];
    public List<CvEntry> Cv { get; init; } = [];
    public List<BankEntry> Bank { get; init; } = [];
}

public partial class GlBook
{
    /// Run a posting, collect what it appended, then cut everything back (lists, number series, indexes, changed records).
    public PostingPreview DryRun(string what, Func<object?> post)
    {
        var mark = MarkNow();
        string? error = null;
        List<GlEntry> entries = [];
        List<VatEntry> vat = [];
        List<Ile> iles = [];
        List<CvEntry> cv = [];
        List<DtlEntry> dtl = [];
        List<BankEntry> bank = [];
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
            failed = e;   // 别的异常照旧往外抛；下面的清理自己再失败时不能盖掉它（见 RollbackQuietly）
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
                Rollback(mark, true);
            }
            catch when (failed != null) { }
            _depth--;
            if (_depth == 0) _undo.Clear();
        }
        return new PostingPreview(entries, vat, iles, error, what) { Cv = cv, Dtl = dtl, Bank = bank };
    }

    /// Preview the credit memo / reversal of a posted document, dated on the document date or, outside the allowed period, the first open day.
    public PostingPreview PreviewCorrection(GlDoc orig)
    {
        var date = InRange(orig.Date) ? orig.Date : FirstOpenDate();
        var kind = orig.Kind switch { GlKind.SalesInvoice => "销售贷项", GlKind.PurchaseInvoice => "采购贷项", _ => "冲销单" };
        return DryRun($"{orig.No} 的{kind}（过账日期 {date:yyyy-MM-dd}）", () => GlOps.Reverse(this, orig.No, new ReverseReq(date)));
    }
}
