using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// Book-level, undoable row tables: when a trial posting fails / on preview the appended rows are cut back. Rows are found by No / Id, not by position.
public interface IUndoRowTable<T> : IRowTable<T>, IAppendable where T : class
{
    new int Count { get; }
}

public abstract class MemUndoRowTable<T> : MemRowTable<T>, IUndoRowTable<T> where T : class
{
    public void TrimTo(int count) { while (Rows.Count > count) Rows.RemoveAt(Rows.Count - 1); }
}

/// Posted documents (GlDoc). Id is a counter, not a position.
public interface IDocsTable : IUndoRowTable<GlDoc>
{
    bool Contains(GlDoc d);
    GlDoc? ById(int id);
    /// Fetch a page sorted by one column ("id" / "date" / "registerNo"; equal values by append order) (used for the first page of a dataset query); a column not supported, or the in-memory implementation: returns null and the caller goes through the whole table. Total = Count.
    IReadOnlyList<GlDoc>? PageOf(string field, bool desc, int skip, int take);
    /// By document number (case-insensitive).
    GlDoc? ByNo(string no);
    /// The largest Id (to restore the counter on load); 0 if none.
    int MaxId();
    /// Posted documents (in append order).
    IEnumerable<GlDoc> Posted();
    IEnumerable<GlDoc> Unposted();
    int CountPosted();
    int CountUnposted();
    /// The number of unposted documents whose kind is in kinds.
    int CountUnpostedOfKinds(params GlKind[] kinds);
    IEnumerable<GlDoc> PostedOfKind(GlKind kind);
    /// Posted documents dated within [from, to].
    IEnumerable<GlDoc> PostedBetween(DateTime from, DateTime to);
    /// Posted documents that corrected / reversed the document id.
    IEnumerable<GlDoc> PostedAppliedTo(int id);
    /// Posted documents that corrected another document (AppliesToDocId is not 0).
    IEnumerable<GlDoc> PostedCorrections();
    /// Posted documents that are not correction documents (AppliesToDocId is 0).
    IEnumerable<GlDoc> PostedOriginals();
    /// Posted documents with a line that refers to these item ledger entries (receipt / shipment / return lines, or item charge assignments to them).
    IEnumerable<GlDoc> PostedReferencingIles(ICollection<int> ileNos);
    /// The largest sequence number of each kind of document (the last segment of the document number that parses as a positive integer); restores the document number counter on load.
    Dictionary<GlKind, int> MaxSeqByKind();
    /// Documents whose number is not empty and contains q (case-insensitive; q empty = all), newest date first (same day, larger Id first), the first take.
    IReadOnlyList<GlDoc> SearchNo(string q, int take);
    /// Candidates for global search: posted documents where the search term (or each term of a multi-term search) appears in the number / title ("kind name number") / external number / source / kind / party name and code / reason code;
    /// more may be returned but never fewer. kindTexts = the display name of each kind of document (used for the title).
    IEnumerable<GlDoc> PostedSearchCandidates(string term, string[] tokens, IReadOnlyList<(GlKind Kind, string Text)> kindTexts);
}

