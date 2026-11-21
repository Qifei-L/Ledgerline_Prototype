namespace Ledgerline.Prototypes.GeneralLedger;

// 应收's runs (CvLedger.cs, Reminders.cs):
//   run customer-unapply { entryNo, application?, postingDate? }              撤销核销 (Unapply Entries; preview supported)
//   run reminder-create / fin-charge-create { postingDate, customer? }          创建催款单 / 创建财务费用通知单 (preview supported)
//   run reminder-issue / fin-charge-issue { no, postingDate? }                  发出 (Issue; preview supported)
public static partial class UiData
{
    public static void RegisterReceivablesWrites()
    {
        UiWrite.Runs["customer-unapply"] = (gl, r) =>
        {
            var no = r.Params.Int("entryNo") ?? throw new UiFieldException("entryNo", "请先选一行");
            var app = gl.Unapply(CvSide.Customer, no, new UnapplyReq(r.Params.Date("postingDate")), r.Params.Int("application") is int x && x != 0 ? x : null);
            return new { message = $"已撤销核销 #{app}（分录重新打开）" };
        };
        UiWrite.Runs["reminder-create"] = (gl, r) => CreateReminderDocs(gl, r, false);
        UiWrite.Runs["fin-charge-create"] = (gl, r) => CreateReminderDocs(gl, r, true);
        UiWrite.Runs["reminder-issue"] = IssueReminderDoc;
        UiWrite.Runs["fin-charge-issue"] = IssueReminderDoc;
    }

    static object CreateReminderDocs(GlBook gl, RunReq r, bool fin)
    {
        var date = r.Params.Date("postingDate") ?? gl.WorkDate;
        var who = r.Params.Str("customer") is { Length: > 0 } no ? CustomerByNo(gl, no).Name : null;
        var req = new CreateRemindersReq(date, who);
        var made = fin ? gl.CreateFinChargeMemos(req) : gl.CreateReminders(req);
        var what = fin ? "财务费用通知单" : "催款单";
        var msg = made.Count == 0
            ? $"没有要{(fin ? "收利息" : "催款")}的客户（截至 {D(date)}；已有未发出的{what}的客户不再建）"
            : $"已创建 {made.Count} 张{what}：" + string.Join("；", made.Select(d => $"{d.No} {gl.M.ContactById(d.ContactId)?.Name} {d.Total:N2}"));
        return new { message = msg, open = new { page = fin ? "ar.fin-charge-memos" : "ar.reminders", @params = new Dictionary<string, string>() } };
    }

    static object IssueReminderDoc(GlBook gl, RunReq r)
    {
        var no = r.Params.Str("no") is { Length: > 0 } x ? x : throw new UiFieldException("no", "请先选一张催款单 / 财务费用通知单");
        var d = gl.Issue(no, new IssueReq(r.Params.Date("postingDate")));
        var what = d.FinCharge ? "财务费用通知单" : "催款单";
        return new
        {
            message = $"已发出{what} {d.No} → {d.IssuedNo}（{d.Total:N2}{(d.EntryNo != 0 ? $"，客户分类账分录 #{d.EntryNo}" : "，没有金额，不记账")}）",
            open = new { page = d.FinCharge ? "ar.issued-fin-charge-memo" : "ar.issued-reminder", @params = new Dictionary<string, string> { ["no"] = d.IssuedNo } }
        };
    }
}
