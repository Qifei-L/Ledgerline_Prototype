using Ledgerline.Modules.Foundation;
using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Gl;
using Ledgerline.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Gl;

public sealed record PostedBatchResult(
    int TransactionNo,
    int RegisterNo,
    int FromEntryNo,
    int ToEntryNo,
    IReadOnlyList<GlEntry> Entries,
    decimal TotalDebit,
    decimal TotalCredit);

public sealed class GlPostingEngine
{
    public static async Task<int> NextSequenceAsync(BookDbContext db, string name, int count = 1, CancellationToken ct = default)
    {
        var seq = await db.GlSequences
            .FromSqlRaw($"SELECT * FROM \"{db.SchemaName}\".gl_sequence WHERE \"Name\" = {{0}} FOR UPDATE", name)
            .FirstOrDefaultAsync(ct);
        if (seq == null)
        {
            seq = new GlSequence { Name = name, LastValue = count };
            db.GlSequences.Add(seq);
            await db.SaveChangesAsync(ct);
            return 1;
        }
        var first = seq.LastValue + 1;
        seq.LastValue += count;
        await db.SaveChangesAsync(ct);
        return first;
    }

    public static async Task ValidatePostingDateAsync(BookDbContext db, GlSetup setup, DateOnly postingDate, bool isClosingEntry, CancellationToken ct = default)
    {
        if (setup.LockDate.HasValue && postingDate <= setup.LockDate.Value)
            throw new ValidationDomainException($"Posting date {postingDate:yyyy-MM-dd} is on or before lock date {setup.LockDate.Value:yyyy-MM-dd}.");
        if (setup.AllowPostingFrom.HasValue && postingDate < setup.AllowPostingFrom.Value)
            throw new ValidationDomainException($"Posting date {postingDate:yyyy-MM-dd} is before allowed posting from {setup.AllowPostingFrom.Value:yyyy-MM-dd}.");
        if (setup.AllowPostingTo.HasValue && postingDate > setup.AllowPostingTo.Value)
            throw new ValidationDomainException($"Posting date {postingDate:yyyy-MM-dd} is after allowed posting to {setup.AllowPostingTo.Value:yyyy-MM-dd}.");

        if (!isClosingEntry)
        {
            var closed = await db.AccountingPeriods.AsNoTracking()
                .FirstOrDefaultAsync(p => p.StartingDate <= postingDate && p.EndDate >= postingDate && p.Closed, ct);
            if (closed != null)
                throw new ValidationDomainException($"Accounting period '{closed.Name}' covering {postingDate:yyyy-MM-dd} is closed.");
        }
    }

    public static async Task<PostedBatchResult> PostEntriesAsync(
        BookDbContext db,
        CallerContext actor,
        IReadOnlyList<PostingLineInput> rawLines,
        CancellationToken ct = default)
    {
        var setup = await db.GlSetups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct)
            ?? throw new NotFoundDomainException("General Ledger setup is not initialized.");

        var active = rawLines.Where(l => l.Amount != 0m || (l.AcyAmount.HasValue && l.AcyAmount.Value != 0m)).ToList();
        if (active.Count == 0)
            throw new ValidationDomainException("At least one non-zero posting line is required.");

        var lcyPrecision = new RoundingPrecision(setup.AmountRoundingPrecision);
        RoundingPrecision? acyPrecision = setup.AdditionalReportingCurrency != null
            ? new RoundingPrecision(setup.AcyRoundingPrecision ?? 0.01m)
            : null;

        var accountIds = active.Select(l => l.AccountId).Distinct().ToList();
        var accounts = await db.GlAccounts.AsNoTracking()
            .Where(a => accountIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, ct);

        var prepared = new List<(PostingLineInput Line, GlAccount Account, decimal Amount, decimal Debit, decimal Credit, decimal AcyAmount, decimal AcyDebit, decimal AcyCredit)>(active.Count);

