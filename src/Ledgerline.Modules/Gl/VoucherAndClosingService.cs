using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Foundation;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Gl;

public sealed record CloseIncomeStatementRequest(
    DateOnly FiscalYearEnd,
    DateOnly PostingDate,
    string DocumentNo,
    int RetainedEarningsAccountId,
    string Description = "Close Income Statement");

public sealed class GlClosingService(IBookContextFactory factory)
{
    public Task<PostedBatchResult> PreviewCloseIncomeStatementAsync(CallerContext caller, CloseIncomeStatementRequest req, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        return factory.PreviewBookAsync(caller.BookSchema, db => CloseCoreAsync(db, caller, req, ct), ct);
    }

    public Task<PostedBatchResult> CloseIncomeStatementAsync(CallerContext caller, CloseIncomeStatementRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, db => CloseCoreAsync(db, caller, req, ct), ct);
    }

    private static async Task<PostedBatchResult> CloseCoreAsync(BookDbContext db, CallerContext caller, CloseIncomeStatementRequest req, CancellationToken ct)
    {
        var docNo = CodeNormalizer.NormalizeCode(req.DocumentNo, "document_no");
        var reAcct = await db.GlAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == req.RetainedEarningsAccountId, ct)
            ?? throw new NotFoundDomainException($"Retained earnings account #{req.RetainedEarningsAccountId} was not found.");
        if (reAcct.AccountType != AccountType.Posting || reAcct.IncomeBalance != IncomeBalance.BalanceSheet)
            throw new ValidationDomainException("Retained earnings account must be a Balance Sheet posting account.");

        var isAccountIds = await db.GlAccounts.AsNoTracking()
            .Where(a => a.AccountType == AccountType.Posting && a.IncomeBalance == IncomeBalance.IncomeStatement)
            .Select(a => a.Id)
            .ToListAsync(ct);

        var balances = await db.GlEntries.AsNoTracking()
            .Where(e => isAccountIds.Contains(e.AccountId) && e.PostingDate <= req.FiscalYearEnd)
            .GroupBy(e => e.AccountId)
            .Select(g => new { AccountId = g.Key, Net = g.Sum(x => x.Amount) })
            .Where(x => x.Net != 0m)
            .ToListAsync(ct);

        if (balances.Count == 0)
            throw new ValidationDomainException($"No open Income Statement balances found through {req.FiscalYearEnd:yyyy-MM-dd}.");

        var desc = string.IsNullOrWhiteSpace(req.Description) ? $"Close Income Statement {req.FiscalYearEnd:yyyy-MM-dd}" : req.Description.Trim();
        var lines = new List<PostingLineInput>(balances.Count + 1);
        var lineNo = 1;
        decimal netProfitToRetained = 0m;

        foreach (var b in balances.OrderBy(x => x.AccountId))
        {
            var closeAmt = -b.Net;
            netProfitToRetained += b.Net;
            lines.Add(new PostingLineInput(
                lineNo++,
                b.AccountId,
                req.PostingDate,
                req.FiscalYearEnd,
                docNo,
                closeAmt,
                desc,
                Correction: false,
                DocumentType: "closing",
                SourceCode: "CLSINCOME",
                ReasonCode: "CLOSING",
                SystemCreated: true,
                IsClosingEntry: true));
        }

        lines.Add(new PostingLineInput(
            lineNo,
            reAcct.Id,
            req.PostingDate,
            req.FiscalYearEnd,
            docNo,
            netProfitToRetained,
            desc,
            Correction: false,
            DocumentType: "closing",
            SourceCode: "CLSINCOME",
            ReasonCode: "CLOSING",
            SystemCreated: true,
            IsClosingEntry: true));

        return await GlPostingEngine.PostEntriesAsync(db, caller, lines, ct);
    }
}
