namespace Ledgerline.Prototypes.GeneralLedger;

// 采购单据审批 (docs/ui-skeleton.md §6 phase 3), BC style: Approval User Setup (审批用户设置), the purchase approval workflows
// with approver type "Approver" and limit type "Approver Chain", approval entries (审批分录) and Requests to Approve (请求待我审批).
// The prototype has no login: the desktop picks a current user and sends it as params.user; nothing here is security.

/// BC: Approval Entry.Status.
public enum ApprovalStatus { Created, Open, Approved, Rejected, Canceled, Delegated }

/// BC: User Setup (the approval fields of 审批用户设置).
public class ApprovalUser
{
    public string UserId { get; set; } = "";
    public string UserName { get; set; } = "";
    /// 审批人 ID (Approver ID): who approves this user's requests (and the next step up the chain).
    public string ApproverId { get; set; } = "";
    /// 采购金额审批限额 (Purchase Amount Approval Limit), LCY incl. VAT. As in BC, 0 without 无限制 = may not approve alone.
    public decimal PurchaseLimit { get; set; }
    public bool UnlimitedPurchase { get; set; }
    /// 替代者 (Substitute): who takes delegated requests.
    public string Substitute { get; set; } = "";
    public string Email { get; set; } = "";
}

/// BC: Approval Entry.
public class ApprovalEntry
{
    public int EntryNo { get; set; }
    /// The request this entry belongs to (the first entry no. of that send): a document sent again gets a new request.
    public int RequestNo { get; set; }
    public PurchDocType DocType { get; set; }
    public string DocNo { get; set; } = "";
    public int SequenceNo { get; set; }
    public string SenderId { get; set; } = "";
    public string ApproverId { get; set; } = "";
    public ApprovalStatus Status { get; set; }
    public DateTime SentAt { get; set; }
    public DateTime LastModifiedAt { get; set; }
    public string LastModifiedBy { get; set; } = "";
    public DateTime DueDate { get; set; }
    /// The document's amount incl. VAT in its currency and in LCY when the request was sent (what the chain was built on).
    public decimal Amount { get; set; }
    public decimal AmountLcy { get; set; }
    public string Currency { get; set; } = "";
    public int VendorId { get; set; }
    /// 委托: the entry this one took over from (0 = none).
    public int DelegatedFrom { get; set; }
}

/// BC: Approval Comment Line.
public class ApprovalComment
{
    public int EntryNo { get; set; }
    public PurchDocType DocType { get; set; }
    public string DocNo { get; set; } = "";
    public string UserId { get; set; } = "";
    public DateTime At { get; set; }
    public string Comment { get; set; } = "";
}

/// BC: Posted Approval Entry. When a document is posted (or a quote made into an order), its approval entries are kept here,
/// linked to the posted document (BC: Posted Record ID / Document No.), and taken off the approval entries.
public class PostedApprovalEntry
{
    public int EntryNo { get; set; }
    /// The approval entry it was (its number there) and the unposted document it was on.
    public int ApprovalEntryNo { get; set; }
    public PurchDocType DocType { get; set; }
    public string DocNo { get; set; } = "";
    /// The posted document (采购发票 PI-033, 采购贷项通知单 PC-004, or for a quote the order made from it).
    public string PostedDocType { get; set; } = "";
    public string PostedDocNo { get; set; } = "";
    /// 迭代编号 (Iteration No.): which request of the document (1 = the first send).
    public int IterationNo { get; set; }
    public int SequenceNo { get; set; }
    public string SenderId { get; set; } = "";
    public string ApproverId { get; set; } = "";
    public ApprovalStatus Status { get; set; }
    public DateTime SentAt { get; set; }
    public DateTime LastModifiedAt { get; set; }
    public string LastModifiedBy { get; set; } = "";
    public DateTime DueDate { get; set; }
    public decimal Amount { get; set; }
    public decimal AmountLcy { get; set; }
    public string Currency { get; set; } = "";
    public int VendorId { get; set; }
    public int DelegatedFrom { get; set; }
    /// BC: Posted Approval Comment Line, kept on the entry as text.
    public string Comment { get; set; } = "";
    public DateTime PostedAt { get; set; }
}

