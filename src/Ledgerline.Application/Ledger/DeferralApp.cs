using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Ledger;

/// Deferral template: Account is the code of the deferral account, AccountLabel is "code name"; Start = posting (the posting month) / next (the next month), StartText is its display text.
public sealed record DeferralTemplateView(string Code, string Description, string Account, string AccountLabel, int Periods, string Start, string StartText);

/// One period of a deferral schedule: which period, recognition date, amount (positive).
public sealed record DeferralPeriodView(int No, DateTime Date, decimal Amount);

/// What pages that pick a deferral template need (read-only for the UI): templates, the default template of accounts (account code -> template code), allowed deferral posting from / to.
public sealed record DeferralPageData(IReadOnlyList<DeferralTemplateView> Templates, IReadOnlyDictionary<string, string> AccountDefaults,
    DateTime? AllowFrom, DateTime? AllowTo);

/// Trial calculation of the deferral schedule of a line: the date and amount of each period; Error not empty = cannot be worked out (the reason).
public sealed record DeferralPlanView(IReadOnlyList<DeferralPeriodView> Periods, string? Error);

/// One row of the deferral list: one line of a posted document. Total / Recognized / Unrecognized are all positive (local currency, excluding tax),
/// Income = income (the deferral account is prepayment) or expense (prepaid); Reversed = the document was reversed (all three amounts are 0, Original is the original total).
public sealed record DeferralRowView(int Id, string DocNo, int DocId, string Source, int LineNo, string? Contact, string Description, string Template,
    string DeferralAccount, string Account, bool Income, DateTime PostingDate, DateTime StartDate, DateTime EndDate, int Periods,
    decimal Total, decimal Recognized, decimal Unrecognized, bool Reversed, decimal Original, IReadOnlyList<DeferralPeriodView> Schedule);

/// One deferral account: the total of the unrecognized amounts on the list, and this account's balance in the G/L (positive in the same direction); the two numbers should be equal.
public sealed record DeferralAccountView(string Account, string AccountCode, decimal Unrecognized, decimal Balance);

public sealed record DeferralListData(IReadOnlyList<DeferralRowView> Rows, IReadOnlyList<DeferralAccountView> Accounts);

/// The deferral application layer: templates, the default template of accounts, allowed deferral posting period, trial calculation of the schedule of a line, the deferral list. Posting is in the document's own posting (invoice draft, receipt / payment document).
public sealed class DeferralApp(BookCommandExecutor exec)
{
    static DeferralTemplateView View(GlBook gl, DeferralTemplate t) => new(t.Code, t.Description, gl.M.Code(t.AccountId) ?? "", gl.M.AccLabel(t.AccountId),
        t.Periods, t.Start == DeferralStart.NextMonth ? "next" : "posting", t.Start.Text());

    /// Templates (sorted by code), default template of accounts, allowed deferral posting from / to. The document pages, account card, G/L setup and template page all read it.
    public DeferralPageData Page(Caller c) =>
        exec.Read(c, Permissions.BooksRead, gl => new DeferralPageData(
            gl.M.DeferralTemplates.OrderBy(t => t.Code, StringComparer.Ordinal).Select(t => View(gl, t)).ToList(),
            gl.M.AccountDeferrals.Where(kv => gl.M.Code(kv.Key) != null).ToDictionary(kv => gl.M.Code(kv.Key)!, kv => kv.Value),
            gl.M.DeferralAllowFrom, gl.M.DeferralAllowTo));

    public DeferralTemplateView PutTemplate(Caller c, DeferralTemplateReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.SetupDeferralTemplateSaved,
            gl => View(gl, DeferralOps.PutTemplate(gl, r)), v => v.Code);

