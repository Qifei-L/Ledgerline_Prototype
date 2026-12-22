using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Approval;

public sealed record SaveApprovalRuleRequest(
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

public sealed record SaveApprovalDelegateRequest(
    int UserId,
    int SubstituteUserId,
    DateOnly FromDate,
    DateOnly ToDate,
    bool Active = true);

public sealed record SubmitApprovalRequest(
    ApprovalDocType DocType,
    string DocNo,
    decimal Amount,
    string Currency,
    Guid? DocumentSystemId = null,
    string? Comment = null);

public sealed record DecideApprovalRequest(string? Comment = null);

public sealed class ApprovalService(IBookContextFactory factory)
{
    public Task<List<ApprovalRule>> ListRulesAsync(CallerContext caller, ApprovalDocType? docType = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.ApprovalRules.AsQueryable();
            if (docType.HasValue) q = q.Where(r => r.DocType == docType.Value);
            return q.OrderBy(r => r.DocType).ThenBy(r => r.Sequence).ThenBy(r => r.Id).ToListAsync(ct);
        }, ct);

    public Task<ApprovalRule> CreateRuleAsync(CallerContext caller, SaveApprovalRuleRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
            throw new ValidationDomainException("Approval rule name is required.");
        if (req.MinAmount < 0m || (req.MaxAmount.HasValue && req.MaxAmount.Value < req.MinAmount))
            throw new ValidationDomainException("Invalid approval amount bracket.");
        if (req.DueHours <= 0)
            throw new ValidationDomainException("DueHours must be > 0.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var rule = new ApprovalRule
            {
                Name = req.Name.Trim(),
                DocType = req.DocType,
                MinAmount = Math.Round(req.MinAmount, 2, MidpointRounding.ToEven),
                MaxAmount = req.MaxAmount.HasValue ? Math.Round(req.MaxAmount.Value, 2, MidpointRounding.ToEven) : null,
                Currency = string.IsNullOrWhiteSpace(req.Currency) ? null : CodeNormalizer.NormalizeCurrency(req.Currency, "currency"),
                ApproverUserId = req.ApproverUserId,
                SubstituteUserId = req.SubstituteUserId,
                DueHours = req.DueHours,
                Sequence = req.Sequence,
                Active = req.Active
            };
            db.ApprovalRules.Add(rule);
            await db.SaveChangesAsync(ct);
            return rule;
        }, ct);
    }

    public Task DeleteRuleAsync(CallerContext caller, int ruleId, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var rule = await db.ApprovalRules.FirstOrDefaultAsync(r => r.Id == ruleId, ct)
                ?? throw new NotFoundDomainException($"Approval rule #{ruleId} not found.");
            db.ApprovalRules.Remove(rule);
            return true;
        }, ct);
    }

    public Task<List<ApprovalDelegate>> ListDelegatesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.ApprovalDelegates.OrderByDescending(d => d.FromDate).ToListAsync(ct), ct);

    public Task<ApprovalDelegate> CreateDelegateAsync(CallerContext caller, SaveApprovalDelegateRequest req, CancellationToken ct = default)
    {
        if (req.UserId == req.SubstituteUserId)
            throw new ValidationDomainException("Substitute approver cannot be the same user.");
        if (req.ToDate < req.FromDate)
            throw new ValidationDomainException("ToDate must be >= FromDate.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var del = new ApprovalDelegate
            {
                UserId = req.UserId,
                SubstituteUserId = req.SubstituteUserId,
                FromDate = req.FromDate,
                ToDate = req.ToDate,
                Active = req.Active
            };
            db.ApprovalDelegates.Add(del);
            await db.SaveChangesAsync(ct);
            return del;
        }, ct);
    }

    public Task DeleteDelegateAsync(CallerContext caller, int delegateId, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var del = await db.ApprovalDelegates.FirstOrDefaultAsync(d => d.Id == delegateId, ct)
                ?? throw new NotFoundDomainException($"Approval delegate #{delegateId} not found.");
            db.ApprovalDelegates.Remove(del);
            return true;
        }, ct);
    }

    public Task<List<ApprovalRequest>> ListRequestsAsync(CallerContext caller, ApprovalStatus? status = null, bool pendingForMe = false, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.ApprovalRequests.Include(r => r.Entries.OrderBy(e => e.Step)).AsQueryable();
            if (status.HasValue) q = q.Where(r => r.Status == status.Value);
            if (pendingForMe)
                q = q.Where(r => r.Status == ApprovalStatus.Pending && r.Entries.Any(e => e.Status == ApprovalStatus.Pending && e.EffectiveApproverUserId == caller.UserId));
            return q.OrderByDescending(r => r.Id).ToListAsync(ct);
        }, ct);

    public Task<ApprovalRequest> SubmitAsync(CallerContext caller, SubmitApprovalRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.DocNo))
            throw new ValidationDomainException("Document number is required.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var docNo = req.DocNo.Trim();
            var alreadyPending = await db.ApprovalRequests.AnyAsync(
                r => r.DocType == req.DocType && r.DocNo == docNo && r.Status == ApprovalStatus.Pending, ct);
            if (alreadyPending)
                throw new ConflictDomainException($"Document {req.DocType} '{docNo}' already has a pending approval request.");

            var absAmount = Math.Round(Math.Abs(req.Amount), 2, MidpointRounding.ToEven);
            var ccy = string.IsNullOrWhiteSpace(req.Currency) ? caller.BaseCurrency : CodeNormalizer.NormalizeCurrency(req.Currency, "currency");
            var allRules = await db.ApprovalRules.AsNoTracking()
                .Where(r => r.Active && r.DocType == req.DocType)
                .OrderBy(r => r.Sequence).ThenBy(r => r.Id)
                .ToListAsync(ct);

            var matched = allRules.Where(r => r.Matches(req.DocType, absAmount, ccy)).ToList();
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var delegates = await db.ApprovalDelegates.AsNoTracking().Where(d => d.Active).ToListAsync(ct);

            var request = new ApprovalRequest
            {
                DocType = req.DocType,
                DocumentSystemId = req.DocumentSystemId,
                DocNo = docNo,
                Amount = absAmount,
                Currency = ccy,
                RequesterUserId = caller.UserId,
                Status = matched.Count == 0 ? ApprovalStatus.Approved : ApprovalStatus.Pending,
                CurrentStep = matched.Count == 0 ? 0 : 1,
                CompletedAtUtc = matched.Count == 0 ? DateTime.UtcNow : null,
                Comment = req.Comment?.Trim()
            };

            var step = 1;
            var now = DateTime.UtcNow;
            foreach (var rule in matched)
            {
                var activeDel = delegates.FirstOrDefault(d => d.UserId == rule.ApproverUserId && d.IsEffectiveOn(today));
                var effectiveApprover = activeDel?.SubstituteUserId ?? rule.ApproverUserId;
                request.Entries.Add(new ApprovalEntry
                {
                    Step = step,
                    RuleId = rule.Id,
                    ApproverUserId = rule.ApproverUserId,
                    EffectiveApproverUserId = effectiveApprover,
                    Status = step == 1 ? ApprovalStatus.Pending : ApprovalStatus.Open,
                    DueAtUtc = step == 1 ? now.AddHours(rule.DueHours) : null
                });
                step++;
            }

            db.ApprovalRequests.Add(request);
            await db.SaveChangesAsync(ct);
            return request;
        }, ct);
    }

    public Task<ApprovalRequest> ApproveAsync(CallerContext caller, int requestId, DecideApprovalRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var ar = await db.ApprovalRequests.Include(r => r.Entries.OrderBy(e => e.Step))
                .FirstOrDefaultAsync(r => r.Id == requestId, ct)
                ?? throw new NotFoundDomainException($"Approval request #{requestId} not found.");
            if (ar.Status != ApprovalStatus.Pending)
                throw new ConflictDomainException($"Approval request #{requestId} is '{ar.Status}', not Pending.");

            var current = ar.Entries.FirstOrDefault(e => e.Step == ar.CurrentStep && e.Status == ApprovalStatus.Pending)
                ?? throw new ConflictDomainException("No active pending approval step found.");

            if (!caller.IsOrgAdmin && current.EffectiveApproverUserId != caller.UserId && current.ApproverUserId != caller.UserId)
                throw new PermissionDeniedDomainException("You are not authorized to approve this step.");

            var now = DateTime.UtcNow;
            current.Status = ApprovalStatus.Approved;
            current.DecidedAtUtc = now;
            current.DecidedByUserId = caller.UserId;
            current.Comment = req.Comment?.Trim();

            var next = ar.Entries.FirstOrDefault(e => e.Step > current.Step && e.Status == ApprovalStatus.Open);
            if (next != null)
            {
                var nextRule = await db.ApprovalRules.AsNoTracking().FirstOrDefaultAsync(r => r.Id == next.RuleId, ct);
                next.Status = ApprovalStatus.Pending;
                next.DueAtUtc = now.AddHours(nextRule?.DueHours ?? 48);
                ar.CurrentStep = next.Step;
            }
            else
            {
                ar.Status = ApprovalStatus.Approved;
                ar.CompletedAtUtc = now;
            }

            ar.Version += 1;
            return ar;
        }, ct);
    }

    public Task<ApprovalRequest> RejectAsync(CallerContext caller, int requestId, DecideApprovalRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var ar = await db.ApprovalRequests.Include(r => r.Entries.OrderBy(e => e.Step))
                .FirstOrDefaultAsync(r => r.Id == requestId, ct)
                ?? throw new NotFoundDomainException($"Approval request #{requestId} not found.");
            if (ar.Status != ApprovalStatus.Pending)
                throw new ConflictDomainException($"Approval request #{requestId} is '{ar.Status}', not Pending.");

            var current = ar.Entries.FirstOrDefault(e => e.Step == ar.CurrentStep && e.Status == ApprovalStatus.Pending)
                ?? throw new ConflictDomainException("No active pending approval step found.");

            if (!caller.IsOrgAdmin && current.EffectiveApproverUserId != caller.UserId && current.ApproverUserId != caller.UserId)
                throw new PermissionDeniedDomainException("You are not authorized to reject this step.");

            var now = DateTime.UtcNow;
            current.Status = ApprovalStatus.Rejected;
            current.DecidedAtUtc = now;
            current.DecidedByUserId = caller.UserId;
            current.Comment = req.Comment?.Trim();

            foreach (var open in ar.Entries.Where(e => e.Status == ApprovalStatus.Open))
                open.Status = ApprovalStatus.Cancelled;

            ar.Status = ApprovalStatus.Rejected;
            ar.CompletedAtUtc = now;
            ar.Version += 1;
            return ar;
        }, ct);
    }

    public Task<ApprovalRequest> CancelAsync(CallerContext caller, int requestId, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var ar = await db.ApprovalRequests.Include(r => r.Entries)
                .FirstOrDefaultAsync(r => r.Id == requestId, ct)
                ?? throw new NotFoundDomainException($"Approval request #{requestId} not found.");
            if (ar.Status != ApprovalStatus.Pending)
                throw new ConflictDomainException($"Only Pending approval requests can be cancelled.");
            if (!caller.IsOrgAdmin && ar.RequesterUserId != caller.UserId)
                throw new PermissionDeniedDomainException("Only the requester or an admin can cancel an approval request.");

            foreach (var e in ar.Entries.Where(x => x.Status is ApprovalStatus.Open or ApprovalStatus.Pending))
                e.Status = ApprovalStatus.Cancelled;

            ar.Status = ApprovalStatus.Cancelled;
            ar.CompletedAtUtc = DateTime.UtcNow;
            ar.Version += 1;
            return ar;
        }, ct);
    }

    private static void EnsureWritable(CallerContext caller)
    {
        if (caller.ReadOnly)
            throw new PermissionDeniedDomainException("Read-only users cannot modify approval workflows.");
    }
}
