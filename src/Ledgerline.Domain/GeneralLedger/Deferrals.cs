using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

// Deferrals (BC: Deferrals): income or expense is not all recognized on the posting day but recognized in monthly periods.
//   Deferral template: code, description, deferral account (sales side = prepayment, purchase side = prepaid), number of periods (months), start in the posting month or the next month.
//   The accountant picks a template on the lines of sales / purchase invoices and on the account lines of receipt / payment documents; the start date and number of periods can be changed on the line. Not picked = no deferral.
//   Posting (as BC): the document posts as it is (the line amount goes to the line's own income / expense account), and in the same write the whole deferral schedule is posted in one go:
//     posting date: the line's account -> the deferral account (the line amount moves into the deferral account);
//     each period: the deferral account -> the line's account, dated in its own month (first period = start date, later periods = the 1st of each month).
//   Each period has the same amount, with the rounding difference in the last period. It is not a task that runs once a month: the entries of future months are already recorded when the document posts,
//   so "allowed deferral posting from / to" is needed, so that entries with future dates pass the period check.
//   Reversal: when the document is reversed (PostedDocOps), its whole deferral schedule is reversed with it.
//   Deferral entries are not attached to the document's system id (DocId = 0, same document number): the document's existing reversal, credit and amount statistics all find entries by the document system id, and are not affected.

public enum DeferralStart { PostingMonth, NextMonth }

/// Deferral template.
public class DeferralTemplate
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    /// Deferral account: on the sales side prepayment (liability), on the purchase side prepaid (asset).
    public int AccountId { get; set; }
    /// Number of periods (months).
    public int Periods { get; set; } = 12;
    public DeferralStart Start { get; set; }
}

/// One period of a deferral schedule: recognition date, amount (the same sign as DeferralSchedule.Amount).
public class DeferralPeriod
{
    public DateTime Date { get; set; }
    public decimal Amount { get; set; }
}

/// The deferral schedule of one line of a posted document. Amount = the amount the document recorded on the line's account (debit positive: expense positive, income negative), local currency, excluding tax.
public class DeferralSchedule
{
    public int Id { get; set; }
    /// The posted document (number, system id) and the draft (table name, draft number, which line).
    public string DocNo { get; set; } = "";
    public int DocId { get; set; }
    public string SourceTable { get; set; } = "";
    public string SourceNo { get; set; } = "";
    public int LineNo { get; set; }
    public int ContactId { get; set; }
    public string Description { get; set; } = "";
    public string TemplateCode { get; set; } = "";
    public int DeferralAccountId { get; set; }
    /// The line's income / expense account.
    public int AccountId { get; set; }
    public DateTime PostingDate { get; set; }
    public DateTime StartDate { get; set; }
    public decimal Amount { get; set; }
    public List<DeferralPeriod> Periods { get; set; } = new();
    /// The G/L entry numbers this schedule recorded (the pair that moves into the deferral account, plus one pair for each period).
    public List<int> EntryNos { get; set; } = new();
    /// When the document is reversed the whole schedule is reversed with it.
    public bool Reversed { get; set; }

    /// The amount already recognized up to a given day (0 for a reversed schedule).
    public decimal RecognizedAt(DateTime asOf) => Reversed ? 0 : Periods.Where(p => p.Date <= asOf).Sum(p => p.Amount);
}

public partial class BcMaster
{
    public List<DeferralTemplate> DeferralTemplates { get; set; } = new();
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.IDeferralScheduleTable DeferralSchedules { get; set; } = new Ledgerline.Domain.Tables.MemDeferralScheduleTable();
    /// The default deferral template of an account: account system id -> template code. It is filled in when this account is picked on a line; the accountant may change or clear it.
    public Dictionary<int, string> AccountDeferrals { get; set; } = new();
    /// Allowed deferral posting from / to (empty = not set): deferral entries dated within this range can post regardless of "allowed posting from / to"; closed months still cannot.
    public DateTime? DeferralAllowFrom { get; set; }
    public DateTime? DeferralAllowTo { get; set; }

