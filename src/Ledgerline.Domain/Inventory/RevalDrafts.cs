using Ledgerline.Domain.Platform;

namespace Ledgerline.Domain.GeneralLedger;

// Inventory revaluation draft (BC: Revaluation Journal). Saved as a draft (Unposted) first like the other inventory documents, edited, then
// posted through the one revaluation posting GlBook.PostRevaluation: every line with a difference becomes its own
// revaluation document, all lines together or none. The draft keeps only what the accountant entered (date, location,
// reason code, variance account, item and new unit cost); stock, old cost and the difference are read live.

public enum RevalDraftStatus { Open, Posted }

/// Inventory revaluation: header for the whole batch, one line per item.
public class RevalDraft
{
    /// Version: new = 1, add 1 on every save (for the concurrent-change check).
    public int Version { get; set; } = 1;
    public int Id { get; set; }
    public string No { get; set; } = "";
    public DateTime Date { get; set; }
    /// Warehouse; 0 = all locations.
    public int LocationId { get; set; }
    public string? ReasonCode { get; set; }
    /// Revaluation difference account (account code); blank = each item's posting setup.
    public string? VarianceAccount { get; set; }
    /// Revaluation description (written to the revaluation document), department, project, and whether to also update the standard cost on the item card: all handed to GlBook.PostRevaluation.
    public string? Reason { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
    public bool UpdateStandardCost { get; set; }
    public RevalDraftStatus Status { get; set; }
    /// The revaluation documents it posted, one per item with a difference (empty while open).
    public List<string> PostedDocNos { get; set; } = new();
    public List<RevalDraftLine> Lines { get; set; } = new();
}

public class RevalDraftLine
{
    public int LineNo { get; set; }
    public int ItemId { get; set; }
    public decimal NewUnitCost { get; set; }
    /// Revalue only this inbound entry (item entry no.); empty = revalue all stock by warehouse.
    public int? ApplyToIleNo { get; set; }
}

public partial class BcMaster
{
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.IRevalDraftTable RevalDrafts { get; set; } = new Ledgerline.Domain.Tables.MemRevalDraftTable();
}

public record RevalDraftLineReq(string Item, decimal NewUnitCost, int? ApplyToIleNo = null);
public record RevalDraftReq(DateTime Date, string? Location = null, string? ReasonCode = null, string? VarianceAccount = null,
    List<RevalDraftLineReq>? Lines = null, string? Reason = null, string? Dept = null, string? Project = null, bool UpdateStandardCost = false, int? Version = null);

public static class RevalDraftOps
{
    static string Table => L.T("Inventory revaluation");
    const string Prefix = "RV";

