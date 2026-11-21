namespace Ledgerline.Prototypes.GeneralLedger;

// 审批 (Approvals.cs): read sources for the approval pages and the desktop's current-user choice.
public static partial class UiData
{
    public static void RegisterApprovals()
    {
        Sources["users"] = Users;
        Sources["approval-users"] = ApprovalUsers;
        Sources["approval-entries"] = ApprovalEntries;
        Sources["approval-requests"] = ApprovalRequests;
        Sources["approval-workflows"] = ApprovalWorkflows;
        Sources["posted-approval-entries"] = PostedApprovalEntries;
    }

    /// The users the desktop can act as (no login in the prototype): { rows: [{ userId, userName, label }] }.
    static object Users(GlBook gl, IQueryCollection q) =>
        List(gl.Appr.Users.Select(u => R(("userId", u.UserId), ("userName", u.UserName), ("label", u.UserName == "" ? u.UserId : $"{u.UserName}（{u.UserId}）"))), q, ["userId", "userName"]);

    /// 审批用户设置 (Approval User Setup).
    static object ApprovalUsers(GlBook gl, IQueryCollection q) =>
        List(gl.Appr.Users.Select(u => ApprovalUserRow(gl, u)), q, ["userId", "userName", "approverId", "substitute"]);

    public static Row ApprovalUserRow(GlBook gl, ApprovalUser u) => R(("userId", u.UserId), ("userName", u.UserName), ("approverId", u.ApproverId),
        ("purchaseAmountApprovalLimit", u.PurchaseLimit), ("unlimitedPurchaseApproval", u.UnlimitedPurchase ? "是" : "否"),
        ("substitute", u.Substitute), ("email", u.Email),
        ("openRequests", gl.Appr.Entries.Count(e => e.Status == ApprovalStatus.Open && e.ApproverId == u.UserId)));

    public static List<Row> ApprovalUserRows(GlBook gl) => gl.Appr.Users.Select(u => ApprovalUserRow(gl, u)).ToList();

    static Row EntryRow(GlBook gl, ApprovalEntry e, Dictionary<int, string> comments)
    {
        var c = gl.M.ContactById(e.VendorId);
        var doc = gl.PurchDrafts.FirstOrDefault(d => d.Type == e.DocType && d.No == e.DocNo);
        return R(("entryNo", e.EntryNo), ("tableName", "采购单据"), ("limitType", "审批人链"), ("approvalType", "审批人"),
            ("documentType", e.DocType.Text()), ("documentTypeKey", e.DocType.Key()), ("documentNo", e.DocNo), ("no", e.DocNo), ("docPage", e.DocType.Page()),
            ("docExists", doc != null),
            ("toApprove", $"{e.DocType.Text()} {e.DocNo} · {c?.Name}"),
            ("details", c == null ? null : $"{c.Vend.No} {c.Name}"),
            ("sequenceNo", e.SequenceNo), ("senderId", e.SenderId), ("approverId", e.ApproverId),
            ("status", e.Status.Text()), ("statusKey", e.Status.Key()), ("isOpen", e.Status == ApprovalStatus.Open),
            ("dateTimeSentForApproval", e.SentAt.ToString("yyyy-MM-dd HH:mm")), ("lastDateTimeModified", e.LastModifiedAt.ToString("yyyy-MM-dd HH:mm")),
            ("lastModifiedById", e.LastModifiedBy), ("dueDate", D(e.DueDate)), ("overdue", e.Status == ApprovalStatus.Open && e.DueDate < gl.WorkDate ? "逾期" : ""),
            ("amount", e.Amount), ("amountLcy", e.AmountLcy), ("currencyCode", e.Currency),
            ("delegatedFrom", e.DelegatedFrom == 0 ? null : e.DelegatedFrom),
            ("comment", comments.GetValueOrDefault(e.EntryNo)));
    }

    static Dictionary<int, string> LastComments(GlBook gl) => gl.Appr.Comments.Where(c => c.EntryNo != 0).GroupBy(c => c.EntryNo)
        .ToDictionary(g => g.Key, g => string.Join("；", g.Select(c => $"{c.UserId}：{c.Comment}")));