        foreach (var line in active)
        {
            await ValidatePostingDateAsync(db, setup, line.PostingDate, line.IsClosingEntry, ct);

            if (!accounts.TryGetValue(line.AccountId, out var acct))
                throw new NotFoundDomainException($"G/L Account #{line.AccountId} was not found.");

            if (acct.AccountType != AccountType.Posting)
                throw new ValidationDomainException($"Account '{acct.Code}' is type {acct.AccountType}; only Posting accounts can be posted.");
            if (acct.Blocked)
                throw new ValidationDomainException($"Account '{acct.Code}' is blocked.");
            if (!acct.DirectPosting && !line.SystemCreated)
                throw new ValidationDomainException($"Account '{acct.Code}' does not allow direct manual posting.");

            if (acct.DebitCredit == DebitCreditRestriction.Debit && !line.Correction && line.Amount < 0m)
                throw new ValidationDomainException($"Account '{acct.Code}' only allows debit postings.");
            if (acct.DebitCredit == DebitCreditRestriction.Credit && !line.Correction && line.Amount > 0m)
                throw new ValidationDomainException($"Account '{acct.Code}' only allows credit postings.");

            if (acct.SourceCurrencyPosting == SourceCurrencyPosting.SameCurrency && !string.IsNullOrWhiteSpace(acct.SourceCurrencyCode))
            {
                var lineCcy = string.IsNullOrWhiteSpace(line.SourceCurrencyCode) ? setup.LcyCode : line.SourceCurrencyCode;
                if (!string.Equals(lineCcy, acct.SourceCurrencyCode, StringComparison.OrdinalIgnoreCase))
                    throw new ValidationDomainException($"Account '{acct.Code}' only accepts currency '{acct.SourceCurrencyCode}', got '{lineCcy}'.");
            }

            await DimensionService.ValidateAccountDimensionsAsync(db, acct, line.DimensionSetId, line.SystemCreated, ct);

            var amt = lcyPrecision.Round(line.Amount);
            var (debit, credit) = LedgerMath.SplitDebitCredit(amt, line.Correction);

            decimal acyAmt = 0m, acyDebit = 0m, acyCredit = 0m;
            if (setup.AdditionalReportingCurrency != null && acyPrecision.HasValue)
            {
                acyAmt = line.AcyAmount.HasValue
                    ? acyPrecision.Value.Round(line.AcyAmount.Value)
                    : await CurrencyService.ConvertLcyToAcyAsync(db, setup.AdditionalReportingCurrency, amt, line.PostingDate, acyPrecision.Value, ct);
                (acyDebit, acyCredit) = LedgerMath.SplitDebitCredit(acyAmt, line.Correction);
            }

            prepared.Add((line, acct, amt, debit, credit, acyAmt, acyDebit, acyCredit));
        }

        var netLcy = prepared.Sum(p => p.Amount);
        if (netLcy != 0m)
            throw new ValidationDomainException($"Posting is out of balance in {setup.LcyCode}: net difference is {netLcy:N2} (Debit {prepared.Sum(p => p.Debit):N2} vs Credit {prepared.Sum(p => p.Credit):N2}).");

        if (setup.AdditionalReportingCurrency != null)
        {
            var netAcy = prepared.Sum(p => p.AcyAmount);
            if (netAcy != 0m)
            {
                if (!setup.AcyRoundingAccountId.HasValue)
                    throw new ValidationDomainException($"Parallel currency ({setup.AdditionalReportingCurrency}) rounding difference of {netAcy:N2} requires an ACY Rounding Account in G/L Setup.");
                var roundAcct = await db.GlAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == setup.AcyRoundingAccountId.Value, ct)
                    ?? throw new NotFoundDomainException("Configured ACY Rounding Account was not found.");
                var diff = -netAcy;
                var (rd, rc) = LedgerMath.SplitDebitCredit(diff, false);
                var firstLine = prepared[0].Line;
                var roundInput = new PostingLineInput(
                    prepared.Count + 1,
                    roundAcct.Id,
                    firstLine.PostingDate,
                    firstLine.DocumentDate,
                    firstLine.DocumentNo,
                    0m,
                    $"Parallel currency ({setup.AdditionalReportingCurrency}) rounding",
                    false,
                    firstLine.DocumentType,
                    firstLine.ExternalDocumentNo,
                    null,
                    null,
                    diff,
                    null,
                    firstLine.SourceCode,
                    firstLine.ReasonCode,
                    true,
                    firstLine.IsClosingEntry);
                prepared.Add((roundInput, roundAcct, 0m, 0m, 0m, diff, rd, rc));
            }
        }

        var txNo = await NextSequenceAsync(db, "transaction_no", 1, ct);
        var regNo = await NextSequenceAsync(db, "register_no", 1, ct);
        var firstEntryNo = await NextSequenceAsync(db, "entry_no", prepared.Count, ct);

        var now = DateTime.UtcNow;
        var entries = new List<GlEntry>(prepared.Count);
        for (var i = 0; i < prepared.Count; i++)
        {
            var p = prepared[i];
            var entry = new GlEntry
            {
                EntryNo = firstEntryNo + i,
                TransactionNo = txNo,
                LineNo = p.Line.LineNo,
                AccountId = p.Account.Id,
                AccountCode = p.Account.Code,
                PostingDate = p.Line.PostingDate,
                DocumentDate = p.Line.DocumentDate,
                DocumentNo = p.Line.DocumentNo,
                DocumentType = p.Line.DocumentType,
                ExternalDocumentNo = p.Line.ExternalDocumentNo,
                Description = p.Line.Description,
                Amount = p.Amount,
                DebitAmount = p.Debit,
                CreditAmount = p.Credit,
                Correction = p.Line.Correction,
                SourceCurrencyCode = p.Line.SourceCurrencyCode,
                SourceAmount = p.Line.SourceAmount,
                AcyAmount = p.AcyAmount,
                AcyDebitAmount = p.AcyDebit,
                AcyCreditAmount = p.AcyCredit,
                DimensionSetId = p.Line.DimensionSetId,
                SourceCode = string.IsNullOrWhiteSpace(p.Line.SourceCode) ? "GENJNL" : p.Line.SourceCode,
                ReasonCode = p.Line.ReasonCode,
                SystemCreated = p.Line.SystemCreated,
                IsClosingEntry = p.Line.IsClosingEntry,
                Reversed = false,
                ReversedEntryNo = p.Line.ReversedEntryNo,
                CreatedBy = actor.Email,
                CreatedAt = now
            };
            entries.Add(entry);
            db.GlEntries.Add(entry);
        }

        var head = prepared[0].Line;
        db.GlRegisters.Add(new GlRegister
        {
            RegisterNo = regNo,
            TransactionNo = txNo,
            FromEntryNo = firstEntryNo,
            ToEntryNo = firstEntryNo + prepared.Count - 1,
            PostingDate = head.PostingDate,
            DocumentNo = head.DocumentNo,
            SourceCode = string.IsNullOrWhiteSpace(head.SourceCode) ? "GENJNL" : head.SourceCode,
            ReasonCode = head.ReasonCode,
            UserId = actor.Email,
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);

        return new PostedBatchResult(
            txNo,
            regNo,
            firstEntryNo,
            firstEntryNo + prepared.Count - 1,
            entries,
            entries.Sum(e => e.DebitAmount),
            entries.Sum(e => e.CreditAmount));
    }
}

