namespace Ledgerline.Domain.GeneralLedger;

// Application document: the only way the accountant applies customer / vendor ledger entries to each other.
// Saved as a draft (Unposted) first, edited, then posted: posting calls GlBook.PostApplication unchanged with the document's
// values (the applying entry, the entries it is applied to with an amount or blank = all that is open, the date) and keeps
// the application number it returns. Unapply calls GlBook.Unapply unchanged for that application and keeps the document
// (status Unapplied). All real checks are made when it posts; saving only refuses what cannot be stored.

public enum ApplicationDocStatus { Open, Posted, Unapplied }

/// Application document: side (customer / vendor), party, posting date, description, the applying entry (application entry, usually a payment or credit memo),
/// the entries it is applied to, and after posting the application it produced.
public class ApplicationDoc
{
    /// Version: new = 1, add 1 on every save (for the concurrent-change check).
    public int Version { get; set; } = 1;
    public int Id { get; set; }
    public string No { get; set; } = "";
    public CvSide Side { get; set; }
    /// Party (0 = not picked yet).
    public int ContactId { get; set; }
    public DateTime Date { get; set; }
    public string Memo { get; set; } = "";
    /// Application entry: the applying ledger entry's number (0 = not picked yet).
    public int EntryNo { get; set; }
    public ApplicationDocStatus Status { get; set; }
    /// The application number GlBook.PostApplication gave (0 while open).
    public int ApplicationNo { get; set; }
    /// The date the application was undone (set when unapplying).
    public DateTime? UnappliedDate { get; set; }
    /// Corrected from: the posted application document this draft corrects (its posting reverses it first); null = an ordinary draft.
    public string? CorrectsDocNo { get; set; }
    public List<ApplicationDocLine> Lines { get; set; } = new();
}

/// One entry the applying entry is applied to; Amount blank = all that is open.
public class ApplicationDocLine
{
    public int LineNo { get; set; }
    public int EntryNo { get; set; }
    public decimal? Amount { get; set; }
}

public partial class BcMaster
{
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.IApplicationDocTable ApplicationDocs { get; set; } = new Ledgerline.Domain.Tables.MemApplicationDocTable();
}

public record ApplicationDocLineReq(int EntryNo, decimal? Amount = null);
/// Save an application document draft. Side: customer / vendor (fixed once the draft exists).
public record ApplicationDocReq(string Side, DateTime Date, int? ContactId = null, int? EntryNo = null, string? Memo = null,
    List<ApplicationDocLineReq>? Lines = null, int? Version = null);
public record ApplicationDocUnapplyReq(DateTime? Date = null);

public static class ApplicationDocOps
{
    static string Table => L.T("Application document");
    const string Prefix = "AL";

