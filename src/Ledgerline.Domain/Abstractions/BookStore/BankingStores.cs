using Ledgerline.Domain.Banking;

namespace Ledgerline.Domain.Abstractions.BookStore;

// Book database: bank statement import, automatic matching.

/// Persistence port for imported bank statement batches, lines, and SHA-256 deduplication indexes.
public interface IBankImportStore
{
    StatementImportBatch SaveBatch(StatementImportBatch batch);
    IReadOnlyList<StatementImportBatch> ListBatches(int bookId, string? bankAccountCode = null);
    StatementImportBatch? FindBatch(int bookId, int batchId);
    IReadOnlyList<ImportedStatementLine> ListLines(int bookId, string? bankAccountCode = null, bool unmatchedOnly = false);
    ImportedStatementLine? FindLine(int bookId, int lineId);
    Dictionary<string, int> GetFingerprintCounts(int bookId, string bankAccountCode);
    HashSet<string> GetExternalIds(int bookId, string bankAccountCode);
    void MarkLineMatched(int bookId, int lineId, string? docNo, int? cvEntryNo);
}

/// Persistence port for automatic payment matching rules and matching sessions.
public interface IPaymentMatchStore
{
    IReadOnlyList<PaymentMatchRule> ListRules(int bookId);
    PaymentMatchRule? FindRule(int bookId, int ruleId);
    PaymentMatchRule UpsertRule(PaymentMatchRule rule);
    bool DeleteRule(int bookId, int ruleId);
    PaymentMatchSession SaveSession(PaymentMatchSession session);
    PaymentMatchSession? FindSession(int bookId, int sessionId);
    void UpdateSession(PaymentMatchSession session);
}
