using System.Text.Json.Serialization;

namespace Ledgerline.Domain.Banking;

/// Supported external bank statement import formats.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BankStatementFormat
{
    Csv,
    Mt940,
    Ofx,
    Camt053
}

/// Cash-flow direction filter for automatic payment matching rules.
/// Credit = bank inflow (Amount > 0); Debit = bank outflow (Amount < 0); Both = either direction.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MatchDirection
{
    Both,
    Credit,
    Debit
}

/// Confidence level produced by the automatic payment matching engine.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MatchConfidence
{
    None,
    Rule,
    Medium,
    High,
    Exact
}

/// Normalized single bank statement transaction line imported from CSV / MT940 / OFX / CAMT.053.
public sealed class ImportedStatementLine
{
    public int Id { get; set; }
    public int BatchId { get; set; }
    public int BookId { get; set; }
    public string BankAccountCode { get; set; } = "";
    public DateTime BookingDate { get; set; }
    public DateTime? ValueDate { get; set; }
    /// Signed amount in bank account currency (+ inflow / credit, - outflow / debit).
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "";
    public string Reference { get; set; } = "";
    public string Counterparty { get; set; } = "";
    public string Description { get; set; } = "";
    public string ExternalId { get; set; } = "";
    public string FingerprintSha256 { get; set; } = "";
    public bool IsMatched { get; set; }
    public string? MatchedDocNo { get; set; }
    public int? MatchedCvEntryNo { get; set; }

    public ImportedStatementLine Clone() => new()
    {
        Id = Id,
        BatchId = BatchId,
        BookId = BookId,
        BankAccountCode = BankAccountCode,
        BookingDate = BookingDate,
        ValueDate = ValueDate,
        Amount = Amount,
        Currency = Currency,
        Reference = Reference,
        Counterparty = Counterparty,
        Description = Description,
        ExternalId = ExternalId,
        FingerprintSha256 = FingerprintSha256,
        IsMatched = IsMatched,
        MatchedDocNo = MatchedDocNo,
        MatchedCvEntryNo = MatchedCvEntryNo
    };
}

/// Persisted batch metadata and deduplicated lines from one bank statement import operation.
public sealed class StatementImportBatch
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string BankAccountCode { get; set; } = "";
    public BankStatementFormat Format { get; set; }
    public string FileName { get; set; } = "";
    public DateTime ImportedAtUtc { get; set; } = DateTime.UtcNow;
    public int ImportedByUserId { get; set; }
    public int TotalLines { get; set; }
    public int DuplicateSkipped { get; set; }
    public decimal? OpeningBalance { get; set; }
    public decimal? ClosingBalance { get; set; }
    public List<ImportedStatementLine> Lines { get; set; } = [];

    public StatementImportBatch Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        BankAccountCode = BankAccountCode,
        Format = Format,
        FileName = FileName,
        ImportedAtUtc = ImportedAtUtc,
        ImportedByUserId = ImportedByUserId,
        TotalLines = TotalLines,
        DuplicateSkipped = DuplicateSkipped,
        OpeningBalance = OpeningBalance,
        ClosingBalance = ClosingBalance,
        Lines = Lines.Select(l => l.Clone()).ToList()
    };
}

/// Deterministic text/counterparty/amount rule mapping bank statement lines to a direct G/L account (and optional tax code).
public sealed class PaymentMatchRule
{
    public int Id { get; set; }
    public int BookId { get; set; }
    /// Lower number indicates higher precedence.
    public int Priority { get; set; } = 100;
    public string Name { get; set; } = "";
    public MatchDirection Direction { get; set; } = MatchDirection.Both;
    public string KeywordContains { get; set; } = "";
    public string CounterpartyContains { get; set; } = "";
    public decimal? MinAmount { get; set; }
    public decimal? MaxAmount { get; set; }
    public string TargetAccountCode { get; set; } = "";
    public string? TargetTaxCode { get; set; }
    public string? MemoTemplate { get; set; }
    public bool Active { get; set; } = true;

    public PaymentMatchRule Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        Priority = Priority,
        Name = Name,
        Direction = Direction,
        KeywordContains = KeywordContains,
        CounterpartyContains = CounterpartyContains,
        MinAmount = MinAmount,
        MaxAmount = MaxAmount,
        TargetAccountCode = TargetAccountCode,
        TargetTaxCode = TargetTaxCode,
        MemoTemplate = MemoTemplate,
        Active = Active
    };
}

/// Proposed match for a single imported bank statement line produced by a payment matching run.
public sealed class PaymentMatchProposal
{
    public int LineId { get; set; }
    public DateTime LineDate { get; set; }
    public decimal Amount { get; set; }
    public string Counterparty { get; set; } = "";
    public string Reference { get; set; } = "";
    public MatchConfidence Confidence { get; set; } = MatchConfidence.None;
    public int Score { get; set; }
    /// Match classification: "CustomerCv", "VendorCv", "GlRule", or "Unmatched".
    public string MatchKind { get; set; } = "Unmatched";
    public string? SuggestedContactName { get; set; }
    public string? SuggestedDocNo { get; set; }
    public int? SuggestedCvEntryNo { get; set; }
    public string? SuggestedAccountCode { get; set; }
    public string? SuggestedTaxCode { get; set; }
    public int? RuleId { get; set; }
    public string Reason { get; set; } = "";
    public bool Applied { get; set; }

    public PaymentMatchProposal Clone() => new()
    {
        LineId = LineId,
        LineDate = LineDate,
        Amount = Amount,
        Counterparty = Counterparty,
        Reference = Reference,
        Confidence = Confidence,
        Score = Score,
        MatchKind = MatchKind,
        SuggestedContactName = SuggestedContactName,
        SuggestedDocNo = SuggestedDocNo,
        SuggestedCvEntryNo = SuggestedCvEntryNo,
        SuggestedAccountCode = SuggestedAccountCode,
        SuggestedTaxCode = SuggestedTaxCode,
        RuleId = RuleId,
        Reason = Reason,
        Applied = Applied
    };
}

/// Snapshot of proposals generated during one automatic payment matching run.
public sealed class PaymentMatchSession
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string BankAccountCode { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public List<PaymentMatchProposal> Proposals { get; set; } = [];

    public PaymentMatchSession Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        BankAccountCode = BankAccountCode,
        CreatedAtUtc = CreatedAtUtc,
        Proposals = Proposals.Select(p => p.Clone()).ToList()
    };
}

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