    /// 审批分录 (Approval Entries): all of them, newest first; filters status (open / created / approved / rejected / canceled /
    /// delegated), approver (= user: sender or approver), sender (only requests this user sent; 我发送的请求), no.
    static object ApprovalEntries(GlBook gl, IQueryCollection q)
    {
        var status = Str(q, "status");
        var user = Str(q, "approver");
        var sender = Str(q, "sender");
        var no = Str(q, "no");
        var comments = LastComments(gl);
        var rows = gl.Appr.Entries.Where(e => (status == null || e.Status.Key() == status) && (user == null || e.ApproverId == user || e.SenderId == user)
                && (sender == null || e.SenderId.Equals(sender, StringComparison.OrdinalIgnoreCase)) && (no == null || e.DocNo.Equals(no, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(e => e.EntryNo).Select(e => EntryRow(gl, e, comments));
        return List(rows, q, ["documentNo", "senderId", "approverId", "toApprove"], "amountLcy");
    }

    /// 请求待我审批 (Requests to Approve): open entries whose approver is the current user (user=).
    static object ApprovalRequests(GlBook gl, IQueryCollection q)
    {
        var user = Str(q, "user");
        var comments = LastComments(gl);
        var rows = gl.Appr.Entries.Where(e => e.Status == ApprovalStatus.Open && user != null && e.ApproverId.Equals(user, StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e.DueDate).ThenBy(e => e.EntryNo).Select(e => EntryRow(gl, e, comments));
        return List(rows, q, ["documentNo", "senderId", "toApprove", "details"], "amountLcy");
    }

    /// 工作流 (Workflows): the purchase approval workflows, one per document type, enabled or not.
    static object ApprovalWorkflows(GlBook gl, IQueryCollection q)
    {
        var rows = Enum.GetValues<PurchDocType>().Select(t => R(("code", $"MS-{t.Prefix()}APW"), ("type", t.Key()),
            ("description", $"{t.Text()}审批工作流"), ("enabled", gl.WorkflowEnabled(t) ? "是" : "否"), ("isEnabled", gl.WorkflowEnabled(t)), ("isDisabled", !gl.WorkflowEnabled(t)),
            ("approverType", "审批人"), ("limitType", "审批人链"),
            ("pending", gl.PurchDrafts.Count(d => d.Type == t && d.Status == PurchStatus.PendingApproval))));
        return List(rows, q, ["code", "description"]);
    }

    /// 已过账审批分录 (Posted Approval Entries), newest first; filters postedNo (the posted document: invoice, credit memo, or the
    /// order a quote was made into), no (the unposted document it was on), approver (sender or approver), search.
    static object PostedApprovalEntries(GlBook gl, IQueryCollection q)
    {
        var posted = Str(q, "postedNo");
        var no = Str(q, "no");
        var user = Str(q, "approver");
        var rows = gl.M.Approvals.Posted.Where(e => (posted == null || e.PostedDocNo.Equals(posted, StringComparison.OrdinalIgnoreCase))
                && (no == null || e.DocNo.Equals(no, StringComparison.OrdinalIgnoreCase)) && (user == null || e.ApproverId == user || e.SenderId == user))
            .OrderByDescending(e => e.EntryNo).Select(e => PostedApprovalRow(gl, e));
        return List(rows, q, ["postedDocNo", "documentNo", "senderId", "approverId", "comment"], "amountLcy");
    }

    static Row PostedApprovalRow(GlBook gl, PostedApprovalEntry e)
    {
        var c = gl.M.ContactById(e.VendorId);
        var postedPage = e.PostedDocType switch
        {
            "已过账采购发票" => "ap.posted-invoice", "已过账采购贷项通知单" => "ap.posted-credit-memo",
            _ => gl.PurchDrafts.Any(d => d.No == e.PostedDocNo) ? PurchDocType.Order.Page() : null
        };
        return R(("entryNo", e.EntryNo), ("approvalEntryNo", e.ApprovalEntryNo), ("tableName", "采购单据"),
            ("postedDocType", e.PostedDocType), ("postedDocNo", e.PostedDocNo), ("postedPage", postedPage),
            ("documentType", e.DocType.Text()), ("documentNo", e.DocNo), ("iterationNo", e.IterationNo), ("sequenceNo", e.SequenceNo),
            ("details", c == null ? null : $"{c.Vend.No} {c.Name}"),
            ("senderId", e.SenderId), ("approverId", e.ApproverId), ("status", e.Status.Text()), ("statusKey", e.Status.Key()),
            ("dateTimeSentForApproval", e.SentAt.ToString("yyyy-MM-dd HH:mm")), ("lastDateTimeModified", e.LastModifiedAt.ToString("yyyy-MM-dd HH:mm")),
            ("lastModifiedById", e.LastModifiedBy), ("dueDate", D(e.DueDate)), ("amount", e.Amount), ("amountLcy", e.AmountLcy), ("currencyCode", e.Currency),
            ("delegatedFrom", e.DelegatedFrom == 0 ? null : e.DelegatedFrom), ("comment", e.Comment == "" ? null : e.Comment));
    }

    /// The approval FactBox of a posted invoice / credit memo: how many posted approval entries it has and who approved.
    public static void PostedApprovalFields(GlBook gl, Row rec, string postedNo)
    {
        var mine = gl.M.Approvals.Posted.Where(e => e.PostedDocNo == postedNo).ToList();
        var last = mine.Count == 0 ? 0 : mine.Max(e => e.IterationNo);
        var approved = mine.Where(e => e.IterationNo == last && e.Status == ApprovalStatus.Approved).OrderBy(e => e.SequenceNo).ToList();
        rec["postedApprovalEntries"] = mine.Count;
        rec["hasPostedApprovals"] = mine.Count > 0;
        rec["approvedBy"] = approved.Count == 0 ? (mine.Count == 0 ? "没有审批" : null) : string.Join(" → ", approved.Select(e => e.ApproverId));
        rec["approvalSender"] = mine.FirstOrDefault(e => e.IterationNo == last)?.SenderId;
        rec["approvedAt"] = approved.Count == 0 ? null : approved.Max(e => e.LastModifiedAt).ToString("yyyy-MM-dd HH:mm");
    }
}
