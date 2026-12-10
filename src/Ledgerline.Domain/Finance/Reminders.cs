namespace Ledgerline.Domain.GeneralLedger;

// Reminders and Finance Charge Memos, BC style.
// Create Reminders looks at each customer with reminder terms: open invoices past their due date plus the next level's
// grace period (level 1: from the due date; later levels: from the previous reminder's due date) go on a draft reminder at that level,
// with the level's additional fee. Issue posts the fee (receivables / the posting group's additional fee account) as a ledger
// entry of type reminder and raises the invoices' reminder level. Finance charge memos charge interest (balance due x rate x days / interest period)
// from the due date (or the last memo) to the memo date, plus the fee; issuing posts it to the posting group's interest account.

public class ReminderLine
{
    /// Type: customer ledger entry / additional fee / interest.
    public string Type { get; set; } = "";
    public int EntryNo { get; set; }
    public string DocNo { get; set; } = "";
    public CvDocType DocType { get; set; }
    public DateTime? DueDate { get; set; }
    public decimal OriginalAmount { get; set; }
    public decimal RemainingAmount { get; set; }
    /// The fee, or the interest on this entry.
    public decimal Amount { get; set; }
    public int Days { get; set; }
    public string Description { get; set; } = "";
}

/// Reminder / finance charge memo: a draft until issued (reminder issued / finance charge memo issued).
public class ReminderDoc
{
    public bool FinCharge { get; set; }
    public string No { get; set; } = "";
    public int ContactId { get; set; }
    public string Currency { get; set; } = "";
    public DateTime PostingDate { get; set; }
    public DateTime DocumentDate { get; set; }
    public DateTime DueDate { get; set; }
    public string Terms { get; set; } = "";
    public int Level { get; set; }
    public List<ReminderLine> Lines { get; set; } = new();
    public bool Issued { get; set; }
    public string IssuedNo { get; set; } = "";
    public int EntryNo { get; set; }
    public decimal Total => Lines.Sum(l => l.Amount);
}

public record ReminderTermsReq(string? Description, int MaxReminders, List<ReminderLevelReq> Levels);
public record ReminderLevelReq(string GracePeriod, string? DueDateCalc = null, decimal AdditionalFee = 0);
public record FinChargeTermsReq(string? Description, decimal InterestRate, int InterestPeriodDays, string? GracePeriod = null,
    decimal AdditionalFee = 0, decimal MinimumAmount = 0, string? DueDateCalc = null);
public record CreateRemindersReq(DateTime Date, string? Customer = null);
public record IssueReq(DateTime? PostingDate = null);

public partial class GlBook
{
    public Tables.IReminderTable Reminders { get; private set; } = new Tables.MemReminderTable();
    public Tables.IReminderTable FinChargeMemos { get; private set; } = new Tables.MemReminderTable();

