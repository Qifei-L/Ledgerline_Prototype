using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Reporting;

namespace Ledgerline.Web.Shared;

/// <summary>
/// Maps a PG SAVEPOINT PostedBatchResult into a FindEntriesAuditResult
/// so Posting Preview, Reverse Preview, and Void Preview share the unified
/// FindEntriesDialog + FindEntriesView large modal across every document page.
/// </summary>
public static class FindEntriesPreviewMapper
{
    public static FindEntriesAuditResult FromBatch(
        PostedBatchResult batch,
        IReadOnlyDictionary<int, GlAccount> accountMap,
        string baseCurrency,
        string statusLabel,
        string? fallbackDocNo = null,
        DateOnly? fallbackPostingDate = null,
        string fallbackSourceCode = "GENJNL")
    {
        var docNo = batch.Entries.FirstOrDefault()?.DocumentNo ?? fallbackDocNo ?? "";
        var postDate = batch.Entries.FirstOrDefault()?.PostingDate
            ?? fallbackPostingDate
            ?? DateOnly.FromDateTime(DateTime.Today);
        var sourceCode = batch.Entries.FirstOrDefault()?.SourceCode ?? fallbackSourceCode;

        var rows = batch.Entries.Select(e =>
        {
            accountMap.TryGetValue(e.AccountId, out var a);
            return new FindEntriesAuditRow(
                e.EntryNo,
                batch.TransactionNo > 0 ? batch.TransactionNo : (int?)null,
                e.PostingDate,
                e.DocumentNo,
                a?.Code ?? e.AccountCode,
                a?.Name ?? "",
                e.SourceCode,
                e.Description,
                baseCurrency,
                e.DebitAmount,
                e.CreditAmount,
                e.Amount,
                statusLabel,
                false,
                e.Correction);
        }).ToList();

        var totalDebit = rows.Sum(r => r.Debit);
        var totalCredit = rows.Sum(r => r.Credit);
        var net = rows.Sum(r => r.Amount);

        var glTable = new FindEntriesAuditTable(
            "gl_entry",
            "G/L Entries",
            "General Ledger",
            rows.Count,
            totalDebit,
            totalCredit,
            net,
            $"/gl/entries?docNo={Uri.EscapeDataString(docNo)}",
            rows);

        return new FindEntriesAuditResult(
            batch.TransactionNo > 0 ? batch.TransactionNo : (int?)null,
            docNo,
            postDate,
            sourceCode,
            rows.Count,
            totalDebit,
            totalCredit,
            null,
            null,
            [glTable]);
    }
}
