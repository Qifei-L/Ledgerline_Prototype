using Ledgerline.Application.Platform;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Abstractions.BookStore;

namespace Ledgerline.Application.Governance;

// ---------- Approval DTOs ----------

public sealed record CreateApprovalRuleReq(
    string Name,
    ApprovalDocType DocType,
    decimal MinAmount,
    decimal? MaxAmount,
    string? Currency,
    int ApproverUserId,
    int? SubstituteUserId = null,
    int DueHours = 48,
    int Sequence = 1,
    bool Active = true);

public sealed record UpdateApprovalRuleReq(
    string? Name = null,
    ApprovalDocType? DocType = null,
    decimal? MinAmount = null,
    decimal? MaxAmount = null,
    bool ClearMaxAmount = false,
    string? Currency = null,
    bool ClearCurrency = false,
    int? ApproverUserId = null,
    int? SubstituteUserId = null,
    bool ClearSubstituteUserId = false,
    int? DueHours = null,
    int? Sequence = null,
    bool? Active = null);

public sealed record CreateApprovalDelegateReq(
    int UserId,
    int SubstituteUserId,
    DateTime FromDate,
    DateTime ToDate,
    bool Active = true);

public sealed record SubmitApprovalReq(
    ApprovalDocType DocType,
    string DocNo,
    decimal Amount,
    string? Currency = "CNY",
    string? Comment = null);

public sealed record ApprovalDecisionReq(string? Comment = null);

public sealed record ApprovalEvaluationResult(
    bool Required,
    int StepCount,
    IReadOnlyList<ApprovalRule> MatchedRules);

public sealed record OverdueApprovalView(
    int RequestId,
    int BookId,
    ApprovalDocType DocType,
    string DocNo,
    decimal Amount,
    string Currency,
    int RequesterUserId,
    int Step,
    int ApproverUserId,
    int EffectiveApproverUserId,
    DateTime DueAtUtc,
    double HoursOverdue,
    ApprovalRequest Request);