    /// Create reminders: one draft per customer and currency with something to remind (none if a draft for the customer is still open).
    public List<ReminderDoc> CreateReminders(CreateRemindersReq r) => Atomic(() =>
    {
        M.RequireTradeFeature(TradeFeature.Reminders);
        var made = new List<ReminderDoc>();
        foreach (var c in M.Contacts.ScanAll().Where(c => c.IsCustomer && c.ReminderTerms != "" && (r.Customer == null || c.Name == r.Customer)))
        {
            var t = M.ReminderTermsList.FirstOrDefault(x => x.Code == c.ReminderTerms) ?? throw new ArgumentException(L.T("Reminder terms not found: {0}", c.ReminderTerms));
            if (Reminders.AnyUnissuedOf(c.Id)) continue;
            foreach (var g in CvEntries.OfParty(CvSide.Customer, c.Id).Where(e => e.Open && e.Remaining > 0 && e.DocType == CvDocType.Invoice && e.Date <= r.Date)
                         .GroupBy(e => e.Currency))
            {
                var lines = new List<(CvEntry E, int Level)>();
                foreach (var e in g)
                {
                    var next = e.LastReminderLevel + 1;
                    if (t.MaxReminders > 0 && next > t.MaxReminders) continue;
                    var lv = t.Levels.FirstOrDefault(x => x.No == next) ?? t.Levels.LastOrDefault();
                    if (lv == null) continue;
                    var from = e.LastReminderLevel == 0 ? e.DueDate : e.LastReminderDue ?? e.DueDate;
                    if (DateFormula.Calc(lv.GracePeriod, from) < r.Date) lines.Add((e, next));
                }
                if (lines.Count == 0) continue;
                var level = Math.Min(lines.Max(x => x.Level), t.Levels.Max(x => x.No));
                var lvl = t.Levels.First(x => x.No == level);
                var doc = new ReminderDoc
                {
                    No = $"RM-{Reminders.Count + 1:0000}", ContactId = c.Id, Currency = g.Key, PostingDate = r.Date, DocumentDate = r.Date,
                    DueDate = DateFormula.Calc(lvl.DueDateCalc, r.Date), Terms = t.Code, Level = level
                };
                foreach (var (e, lv) in lines.OrderBy(x => x.E.DueDate))
                    doc.Lines.Add(new ReminderLine
                    {
                        Type = L.T("Customer ledger entry"), EntryNo = e.No, DocNo = e.DocNo, DocType = e.DocType, DueDate = e.DueDate, OriginalAmount = e.Amount,
                        RemainingAmount = e.Remaining, Days = (r.Date - e.DueDate).Days, Description = L.T("{0} (reminder no. {1})", e.Description, lv)
                    });
                var fee = g.Key == "" ? lvl.AdditionalFee : RoundIn(g.Key, lvl.AdditionalFee / RateAt(g.Key, r.Date));
                if (fee != 0) doc.Lines.Add(new ReminderLine { Type = L.T("Additional fee"), Amount = fee, Description = L.T("Reminder fee (level {0})", level) });
                Reminders.Add(doc);
                DraftLog.Created(M, L.T("Reminder"), doc.No);
                made.Add(doc);
            }
        }
        return made;
    });

    /// Create finance charge memos: interest on each overdue open invoice past the grace period, for the days since its due date or the last memo.
    public List<ReminderDoc> CreateFinChargeMemos(CreateRemindersReq r) => Atomic(() =>
    {
        M.RequireTradeFeature(TradeFeature.Reminders);
        var made = new List<ReminderDoc>();
        foreach (var c in M.Contacts.ScanAll().Where(c => c.IsCustomer && c.FinChargeTerms != "" && (r.Customer == null || c.Name == r.Customer)))
        {
            var t = M.FinChargeTermsList.FirstOrDefault(x => x.Code == c.FinChargeTerms) ?? throw new ArgumentException(L.T("Finance charge terms not found: {0}", c.FinChargeTerms));
            if (FinChargeMemos.AnyUnissuedOf(c.Id)) continue;
            foreach (var g in CvEntries.OfParty(CvSide.Customer, c.Id).Where(e => e.Open && e.Remaining > 0 && e.DocType == CvDocType.Invoice && e.Date <= r.Date)
                         .GroupBy(e => e.Currency))
            {
                var doc = new ReminderDoc
                {
                    FinCharge = true, No = $"FC-{FinChargeMemos.Count + 1:0000}", ContactId = c.Id, Currency = g.Key, PostingDate = r.Date, DocumentDate = r.Date,
                    DueDate = DateFormula.Calc(t.DueDateCalc, r.Date), Terms = t.Code
                };
                foreach (var e in g.OrderBy(e => e.DueDate))
                {
                    if (DateFormula.Calc(t.GracePeriod, e.DueDate) >= r.Date) continue;
                    var from = e.LastFinChargeDate ?? e.DueDate;
                    var days = (r.Date - from).Days;
                    if (days <= 0) continue;
                    var interest = RoundIn(g.Key, e.Remaining * t.InterestRatePct / 100 * days / t.InterestPeriodDays);
                    if (interest == 0) continue;
                    doc.Lines.Add(new ReminderLine
                    {
                        Type = L.T("Interest"), EntryNo = e.No, DocNo = e.DocNo, DocType = e.DocType, DueDate = e.DueDate, OriginalAmount = e.Amount, RemainingAmount = e.Remaining,
                        Amount = interest, Days = days,
                        Description = L.T("{0} overdue {1} days: {2:N2} × {3}% × {4} ÷ {5}", e.DocNo, days, e.Remaining, t.InterestRatePct, days, t.InterestPeriodDays)
                    });
                }
                if (doc.Lines.Count == 0) continue;
                var fee = g.Key == "" ? t.AdditionalFee : RoundIn(g.Key, t.AdditionalFee / RateAt(g.Key, r.Date));
                if (fee != 0) doc.Lines.Add(new ReminderLine { Type = L.T("Additional fee"), Amount = fee, Description = L.T("Finance charge fee") });
                var min = g.Key == "" ? t.MinimumAmount : RoundIn(g.Key, t.MinimumAmount / RateAt(g.Key, r.Date));
                if (doc.Total < min) continue;
                FinChargeMemos.Add(doc);
                DraftLog.Created(M, L.T("Finance charge memo"), doc.No);
                made.Add(doc);
            }
        }
        return made;
    });

