using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

/// Approvals' writes and actions for the desktop (docs/ui-skeleton.md §7, Approvals.cs). Every one takes params.user, the
/// desktop's current user (no login; it only says who acts).
///   run purchase-send-approval / purchase-cancel-approval     { no, user, comment? }
///   run approval-approve / approval-reject / approval-delegate { entryNo | no, user, comment? }
///   run approval-workflow-enable / approval-workflow-disable  { type }
///   write approval-user   key { userId }; values userId, userName, approverId, purchaseAmountApprovalLimit,
///                         unlimitedPurchaseApproval, substitute, email; answers { rows } like the approval-users source
public static class UiWriteApprovals
{
    public static void Register()
    {
        UiWrite.Runs["purchase-send-approval"] = (gl, r) => Doc(gl, r, d => gl.SendApprovalRequest(d, r.Params.Str("user"), r.Params.Str("comment")));
        UiWrite.Runs["purchase-cancel-approval"] = (gl, r) => Doc(gl, r, d => gl.CancelApprovalRequest(d, r.Params.Str("user"), r.Params.Str("comment")));
        UiWrite.Runs["approval-approve"] = (gl, r) => Entry(gl, r, gl.Approve);
        UiWrite.Runs["approval-reject"] = (gl, r) => Entry(gl, r, gl.Reject);
        UiWrite.Runs["approval-delegate"] = (gl, r) => Entry(gl, r, gl.Delegate);
        UiWrite.Runs["approval-workflow-enable"] = (gl, r) => Workflow(gl, r, true);
        UiWrite.Runs["approval-workflow-disable"] = (gl, r) => Workflow(gl, r, false);
        UiWrite.Writes["approval-user"] = User;
    }

    static object Out(PurchResult res) => new { message = res.Message, open = res.Open };

    static object Doc(GlBook gl, RunReq r, Func<PurchDraft, PurchResult> f) => gl.PurchUnit(() => Out(f(gl.Draft(r.Params.Str("no")))));

    /// From Requests to Approve (entryNo) or a document page (no): the run answers without "open" when it came from the list,
    /// so the list just reloads.
    static object Entry(GlBook gl, RunReq r, Func<int?, string?, string?, string?, PurchResult> f) => gl.PurchUnit(() =>
    {
        var entry = r.Params.Int("entryNo");
        var res = f(entry, r.Params.Str("no"), r.Params.Str("user"), r.Params.Str("comment"));
        return entry is int n && n != 0 ? new { message = res.Message, open = (object?)null } : Out(res);
    });

    static object Workflow(GlBook gl, RunReq r, bool on) => gl.PurchUnit(() =>
    {
        var t = PurchText.ParseType(r.Params.Str("type"));
        var a = gl.Appr;
        if (on && !a.Workflows.Contains(t.Key())) a.Workflows.Add(t.Key());
        if (!on)
        {
            // BC: a workflow with requests out cannot be disabled... the prototype asks to finish them first as well.
            if (gl.PurchDrafts.Any(d => d.Type == t && d.Status == PurchStatus.PendingApproval))
                throw new ArgumentException($"还有{t.Text()}在等待审批：先处理或取消这些请求，再停用工作流");
            a.Workflows.Remove(t.Key());
        }
        return (object)new { message = $"{t.Text()}审批工作流已{(on ? "启用" : "停用")}", open = (object?)null };
    });

    // ---------- 审批用户设置 ----------

    static object User(GlBook gl, WriteReq r) => gl.PurchUnit(() =>
    {
        var a = gl.Appr;
        var v = r.Values;
        ApprovalUser u;
        switch (r.Op)
        {
            case "insert":
                var n = 1;
                while (a.Users.Any(x => x.UserId == $"USER{n}")) n++;
                u = new ApprovalUser { UserId = $"USER{n}", UserName = "新用户" };
                a.Users.Add(u);
                break;
            case "update":
                u = gl.ApprUser(r.Key.Str("userId"), "userId");
                break;
            case "delete":
                u = gl.ApprUser(r.Key.Str("userId"), "userId");
                if (a.Entries.Any(e => e.Status is ApprovalStatus.Open or ApprovalStatus.Created && (e.ApproverId == u.UserId || e.SenderId == u.UserId)))
                    throw new ArgumentException($"{u.UserId} 还有未完成的审批请求，不能删除");
                if (a.Users.FirstOrDefault(x => x.ApproverId == u.UserId || x.Substitute == u.UserId) is { } used)
                    throw new ArgumentException($"{used.UserId} 把 {u.UserId} 填作审批人或替代者，先改掉再删除");
                a.Users.Remove(u);
                return (object)new { rows = UiData.ApprovalUserRows(gl), deleted = u.UserId };
            default:
                throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        foreach (var k in v?.Select(kv => kv.Key).ToList() ?? []) Set(gl, u, k, v);
        return new { rows = UiData.ApprovalUserRows(gl), key = new Dictionary<string, object> { ["userId"] = u.UserId } };
    });

    static void Set(GlBook gl, ApprovalUser u, string k, JsonObject? v)
    {
        var a = gl.Appr;
        string S() => v.Str(k) ?? "";
        string Other()
        {
            if (S() == "") return "";
            var o = a.Users.FirstOrDefault(x => x.UserId.Equals(S(), StringComparison.OrdinalIgnoreCase)) ?? throw new UiFieldException(k, $"用户 {S()} 不在审批用户设置里");
            if (o == u) throw new UiFieldException(k, "不能填自己");
            return o.UserId;
        }
        switch (k)
        {
            case "userId":
                var id = S().ToUpperInvariant();
                if (id == "") throw new UiFieldException(k, "用户 ID 不能为空");
                if (id == u.UserId) break;
                if (a.Users.Any(x => x.UserId == id)) throw new UiFieldException(k, $"用户 ID {id} 已有");
                if (a.Entries.Any(e => e.ApproverId == u.UserId || e.SenderId == u.UserId)) throw new UiFieldException(k, $"{u.UserId} 已经有审批分录，不能改 ID");
                foreach (var x in a.Users)
                {
                    if (x.ApproverId == u.UserId) x.ApproverId = id;
                    if (x.Substitute == u.UserId) x.Substitute = id;
                }
                u.UserId = id;
                break;
            case "userName": u.UserName = S(); break;
            case "approverId":
                u.ApproverId = Other();
                break;
            case "substitute": u.Substitute = Other(); break;
            case "purchaseAmountApprovalLimit":
                var lim = v.Dec(k) ?? 0;
                if (lim < 0) throw new UiFieldException(k, "限额不能是负数");
                if (lim != 0 && u.UnlimitedPurchase) throw new UiFieldException(k, "已勾选「无限制采购审批」，不用填限额（先取消无限制）");
                u.PurchaseLimit = lim;
                break;
            case "unlimitedPurchaseApproval":
                u.UnlimitedPurchase = v.Bool(k) ?? false;
                if (u.UnlimitedPurchase) u.PurchaseLimit = 0;
                break;
            case "email": u.Email = S(); break;
            default:
                throw new UiFieldException(k, $"字段 {k} 不能在这里修改");
        }
    }
}