public sealed class GlReversalService(IBookContextFactory factory)
{
    public Task<PostedBatchResult> PreviewReverseTransactionAsync(CallerContext caller, int transactionNo, DateOnly? reversalDate = null, string? reasonCode = null, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        return factory.PreviewBookAsync(caller.BookSchema, db =>
            ReverseCoreAsync(db, caller, transactionNo, reversalDate, reasonCode, ct), ct);
    }

    public Task<PostedBatchResult> ReverseTransactionAsync(CallerContext caller, int transactionNo, DateOnly? reversalDate = null, string? reasonCode = null, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        return factory.WriteBookAsync(caller.BookSchema, lockBook: true, db =>
            ReverseCoreAsync(db, caller, transactionNo, reversalDate, reasonCode, ct), ct);
    }

    internal static async Task<PostedBatchResult> ReverseCoreAsync(
        BookDbContext db,
        CallerContext caller,
        int transactionNo,
        DateOnly? reversalDate,
        string? reasonCode,
        CancellationToken ct)
    {
        var originals = await db.GlEntries
            .Where(e => e.TransactionNo == transactionNo)
            .OrderBy(e => e.EntryNo)
            .ToListAsync(ct);

        if (originals.Count == 0)
            throw new NotFoundDomainException($"G/L Transaction #{transactionNo} was not found.");
        if (originals.Any(e => e.Reversed))
            throw new ConflictDomainException($"G/L Transaction #{transactionNo} has already been reversed.");
        if (originals.Any(e => e.ReversedEntryNo.HasValue))
            throw new ValidationDomainException($"G/L Transaction #{transactionNo} is itself a reversal entry and cannot be reversed again.");

        var normReason = string.IsNullOrWhiteSpace(reasonCode) ? "CORR" : CodeNormalizer.NormalizeCode(reasonCode, "reason_code");
        var postDate = reversalDate ?? originals[0].PostingDate;

        var mirrorLines = originals.Select((e, idx) => new PostingLineInput(
            idx + 1,
            e.AccountId,
            postDate,
            postDate,
            e.DocumentNo,
            -e.Amount,
            $"Reversal of Tx #{transactionNo}: {e.Description}",
            Correction: !e.Correction,
            DocumentType: "reversal",
            ExternalDocumentNo: e.ExternalDocumentNo,
            SourceCurrencyCode: e.SourceCurrencyCode,
            SourceAmount: e.SourceAmount.HasValue ? -e.SourceAmount.Value : null,
            AcyAmount: e.AcyAmount != 0m ? -e.AcyAmount : null,
            DimensionSetId: e.DimensionSetId,
            SourceCode: "REVERSAL",
            ReasonCode: normReason,
            SystemCreated: true,
            IsClosingEntry: e.IsClosingEntry,
            ReversedEntryNo: e.EntryNo)).ToList();

        var result = await GlPostingEngine.PostEntriesAsync(db, caller, mirrorLines, ct);

        for (var i = 0; i < originals.Count; i++)
        {
            originals[i].Reversed = true;
            originals[i].ReversedByEntryNo = result.Entries[i].EntryNo;
        }

        var voucher = await db.JournalVouchers.FirstOrDefaultAsync(v => v.PostedTransactionNo == transactionNo, ct);
        if (voucher != null)
        {
            voucher.Status = DocumentStatus.Reversed;
            voucher.ReversalTransactionNo = result.TransactionNo;
            voucher.Version += 1;
        }

        FoundationService.RecordChange(db, "gl_entry", $"TX-{transactionNo}", "Reverse", "reversal_tx", "", result.TransactionNo.ToString(), caller.Email);
        await db.SaveChangesAsync(ct);
        return result;
    }
}