    public ReminderDoc ReminderDocOf(string no) =>
        Reminders.ByNoOrIssuedNo(no) ?? FinChargeMemos.ByNoOrIssuedNo(no)
        ?? throw new ArgumentException(L.T("Reminder / finance charge memo not found: {0}", no));

    /// Issue: fee / interest to the customer (a ledger entry of type reminder / finance charge memo) and the posting group's account;
    /// the reminded invoices move up a level.
    public ReminderDoc Issue(string no, IssueReq? r) => Atomic(() =>
    {
        var doc = ReminderDocOf(no);
        if (doc.Issued) throw new ArgumentException(L.T("{0} has already been issued ({1})", no, doc.IssuedNo));
        var c = M.ContactById(doc.ContactId)!;
        var date = r?.PostingDate ?? doc.PostingDate;
        CheckPeriodOpen(date);
        var list = doc.FinCharge ? FinChargeMemos : Reminders;
        var issuedNo = $"{(doc.FinCharge ? "IFC" : "IRM")}-{list.CountIssued() + 1:0000}";
        var total = doc.Total;
        if (total != 0)
        {
            var group = M.CustomerGroups.FirstOrDefault(g => g.Code == c.CustomerGroup) ?? throw new ArgumentException(L.T("{0} has no customer posting group", c.Name));
            var interest = doc.Lines.Where(l => L.Norm(l.Type) == "Interest").Sum(l => l.Amount);
            var fee = total - interest;
            if (interest != 0 && group.InterestAccId == 0) throw new ArgumentException(L.T("Customer posting group {0} has no interest account", group.Code));
            if (fee != 0 && group.AddFeeAccId == 0) throw new ArgumentException(L.T("Customer posting group {0} has no additional fee account", group.Code));
            var d = NewDoc(GlKind.Journal, date);
            d.No = issuedNo; d.ContactId = ContactId.From(c.Id); d.Currency = doc.Currency; d.Rate = RateAt(doc.Currency, date);
            d.Origin = doc.FinCharge ? L.T("Finance charge memo {0}", doc.No) : L.T("Reminder {0}", doc.No);
            var control = M.Receivables(c);
            var lcy = ToLcy(total, d.Rate);
            var interestLcy = ToLcy(interest, d.Rate);
            GlLine J(int acc, decimal dmc, string m) => new() { AccountId = AccountId.From(acc), Debit = dmc > 0 ? dmc : 0, Credit = dmc < 0 ? -dmc : 0, Memo = m };
            var fcy = d.Currency != "";
            d.Lines.Add(J(control.Id, lcy, d.Origin));
            if (fcy) d.Lines[^1].AmountFcy = total;
            if (interestLcy != 0) { d.Lines.Add(J(group.InterestAccId, -interestLcy, L.T("{0} interest", d.Origin))); if (fcy) d.Lines[^1].AmountFcy = -interest; }
            if (lcy - interestLcy != 0) { d.Lines.Add(J(group.AddFeeAccId, -(lcy - interestLcy), L.T("{0} additional fee", d.Origin))); if (fcy) d.Lines[^1].AmountFcy = -(total - interest); }
            var type = doc.FinCharge ? CvDocType.FinanceChargeMemo : CvDocType.Reminder;
            _hook = x =>
            {
                var e = NewCv(CvSide.Customer, x, c, type, total, lcy, control, d.Origin, doc.DueDate);
                Touch(doc); doc.EntryNo = e.No;
            };
            if (Post(d) is { } err) throw new ArgumentException(err);
        }
        foreach (var l in doc.Lines.Where(l => l.EntryNo != 0))
        {
            var e = Cv(CvSide.Customer, l.EntryNo);
            Touch(e);
            if (doc.FinCharge) e.LastFinChargeDate = doc.DocumentDate;
            else { e.LastReminderLevel++; e.LastReminderDue = doc.DueDate; }
        }
        Touch(doc); doc.Issued = true; doc.IssuedNo = issuedNo; doc.PostingDate = date;
        return doc;
    });