    static int NextNo(IEnumerable<string> nos, string prefix) =>
        nos.Where(x => x.StartsWith(prefix + "-"))
            .Select(x => int.TryParse(x[(prefix.Length + 1)..], out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1;

    public static string StatusText(this ApplicationDocStatus s) => s switch
    {
        ApplicationDocStatus.Open => L.T("Not posted"), ApplicationDocStatus.Posted => L.T("Posted"), _ => L.T("Reversed")
    };

    static string SideKey(CvSide s) => s == CvSide.Customer ? "customer" : "vendor";

    public static ApplicationDoc Find(BcMaster m, string no) =>
        m.ApplicationDocs.ByNo(no) ?? throw new ArgumentException(L.T("Application not found: {0}", no));

    static ApplicationDoc OpenDoc(BcMaster m, string no)
    {
        var d = Find(m, no);
        if (d.Status != ApplicationDocStatus.Open) throw new ArgumentException(L.T("{0} is already posted", no));
        return d;
    }

    /// Save a draft: a new one when no is blank, else replace the open draft's header and lines. The party, the applying
    /// entry and the lines may still be missing (the page saves while the accountant picks); all of that is checked when
    /// it posts. Only what cannot be stored is refused here.
    public static ApplicationDoc Save(BcMaster m, string? no, ApplicationDocReq r)
    {
        var side = CvText.ParseSide(r.Side);
        var contact = r.ContactId is int cid && cid != 0 ? m.ContactById(cid) ?? throw new ArgumentException(L.T("Customer/vendor #{0} not found", cid)) : null;
        if (contact != null && !(side == CvSide.Customer ? contact.IsCustomer : contact.IsVendor))
            throw new ArgumentException(L.T("{0} is not a {1}", contact.Name, side.Text()));
        var lines = new List<ApplicationDocLine>();
        foreach (var (l, n) in (r.Lines ?? []).Select((l, i) => (l, i + 1)))
        {
            if (l.Amount < 0) throw new ArgumentException(L.T("Line {0}: application amount cannot be negative", n));
            lines.Add(new ApplicationDocLine { LineNo = n, EntryNo = l.EntryNo, Amount = l.Amount });
        }

        ApplicationDoc d;
        Dictionary<string, string?>? before = null;
        if (string.IsNullOrWhiteSpace(no))
        {
            d = new ApplicationDoc { Id = m.NextId(), No = $"{Prefix}-{m.ApplicationDocs.NextSeq(Prefix):000}", Side = side };
            m.ApplicationDocs.Add(d);
        }
        else
        {
            d = OpenDoc(m, no);
            DraftVersion.Check(d.Version, r.Version);
            if (d.Side != side) throw new ArgumentException(L.T("{0} is a {1} application", d.No, d.Side.Text()));
            before = DraftLog.Snap(m, d);
        }
        d.ContactId = contact?.Id ?? 0;
        d.Date = r.Date.Date;
        d.Memo = r.Memo?.Trim() ?? "";
        d.EntryNo = r.EntryNo ?? 0;
        d.Lines = lines;
        if (before == null) DraftLog.Created(m, Table, d.No);
        else { d.Version++; DraftLog.Changed(m, Table, d.No, before, d); }
        return d;
    }

    public static ApplicationDoc Delete(BcMaster m, string no)
    {
        var d = OpenDoc(m, no);
        m.ApplicationDocs.Remove(d);
        DraftLog.Deleted(m, Table, d.No);
        return d;
    }

    /// The request an open draft posts as: the same ApplyReq the direct post application takes. Used for the preview and for the
    /// posting itself. Everything about the entries (same party, same currency, open, dates, amounts, discount, tolerance,
    /// period) is checked by GlBook.PostApplication.
    public static ApplyReq PostReq(GlBook gl, string no)
    {
        var m = gl.M;
        var d = OpenDoc(m, no);
        if (d.ContactId == 0) throw new ArgumentException(L.T("Select a {0}", d.Side.Text()));
        if (d.EntryNo == 0) throw new ArgumentException(L.T("Select the entry to apply"));
        var applying = gl.Cv(d.Side, d.EntryNo);
        if (applying.ContactId != d.ContactId)
            throw new ArgumentException(L.T("Entry #{0} is not a {1} entry", applying.No, m.ContactById(d.ContactId)?.Name ?? $"#{d.ContactId}"));
        var lines = d.Lines.Where(l => l.EntryNo != 0).ToList();
        if (lines.Count == 0) throw new ArgumentException(L.T("Select at least one entry to apply"));
        foreach (var l in lines)
        {
            if (l.EntryNo == d.EntryNo) throw new ArgumentException(L.T("Line {0} is the application entry itself", l.LineNo));
            if (lines.Any(x => x != l && x.EntryNo == l.EntryNo)) throw new ArgumentException(L.T("Entry #{0} was selected more than once", l.EntryNo));
            if (l.Amount < 0) throw new ArgumentException(L.T("Line {0}: application amount cannot be negative", l.LineNo));
        }
        return new ApplyReq(SideKey(d.Side), d.EntryNo, lines.Select(l => new ApplyEntryReq(l.EntryNo, l.Amount)).ToList(), d.Date,
            d.Memo == "" ? null : d.Memo);
    }

    /// Post: GlBook.PostApplication with the draft's values; the document keeps the application number it returns.
    public static ApplicationDoc Post(GlBook gl, string no)
    {
        var d = OpenDoc(gl.M, no);
        if (d.CorrectsDocNo is { } fix && !gl.InCorrection) return PostedDocOps.PostCorrection(gl, fix, () => Post(gl, no));
        var app = gl.PostApplication(PostReq(gl, no));
        d.ApplicationNo = app;
        d.Status = ApplicationDocStatus.Posted;
        return d;
    }

    /// What Unapply undoes: GlBook.Unapply works on the latest application of an entry, so this is an entry of the document
    /// that took part in its application (the applying entry first; with several entries to apply from, the applying one
    /// is used last and may have given nothing), and it must still have this document's application as its latest one.
    public static (CvSide Side, int EntryNo) UnapplyTarget(GlBook gl, string no)
    {
        var d = Find(gl.M, no);
        if (d.Status == ApplicationDocStatus.Open) throw new ArgumentException(L.T("{0} is not posted yet", no));
        if (d.Status == ApplicationDocStatus.Unapplied) throw new ArgumentException(L.T("{0} is reversed", no));
        var dtl = gl.DtlEntries.OfApplication(d.Side, d.ApplicationNo).Where(x => x.Type == DtlType.Application && !x.Unapplied).ToList();
        if (dtl.Count == 0) throw new ArgumentException(L.T("The application of {0} has already been unapplied", no));
        var took = d.Lines.Select(l => l.EntryNo).Prepend(d.EntryNo).First(n => dtl.Any(x => x.EntryNo == n));
        var e = gl.Cv(d.Side, took);
        var latest = gl.LatestApplication(e);
        if (latest != d.ApplicationNo)
            throw new ArgumentException(L.T("Entry #{0} was applied again afterwards ({1}); unapply the later one first", e.No, ByApplication(gl.M, d.Side, latest)?.No ?? L.T("Application #{0}", latest)));
        return (d.Side, took);
    }

    /// Unapply: GlBook.Unapply for the document's application; the document stays, marked Unapplied.
    public static ApplicationDoc Unapply(GlBook gl, string no, ApplicationDocUnapplyReq? r)
    {
        var d = Find(gl.M, no);
        var (side, entryNo) = UnapplyTarget(gl, no);
        var app = gl.Unapply(side, entryNo, new UnapplyReq(r?.Date));
        d.Status = ApplicationDocStatus.Unapplied;
        d.UnappliedDate = gl.DtlEntries.OfApplication(side, app).Where(x => x.Unapplied && x.UnappliedByNo == x.No)
            .Select(x => (DateTime?)x.Date).DefaultIfEmpty(r?.Date).Max();
        return d;
    }

    /// The posted application document that produced an application, if any.
    public static ApplicationDoc? ByApplication(BcMaster m, CvSide side, int applicationNo) =>
        applicationNo == 0 ? null
            : m.ApplicationDocs.PostedOfApplication(side, applicationNo);
}