public sealed class MemDocsTable : MemUndoRowTable<GlDoc>, IDocsTable
{
    public IReadOnlyList<GlDoc>? PageOf(string field, bool desc, int skip, int take) => null;
    public bool Contains(GlDoc d) => Rows.Contains(d);
    public GlDoc? ById(int id) => Rows.FirstOrDefault(d => d.Id == id);
    public GlDoc? ByNo(string no) => Rows.FirstOrDefault(d => d.No.Equals(no, StringComparison.OrdinalIgnoreCase));
    public int MaxId() => Rows.Select(d => d.Id).DefaultIfEmpty(0).Max();
    public IEnumerable<GlDoc> PostedSearchCandidates(string term, string[] tokens, IReadOnlyList<(GlKind Kind, string Text)> kindTexts) => Rows.Where(d => d.Posted);
    public IReadOnlyList<GlDoc> SearchNo(string q, int take) =>
        Rows.Where(d => d.No != "" && (q == "" || d.No.Contains(q, StringComparison.OrdinalIgnoreCase))).OrderByDescending(d => d.Date).ThenByDescending(d => d.Id).Take(take).ToList();
    public IEnumerable<GlDoc> Posted() => Rows.Where(d => d.Posted);
    public IEnumerable<GlDoc> Unposted() => Rows.Where(d => !d.Posted);
    public int CountPosted() => Rows.Count(d => d.Posted);
    public int CountUnposted() => Rows.Count(d => !d.Posted);
    public int CountUnpostedOfKinds(params GlKind[] kinds) => Rows.Count(d => !d.Posted && kinds.Contains(d.Kind));
    public IEnumerable<GlDoc> PostedOfKind(GlKind kind) => Rows.Where(x => x.Posted && x.Kind == kind);
    public IEnumerable<GlDoc> PostedBetween(DateTime from, DateTime to) => Rows.Where(d => d.Posted && d.Date >= from && d.Date <= to);
    public IEnumerable<GlDoc> PostedAppliedTo(int id) => Rows.Where(x => x.Posted && x.AppliesToDocId.Value == id);
    public IEnumerable<GlDoc> PostedCorrections() => Rows.Where(x => x.Posted && x.AppliesToDocId != 0);
    public IEnumerable<GlDoc> PostedOriginals() => Rows.Where(d => d.Posted && d.AppliesToDocId == 0);
    public IEnumerable<GlDoc> PostedReferencingIles(ICollection<int> ileNos) => Rows.Where(x => x.Posted
        && x.Lines.Any(l => ileNos.Contains(l.ReceiptIleNo) || ileNos.Contains(l.ShipmentIleNo) || ileNos.Contains(l.ReturnReceiptIleNo)
                            || ileNos.Contains(l.ReturnShipmentIleNo) || l.Assign.Any(a => ileNos.Contains(a.IleNo))));
    public Dictionary<GlKind, int> MaxSeqByKind()
    {
        var res = new Dictionary<GlKind, int>();
        foreach (var d in Rows)
            if (int.TryParse(d.No.Split('-').Last(), out var n) && n > res.GetValueOrDefault(d.Kind)) res[d.Kind] = n;
        return res;
    }
}

public interface IVatReturnTable : IRowTable<VatReturn>
{
    VatReturn? ByNo(string no);
    IEnumerable<VatReturn> NotSubmitted();
    /// The latest submitted return of the same template and the same report that ended before from; null if none.
    VatReturn? LastSubmittedBefore(string template, string statement, DateTime from);
}
public sealed class MemVatReturnTable : MemRowTable<VatReturn>, IVatReturnTable
{
    public VatReturn? ByNo(string no) => Rows.FirstOrDefault(r => r.No == no);
    public IEnumerable<VatReturn> NotSubmitted() => Rows.Where(r => r.Status != VatReturnStatus.Submitted);
    public VatReturn? LastSubmittedBefore(string template, string statement, DateTime from) =>
        Rows.Where(r => r.Template == template && r.Statement == statement && r.Status == VatReturnStatus.Submitted && r.End < from)
            .OrderByDescending(r => r.End).FirstOrDefault();
}

/// VAT return periods (ordered by start date; one a month, a limited number). No is the primary key.
public interface IVatPeriodTable : IRowTable<VatReturnPeriod>
{
    VatReturnPeriod? ByNo(string no);
    /// The period that contains this day (the first one).
    VatReturnPeriod? ForDate(DateTime date);
    /// The first period that is not closed.
    VatReturnPeriod? FirstNotClosed();
    /// The last period (the latest start date).
    VatReturnPeriod? Last();
    /// Periods whose start date >= from and end date <= to.
    List<VatReturnPeriod> Within(DateTime from, DateTime to);
    List<VatReturnPeriod> OrderedByStartDesc();
    /// The in-memory implementation keeps them sorted by start date; the database implementation's query is already ordered by start date.
    void SortByStart();
}
public sealed class MemVatPeriodTable : MemRowTable<VatReturnPeriod>, IVatPeriodTable
{
    public VatReturnPeriod? ByNo(string no) => Rows.FirstOrDefault(p => p.No == no);
    public VatReturnPeriod? ForDate(DateTime d) => Rows.FirstOrDefault(x => x.Start <= d && d <= x.End);
    public VatReturnPeriod? FirstNotClosed() => Rows.FirstOrDefault(p => p.Status != VatPeriodStatus.Closed);
    public VatReturnPeriod? Last() => Rows.LastOrDefault();
    public List<VatReturnPeriod> Within(DateTime from, DateTime to) => Rows.Where(p => p.Start >= from && p.End <= to).ToList();
    public List<VatReturnPeriod> OrderedByStartDesc() => Rows.OrderByDescending(p => p.Start).ToList();
    public void SortByStart() => Rows.Sort((a, b) => a.Start.CompareTo(b.Start));
}