    public DeferralTemplate? DeferralTemplate(string? code) =>
        string.IsNullOrWhiteSpace(code) ? null : DeferralTemplates.FirstOrDefault(t => t.Code.Equals(code.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// Saving a deferral template: Start = posting (the posting month) / next (the next month).
public record DeferralTemplateReq(string Code, string? Description, string Account, int Periods, string? Start = null);

/// One line to defer when a document posts: which line, the line's account, the amount the document recorded on this account (debit positive), the template, the start date and number of periods changed on the line (empty = per template).
public sealed record DeferralLine(int LineNo, int AccountId, decimal Amount, string Template, DateTime? Start, int? Periods, string Description);

public static class DeferralOps
{
    public const int MaxPeriods = 600;

    public static string Text(this DeferralStart s) => s == DeferralStart.NextMonth ? L.T("Next month") : L.T("Posting month");

    public static DeferralStart ParseStart(string? s) => L.Norm(s?.Trim().ToLowerInvariant()) switch
    {
        null or "" or "posting" or "postingmonth" or "Posting month" => DeferralStart.PostingMonth,
        "next" or "nextmonth" or "Next month" => DeferralStart.NextMonth,
        var x => throw new ArgumentException(L.T("Unknown start: {0} (posting month / next month)", x))
    };

    // ---------- Templates, default template of accounts, allowed deferral posting period ----------

    /// Create or change (by code). The deferral account must be a posting account and cannot be a control account (receivables, payables, bank and inventory are posted by subledgers).
    public static DeferralTemplate PutTemplate(GlBook gl, DeferralTemplateReq r)
    {
        var m = gl.M;
        var code = r.Code?.Trim() ?? "";
        if (code == "") throw new ArgumentException(L.T("Enter a code"));
        if (string.IsNullOrWhiteSpace(r.Account)) throw new ArgumentException(L.T("Select a deferral account"));
        var acc = m.AccByCode(r.Account.Trim());
        if (gl.InfoOf(acc).Type != AccType.Posting) throw new ArgumentException(L.T("{0} is not a posting account", m.AccLabel(acc)));
        if (!gl.DirectPostingOf(acc)) throw new ArgumentException(L.T("{0} does not allow direct posting and cannot be a deferral account", m.AccLabel(acc)));
        if (r.Periods < 1 || r.Periods > MaxPeriods) throw new ArgumentException(L.T("Number of periods must be between 1 and {0}", MaxPeriods));
        var start = ParseStart(r.Start);
        var t = m.DeferralTemplate(code);
        if (t == null)
        {
            t = new DeferralTemplate { Id = m.NextId(), Code = code };
            m.DeferralTemplates.Add(t);
            m.Log(L.T("Deferral template"), code, L.T("Template"), null, code, L.T("Created"));
        }
        var desc = r.Description?.Trim() ?? "";
        if (t.Description != desc) m.Log(L.T("Deferral template"), t.Code, L.T("Description"), t.Description, desc);
        if (t.AccountId != acc) m.Log(L.T("Deferral template"), t.Code, L.T("Deferral account"), t.AccountId == 0 ? null : m.AccLabel(t.AccountId), m.AccLabel(acc));
        if (t.Periods != r.Periods) m.Log(L.T("Deferral template"), t.Code, L.T("Periods"), t.Periods.ToString(), r.Periods.ToString());
        if (t.Start != start) m.Log(L.T("Deferral template"), t.Code, L.T("Start"), t.Start.Text(), start.Text());
        (t.Description, t.AccountId, t.Periods, t.Start) = (desc, acc, r.Periods, start);
        return t;
    }

    /// Delete a template: it cannot be deleted while unposted document lines use it; the accounts that use it as default are cleared together. Posted deferral schedules are not affected.
    public static DeferralTemplate DeleteTemplate(GlBook gl, string code)
    {
        var m = gl.M;
        var t = m.DeferralTemplate(code) ?? throw new NotFoundDomainException(L.T("Deferral template not found: {0}", code));
        var used = m.InvoiceDrafts.ScanAll().Where(d => d.Status == InvoiceDraftStatus.Open && d.Lines.Any(l => l.DeferralCode == t.Code)).Select(d => d.No)
            .Concat(m.PaymentDocs.ScanAll().Where(d => d.Status == BankDocStatus.Open && d.Lines.Any(l => l.DeferralCode == t.Code)).Select(d => d.No)).ToList();
        if (used.Count > 0) throw new ArgumentException(L.T("Deferral template {0} is still used by unposted documents: {1}", t.Code, string.Join(L.T(" / "), used.Take(5))));
        foreach (var acc in m.AccountDeferrals.Where(kv => kv.Value == t.Code).Select(kv => kv.Key).ToList()) m.AccountDeferrals.Remove(acc);
        m.DeferralTemplates.Remove(t);
        m.Log(L.T("Deferral template"), t.Code, L.T("Template"), t.Code, null, L.T("Deleted"));
        return t;
    }

    /// The default deferral template of an account (template empty = clear).
    public static void SetAccountTemplate(GlBook gl, string accountCode, string? template)
    {
        var m = gl.M;
        var acc = m.AccByCode(accountCode.Trim());
        var old = m.AccountDeferrals.GetValueOrDefault(acc);
        var t = string.IsNullOrWhiteSpace(template) ? null : m.DeferralTemplate(template) ?? throw new ArgumentException(L.T("Deferral template not found: {0}", template));
        if (t != null && gl.InfoOf(acc).Type != AccType.Posting) throw new ArgumentException(L.T("{0} is not a posting account", m.AccLabel(acc)));
        if (t != null && t.AccountId == acc) throw new ArgumentException(L.T("Account {0} is the deferral account of template {1}; it cannot use that template as its default", m.AccLabel(acc), t.Code));
        if (old == t?.Code) return;
        if (t == null) m.AccountDeferrals.Remove(acc); else m.AccountDeferrals[acc] = t.Code;
        m.Log(L.T("Account"), m.Code(acc) ?? "", L.T("Default deferral template"), old, t?.Code);
    }

    /// Allowed deferral posting from / to (both empty = not set separately; the dates of deferral entries are checked against "allowed posting from / to").
    public static void SetPostingRange(GlBook gl, DateTime? from, DateTime? to)
    {
        var m = gl.M;
        (from, to) = (from?.Date, to?.Date);
        if (from is { } f && to is { } t && f > t) throw new ArgumentException(L.T("Allow deferral posting from cannot be later than to"));
        static string? D(DateTime? d) => d?.ToString("yyyy-MM-dd");
        if (m.DeferralAllowFrom != from) m.Log(L.T("General ledger setup"), L.T("Deferral"), L.T("Allow deferral posting from"), D(m.DeferralAllowFrom), D(from));
        if (m.DeferralAllowTo != to) m.Log(L.T("General ledger setup"), L.T("Deferral"), L.T("Allow deferral posting to"), D(m.DeferralAllowTo), D(to));
        (m.DeferralAllowFrom, m.DeferralAllowTo) = (from, to);
    }

    // ---------- Schedule ----------

    /// The start date given by the template: posting month = the posting date; next month = the 1st of next month.
    public static DateTime StartOf(DeferralTemplate t, DateTime posting) =>
        t.Start == DeferralStart.NextMonth ? new DateTime(posting.Year, posting.Month, 1).AddMonths(1) : posting.Date;

    /// Periods: the first period is on the start date and each later period on the 1st of the following months; every period has the same amount, with the rounding difference in the last period.
    public static List<DeferralPeriod> Plan(DateTime start, int periods, decimal amount, int decimals)
    {
        if (periods < 1 || periods > MaxPeriods) throw new ArgumentException(L.T("Deferral periods must be between 1 and {0}", MaxPeriods));
        var list = new List<DeferralPeriod>();
        var each = Money.Round(amount / periods, decimals);
        var first = new DateTime(start.Year, start.Month, 1);
        decimal done = 0;
        for (var i = 0; i < periods; i++)
        {
            var a = i == periods - 1 ? amount - done : each;
            done += a;
            list.Add(new DeferralPeriod { Date = i == 0 ? start.Date : first.AddMonths(i), Amount = a });
        }
        return list;
    }

    /// The deferral filled in on a draft line (checked on save): the template must exist and the number of periods be in range; when no template is picked the start date and number of periods are cleared together.
    public static (string? Code, DateTime? Start, int? Periods) LineChoice(BcMaster m, string? template, DateTime? start, int? periods, int lineNo)
    {
        if (string.IsNullOrWhiteSpace(template)) return (null, null, null);
        var t = m.DeferralTemplate(template) ?? throw new ArgumentException(L.T("Line {0}: deferral template not found: {1}", lineNo, template.Trim()));
        if (periods is < 1 or > MaxPeriods) throw new ArgumentException(L.T("Line {0}: deferral periods must be between 1 and {1}", lineNo, MaxPeriods));
        return (t.Code, start?.Date, periods);
    }

    // ---------- Document lines -> lines to defer (after the document posts, take the account and amount from the posted document lines) ----------

    /// The lines of an invoice draft that picked a deferral. The account and amount are taken from what posting recorded:
    ///   an item line of a sales invoice = the account this line recorded income to, the amount excluding tax (credit);
    ///   an account line of a purchase invoice = the line's account, the amount excluding tax; a non-inventory item / service line = the purchase account, the amount excluding tax;
    ///   an invoice with only account lines (expense invoice / expense bill) = the line's account, the amount excluding tax.
    /// Lines that cannot be deferred (refused, and the whole document does not post): purchase lines of inventory items and lines brought in from a receipt (they go into inventory), additional fee lines (they go into item cost), full-amount tax lines (the whole line is tax).
    public static List<DeferralLine> ForInvoice(GlBook gl, InvoiceDraft d, GlDoc posted)
    {
        var list = new List<DeferralLine>();
        if (d.Lines.All(l => l.DeferralCode == null)) return list;
        var m = gl.M;
        var sales = d.Side == OrderSide.Sales;
        DeferralLine Line(InvoiceDraftLine l, int acc, decimal amount)
        {
            if (acc == 0) throw new ArgumentException(L.T("Line {0} is not booked to a revenue / expense account and cannot be deferred", l.LineNo));
            if (amount == 0) throw new ArgumentException(L.T("Line {0} has no amount excluding tax (the whole line is tax, or the amount is 0) and cannot be deferred", l.LineNo));
            return new DeferralLine(l.LineNo, acc, amount, l.DeferralCode!, l.DeferralStart, l.DeferralPeriods, l.Description);
        }
        if (posted.Kind == GlKind.Journal)
        {
            // Expense invoice / expense bill: the i-th account line is the i-th line of the posted voucher (the last line is receivable / payable).
            var accounts = d.Lines.Where(l => l.LineType == "Account").ToList();
            for (var i = 0; i < accounts.Count && i < posted.Lines.Count; i++)
            {
                if (accounts[i].DeferralCode == null) continue;
                var g = posted.Lines[i];
                list.Add(Line(accounts[i], g.AccountId.Value, Math.Sign(g.Debit - g.Credit) * g.NetAmount));
            }
            return list;
        }
        // Sales / purchase invoice: the draft lines match the lines of the posted document in order; an item line with lot / serial numbers may be split into several lines at posting (the quantities add up to this line).
        var contact = m.PostingContact(posted);
        var j = 0;
        foreach (var l in d.Lines)
        {
            var from = j;
            if (l.LineType == "Item" && l.SourceDocNo == null)
            {
                decimal q = 0;
                while (j < posted.Lines.Count && q < l.Qty && posted.Lines[j].ItemId.Value == l.ItemId) { q += Math.Abs(posted.Lines[j].Qty); j++; }
                if (j == from) j++;
            }
            else j++;
            if (l.DeferralCode == null) continue;
            var parts = posted.Lines.Skip(from).Take(j - from).ToList();
            if (parts.Count == 0) throw new ArgumentException(L.T("Line {0} does not match a posted document line and cannot be deferred", l.LineNo));
            var net = parts.Sum(p => p.NetAmount);
            if (l.LineType == "Charge") throw new ArgumentException(L.T("Line {0} is an item charge line (added to item cost) and cannot be deferred", l.LineNo));
            if (l.LineType == "Account")
            {
                if (parts[0].AccountId.Value != l.AccountId) throw new ArgumentException(L.T("Line {0} does not match a posted document line and cannot be deferred", l.LineNo));
                list.Add(Line(l, l.AccountId, net));
                continue;
            }
            if (parts.Any(p => p.ItemId.Value != l.ItemId)) throw new ArgumentException(L.T("Line {0} does not match a posted document line and cannot be deferred", l.LineNo));
            if (sales)
            {
                list.Add(Line(l, parts[0].SalesAccountId.Value, -net));
                continue;
            }
            var item = m.ItemById(l.ItemId) ?? throw new ArgumentException(L.T("Line {0}: select an item", l.LineNo));
            if (l.SourceDocNo != null) throw new ArgumentException(L.T("Line {0} was brought in from a receipt (already in inventory) and cannot be deferred", l.LineNo));
            if (item.Type == ItemType.Inventory) throw new ArgumentException(L.T("Line {0}: {1} is an inventory item (goes to inventory) and cannot be deferred", l.LineNo, item.Name));
            list.Add(Line(l, m.Purchase(item, contact).Id, net));
        }
        return list;
    }

    /// Account lines of receipt / payment documents that picked a deferral: the i-th line is the i-th line of the posted voucher (the last line is the bank); amount = the local-currency amount this line recorded on the account.
    public static List<DeferralLine> ForPayment(PaymentDoc d, GlDoc posted)
    {
        var list = new List<DeferralLine>();
        var lines = BankDocOps.LinesOf(d);
        for (var i = 0; i < lines.Count && i < posted.Lines.Count; i++)
        {
            var l = lines[i];
            if (l.DeferralCode == null) continue;
            if (l.Kind != PaymentLineKind.Account) throw new ArgumentException(L.T("Line {0}: only account lines can be deferred", l.LineNo));
            var g = posted.Lines[i];
            if (g.AccountId.Value != l.AccountId) throw new ArgumentException(L.T("Line {0} does not match a posted document line and cannot be deferred", l.LineNo));
            list.Add(new DeferralLine(l.LineNo, l.AccountId, g.Debit - g.Credit, l.DeferralCode, l.DeferralStart, l.DeferralPeriods, l.Description));
        }
        return list;
    }
}

public partial class GlBook
{
    bool InDeferralRange(DateTime d) =>
        (M.DeferralAllowFrom != null || M.DeferralAllowTo != null)
        && (M.DeferralAllowFrom is not { } f || d >= f) && (M.DeferralAllowTo is not { } t || d <= t);

    /// Whether the date of a deferral entry can post: inside the allowed posting period (as for documents), or inside "allowed deferral posting from / to"; closed months are never allowed.
    public bool DeferralDateOpen(DateTime d) => !IsMonthClosed(d) && (InRange(d) || InDeferralRange(d));

    void CheckDeferralDate(DateTime d)
    {
        if (DeferralDateOpen(d)) return;
        var ym = d.ToString("yyyy-MM");
        if (IsMonthClosed(d)) throw new PeriodClosedDomainException(L.T("Accounting period {0} is closed; the deferral entry cannot be posted on {1:yyyy-MM-dd}", ym, d), ym);
        if (M.DeferralAllowFrom == null && M.DeferralAllowTo == null)
            throw new PeriodClosedDomainException(
                L.T("The deferral entry date {0:yyyy-MM-dd} is outside the allowed posting period {1:yyyy-MM-dd} ~ {2:yyyy-MM-dd}: fill in \"Allow deferral posting from / to\" in general ledger setup", d, AllowFrom, AllowTo), ym);
        throw new PeriodClosedDomainException(
            L.T("The deferral entry date {0:yyyy-MM-dd} is outside the allowed deferral posting period {1:yyyy-MM-dd} ~ {2:yyyy-MM-dd}", d, M.DeferralAllowFrom, M.DeferralAllowTo), ym);
    }

    /// The amounts of a local-currency amount in each parallel currency (converted on the basis of the document's posting day, as the document's own lines are); empty when the book has no parallel currency.
    Dictionary<int, decimal>? DeferralParallel(GlDoc doc, decimal amount)
    {
        if (M.ParallelCurrencies.Count == 0) return null;
        var map = new Dictionary<int, decimal>();
        foreach (var p in M.ParallelCurrencies)
            map[p.Slot] = Translate(p, "", amount, amount, TranslationDate(p, doc, doc.Date), ParRateOf(doc, p)).Amount;
        return map;
    }

    /// One pair of deferral entries: the debit account is debited and the credit account credited with the same amount (when amount is negative the direction is reversed), in the open posting batch. Returns the two entry numbers.
    int[] DeferralPair(GlDoc doc, DateTime date, int toAcc, int fromAcc, decimal amount, Dictionary<int, decimal>? par, string memo, string? dept, string? project)
    {
        GlEntry Entry(int acc, decimal dmc, Dictionary<int, decimal>? p) => new()
        {
            No = Entries.Count + 1, Date = date, DocNo = doc.No, AccountId = AccountId.From(acc),
            Debit = dmc > 0 ? dmc : 0, Credit = dmc < 0 ? -dmc : 0, ContactId = doc.ContactId, Memo = memo, Source = L.T("Deferral"),
            RegisterNo = _reg!.No, TransactionNo = _txn, Dept = dept, Project = project, SourceCode = _reg.SourceCode, ReasonCode = doc.ReasonCode,
            AmountFcy = dmc, Parallel = Clean(p)
        };
        Entries.Add(Entry(toAcc, amount, par));
        Entries.Add(Entry(fromAcc, -amount, Neg(par)));
        return [Entries.Count - 1, Entries.Count];
    }

    /// After a document posts, post in one go (one posting batch) the whole deferral schedule of the lines that picked a deferral:
    /// on the posting date move the line amount from the line's account into the deferral account, then each period move it back from the deferral account to the line's account, dated in each month.
    /// In the same write as the caller (Atomic / preview): if this fails, the document does not post either.
    internal void PostDeferrals(GlDoc doc, string table, string sourceNo, List<DeferralLine> lines)
    {
        if (lines.Count == 0) return;
        var decimals = M.Company.AmountDecimals;
        // The entries the document recorded on each line's account: deferral entries use the same department / project as it.
        var own = Entries.OfDoc(doc.Id).Where(e => e.DocNo == doc.No).ToList();
        var taken = new HashSet<int>();
        var plans = new List<(DeferralLine Line, DeferralTemplate T, DateTime Start, List<DeferralPeriod> Periods)>();
        foreach (var l in lines)
        {
            var t = M.DeferralTemplate(l.Template) ?? throw new ArgumentException(L.T("Line {0}: deferral template not found: {1}", l.LineNo, l.Template));
            if (t.AccountId == l.AccountId) throw new ArgumentException(L.T("Line {0}: the account is the deferral account of template {1} and cannot be deferred", l.LineNo, t.Code));
            CheckPostable(t.AccountId);
            CheckPostable(l.AccountId);
            var start = l.Start?.Date ?? DeferralOps.StartOf(t, doc.Date);
            if (start < doc.Date) throw new ArgumentException(L.T("Line {0}: deferral start date {1:yyyy-MM-dd} cannot be earlier than the posting date {2:yyyy-MM-dd}", l.LineNo, start, doc.Date));
            var periods = DeferralOps.Plan(start, l.Periods ?? t.Periods, l.Amount, decimals);
            foreach (var p in periods) CheckDeferralDate(p.Date);
            plans.Add((l, t, start, periods));
        }
        Open(L.T("Deferral {0}", doc.No), "DEFERRAL");
        foreach (var (l, t, start, periods) in plans)
        {
            var src = own.FirstOrDefault(e => e.AccountId.Value == l.AccountId && e.Debit - e.Credit == l.Amount && taken.Add(e.No));
            var (dept, project) = src != null ? (src.Dept, src.Project) : (doc.Dept, doc.Project);
            var what = string.IsNullOrWhiteSpace(l.Description) ? L.T("{0} line {1}", doc.No, l.LineNo) : l.Description;
            var s = new DeferralSchedule
            {
                Id = M.NextId(), DocNo = doc.No, DocId = doc.Id, SourceTable = table, SourceNo = sourceNo, LineNo = l.LineNo,
                ContactId = doc.ContactId, Description = l.Description, TemplateCode = t.Code, DeferralAccountId = t.AccountId, AccountId = l.AccountId,
                PostingDate = doc.Date, StartDate = start, Amount = l.Amount, Periods = periods
            };
            // Parallel currencies: the total is converted once on the document's basis, and then divided equally among the periods like the local currency (with the rounding difference in the last period), so that the deferral account is moved out exactly in every currency.
            var par = DeferralParallel(doc, l.Amount);
            var parPeriods = par == null ? null : M.ParallelCurrencies.ToDictionary(p => p.Slot,
                p => DeferralOps.Plan(start, periods.Count, par.GetValueOrDefault(p.Slot), p.Decimals));
            s.EntryNos.AddRange(DeferralPair(doc, doc.Date, t.AccountId, l.AccountId, l.Amount, par, L.T("Transfer to deferral {0}", what), dept, project));
            for (var i = 0; i < periods.Count; i++)
            {
                var pp = parPeriods?.ToDictionary(kv => kv.Key, kv => kv.Value[i].Amount);
                s.EntryNos.AddRange(DeferralPair(doc, periods[i].Date, l.AccountId, t.AccountId, periods[i].Amount, pp,
                    L.T("Deferral recognition {0}/{1} {2}", i + 1, periods.Count, what), dept, project));
            }
            M.DeferralSchedules.Add(s);
            // The deferral schedule is not in the tables the ledger trims back by length: when posting fails or it is only a preview, it is removed here.
            OnUndo(() => M.DeferralSchedules.Remove(s));
        }
        Close();
    }

    /// When a document is reversed: its whole deferral schedule that has not been reversed is reversed (an opposite entry for every deferral entry). The date is the same as the original entry, so the income / expense of each month is exactly offset;
    /// where the original entry's date can no longer be posted (the month is closed, or not in the allowed period), the reversal date is used. No deferral schedule = nothing is done.
    internal void ReverseDeferrals(GlDoc doc, DateTime date, string? reason)
    {
        var list = M.DeferralSchedules.ActiveOfDoc(doc.Id, doc.No).ToList();
        if (list.Count == 0) return;
        var es = list.SelectMany(s => s.EntryNos).Select(n => Entries.Find(n)!).ToList();
        foreach (var acc in es.Select(x => x.AccountId.Value).Distinct()) CheckPostable(acc);
        if (es.Any(x => !DeferralDateOpen(x.Date))) CheckDeferralDate(date);
        var reg = Open(L.T("Reverse deferral {0}", doc.No), "DEFERRAL");
        foreach (var x in es)
        {
            Entries.Add(new GlEntry
            {
                No = Entries.Count + 1, Date = DeferralDateOpen(x.Date) ? x.Date : date, DocNo = x.DocNo, AccountId = x.AccountId,
                Debit = x.Credit, Credit = x.Debit, ContactId = x.ContactId, Memo = L.T("Reverse {0}", x.Memo), Source = L.T("Reverse entry #{0}", x.No),
                RegisterNo = reg.No, TransactionNo = _txn, Dept = x.Dept, Project = x.Project, ReversalOfNo = x.No, Reversed = true,
                SourceCode = reg.SourceCode, ReasonCode = reason ?? x.ReasonCode, AmountFcy = -x.AmountFcy, Parallel = Neg(x.Parallel)
            });
            Touch(x);
            x.Reversed = true;
            x.ReversedByNo = Entries.Count;
        }
        Close();
        foreach (var s in list)
        {
            Touch(s);
            s.Reversed = true;
        }
    }
}