    static int NextNo(IEnumerable<string> nos, string prefix) =>
        nos.Where(x => x.StartsWith(prefix + "-"))
            .Select(x => int.TryParse(x[(prefix.Length + 1)..], out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1;

    public static string StatusText(this RevalDraftStatus s) => s == RevalDraftStatus.Open ? L.T("Not posted") : L.T("Posted");

    /// Save a draft: a new one when no is blank, else replace the open draft's header and lines.
    public static RevalDraft SaveDraft(BcMaster m, string? no, RevalDraftReq r)
    {
        m.RequireModule(BookModule.Inventory);
        m.RequireInvFeature(InvFeature.Revaluation);
        var loc = string.IsNullOrWhiteSpace(r.Location) ? 0 : m.RequireLocationId(r.Location, Table).Value;
        if (r.ReasonCode != null && m.ReasonCodes.All(x => x.Code != r.ReasonCode)) throw new ArgumentException(L.T("Reason code not found: {0}", r.ReasonCode));
        var variance = string.IsNullOrWhiteSpace(r.VarianceAccount) ? null : r.VarianceAccount.Trim();
        if (variance != null) m.AccByCode(variance);
        var lines = new List<RevalDraftLine>();
        foreach (var (l, n) in (r.Lines ?? []).Select((l, i) => (l, i + 1)))
        {
            var item = GlOps.FindItem(m, l.Item);
            if (item.Type != ItemType.Inventory) throw new ArgumentException(L.T("Line {0}: {1} is not an inventory item", n, item.Name));
            if (l.NewUnitCost < 0) throw new ArgumentException(L.T("Line {0}: new unit cost cannot be negative", n));
            if (l.ApplyToIleNo is <= 0) throw new ArgumentException(L.T("Line {0}: item entry no. must be greater than 0", n));
            lines.Add(new RevalDraftLine { LineNo = n, ItemId = item.Id, NewUnitCost = l.NewUnitCost, ApplyToIleNo = l.ApplyToIleNo });
        }

        RevalDraft d;
        Dictionary<string, string?>? before = null;
        if (string.IsNullOrWhiteSpace(no))
        {
            d = new RevalDraft { Id = m.NextId(), No = $"{Prefix}-{m.RevalDrafts.NextSeq(Prefix):000}" };
            m.RevalDrafts.Add(d);
        }
        else
        {
            d = OpenDraft(m, no);
            DraftVersion.Check(d.Version, r.Version);
            before = DraftLog.Snap(m, d);
        }
        d.Date = r.Date.Date;
        d.LocationId = loc;
        d.ReasonCode = r.ReasonCode;
        d.VarianceAccount = variance;
        d.Reason = string.IsNullOrWhiteSpace(r.Reason) ? null : r.Reason.Trim();
        d.Dept = string.IsNullOrWhiteSpace(r.Dept) ? null : r.Dept.Trim();
        d.Project = string.IsNullOrWhiteSpace(r.Project) ? null : r.Project.Trim();
        d.UpdateStandardCost = r.UpdateStandardCost;
        d.Lines = lines;
        if (before == null) DraftLog.Created(m, Table, d.No);
        else { d.Version++; DraftLog.Changed(m, Table, d.No, before, d); }
        return d;
    }

    static RevalDraft OpenDraft(BcMaster m, string no)
    {
        var d = m.RevalDrafts.ByNo(no) ?? throw new ArgumentException(L.T("Inventory revaluation not found: {0}", no));
        if (d.Status != RevalDraftStatus.Open) throw new ArgumentException(L.T("{0} is already posted", no));
        return d;
    }

    public static RevalDraft DeleteDraft(BcMaster m, string no)
    {
        var d = OpenDraft(m, no);
        m.RevalDrafts.Remove(d);
        DraftLog.Deleted(m, Table, d.No);
        return d;
    }

    /// The revaluation request one draft line posts with (the same request the new revaluation page built before drafts).
    public static InventoryRevalReq LineReq(BcMaster m, RevalDraft d, RevalDraftLine l) =>
        new(m.ItemById(l.ItemId)?.Name ?? throw new ArgumentException(L.T("Line {0}: the item no longer exists", l.LineNo)), l.NewUnitCost, d.Date,
            d.LocationId == 0 ? null : m.LocName(d.LocationId), l.ApplyToIleNo, d.Reason, d.VarianceAccount, d.Dept, d.Project, d.UpdateStandardCost,
            ReasonCode: d.ReasonCode);

    /// Post every line with a difference through GlBook.PostRevaluation, one revaluation document per item, all or none.
    /// Lines without a difference are not posted (as on the page before drafts); a line that cannot be revalued stops it all.
    public static (RevalDraft Draft, List<InventoryRevalResult> Posted) PostDraft(GlBook gl, string no)
    {
        var m = gl.M;
        var d = OpenDraft(m, no);
        if (d.Lines.Count == 0) throw new ArgumentException(L.T("{0} has no lines", d.No));
        var reqs = new List<InventoryRevalReq>();
        foreach (var l in d.Lines)
        {
            var req = LineReq(m, d, l);
            InventoryRevalPreview p;
            try { p = gl.PreviewRevaluation(req); }
            catch (ValidationDomainException ex) { throw new ValidationDomainException(L.T("Line {0} {1}: {2}", l.LineNo, req.Item, ex.Message)); }
            catch (ArgumentException ex) { throw new ArgumentException(L.T("Line {0} {1}: {2}", l.LineNo, req.Item, ex.Message)); }
            if (p.RevalAmount != 0) reqs.Add(req);
        }
        if (reqs.Count == 0) throw new ArgumentException(L.T("{0} has no lines with a revaluation difference; nothing to post", d.No));
        var done = gl.Atomic(() => reqs.Select(gl.PostRevaluation).ToList());
        d.PostedDocNos = done.Select(x => x.DocNo).ToList();
        d.Status = RevalDraftStatus.Posted;
        return (d, done);
    }
}