public interface IBankRecTable : IUndoRowTable<BankRec>
{
    /// The statement of a bank account and a statement number (the type may be limited).
    BankRec? ByStatement(int bankAccountId, string no, BankRecType? type);
    /// The statement of a statement number (any bank).
    IReadOnlyList<BankRec> OfStatementNo(string no);
    IEnumerable<BankRec> OfBankAccount(int bankAccountId);
    int CountOfBankAccount(int bankAccountId);
    int CountUnposted();
}
public sealed class MemBankRecTable : MemUndoRowTable<BankRec>, IBankRecTable
{
    public BankRec? ByStatement(int id, string no, BankRecType? type) => Rows.FirstOrDefault(r => r.BankAccountId == id && r.StatementNo == no && (type == null || r.Type == type));
    public IReadOnlyList<BankRec> OfStatementNo(string no) => Rows.Where(r => r.StatementNo == no).ToList();
    public IEnumerable<BankRec> OfBankAccount(int id) => Rows.Where(x => x.BankAccountId == id);
    public int CountOfBankAccount(int id) => Rows.Count(x => x.BankAccountId == id);
    public int CountUnposted() => Rows.Count(r => !r.Posted);
}

/// Reminders / finance charge memos (one object for each of the two tables).
public interface IReminderTable : IUndoRowTable<ReminderDoc>
{
    /// Whether this customer has a document that has not been issued.
    bool AnyUnissuedOf(int contactId);
    /// The document whose number or its voucher number after issue equals no.
    ReminderDoc? ByNoOrIssuedNo(string no);
    ReminderDoc? ByIssuedNo(string issuedNo);
    int CountIssued();
    int CountIssuedOfContact(int contactId);
    IEnumerable<ReminderDoc> Unissued();
    /// Issued documents after doc (in append order).
    IEnumerable<ReminderDoc> IssuedAfter(ReminderDoc doc);
    /// Issued documents before doc (in append order).
    IEnumerable<ReminderDoc> IssuedBefore(ReminderDoc doc);
}
public sealed class MemReminderTable : MemUndoRowTable<ReminderDoc>, IReminderTable
{
    public bool AnyUnissuedOf(int contactId) => Rows.Any(x => !x.Issued && x.ContactId == contactId);
    public ReminderDoc? ByNoOrIssuedNo(string no) => Rows.FirstOrDefault(x => x.No == no || x.IssuedNo == no);
    public ReminderDoc? ByIssuedNo(string issuedNo) => Rows.FirstOrDefault(x => x.Issued && x.IssuedNo == issuedNo);
    public int CountIssued() => Rows.Count(x => x.Issued);
    public int CountIssuedOfContact(int contactId) => Rows.Count(r => r.Issued && r.ContactId == contactId);
    public IEnumerable<ReminderDoc> Unissued() => Rows.Where(r => !r.Issued);
    public IEnumerable<ReminderDoc> IssuedAfter(ReminderDoc doc) { var i = Rows.IndexOf(doc); return Rows.Where(x => x != doc && x.Issued && Rows.IndexOf(x) > i); }
    public IEnumerable<ReminderDoc> IssuedBefore(ReminderDoc doc) { var i = Rows.IndexOf(doc); return Rows.Where(x => x != doc && x.Issued && Rows.IndexOf(x) < i); }
}

/// Change log (append-only). No = position.
public interface IChangeLogTable : IRowTable<ChangeLogEntry>
{
    /// The No of the next one (Count + 1; database implementation: max + 1).
    int NextNo();
    /// Filtered by table name (exact) and record number (contains).
    IEnumerable<ChangeLogEntry> Search(string? table, string? record);
}
public sealed class MemChangeLogTable : MemRowTable<ChangeLogEntry>, IChangeLogTable
{
    public int NextNo() => Rows.Count + 1;
    public IEnumerable<ChangeLogEntry> Search(string? table, string? record) =>
        Rows.Where(x => (table == null || x.Table == table) && (record == null || x.Record.Contains(record)));
}

/// User posting time register (one row per user + date, updated in place at posting: LastAt, Postings).
public interface ITimeRegisterTable : IRowTable<TimeRegisterEntry>
{
    TimeRegisterEntry? OfUserDate(string user, DateTime date);
    /// The register rows of a user (null = all).
    IEnumerable<TimeRegisterEntry> OfUser(string? user);
}
public sealed class MemTimeRegisterTable : MemRowTable<TimeRegisterEntry>, ITimeRegisterTable
{
    public TimeRegisterEntry? OfUserDate(string user, DateTime date) => Rows.FirstOrDefault(x => x.User == user && x.Date == date);
    public IEnumerable<TimeRegisterEntry> OfUser(string? user) => Rows.Where(e => user == null || e.User == user);
}