/// Application service for multi-level document approval rules, delegation/substitution, workflow submission, decisions, and overdue tracking.
public sealed class ApprovalService(
    IApprovalStore store,
    AccessControlService? access = null)
{
    // ---------- Approval Rules CRUD ----------

    public IReadOnlyList<ApprovalRule> ListRules(int bookId)
    {
        ValidateBookId(bookId);
        return store.ListRules(bookId);
    }

    public ApprovalRule CreateRule(int bookId, CreateApprovalRuleReq req)
    {
        ValidateBookId(bookId);
        var rule = new ApprovalRule
        {
            BookId = bookId,
            Name = req.Name?.Trim() ?? "",
            DocType = req.DocType,
            MinAmount = req.MinAmount,
            MaxAmount = req.MaxAmount,
            Currency = NormalizeOptionalCurrency(req.Currency),
            ApproverUserId = req.ApproverUserId,
            SubstituteUserId = req.SubstituteUserId,
            DueHours = req.DueHours,
            Sequence = req.Sequence,
            Active = req.Active
        };
        ValidateRule(rule);
        return store.AddRule(rule);
    }

    public ApprovalRule UpdateRule(int bookId, int ruleId, UpdateApprovalRuleReq req)
    {
        ValidateBookId(bookId);
        var rule = store.FindRuleById(ruleId);
        if (rule == null || rule.BookId != bookId)
            throw new NotFoundDomainException(L.T("Approval rule does not exist: #{0}", ruleId));

        if (req.Name != null) rule.Name = req.Name.Trim();
        if (req.DocType.HasValue) rule.DocType = req.DocType.Value;
        if (req.MinAmount.HasValue) rule.MinAmount = req.MinAmount.Value;
        if (req.ClearMaxAmount) rule.MaxAmount = null;
        else if (req.MaxAmount.HasValue) rule.MaxAmount = req.MaxAmount.Value;
        if (req.ClearCurrency) rule.Currency = null;
        else if (req.Currency != null) rule.Currency = NormalizeOptionalCurrency(req.Currency);
        if (req.ApproverUserId.HasValue) rule.ApproverUserId = req.ApproverUserId.Value;
        if (req.ClearSubstituteUserId) rule.SubstituteUserId = null;
        else if (req.SubstituteUserId.HasValue) rule.SubstituteUserId = req.SubstituteUserId.Value;
        if (req.DueHours.HasValue) rule.DueHours = req.DueHours.Value;
        if (req.Sequence.HasValue) rule.Sequence = req.Sequence.Value;
        if (req.Active.HasValue) rule.Active = req.Active.Value;

        ValidateRule(rule);
        return store.UpdateRule(rule);
    }

    public void DeleteRule(int bookId, int ruleId)
    {
        ValidateBookId(bookId);
        if (!store.DeleteRule(bookId, ruleId))
            throw new NotFoundDomainException(L.T("Approval rule does not exist: #{0}", ruleId));
    }

    // ---------- Approval Delegates CRUD ----------

    public IReadOnlyList<ApprovalDelegate> ListDelegates(int bookId)
    {
        ValidateBookId(bookId);
        return store.ListDelegates(bookId);
    }

    public ApprovalDelegate? FindDelegate(int bookId, int delegateId)
    {
        ValidateBookId(bookId);
        var del = store.FindDelegateById(delegateId);
        return del != null && del.BookId == bookId ? del : null;
    }

    public ApprovalDelegate CreateDelegate(int bookId, CreateApprovalDelegateReq req)
    {
        ValidateBookId(bookId);
        if (req.UserId <= 0)
            throw new ArgumentException(L.T("The delegated approver UserId is invalid"));
        if (req.SubstituteUserId <= 0)
            throw new ArgumentException(L.T("The substitute UserId is invalid"));
        if (req.UserId == req.SubstituteUserId)
            throw new ArgumentException(L.T("The substitute approver cannot be the same user as the original approver"));
        if (req.ToDate.Date < req.FromDate.Date)
            throw new ArgumentException(L.T("The delegation end date ({0:yyyy-MM-dd}) cannot be earlier than the start date ({1:yyyy-MM-dd})", req.ToDate, req.FromDate));

        var approvalDelegate = new ApprovalDelegate
        {
            BookId = bookId,
            UserId = req.UserId,
            SubstituteUserId = req.SubstituteUserId,
            FromDate = req.FromDate.Date,
            ToDate = req.ToDate.Date,
            Active = req.Active
        };
        return store.AddDelegate(approvalDelegate);
    }

    public void DeleteDelegate(int bookId, int delegateId)
    {
        ValidateBookId(bookId);
        if (!store.DeleteDelegate(bookId, delegateId))
            throw new NotFoundDomainException(L.T("Approval delegation does not exist: #{0}", delegateId));
    }

    // ---------- Rule Evaluation & Delegation Resolution ----------

    /// Evaluates whether a document requires approval and returns matching active rules ordered by Sequence.
    public ApprovalEvaluationResult EvaluateRequired(
        int bookId,
        ApprovalDocType docType,
        decimal amount,
        string? currency = null)
    {
        ValidateBookId(bookId);
        if (amount < 0)
            throw new ArgumentException(L.T("The approval amount cannot be negative"));

        var matched = store.ListRules(bookId)
            .Where(r => r.Matches(docType, amount, currency))
            .OrderBy(r => r.Sequence)
            .ThenBy(r => r.Id)
            .ToList();

        return new ApprovalEvaluationResult(matched.Count > 0, matched.Count, matched);
    }

    /// Resolves the effective approver for a user at a given UTC timestamp, following active out-of-office delegates with cycle protection.
    public int ResolveEffectiveApprover(int bookId, int approverUserId, DateTime? asOfUtc = null)
    {
        var now = asOfUtc ?? DateTime.UtcNow;
        var activeDelegates = store.ListDelegates(bookId)
            .Where(d => d.IsEffectiveOn(now))
            .OrderByDescending(d => d.Id)
            .ToList();

        return ResolveDelegateChain(approverUserId, activeDelegates);
    }

    /// Pre-posting approval gate: if an active rule matches (docType, amount, currency), the document MUST have an
    /// approved request for at least that amount; otherwise throws ApprovalRequiredDomainException naming the blocking approver.
    public void EnsureApprovedForPosting(
        int bookId,
        ApprovalDocType docType,
        string docNo,
        decimal amount,
        string? currency = null)
    {
        ValidateBookId(bookId);
        if (amount <= 0m) return;

        var cur = string.IsNullOrWhiteSpace(currency) ? "CNY" : currency.Trim().ToUpperInvariant();
        var evaluation = EvaluateRequired(bookId, docType, amount, cur);
        if (!evaluation.Required) return;

        var normalizedDocNo = docNo?.Trim() ?? "";
        var requests = store.ListRequests(bookId)
            .Where(r => r.DocType == docType && !string.IsNullOrEmpty(normalizedDocNo) && r.DocNo.Equals(normalizedDocNo, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(r => r.Id)
            .ToList();

        var latest = requests.FirstOrDefault();
        if (latest != null && latest.Status == ApprovalStatus.Approved && latest.Amount >= amount)
            return;

        if (latest != null && latest.Status == ApprovalStatus.Pending)
        {
            var pendingEntry = latest.Entries
                .Where(e => e.Status == ApprovalStatus.Pending)
                .OrderBy(e => e.Step)
                .FirstOrDefault();
            var approverLabel = pendingEntry != null
                ? ResolveUserDisplayName(pendingEntry.EffectiveApproverUserId)
                : L.T("Designated approver");
            throw new ApprovalRequiredDomainException(
                L.T("Document {0} has not completed approval (currently at step {1}, waiting for approver: {2}); posting is not allowed", normalizedDocNo, latest.CurrentStep, approverLabel),
                normalizedDocNo,
                approverLabel,
                latest.CurrentStep);
        }

        if (latest != null && latest.Status == ApprovalStatus.Rejected)
        {
            var rejectedEntry = latest.Entries.LastOrDefault(e => e.Status == ApprovalStatus.Rejected);
            var approverLabel = rejectedEntry?.DecidedByUserId is int uid ? ResolveUserDisplayName(uid) : L.T("Approver");
            throw new ApprovalRequiredDomainException(
                L.T("The approval of document {0} was rejected by {1}; posting is not allowed", normalizedDocNo, approverLabel),
                normalizedDocNo,
                approverLabel,
                latest.CurrentStep);
        }

        var firstRule = evaluation.MatchedRules[0];
        var firstApproverId = ResolveEffectiveApprover(bookId, firstRule.ApproverUserId);
        var firstApproverName = ResolveUserDisplayName(firstApproverId);
        throw new ApprovalRequiredDomainException(
            L.T("Document {0} (amount {1:N2} {2}) hits approval rule \"{3}\"; it must be submitted for approval and approved by {4} (step {5}) before posting", (string.IsNullOrEmpty(normalizedDocNo) ? docType.ToString() : normalizedDocNo), amount, cur, firstRule.Name, firstApproverName, firstRule.Sequence),
            normalizedDocNo,
            firstApproverName,
            firstRule.Sequence);
    }

    string ResolveUserDisplayName(int userId)
    {
        if (access == null) return L.T("User #{0}", userId);
        var u = access.FindUser(userId);
        return u == null ? L.T("User #{0}", userId) : $"{u.DisplayName}({u.Username})";
    }

    // ---------- Workflow Operations ----------

    /// Submits a document for multi-level approval according to matching active rules and active delegates.
    public ApprovalRequest Submit(int actorUserId, int bookId, SubmitApprovalReq req)
    {
        ValidateBookId(bookId);
        if (actorUserId <= 0)
            throw new ArgumentException(L.T("Invalid requester user ID"));

        var docNo = req.DocNo?.Trim() ?? "";
        if (docNo.Length == 0)
            throw new ArgumentException(L.T("The document no. cannot be empty"));
        if (req.Amount < 0)
            throw new ArgumentException(L.T("The approval amount cannot be negative"));

        var currency = string.IsNullOrWhiteSpace(req.Currency) ? "CNY" : req.Currency.Trim().ToUpperInvariant();

        if (store.FindActiveRequest(bookId, req.DocType, docNo) != null)
            throw new ConflictDomainException(L.T("Document {0} {1} already has a pending approval request; do not submit it again", req.DocType, docNo));

        var evaluation = EvaluateRequired(bookId, req.DocType, req.Amount, currency);
        if (!evaluation.Required)
            throw new ArgumentException(L.T("No enabled approval rule matches {0} (amount {1} {2})", req.DocType, req.Amount, currency));

        var now = DateTime.UtcNow;
        var activeDelegates = store.ListDelegates(bookId)
            .Where(d => d.IsEffectiveOn(now))
            .OrderByDescending(d => d.Id)
            .ToList();

        var firstStep = evaluation.MatchedRules.Min(r => r.Sequence);
        var entries = new List<ApprovalEntry>(evaluation.MatchedRules.Count);
        foreach (var rule in evaluation.MatchedRules)
        {
            var isFirst = rule.Sequence == firstStep;
            var effectiveApprover = ResolveDelegateChain(rule.ApproverUserId, activeDelegates);
            entries.Add(new ApprovalEntry
            {
                Step = rule.Sequence,
                RuleId = rule.Id,
                ApproverUserId = rule.ApproverUserId,
                EffectiveApproverUserId = effectiveApprover,
                Status = isFirst ? ApprovalStatus.Pending : ApprovalStatus.Open,
                DueAtUtc = isFirst && rule.DueHours > 0 ? now.AddHours(rule.DueHours) : null,
                DecidedAtUtc = null,
                DecidedByUserId = null,
                Comment = null
            });
        }

        var request = new ApprovalRequest
        {
            BookId = bookId,
            DocType = req.DocType,
            DocNo = docNo,
            Amount = req.Amount,
            Currency = currency,
            RequesterUserId = actorUserId,
            Status = ApprovalStatus.Pending,
            CurrentStep = firstStep,
            Entries = entries,
            CreatedAtUtc = now,
            CompletedAtUtc = null,
            Comment = string.IsNullOrWhiteSpace(req.Comment) ? null : req.Comment.Trim()
        };

        return store.AddRequest(request);
    }

    /// Approves the current pending step for actorUserId (supports original approver, active delegate, rule substitute, or approval admin).
    public ApprovalRequest Approve(int actorUserId, int bookId, int requestId, string? comment = null)
    {
        ValidateBookId(bookId);
        var request = RequireRequestInBook(bookId, requestId);
        if (request.Status != ApprovalStatus.Pending)
            throw new ConflictDomainException(L.T("Approval request #{0} has status {1} and cannot be approved", requestId, request.Status));

        var now = DateTime.UtcNow;
        var rulesById = store.ListRules(bookId).ToDictionary(r => r.Id);
        var activeDelegates = store.ListDelegates(bookId)
            .Where(d => d.IsEffectiveOn(now))
            .OrderByDescending(d => d.Id)
            .ToList();

        var targetEntry = FindAuthorizedPendingEntry(request, actorUserId, bookId, rulesById, activeDelegates)
            ?? throw new ForbiddenDomainException(L.T("User #{0} is not allowed to approve step {2} of request #{1}", actorUserId, requestId, request.CurrentStep));

        var liveEffective = ResolveDelegateChain(targetEntry.ApproverUserId, activeDelegates);
        targetEntry.EffectiveApproverUserId = liveEffective;
        targetEntry.Status = ApprovalStatus.Approved;
        targetEntry.DecidedAtUtc = now;
        targetEntry.DecidedByUserId = actorUserId;
        if (!string.IsNullOrWhiteSpace(comment))
            targetEntry.Comment = comment.Trim();

        // Advance to next step only when no other entries in the current step remain Pending.
        var anyStillPending = request.Entries.Any(e => e.Status == ApprovalStatus.Pending);
        if (!anyStillPending)
        {
            var nextOpenEntries = request.Entries.Where(e => e.Status == ApprovalStatus.Open).ToList();
            if (nextOpenEntries.Count > 0)
            {
                var nextStep = nextOpenEntries.Min(e => e.Step);
                request.CurrentStep = nextStep;
                foreach (var entry in nextOpenEntries.Where(e => e.Step == nextStep))
                {
                    entry.EffectiveApproverUserId = ResolveDelegateChain(entry.ApproverUserId, activeDelegates);
                    entry.Status = ApprovalStatus.Pending;
                    if (rulesById.TryGetValue(entry.RuleId, out var rule) && rule.DueHours > 0)
                        entry.DueAtUtc = now.AddHours(rule.DueHours);
                }
            }
            else
            {
                request.Status = ApprovalStatus.Approved;
                request.CompletedAtUtc = now;
            }
        }

        return store.UpdateRequest(request);
    }

    /// Rejects the current pending step and terminates the approval request as Rejected.
    public ApprovalRequest Reject(int actorUserId, int bookId, int requestId, string? comment = null)
    {
        ValidateBookId(bookId);
        var request = RequireRequestInBook(bookId, requestId);
        if (request.Status != ApprovalStatus.Pending)
            throw new ConflictDomainException(L.T("Approval request #{0} has status {1} and cannot be rejected", requestId, request.Status));

        var now = DateTime.UtcNow;
        var rulesById = store.ListRules(bookId).ToDictionary(r => r.Id);
        var activeDelegates = store.ListDelegates(bookId)
            .Where(d => d.IsEffectiveOn(now))
            .OrderByDescending(d => d.Id)
            .ToList();

        var targetEntry = FindAuthorizedPendingEntry(request, actorUserId, bookId, rulesById, activeDelegates)
            ?? throw new ForbiddenDomainException(L.T("User #{0} is not allowed to reject step {2} of request #{1}", actorUserId, requestId, request.CurrentStep));

        var trimmedComment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        targetEntry.EffectiveApproverUserId = ResolveDelegateChain(targetEntry.ApproverUserId, activeDelegates);
        targetEntry.Status = ApprovalStatus.Rejected;
        targetEntry.DecidedAtUtc = now;
        targetEntry.DecidedByUserId = actorUserId;
        if (trimmedComment != null)
            targetEntry.Comment = trimmedComment;

        foreach (var entry in request.Entries)
        {
            if (ReferenceEquals(entry, targetEntry))
                continue;
            if (entry.Status is ApprovalStatus.Pending or ApprovalStatus.Open)
                entry.Status = ApprovalStatus.Cancelled;
        }

        request.Status = ApprovalStatus.Rejected;
        request.CompletedAtUtc = now;
        if (trimmedComment != null)
            request.Comment = trimmedComment;

        return store.UpdateRequest(request);
    }

    /// Cancels a pending approval request (allowed for the requester or an approval administrator).
    public ApprovalRequest Cancel(int actorUserId, int bookId, int requestId, string? comment = null)
    {
        ValidateBookId(bookId);
        var request = RequireRequestInBook(bookId, requestId);
        if (request.Status != ApprovalStatus.Pending)
            throw new ConflictDomainException(L.T("Approval request #{0} has status {1} and cannot be cancelled", requestId, request.Status));

        if (request.RequesterUserId != actorUserId && !IsApprovalAdmin(actorUserId, bookId))
            throw new ForbiddenDomainException(L.T("User #{0} is not allowed to cancel request #{1} (only the requester or an approval administrator can)", actorUserId, requestId));

        var now = DateTime.UtcNow;
        var trimmedComment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();

        foreach (var entry in request.Entries)
        {
            if (entry.Status is ApprovalStatus.Pending or ApprovalStatus.Open)
            {
                entry.Status = ApprovalStatus.Cancelled;
                entry.DecidedAtUtc = now;
                entry.DecidedByUserId = actorUserId;
                if (trimmedComment != null)
                    entry.Comment = trimmedComment;
            }
        }

        request.Status = ApprovalStatus.Cancelled;
        request.CompletedAtUtc = now;
        if (trimmedComment != null)
            request.Comment = trimmedComment;

        return store.UpdateRequest(request);
    }

    // ---------- Queries ----------

    /// Lists pending approval requests in a book currently actionable by userId (accounting for active out-of-office delegates and rule substitutes).
    public IReadOnlyList<ApprovalRequest> ListPendingForUser(int userId, int bookId, DateTime? asOfUtc = null)
    {
        ValidateBookId(bookId);
        var now = asOfUtc ?? DateTime.UtcNow;
        var pending = store.ListRequests(bookId, ApprovalStatus.Pending);
        if (pending.Count == 0)
            return [];

        var rulesById = store.ListRules(bookId).ToDictionary(r => r.Id);
        var activeDelegates = store.ListDelegates(bookId)
            .Where(d => d.IsEffectiveOn(now))
            .OrderByDescending(d => d.Id)
            .ToList();

        var result = new List<ApprovalRequest>();
        foreach (var req in pending)
        {
            var matched = false;
            foreach (var entry in req.Entries.Where(e => e.Status == ApprovalStatus.Pending))
            {
                var liveEffective = ResolveDelegateChain(entry.ApproverUserId, activeDelegates);
                entry.EffectiveApproverUserId = liveEffective;

                var isEffective = liveEffective == userId;
                var isOverdueSubstitute = entry.DueAtUtc.HasValue
                    && entry.DueAtUtc.Value < now
                    && rulesById.TryGetValue(entry.RuleId, out var rule)
                    && rule.SubstituteUserId == userId;

                if (isEffective || isOverdueSubstitute)
                    matched = true;
            }

            if (matched)
                result.Add(req);
        }

        return result;
    }

    /// Lists all pending approval entries in a book whose DueAtUtc is strictly before asOfUtc.
    public IReadOnlyList<OverdueApprovalView> ListOverdue(int bookId, DateTime? asOfUtc = null)
    {
        ValidateBookId(bookId);
        var asOf = asOfUtc ?? DateTime.UtcNow;
        var pending = store.ListRequests(bookId, ApprovalStatus.Pending);
        if (pending.Count == 0)
            return [];

        var activeDelegates = store.ListDelegates(bookId)
            .Where(d => d.IsEffectiveOn(asOf))
            .OrderByDescending(d => d.Id)
            .ToList();

        var overdue = new List<OverdueApprovalView>();
        foreach (var req in pending)
        {
            foreach (var entry in req.Entries.Where(e => e.Status == ApprovalStatus.Pending && e.DueAtUtc.HasValue && e.DueAtUtc.Value < asOf))
            {
                var liveEffective = ResolveDelegateChain(entry.ApproverUserId, activeDelegates);
                entry.EffectiveApproverUserId = liveEffective;
                var due = entry.DueAtUtc!.Value;
                overdue.Add(new OverdueApprovalView(
                    req.Id,
                    req.BookId,
                    req.DocType,
                    req.DocNo,
                    req.Amount,
                    req.Currency,
                    req.RequesterUserId,
                    entry.Step,
                    entry.ApproverUserId,
                    liveEffective,
                    due,
                    Math.Round((asOf - due).TotalHours, 2),
                    req));
            }
        }

        return overdue.OrderBy(o => o.DueAtUtc).ToList();
    }

    /// Lists approval requests for a book, optionally filtered by lifecycle status.
    public IReadOnlyList<ApprovalRequest> ListRequests(int bookId, ApprovalStatus? status = null)
    {
        ValidateBookId(bookId);
        return store.ListRequests(bookId, status);
    }

    // ---------- Internal Helpers ----------

    ApprovalRequest RequireRequestInBook(int bookId, int requestId)
    {
        var req = store.FindRequestById(requestId);
        if (req == null || req.BookId != bookId)
            throw new NotFoundDomainException(L.T("Approval request does not exist: #{0}", requestId));
        return req;
    }

    ApprovalEntry? FindAuthorizedPendingEntry(
        ApprovalRequest request,
        int actorUserId,
        int bookId,
        Dictionary<int, ApprovalRule> rulesById,
        List<ApprovalDelegate> activeDelegates)
    {
        var pendingEntries = request.Entries.Where(e => e.Status == ApprovalStatus.Pending).ToList();
        if (pendingEntries.Count == 0)
            return null;

        // 1. Direct match: live delegated effective approver or stored effective approver
        foreach (var entry in pendingEntries)
        {
            var liveEffective = ResolveDelegateChain(entry.ApproverUserId, activeDelegates);
            if (liveEffective == actorUserId || entry.EffectiveApproverUserId == actorUserId)
                return entry;
        }

        // 2. Original approver (e.g. returned early) or rule-configured fallback substitute
        foreach (var entry in pendingEntries)
        {
            if (entry.ApproverUserId == actorUserId)
                return entry;
            if (rulesById.TryGetValue(entry.RuleId, out var rule) && rule.SubstituteUserId == actorUserId)
                return entry;
        }

        // 3. Approval administrator override
        if (IsApprovalAdmin(actorUserId, bookId))
            return pendingEntries[0];

        return null;
    }

    bool IsApprovalAdmin(int userId, int bookId) =>
        access != null && access.HasPermission(userId, bookId, Permissions.SettingsManage);

    static int ResolveDelegateChain(int startUserId, List<ApprovalDelegate> activeDelegates)
    {
        var current = startUserId;
        var visited = new HashSet<int> { current };

        while (true)
        {
            var del = activeDelegates.FirstOrDefault(d => d.UserId == current);
            if (del == null || !visited.Add(del.SubstituteUserId))
                break;
            current = del.SubstituteUserId;
        }

        return current;
    }

    static void ValidateBookId(int bookId)
    {
        if (bookId <= 0)
            throw new ArgumentException(L.T("Invalid book ID"));
    }

    static string? NormalizeOptionalCurrency(string? currency) =>
        string.IsNullOrWhiteSpace(currency) ? null : currency.Trim().ToUpperInvariant();

    static void ValidateRule(ApprovalRule rule)
    {
        if (string.IsNullOrWhiteSpace(rule.Name))
            throw new ArgumentException(L.T("The approval rule name cannot be empty"));
        if (rule.MinAmount < 0)
            throw new ArgumentException(L.T("The minimum approval amount cannot be negative"));
        if (rule.MaxAmount.HasValue && rule.MaxAmount.Value < rule.MinAmount)
            throw new ArgumentException(L.T("The maximum approval amount ({0}) cannot be less than the minimum approval amount ({1})", rule.MaxAmount.Value, rule.MinAmount));
        if (rule.ApproverUserId <= 0)
            throw new ArgumentException(L.T("Invalid approver ApproverUserId"));
        if (rule.SubstituteUserId.HasValue)
        {
            if (rule.SubstituteUserId.Value <= 0)
                throw new ArgumentException(L.T("Invalid substitute approver SubstituteUserId"));
            if (rule.SubstituteUserId.Value == rule.ApproverUserId)
                throw new ArgumentException(L.T("The substitute approver cannot be the same as the primary approver"));
        }
        if (rule.DueHours < 0)
            throw new ArgumentException(L.T("The approval timeout in hours (DueHours) cannot be negative"));
        if (rule.Sequence < 1)
            throw new ArgumentException(L.T("The approval sequence (Sequence) must be greater than or equal to 1"));
    }
}
