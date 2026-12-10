using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Ledger;

/// 递延模板：Account 是递延科目的代码，AccountLabel 是「代码 名称」；Start = posting（过账当月）/ next（下月），StartText 是中文。
public sealed record DeferralTemplateView(string Code, string Description, string Account, string AccountLabel, int Periods, string Start, string StartText);

/// 递延计划的一期：第几期、确认日期、金额（正数）。
public sealed record DeferralPeriodView(int No, DateTime Date, decimal Amount);

/// 选递延模板的页面要的（界面只读）：模板、科目的默认模板（科目代码 → 模板代码）、允许递延过账起 / 止。
public sealed record DeferralPageData(IReadOnlyList<DeferralTemplateView> Templates, IReadOnlyDictionary<string, string> AccountDefaults,
    DateTime? AllowFrom, DateTime? AllowTo);

/// 一行的递延计划试算：每期的日期和金额；Error 不空 = 算不出来（原因）。
public sealed record DeferralPlanView(IReadOnlyList<DeferralPeriodView> Periods, string? Error);

/// 递延清单的一行：一张已过账单据的一行。Total / Recognized / Unrecognized 都是正数（本位币、不含税），
/// Income = 收入（递延科目是预收）还是费用（待摊）；Reversed = 单据已冲销（三个金额都是 0，Original 是原来的总额）。
public sealed record DeferralRowView(int Id, string DocNo, int DocId, string Source, int LineNo, string? Contact, string Description, string Template,
    string DeferralAccount, string Account, bool Income, DateTime PostingDate, DateTime StartDate, DateTime EndDate, int Periods,
    decimal Total, decimal Recognized, decimal Unrecognized, bool Reversed, decimal Original, IReadOnlyList<DeferralPeriodView> Schedule);

/// 一个递延科目：清单上未确认金额的合计，和这个科目在总账上的余额（同一方向为正）；两个数应当相等。
public sealed record DeferralAccountView(string Account, string AccountCode, decimal Unrecognized, decimal Balance);

public sealed record DeferralListData(IReadOnlyList<DeferralRowView> Rows, IReadOnlyList<DeferralAccountView> Accounts);

/// 递延应用层：模板、科目的默认模板、允许递延过账期间、行上的计划试算、递延清单。过账在单据自己的过账里（发票草稿、收付款单）。
public sealed class DeferralApp(BookCommandExecutor exec)
{
    static DeferralTemplateView View(GlBook gl, DeferralTemplate t) => new(t.Code, t.Description, gl.M.Code(t.AccountId) ?? "", gl.M.AccLabel(t.AccountId),
        t.Periods, t.Start == DeferralStart.NextMonth ? "next" : "posting", t.Start.Text());

    /// 模板（按代码排）、科目的默认模板、允许递延过账起 / 止。单据页、科目卡片、总账设置、模板页都读它。
    public DeferralPageData Page(Caller c) =>
        exec.Read(c, Permissions.BooksRead, gl => new DeferralPageData(
            gl.M.DeferralTemplates.OrderBy(t => t.Code, StringComparer.Ordinal).Select(t => View(gl, t)).ToList(),
            gl.M.AccountDeferrals.Where(kv => gl.M.Code(kv.Key) != null).ToDictionary(kv => gl.M.Code(kv.Key)!, kv => kv.Value),
            gl.M.DeferralAllowFrom, gl.M.DeferralAllowTo));

    public DeferralTemplateView PutTemplate(Caller c, DeferralTemplateReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.SetupDeferralTemplateSaved,
            gl => View(gl, DeferralOps.PutTemplate(gl, r)), v => v.Code);