/// Everything about approvals that a book keeps (in BcMaster, so it is saved with the book; absent in older books = seeded on use).
public class ApprovalData
{
    public bool Seeded { get; set; }
    /// Purchase document types whose approval workflow is enabled (BC: Workflows → Enabled), by PurchDocType.Key().
    public List<string> Workflows { get; set; } = new();
    public List<ApprovalUser> Users { get; set; } = new();
    public List<ApprovalEntry> Entries { get; set; } = new();
    public List<ApprovalComment> Comments { get; set; } = new();
    public int LastEntryNo { get; set; }
    /// 已过账审批分录 (Posted Approval Entries); absent in older books.
    public List<PostedApprovalEntry> Posted { get; set; } = new();
}

public static class ApprovalText
{
    public static string Text(this ApprovalStatus s) => s switch
    {
        ApprovalStatus.Created => "已创建", ApprovalStatus.Open => "未结", ApprovalStatus.Approved => "已批准",
        ApprovalStatus.Rejected => "已拒绝", ApprovalStatus.Canceled => "已取消", _ => "已委托"
    };

    public static string Key(this ApprovalStatus s) => s.ToString().ToLowerInvariant();
}

public partial class GlBook
{
    /// The book's approval data; the first use in a CN book adds the demo users and enables the order / invoice workflows
    /// (add-if-missing, like FinReports.EnsureIfrs: users already there are not touched).
    public ApprovalData Appr
    {
        get
        {
            var a = M.Approvals ??= new ApprovalData();
            if (a.Seeded) return a;
            a.Seeded = true;
            if (M.Company.Country != "CN") return a;
            void Add(string id, string name, string approver, decimal limit, bool unlimited, string substitute)
            {
                if (a.Users.Any(u => u.UserId == id)) return;
                a.Users.Add(new ApprovalUser { UserId = id, UserName = name, ApproverId = approver, PurchaseLimit = limit, UnlimitedPurchase = unlimited, Substitute = substitute });
            }
            Add("BUYER", "采购员", "MANAGER", 0, false, "");
            Add("MANAGER", "部门经理", "CFO", 50000, false, "DEPUTY");
            Add("DEPUTY", "副经理", "CFO", 50000, false, "");
            Add("CFO", "财务总监", "", 0, true, "");
            foreach (var t in new[] { PurchDocType.Order, PurchDocType.Invoice })
                if (!a.Workflows.Contains(t.Key())) a.Workflows.Add(t.Key());
            return a;
        }
    }

    public bool WorkflowEnabled(PurchDocType t) => Appr.Workflows.Contains(t.Key());

    public ApprovalUser ApprUser(string? id, string field = "user") =>
        Appr.Users.FirstOrDefault(u => u.UserId.Equals(id ?? "", StringComparison.OrdinalIgnoreCase))
        ?? throw new UiFieldException(field, string.IsNullOrWhiteSpace(id)
            ? "请先选择当前用户（原型没有登录：桌面右上角选用户）"
            : $"用户 {id} 不在审批用户设置里");

    public static bool CanApprove(ApprovalUser u, decimal amountLcy) => u.UnlimitedPurchase || u.PurchaseLimit > 0 && amountLcy <= u.PurchaseLimit;

    /// The document's amount incl. VAT in LCY (BC: Approval Entry."Amount (LCY)"), at the posting date's rate.
    public (decimal Amount, decimal Lcy) ApprovalAmount(PurchDraft d)
    {
        var amount = UiData.DraftAmountInclVat(this, d);
        return (amount, d.Currency == "" ? amount : ToLcy(amount, RateAt(d.Currency, d.PostingDate)));
    }

    /// The entries of a document's current request (the latest send): BC keeps older ones too, the newest decides.
    public List<ApprovalEntry> CurrentRequest(PurchDraft d)
    {
        var mine = Appr.Entries.Where(e => e.DocType == d.Type && e.DocNo == d.No).ToList();
        if (mine.Count == 0) return mine;
        var last = mine.Max(e => e.RequestNo);
        return mine.Where(e => e.RequestNo == last).OrderBy(e => e.SequenceNo).ThenBy(e => e.EntryNo).ToList();
    }

    public ApprovalEntry? OpenEntryFor(PurchDraft d, string? user) => string.IsNullOrWhiteSpace(user) ? null
        : CurrentRequest(d).FirstOrDefault(e => e.Status == ApprovalStatus.Open && e.ApproverId.Equals(user, StringComparison.OrdinalIgnoreCase));

    void Comment(ApprovalEntry? e, PurchDraft d, string user, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        Appr.Comments.Add(new ApprovalComment { EntryNo = e?.EntryNo ?? 0, DocType = d.Type, DocNo = d.No, UserId = user, At = DateTime.Now, Comment = text.Trim() });
    }

