using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Bank;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Purchases;
using Ledgerline.Modules.Sales;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.PaymentRecon;

public sealed record UpsertMatchRuleRequest(
    string Name,
    string KeywordContains,
    int TargetGlAccountId,
    MatchDirection Direction = MatchDirection.Both,
    int Priority = 100,
    bool Active = true);

public sealed class PaymentReconService(
    IBookContextFactory factory,
    SalesService sales,
    PurchasesService purchases,
    BankService bank)
{
    public Task<List<PaymentMatchRule>> ListRulesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.PaymentMatchRules.AsNoTracking().OrderBy(x => x.Priority).ThenBy(x => x.Id).ToListAsync(ct), ct);

    public Task<PaymentMatchRule> CreateRuleAsync(CallerContext caller, UpsertMatchRuleRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.KeywordContains))
            throw new ValidationDomainException("KeywordContains is required.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var rule = new PaymentMatchRule
            {
                Name = req.Name.Trim(),
                KeywordContains = req.KeywordContains.Trim(),
                TargetGlAccountId = req.TargetGlAccountId,
                Direction = req.Direction,
                Priority = req.Priority,
                Active = req.Active
            };
            db.PaymentMatchRules.Add(rule);
            await db.SaveChangesAsync(ct);
            return rule;
        }, ct);
    }

    public Task DeleteRuleAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.PaymentMatchRules.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Payment match rule #{id} not found.");
            db.PaymentMatchRules.Remove(row);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }

    public Task<List<PaymentMatchProposal>> ListProposalsAsync(CallerContext caller, int reconciliationId, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.PaymentMatchProposals.AsNoTracking()
                .Where(x => x.ReconciliationId == reconciliationId)
                .OrderBy(x => x.Id)
                .ToListAsync(ct), ct);

    /// <summary>
    /// Scans unmatched BankReconciliationLines and proposes matches against open AR invoices,
    /// open AP invoices, or deterministic PaymentMatchRules.
    /// </summary>
    public Task<List<PaymentMatchProposal>> GenerateProposalsAsync(CallerContext caller, int reconciliationId, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var recon = await db.BankReconciliations
                .Include(x => x.Lines.OrderBy(l => l.LineNo))
                .FirstOrDefaultAsync(x => x.Id == reconciliationId, ct)
                ?? throw new NotFoundDomainException($"Bank reconciliation #{reconciliationId} not found.");
            if (recon.Status == ReconciliationStatus.Posted)
                throw new ConflictDomainException("Cannot generate proposals for a posted reconciliation.");

            // Clear old pending proposals for this reconciliation before regenerating.
            var oldPending = await db.PaymentMatchProposals
                .Where(x => x.ReconciliationId == reconciliationId && x.Status == ProposalStatus.Pending)
                .ToListAsync(ct);
            db.PaymentMatchProposals.RemoveRange(oldPending);

            var openAr = await db.CustLedgerEntries.AsNoTracking()
                .Where(x => x.Open && !x.Reversed && x.RemainingAmount > 0m)
                .OrderBy(x => x.DueDate).ThenBy(x => x.EntryNo)
                .ToListAsync(ct);

            var openAp = await db.VendLedgerEntries.AsNoTracking()
                .Where(x => x.Open && !x.Reversed && x.RemainingAmount < 0m)
                .OrderBy(x => x.DueDate).ThenBy(x => x.EntryNo)
                .ToListAsync(ct);

            var rules = await db.PaymentMatchRules.AsNoTracking()
                .Where(x => x.Active)
                .OrderBy(x => x.Priority).ThenBy(x => x.Id)
                .ToListAsync(ct);

            var usedAr = new HashSet<int>();
            var usedAp = new HashSet<int>();
            var created = new List<PaymentMatchProposal>();

            foreach (var line in recon.Lines.Where(l => !l.IsMatched && l.StatementAmount != 0m))
            {
                var haystack = $"{line.Reference} {line.Description} {line.Counterparty}".ToUpperInvariant();
                PaymentMatchProposal? prop = null;

                if (line.StatementAmount > 0m)
                {
                    var amt = line.StatementAmount;
                    var exact = openAr.FirstOrDefault(e => !usedAr.Contains(e.Id) && e.RemainingAmount == amt && haystack.Contains(e.DocumentNo.ToUpperInvariant()));
                    if (exact != null)
                    {
                        usedAr.Add(exact.Id);
                        prop = new PaymentMatchProposal
                        {
                            ReconciliationId = recon.Id, ReconciliationLineId = line.Id,
                            TargetKind = MatchTargetKind.CustomerInvoice, Confidence = MatchConfidence.Exact,
                            CustLedgerEntryId = exact.Id, ProposedAmount = amt,
                            Reason = $"Exact doc '{exact.DocumentNo}' & amount match", CreatedBy = caller.Email
                        };
                    }
                    else
                    {
                        var byAmt = openAr.FirstOrDefault(e => !usedAr.Contains(e.Id) && e.RemainingAmount == amt);
                        if (byAmt != null)
                        {
                            usedAr.Add(byAmt.Id);
                            prop = new PaymentMatchProposal
                            {
                                ReconciliationId = recon.Id, ReconciliationLineId = line.Id,
                                TargetKind = MatchTargetKind.CustomerInvoice, Confidence = MatchConfidence.High,
                                CustLedgerEntryId = byAmt.Id, ProposedAmount = amt,
                                Reason = $"Open AR '{byAmt.DocumentNo}' exact amount match", CreatedBy = caller.Email
                            };
                        }
                    }
                }
                else
                {
                    var amt = -line.StatementAmount;
                    var exact = openAp.FirstOrDefault(e => !usedAp.Contains(e.Id) && -e.RemainingAmount == amt && haystack.Contains(e.DocumentNo.ToUpperInvariant()));
                    if (exact != null)
                    {
                        usedAp.Add(exact.Id);
                        prop = new PaymentMatchProposal
                        {
                            ReconciliationId = recon.Id, ReconciliationLineId = line.Id,
                            TargetKind = MatchTargetKind.VendorInvoice, Confidence = MatchConfidence.Exact,
                            VendLedgerEntryId = exact.Id, ProposedAmount = amt,
                            Reason = $"Exact doc '{exact.DocumentNo}' & amount match", CreatedBy = caller.Email
                        };
                    }
                    else
                    {
                        var byAmt = openAp.FirstOrDefault(e => !usedAp.Contains(e.Id) && -e.RemainingAmount == amt);
                        if (byAmt != null)
                        {
                            usedAp.Add(byAmt.Id);
                            prop = new PaymentMatchProposal
                            {
                                ReconciliationId = recon.Id, ReconciliationLineId = line.Id,
                                TargetKind = MatchTargetKind.VendorInvoice, Confidence = MatchConfidence.High,
                                VendLedgerEntryId = byAmt.Id, ProposedAmount = amt,
                                Reason = $"Open AP '{byAmt.DocumentNo}' exact amount match", CreatedBy = caller.Email
                            };
                        }
                    }
                }

                if (prop == null)
                {
                    var dir = line.StatementAmount > 0m ? MatchDirection.Credit : MatchDirection.Debit;
                    var rule = rules.FirstOrDefault(r =>
                        (r.Direction == MatchDirection.Both || r.Direction == dir) &&
                        haystack.Contains(r.KeywordContains.ToUpperInvariant()));
                    if (rule != null)
                    {
                        prop = new PaymentMatchProposal
                        {
                            ReconciliationId = recon.Id, ReconciliationLineId = line.Id,
                            TargetKind = MatchTargetKind.DirectGlAccount, Confidence = MatchConfidence.Rule,
                            DirectGlAccountId = rule.TargetGlAccountId, RuleId = rule.Id,
                            ProposedAmount = Math.Abs(line.StatementAmount),
                            Reason = $"Matched rule '{rule.Name}' ('{rule.KeywordContains}')", CreatedBy = caller.Email
                        };
                    }
                }

                if (prop != null)
                {
                    db.PaymentMatchProposals.Add(prop);
                    created.Add(prop);
                }
            }

            await db.SaveChangesAsync(ct);
            return created;
        }, ct);
    }

    /// <summary>
    /// Applies a pending proposal by posting the underlying AR receipt, AP payment, or direct bank-to-GL entry
    /// and marking the reconciliation line matched.
    /// </summary>
    public async Task<PaymentMatchProposal> ApplyProposalAsync(CallerContext caller, int proposalId, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);

        var (prop, recon, line) = await factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var p = await db.PaymentMatchProposals.AsNoTracking().FirstOrDefaultAsync(x => x.Id == proposalId, ct)
                ?? throw new NotFoundDomainException($"Match proposal #{proposalId} not found.");
            var r = await db.BankReconciliations.AsNoTracking().FirstAsync(x => x.Id == p.ReconciliationId, ct);
            var l = await db.BankReconciliationLines.AsNoTracking().FirstAsync(x => x.Id == p.ReconciliationLineId, ct);
            return (p, r, l);
        }, ct);

        if (prop.Status != ProposalStatus.Pending)
            throw new ConflictDomainException($"Match proposal #{proposalId} is already {prop.Status}.");

        int postedTxNo;
        int matchedBankEntryId;

        if (prop.TargetKind == MatchTargetKind.CustomerInvoice && prop.CustLedgerEntryId.HasValue)
        {
            var ar = await factory.ReadBookAsync(caller.BookSchema, db =>
                db.CustLedgerEntries.AsNoTracking().FirstAsync(x => x.Id == prop.CustLedgerEntryId.Value, ct), ct);
            var rcpt = await sales.PostReceiptAsync(caller, new PostCustomerReceiptRequest(
                ar.CustomerId, recon.BankAccountId, line.TransactionDate, prop.ProposedAmount,
                Description: string.IsNullOrWhiteSpace(line.Description) ? $"Auto-matched {ar.DocumentNo}" : line.Description,
                ApplyToInvoiceEntryId: ar.Id), ct);
            postedTxNo = rcpt.TransactionNo;
            matchedBankEntryId = await factory.ReadBookAsync(caller.BookSchema, db =>
                db.BankLedgerEntries.AsNoTracking().Where(x => x.TransactionNo == postedTxNo).Select(x => x.Id).FirstAsync(ct), ct);
        }
        else if (prop.TargetKind == MatchTargetKind.VendorInvoice && prop.VendLedgerEntryId.HasValue)
        {
            var ap = await factory.ReadBookAsync(caller.BookSchema, db =>
                db.VendLedgerEntries.AsNoTracking().FirstAsync(x => x.Id == prop.VendLedgerEntryId.Value, ct), ct);
            var pmt = await purchases.PostPaymentAsync(caller, new PostVendorPaymentRequest(
                ap.VendorId, recon.BankAccountId, line.TransactionDate, prop.ProposedAmount,
                Description: string.IsNullOrWhiteSpace(line.Description) ? $"Auto-matched {ap.DocumentNo}" : line.Description,
                ApplyToInvoiceEntryId: ap.Id), ct);
            postedTxNo = pmt.TransactionNo;
            matchedBankEntryId = await factory.ReadBookAsync(caller.BookSchema, db =>
                db.BankLedgerEntries.AsNoTracking().Where(x => x.TransactionNo == postedTxNo).Select(x => x.Id).FirstAsync(ct), ct);
        }
        else if (prop.TargetKind == MatchTargetKind.DirectGlAccount && prop.DirectGlAccountId.HasValue)
        {
            var entry = await bank.PostTransactionAsync(caller, new PostBankTransactionRequest(
                recon.BankAccountId, line.TransactionDate,
                line.StatementAmount > 0m ? BankDocumentType.Receipt : BankDocumentType.Charge,
                prop.DirectGlAccountId.Value, line.StatementAmount,
                Description: line.Description, ExternalDocumentNo: line.Reference), ct);
            postedTxNo = entry.TransactionNo;
            matchedBankEntryId = entry.Id;
        }
        else
        {
            throw new ValidationDomainException("Match proposal has no valid target.");
        }

        await bank.MatchLineAsync(caller, recon.Id, new MatchReconciliationLineRequest(line.Id, matchedBankEntryId), ct);

        return await factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var tracked = await db.PaymentMatchProposals.FirstAsync(x => x.Id == proposalId, ct);
            tracked.Status = ProposalStatus.Applied;
            tracked.PostedTransactionNo = postedTxNo;
            await db.SaveChangesAsync(ct);
            return tracked;
        }, ct);
    }

    public Task<PaymentMatchProposal> DismissProposalAsync(CallerContext caller, int proposalId, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var tracked = await db.PaymentMatchProposals.FirstOrDefaultAsync(x => x.Id == proposalId, ct)
                ?? throw new NotFoundDomainException($"Match proposal #{proposalId} not found.");
            if (tracked.Status != ProposalStatus.Pending)
                throw new ConflictDomainException($"Match proposal #{proposalId} is already {tracked.Status}.");
            tracked.Status = ProposalStatus.Dismissed;
            await db.SaveChangesAsync(ct);
            return tracked;
        }, ct);
    }

    public async Task<List<PaymentMatchProposal>> BatchApplyProposalsAsync(CallerContext caller, int reconId, MatchConfidence minConfidence = MatchConfidence.High, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        var pendingIds = await factory.ReadBookAsync(caller.BookSchema, db =>
            db.PaymentMatchProposals.AsNoTracking()
                .Where(x => x.ReconciliationId == reconId && x.Status == ProposalStatus.Pending && x.Confidence >= minConfidence)
                .OrderBy(x => x.Id)
                .Select(x => x.Id)
                .ToListAsync(ct), ct);

        var applied = new List<PaymentMatchProposal>(pendingIds.Count);
        foreach (var pid in pendingIds)
            applied.Add(await ApplyProposalAsync(caller, pid, ct));
        return applied;
    }
}