    public DeletedView<string> DeleteTemplate(Caller c, string code) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.SetupDeferralTemplateDeleted,
            gl => new DeletedView<string>(DeferralOps.DeleteTemplate(gl, code).Code), v => v.Deleted);

    /// 科目的默认递延模板（template 空 = 清掉）。返回科目代码。
    public string SetAccountTemplate(Caller c, string account, string? template) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.SetupDeferralSetupSaved, gl =>
        {
            DeferralOps.SetAccountTemplate(gl, account, template);
            return account;
        }, v => $"科目 {v} 默认递延模板");

    /// 允许递延过账起 / 止（都空 = 不另设）。
    public bool SetPostingRange(Caller c, DateTime? from, DateTime? to) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.SetupDeferralSetupSaved, gl =>
        {
            DeferralOps.SetPostingRange(gl, from, to);
            return true;
        }, _ => "允许递延过账期间");

    /// 行上看的递延计划：按模板、过账日期、行上改的开始日期和期数、行金额试算每期的日期和金额（和过账用同一个算法）。
    /// amount 是行上的金额（单据币种）；过账时按这一行的不含税本位币金额分期。
    public DeferralPlanView Plan(Caller c, string template, DateTime posting, DateTime? start, int? periods, decimal amount, string? currency) =>
        exec.Read(c, Permissions.BooksRead, gl =>
        {
            try
            {
                var t = gl.M.DeferralTemplate(template) ?? throw new ArgumentException($"找不到递延模板：{template}");
                var from = start?.Date ?? DeferralOps.StartOf(t, posting);
                if (from < posting.Date) throw new ArgumentException($"递延开始日期不能早于过账日期 {posting:yyyy-MM-dd}");
                var plan = DeferralOps.Plan(from, periods ?? t.Periods, Math.Abs(amount), gl.DecimalsOf(currency ?? ""));
                return new DeferralPlanView(plan.Select((p, i) => new DeferralPeriodView(i + 1, p.Date, p.Amount)).ToList(), null);
            }
            catch (ArgumentException e) { return new DeferralPlanView([], e.Message); }
        });

    /// 递延清单：到 asOf 为止已过账的单据的每个递延行一行（新的在前）——总额、到 asOf 为止已确认、未确认；
    /// 再按递延科目给出未确认合计和这个科目在总账上到 asOf 为止的余额。
    public DeferralListData List(Caller c, DateTime asOf) =>
        exec.Read(c, Permissions.GlRead, gl =>
        {
            var m = gl.M;
            var day = asOf.Date;
            var rows = m.DeferralSchedules.Where(s => s.PostingDate <= day).OrderByDescending(s => s.PostingDate).ThenByDescending(s => s.Id).Select(s =>
            {
                var sign = s.Amount < 0 ? -1 : 1;
                var total = s.Reversed ? 0 : sign * s.Amount;
                var done = sign * s.RecognizedAt(day);
                return new DeferralRowView(s.Id, s.DocNo, s.DocId, $"{s.SourceTable} {s.SourceNo}", s.LineNo, m.ContactById(s.ContactId)?.Name,
                    s.Description, s.TemplateCode, m.AccLabel(s.DeferralAccountId), m.AccLabel(s.AccountId), s.Amount < 0, s.PostingDate, s.StartDate,
                    s.Periods.Count == 0 ? s.StartDate : s.Periods[^1].Date, s.Periods.Count, total, done, total - done, s.Reversed, sign * s.Amount,
                    s.Periods.Select((p, i) => new DeferralPeriodView(i + 1, p.Date, sign * p.Amount)).ToList());
            }).ToList();
            // 递延科目：模板上现在的，加上已过账计划用过的。同一方向为正：预收（收入一边）按贷方余额，待摊按借方余额。
            var accounts = m.DeferralSchedules.Select(s => s.DeferralAccountId).Concat(m.DeferralTemplates.Select(t => t.AccountId)).Distinct()
                .Where(id => m.Acc(id) != null).OrderBy(id => m.Code(id), StringComparer.Ordinal).Select(id =>
                {
                    var open = m.DeferralSchedules.Where(s => s.DeferralAccountId == id && !s.Reversed && s.PostingDate <= day)
                        .Sum(s => s.Amount - s.RecognizedAt(day));
                    var balance = gl.Entries.Where(e => e.AccountId.Value == id && e.Date <= day).Sum(e => e.Debit - e.Credit);
                    var sign = open < 0 || (open == 0 && balance < 0) ? -1 : 1;
                    return new DeferralAccountView(m.AccLabel(id), m.Code(id) ?? "", sign * open, sign * balance);
                }).ToList();
            return new DeferralListData(rows, accounts);
        });
}
