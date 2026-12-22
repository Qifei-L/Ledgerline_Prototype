using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Bank;

public sealed record AutoMatchRequest(int DateToleranceDays = 5);

public sealed record AutoMatchResult(
    int ReconciliationId,
    int MatchedCount,
    int UnmatchedLineCount,
    decimal MatchedAmount);

public sealed record BankReconTestReport(
    int ReconciliationId,
    int BankAccountId,
    string StatementNo,
    DateOnly StatementDate,
    decimal BalanceLastStatement,
    decimal StatementEndingBalance,
    decimal TotalStatementLines,
    decimal MatchedAmount,
    decimal UnmatchedAmount,
    decimal BookEndingBalance,
    decimal Difference,
    int MatchedLineCount,
    int UnmatchedLineCount,
    bool ReadyToPost);

public sealed class BankParityService(IBookContextFactory factory)
{
    public Task<AutoMatchResult> AutoMatchAsync(CallerContext caller, int reconId, AutoMatchRequest? req = null, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, true, async db =>
        {
            var tolerance = Math.Clamp(req?.DateToleranceDays ?? 5, 0, 60);
            var recon = await db.Set<BankReconciliation>()
                .Include(r => r.Lines)
                .FirstOrDefaultAsync(r => r.Id == reconId, ct)
                ?? throw new NotFoundDomainException($"Bank reconciliation #{reconId} not found.");
            if (recon.Status != ReconciliationStatus.Draft)
                throw new ConflictDomainException("Only Draft reconciliations can be auto-matched.");

            var openEntries = await db.Set<BankLedgerEntry>()
                .Where(e => e.BankAccountId == recon.BankAccountId && !e.Reversed && e.StatementStatus == StatementStatus.Open)
                .OrderBy(e => e.PostingDate).ThenBy(e => e.Id)
                .ToListAsync(ct);

            var claimed = recon.Lines.Where(l => l.MatchedBankEntryId.HasValue).Select(l => l.MatchedBankEntryId!.Value).ToHashSet();
            var matched = 0;
            var matchedAmt = 0m;

            foreach (var line in recon.Lines.Where(l => !l.IsMatched).OrderBy(l => l.LineNo))
            {
                var candidate = openEntries.FirstOrDefault(e =>
                    !claimed.Contains(e.Id) &&
                    e.Amount == line.StatementAmount &&
                    ((!string.IsNullOrWhiteSpace(line.Reference) &&
                      (string.Equals(e.DocumentNo, line.Reference, StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(e.ExternalDocumentNo, line.Reference, StringComparison.OrdinalIgnoreCase))) ||
                     Math.Abs(e.PostingDate.DayNumber - line.TransactionDate.DayNumber) <= tolerance));

                if (candidate == null) continue;
                line.MatchedBankEntryId = candidate.Id;
                line.AppliedAmount = line.StatementAmount;
                line.IsMatched = true;
                candidate.StatementStatus = StatementStatus.BankAccEntryApplied;
                candidate.ReconciliationId = recon.Id;
                claimed.Add(candidate.Id);
                matched++;
                matchedAmt += line.StatementAmount;
            }

            await db.SaveChangesAsync(ct);
            var unmatchedCount = recon.Lines.Count(l => !l.IsMatched);
            return new AutoMatchResult(recon.Id, matched, unmatchedCount, matchedAmt);
        }, ct);

    public Task<BankReconTestReport> GetTestReportAsync(CallerContext caller, int reconId, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var recon = await db.Set<BankReconciliation>()
                .AsNoTracking()
                .Include(r => r.Lines)
                .FirstOrDefaultAsync(r => r.Id == reconId, ct)
                ?? throw new NotFoundDomainException($"Bank reconciliation #{reconId} not found.");

            var totalLines = recon.Lines.Sum(l => l.StatementAmount);
            var matchedAmt = recon.Lines.Where(l => l.IsMatched).Sum(l => l.AppliedAmount);
            var unmatchedAmt = recon.Lines.Where(l => !l.IsMatched).Sum(l => l.StatementAmount);
            var matchedCount = recon.Lines.Count(l => l.IsMatched);
            var unmatchedCount = recon.Lines.Count(l => !l.IsMatched);

            var bookEnding = await db.Set<BankLedgerEntry>().AsNoTracking()
                .Where(e => e.BankAccountId == recon.BankAccountId && !e.Reversed && e.PostingDate <= recon.StatementDate)
                .SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;

            var expectedEnding = recon.BalanceLastStatement + matchedAmt;
            var diff = recon.StatementEndingBalance - expectedEnding;
            var ready = recon.Status == ReconciliationStatus.Draft && unmatchedCount == 0 && diff == 0m;

            return new BankReconTestReport(
                recon.Id, recon.BankAccountId, recon.StatementNo, recon.StatementDate,
                recon.BalanceLastStatement, recon.StatementEndingBalance, totalLines,
                matchedAmt, unmatchedAmt, bookEnding, diff, matchedCount, unmatchedCount, ready);
        }, ct);
}

public static class BankParityEndpoints
{
    public static RouteGroupBuilder MapBankParityEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var bank = bookGroup.MapGroup("/bank").WithTags("Bank Parity");
        bank.MapPost("/reconciliations/{id:int}/auto-match", async (HttpContext ctx, string bookSlug, int id, AutoMatchRequest? req, BankParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.AutoMatchAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));
        bank.MapGet("/reconciliations/{id:int}/test-report", async (HttpContext ctx, string bookSlug, int id, BankParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetTestReportAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        return bookGroup;
    }
}