    // ---------- 发送审批请求 (Send Approval Request) ----------

    /// The approver chain (BC: Approver Type "Approver", Approver Limit Type "Approver Chain"): the sender's approver, then
    /// each approver's approver, until one whose purchase limit covers the amount (LCY incl. VAT).
    public List<ApprovalUser> ApproverChain(ApprovalUser sender, decimal amountLcy)
    {
        var chain = new List<ApprovalUser>();
        var at = sender;
        while (true)
        {
            if (at.ApproverId == "")
                throw new ArgumentException(chain.Count == 0
                    ? $"用户 {sender.UserId} 在审批用户设置里没有审批人 ID（BC：Approver ID must have a value in User Setup）"
                    : $"审批链在 {at.UserId} 结束，没有人能批准 {amountLcy:#,0.00}：请在审批用户设置里给 {at.UserId} 填审批人，或提高限额（BC：No qualified approver was found）");
            var next = Appr.Users.FirstOrDefault(u => u.UserId == at.ApproverId)
                ?? throw new ArgumentException($"{at.UserId} 的审批人 {at.ApproverId} 不在审批用户设置里");
            if (next == sender || chain.Contains(next)) throw new ArgumentException($"审批链绕回了 {next.UserId}：检查审批用户设置里的审批人 ID");
            chain.Add(next);
            if (CanApprove(next, amountLcy)) return chain;
            at = next;
        }
    }

    public PurchResult SendApprovalRequest(PurchDraft d, string? user, string? comment)
    {
        var sender = ApprUser(user);
        if (!WorkflowEnabled(d.Type)) throw new ArgumentException($"{d.Type.Text()}没有启用的审批工作流（BC：No approval workflow for this record type is enabled）");
        if (d.Status == PurchStatus.PendingApproval) throw new ArgumentException($"{d.No} 已经在等待审批");
        if (d.Status != PurchStatus.Open) throw new ArgumentException($"{d.No} 的状态是「{d.Status.Text()}」，只有「未结」的单据能发送审批请求");
        // What release would check: the document must be complete.
        VendorOf(d);
        if (!d.Lines.Any(l => l.Quantity != 0)) throw new ArgumentException($"{d.Type.Text()} {d.No} 没有行：至少要有一行数量不为 0（BC：This document can only be released when ... lines）");
        foreach (var l in d.Lines.Where(l => l.Quantity != 0 && l.No == "")) throw new ArgumentException($"第 {l.LineNo} 行有数量但没有编号");
        var (amount, lcy) = ApprovalAmount(d);
        var chain = ApproverChain(sender, lcy);
        var now = DateTime.Now;
        var seq = 0;
        var request = Appr.LastEntryNo + 1;
        foreach (var u in chain)
        {
            seq++;
            Appr.Entries.Add(new ApprovalEntry
            {
                EntryNo = ++Appr.LastEntryNo, RequestNo = request, DocType = d.Type, DocNo = d.No, SequenceNo = seq, SenderId = sender.UserId, ApproverId = u.UserId,
                Status = seq == 1 ? ApprovalStatus.Open : ApprovalStatus.Created, SentAt = now, LastModifiedAt = now, LastModifiedBy = sender.UserId,
                DueDate = WorkDate.AddDays(2), Amount = amount, AmountLcy = lcy, Currency = d.Currency, VendorId = d.VendorId
            });
        }
        Comment(Appr.Entries[^chain.Count], d, sender.UserId, comment);
        d.Status = PurchStatus.PendingApproval;
        return new($"已发送审批请求：{d.No} 待 {string.Join(" → ", chain.Select(u => u.UserId))} 审批（含税金额 {lcy:#,0.00}）", Open(d.Type, d.No));
    }

    // ---------- 取消审批请求 (Cancel Approval Request) ----------