    public DeletedView<string> DeleteTemplate(Caller c, string code) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.SetupDeferralTemplateDeleted,
            gl => new DeletedView<string>(DeferralOps.DeleteTemplate(gl, code).Code), v => v.Deleted);

    /// The default deferral template of an account (template empty = clear). Returns the account code.
    public string SetAccountTemplate(Caller c, string account, string? template) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.SetupDeferralSetupSaved, gl =>
        {
            DeferralOps.SetAccountTemplate(gl, account, template);
            return account;
        }, v => L.T("Default deferral template of account {0}", v));

    /// Allowed deferral posting from / to (both empty = not set separately).
    public bool SetPostingRange(Caller c, DateTime? from, DateTime? to) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.SetupDeferralSetupSaved, gl =>
        {
            DeferralOps.SetPostingRange(gl, from, to);
            return true;
        }, _ => L.T("Allow deferral posting period"));

    /// The deferral schedule seen on a line: by template, posting date, the start date and number of periods changed on the line, and the line amount, work out the date and amount of each period (same algorithm as posting).
    /// amount is the line amount (document currency); at posting the periods follow this line's local-currency amount excluding tax.
    public DeferralPlanView Plan(Caller c, string template, DateTime posting, DateTime? start, int? periods, decimal amount, string? currency) =>
        exec.Read(c, Permissions.BooksRead, gl =>
        {
            try
            {
                var t = gl.M.DeferralTemplate(template) ?? throw new ArgumentException(L.T("Deferral template not found: {0}", template));
                var from = start?.Date ?? DeferralOps.StartOf(t, posting);
                if (from < posting.Date) throw new ArgumentException(L.T("The deferral start date cannot be earlier than the posting date {0:yyyy-MM-dd}", posting));
                var plan = DeferralOps.Plan(from, periods ?? t.Periods, Math.Abs(amount), gl.DecimalsOf(currency ?? ""));
                return new DeferralPlanView(plan.Select((p, i) => new DeferralPeriodView(i + 1, p.Date, p.Amount)).ToList(), null);
            }
            catch (ArgumentException e) { return new DeferralPlanView([], e.Message); }
        });

    /// Deferral list: one row for each deferral line of documents posted up to asOf (newest first) - total, recognized up to asOf, unrecognized;
    /// then by deferral account, the unrecognized total and this account's G/L balance up to asOf.
    public DeferralListData List(Caller c, DateTime asOf) =>
        exec.Read(c, Permissions.GlRead, gl =>
        {
            var m = gl.M;
            var day = asOf.Date;
            var rows = m.DeferralSchedules.PostedUpTo(day).Select(s =>
            {
                var sign = s.Amount < 0 ? -1 : 1;
                var total = s.Reversed ? 0 : sign * s.Amount;
                var done = sign * s.RecognizedAt(day);
                return new DeferralRowView(s.Id, s.DocNo, s.DocId, $"{s.SourceTable} {s.SourceNo}", s.LineNo, m.ContactById(s.ContactId)?.Name,
                    s.Description, s.TemplateCode, m.AccLabel(s.DeferralAccountId), m.AccLabel(s.AccountId), s.Amount < 0, s.PostingDate, s.StartDate,
                    s.Periods.Count == 0 ? s.StartDate : s.Periods[^1].Date, s.Periods.Count, total, done, total - done, s.Reversed, sign * s.Amount,
                    s.Periods.Select((p, i) => new DeferralPeriodView(i + 1, p.Date, sign * p.Amount)).ToList());
            }).ToList();
            // Deferral accounts: those now on templates, plus those used by posted schedules. Positive in the same direction: prepayment (income side) by credit balance, prepaid by debit balance.
            var accounts = m.DeferralSchedules.DeferralAccountIds().Concat(m.DeferralTemplates.Select(t => t.AccountId)).Distinct()
                .Where(id => m.Acc(id) != null).OrderBy(id => m.Code(id), StringComparer.Ordinal).Select(id =>
                {
                    var open = m.DeferralSchedules.ActiveOfAccount(id, day)
                        .Sum(s => s.Amount - s.RecognizedAt(day));
                    var balance = gl.Entries.Balance(id, day);
                    var sign = open < 0 || (open == 0 && balance < 0) ? -1 : 1;
                    return new DeferralAccountView(m.AccLabel(id), m.Code(id) ?? "", sign * open, sign * balance);
                }).ToList();
            return new DeferralListData(rows, accounts);
        });
}