    /// Reversal of an issued reminder / finance charge memo: its fee / interest transaction reversed entry for entry on its own date (G/L and the
    /// customer entry), and the invoices it reminded back to the level / last interest date they had before it. Only the latest
    /// one on those invoices can be reversed (an earlier one's level is what a later one built on).
    public GlRegister ReverseIssued(string issuedNo, string? reason = null)
    {
        var doc = Reminders.ByIssuedNo(issuedNo) ?? FinChargeMemos.ByIssuedNo(issuedNo)
            ?? throw new ArgumentException(L.T("Issued reminder / finance charge memo not found: {0}", issuedNo));
        var d = Doc(issuedNo) ?? throw new ArgumentException(L.T("{0} was not posted (amount 0); there is no entry to reverse", issuedNo));
        var what = doc.FinCharge ? L.T("Finance charge memo") : L.T("Reminder");
        var list = doc.FinCharge ? FinChargeMemos : Reminders;
        var entryNos = doc.Lines.Where(l => l.EntryNo != 0).Select(l => l.EntryNo).ToHashSet();
        bool Reversed(ReminderDoc x) => Doc(x.IssuedNo) is { } xd && EntriesReversed(xd);
        if (list.IssuedAfter(doc).FirstOrDefault(x => !Reversed(x)
                && x.Lines.Any(l => entryNos.Contains(l.EntryNo))) is { } later)
            throw new ArgumentException(L.T("A later {0} {1} reminds the same invoice: reverse it first", what, later.IssuedNo));
        var mine = Entries.OfDoc(d.Id).Where(e => e.ReversalOfNo == 0).ToList();
        return Atomic(() =>
        {
            var reg = ReverseEntries(mine, L.T("Reverse {0}", issuedNo), CorrectionDefault, reason);
            foreach (var no in entryNos)
            {
                var e = Cv(CvSide.Customer, no);
                // What the invoice had before: the previous issued one (not reversed) that included it.
                var prev = list.IssuedBefore(doc).LastOrDefault(x => !Reversed(x)
                    && x.Lines.Any(l => l.EntryNo == no));
                Touch(e);
                if (doc.FinCharge) e.LastFinChargeDate = prev?.DocumentDate;
                else { e.LastReminderLevel = Math.Max(0, e.LastReminderLevel - 1); e.LastReminderDue = prev?.DueDate; }
            }
            return reg;
        });
    }
}