    public PurchResult CancelApprovalRequest(PurchDraft d, string? user, string? comment)
    {
        var u = ApprUser(user);
        if (d.Status != PurchStatus.PendingApproval) throw new ArgumentException($"{d.No} 没有待审批的请求");
        var req = CurrentRequest(d);
        if (req.Count > 0 && !req[0].SenderId.Equals(u.UserId, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"只有发送请求的 {req[0].SenderId} 能取消这个审批请求（BC：只有发送者或审批管理员能取消）");
        var now = DateTime.Now;
        foreach (var e in req.Where(e => e.Status is ApprovalStatus.Open or ApprovalStatus.Created))
        {
            e.Status = ApprovalStatus.Canceled; e.LastModifiedAt = now; e.LastModifiedBy = u.UserId;
        }
        Comment(req.FirstOrDefault(), d, u.UserId, comment);
        d.Status = PurchStatus.Open;
        return new($"已取消 {d.No} 的审批请求，单据回到「未结」", Open(d.Type, d.No));
    }

    // ---------- 批准 / 拒绝 / 委托 (Approve / Reject / Delegate) ----------

    /// The entry the action is on: by entry no. (Requests to Approve), else the current user's open entry on the document.
    public (ApprovalEntry Entry, PurchDraft Doc) ApprovalTarget(int? entryNo, string? docNo, ApprovalUser u)
    {
        ApprovalEntry e;
        if (entryNo is int n && n != 0)
            e = Appr.Entries.FirstOrDefault(x => x.EntryNo == n) ?? throw new UiFieldException("entryNo", $"没有审批分录 {n}");
        else
        {
            var doc = Draft(docNo);
            e = OpenEntryFor(doc, u.UserId) ?? throw new ArgumentException($"{doc.No} 没有等待 {u.UserId} 审批的请求");
        }
        if (e.Status != ApprovalStatus.Open) throw new ArgumentException($"审批分录 {e.EntryNo} 的状态是「{e.Status.Text()}」，只能处理「未结」的请求");
        if (!e.ApproverId.Equals(u.UserId, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"审批分录 {e.EntryNo} 由 {e.ApproverId} 审批，当前用户是 {u.UserId}");
        var d = PurchDrafts.FirstOrDefault(x => x.Type == e.DocType && x.No == e.DocNo)
            ?? throw new ArgumentException($"找不到 {e.DocType.Text()} {e.DocNo}（已删除或已过账）");
        return (e, d);
    }

    public PurchResult Approve(int? entryNo, string? docNo, string? user, string? comment)
    {
        var u = ApprUser(user);
        var (e, d) = ApprovalTarget(entryNo, docNo, u);
        var now = DateTime.Now;
        e.Status = ApprovalStatus.Approved; e.LastModifiedAt = now; e.LastModifiedBy = u.UserId;
        Comment(e, d, u.UserId, comment);
        var next = CurrentRequest(d).FirstOrDefault(x => x.Status == ApprovalStatus.Created);
        if (next != null)
        {
            next.Status = ApprovalStatus.Open; next.LastModifiedAt = now; next.LastModifiedBy = u.UserId;
            return new($"{u.UserId} 已批准 {d.No}；金额 {e.AmountLcy:#,0.00} 超过 {u.UserId} 的限额，转给 {next.ApproverId} 审批", Open(d.Type, d.No));
        }
        // The last approval: the workflow releases the document (BC: response "Release Document").
        d.Status = PurchStatus.Released;
        return new($"{u.UserId} 已批准 {d.No}：审批完成，单据已发布", Open(d.Type, d.No));
    }

    public PurchResult Reject(int? entryNo, string? docNo, string? user, string? comment)
    {
        var u = ApprUser(user);
        var (e, d) = ApprovalTarget(entryNo, docNo, u);
        var now = DateTime.Now;
        foreach (var x in CurrentRequest(d).Where(x => x.Status is ApprovalStatus.Open or ApprovalStatus.Created))
        {
            x.Status = ApprovalStatus.Rejected; x.LastModifiedAt = now; x.LastModifiedBy = u.UserId;
        }
        Comment(e, d, u.UserId, comment);
        d.Status = PurchStatus.Open;
        return new($"{u.UserId} 已拒绝 {d.No}：单据回到「未结」，{e.SenderId} 可以修改后重新发送", Open(d.Type, d.No));
    }

    /// 委托: the request goes to the approver's substitute (BC changes the entry's approver; the prototype keeps the old entry
    /// as 已委托 and opens a new one for the substitute, so the history shows who passed it on).
    public PurchResult Delegate(int? entryNo, string? docNo, string? user, string? comment)
    {
        var u = ApprUser(user);
        var (e, d) = ApprovalTarget(entryNo, docNo, u);
        var sub = u.Substitute == "" ? throw new ArgumentException($"{u.UserId} 在审批用户设置里没有替代者（BC：There is no substitute ... for user ID {u.UserId}）")
            : Appr.Users.FirstOrDefault(x => x.UserId == u.Substitute) ?? throw new ArgumentException($"替代者 {u.Substitute} 不在审批用户设置里");
        var now = DateTime.Now;
        e.Status = ApprovalStatus.Delegated; e.LastModifiedAt = now; e.LastModifiedBy = u.UserId;
        var n = new ApprovalEntry
        {
            EntryNo = ++Appr.LastEntryNo, RequestNo = e.RequestNo, DocType = e.DocType, DocNo = e.DocNo, SequenceNo = e.SequenceNo, SenderId = e.SenderId, ApproverId = sub.UserId,
            Status = ApprovalStatus.Open, SentAt = e.SentAt, LastModifiedAt = now, LastModifiedBy = u.UserId, DueDate = e.DueDate,
            Amount = e.Amount, AmountLcy = e.AmountLcy, Currency = e.Currency, VendorId = e.VendorId, DelegatedFrom = e.EntryNo
        };
        Appr.Entries.Add(n);
        Comment(n, d, u.UserId, comment);
        return new($"{u.UserId} 已把 {d.No} 的审批委托给 {sub.UserId}", Open(d.Type, d.No));
    }

    // ---------- 已过账审批分录 (Posted Approval Entries) ----------

    /// BC's PostApprovalEntries: copy every approval entry of the document (all its requests) to posted approval entries, linked to
    /// the posted document. Called when an invoice / credit memo is posted from it (an order posted in parts gets a copy per invoice),
    /// and for a quote when the order is made from it.
    public int PostApprovalEntries(PurchDraft d, string postedType, string postedNo)
    {
        if (M.Approvals is not { } a) return 0;
        var mine = a.Entries.Where(e => e.DocType == d.Type && e.DocNo == d.No).OrderBy(e => e.EntryNo).ToList();
        if (mine.Count == 0) return 0;
        var requests = mine.Select(e => e.RequestNo).Distinct().Order().ToList();
        foreach (var e in mine)
            a.Posted.Add(new PostedApprovalEntry
            {
                EntryNo = a.Posted.Select(x => x.EntryNo).DefaultIfEmpty(0).Max() + 1, ApprovalEntryNo = e.EntryNo, DocType = e.DocType, DocNo = e.DocNo,
                PostedDocType = postedType, PostedDocNo = postedNo, IterationNo = requests.IndexOf(e.RequestNo) + 1, SequenceNo = e.SequenceNo,
                SenderId = e.SenderId, ApproverId = e.ApproverId, Status = e.Status, SentAt = e.SentAt, LastModifiedAt = e.LastModifiedAt,
                LastModifiedBy = e.LastModifiedBy, DueDate = e.DueDate, Amount = e.Amount, AmountLcy = e.AmountLcy, Currency = e.Currency,
                VendorId = e.VendorId, DelegatedFrom = e.DelegatedFrom, PostedAt = DateTime.Now,
                Comment = string.Join("；", a.Comments.Where(c => c.EntryNo == e.EntryNo).Select(c => $"{c.UserId}：{c.Comment}"))
            });
        return mine.Count;
    }

    /// BC's DeleteApprovalEntries: the document is gone (fully posted, made into an order, or deleted), so are its approval entries
    /// and comments (what was posted is in the posted approval entries).
    public void DeleteApprovalEntries(PurchDraft d)
    {
        if (M.Approvals is not { } a) return;
        a.Entries.RemoveAll(e => e.DocType == d.Type && e.DocNo == d.No);
        a.Comments.RemoveAll(c => c.DocType == d.Type && c.DocNo == d.No);
    }

    /// The document's approval state in one line (the FactBox / field on the document pages).
    public string ApprovalStatusText(PurchDraft d)
    {
        var req = CurrentRequest(d);
        if (req.Count == 0) return WorkflowEnabled(d.Type) ? "未发送审批请求" : "未启用审批工作流";
        var open = req.FirstOrDefault(e => e.Status == ApprovalStatus.Open);
        var steps = req.Where(e => e.Status != ApprovalStatus.Delegated).Count();
        var done = req.Count(e => e.Status == ApprovalStatus.Approved);
        if (open != null) return $"待 {open.ApproverId} 审批（第 {done + 1}/{steps} 步）";
        if (req.Any(e => e.Status == ApprovalStatus.Rejected)) return $"已被 {req.First(e => e.Status == ApprovalStatus.Rejected).LastModifiedBy} 拒绝";
        if (req.All(e => e.Status is ApprovalStatus.Approved or ApprovalStatus.Delegated)) return $"已批准（{string.Join(" → ", req.Where(e => e.Status == ApprovalStatus.Approved).Select(e => e.ApproverId))}）";
        return "审批请求已取消";
    }
}
