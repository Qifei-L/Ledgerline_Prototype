using System.Text.Json.Serialization;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Abstractions;

// =============================================================================
// 1. Mail & Email Scenarios (Email Accounts, Scenario Templates, Outbox)
// =============================================================================

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EmailScenario
{
    SalesInvoice,
    CustomerStatement,
    Reminder,
    ApprovalRequest,
    BackupAlert,
    PasswordReset,
    General
}

public sealed class EmailAccount
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string FromAddress { get; set; } = "";
    public string SmtpHost { get; set; } = "";
    public int SmtpPort { get; set; } = 587;
    public bool UseSsl { get; set; } = true;
    public string Username { get; set; } = "";
    public string SecretKeyName { get; set; } = "";
    public bool IsDefault { get; set; }
    public bool Active { get; set; } = true;
}

public sealed class EmailScenarioMapping
{
    public int BookId { get; set; }
    public EmailScenario Scenario { get; set; }
    public string AccountCode { get; set; } = "DEFAULT";
    public string SubjectTemplate { get; set; } = "";
    public string BodyTemplate { get; set; } = "";
    public bool Active { get; set; } = true;
}

public sealed record EmailAttachment(
    string FileName,
    string ContentType,
    byte[] Content);

public sealed record EmailMessage(
    string From,
    List<string> To,
    List<string> Cc,
    string Subject,
    string HtmlBody,
    List<EmailAttachment>? Attachments = null,
    string? Scenario = null,
    int? BookId = null);

public sealed record SentEmailRecord(
    int Id,
    int? BookId,
    string Scenario,
    string AccountCode,
    string From,
    List<string> To,
    string Subject,
    string Status,
    string? Error,
    DateTime SentAtUtc,
    List<string> AttachmentNames);

public sealed record MailSendOutcome(string Status, string? Error = null);

public sealed record UpsertEmailAccountReq(
    string Code,
    string DisplayName,
    string FromAddress,
    string SmtpHost = "",
    int SmtpPort = 587,
    bool UseSsl = true,
    string Username = "",
    string SecretKeyName = "",
    bool IsDefault = false,
    bool Active = true);

public sealed record UpsertEmailScenarioReq(
    EmailScenario Scenario,
    string AccountCode,
    string SubjectTemplate,
    string BodyTemplate,
    bool Active = true);

/// Low-level transport port for sending an email message through an EmailAccount.
public interface IMailSender
{
    Task<MailSendOutcome> SendAsync(EmailAccount account, EmailMessage message, CancellationToken ct = default);
}

/// The account after saving; Created = this time it was newly added.
public sealed record EmailAccountUpsertResult(EmailAccount Account, bool Created);

/// Manages email accounts, per-book scenario templates, token interpolation, and outbox history.
/// Only does the technical work: does not check permissions or write audit (done in the application layer).
public interface IEmailService
{
    IReadOnlyList<EmailAccount> ListAccounts();
    EmailAccountUpsertResult UpsertAccount(UpsertEmailAccountReq req);
    /// The account code that was deleted.
    string DeleteAccount(int accountId);
    IReadOnlyList<EmailScenarioMapping> ListScenarios(int bookId);
    EmailScenarioMapping UpsertScenario(int bookId, UpsertEmailScenarioReq req);
    /// actorName is filled into {{Actor}} in the template.
    Task<SentEmailRecord> SendByScenarioAsync(
        string actorName,
        int bookId,
        EmailScenario scenario,
        List<string> to,
        Dictionary<string, string>? tokens = null,
        List<EmailAttachment>? attachments = null,
        List<string>? cc = null,
        CancellationToken ct = default);
    IReadOnlyList<SentEmailRecord> ListOutbox(int? bookId = null, int limit = 100);
}

// =============================================================================
// 2. Excel / CSV Batch Import
// =============================================================================

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ImportEntityKind
{
    Accounts,
    Contacts,
    Items,
    ExchangeRates,
    OpeningBalances
}

public sealed record ImportRowError(int RowNumber, string Field, string Message);

public sealed record SpreadsheetImportResult(
    ImportEntityKind Kind,
    bool DryRun,
    int TotalRows,
    int ValidRows,
    int ImportedCount,
    int SkippedCount,
    List<ImportRowError> Errors,
    List<string> PreviewLines);

/// One row read from the import file: the row number in the sheet, and "normalized header -> cell". It is only file content and does not touch the ledger.
public sealed record SpreadsheetRow(int RowNumber, IReadOnlyDictionary<string, string> Values);

/// Validates and imports CSV (RFC 4180) or Excel SpreadsheetML XML batches into a book.
/// Only does the technical work: does not check permissions or write audit (done in the application layer). Reading the file and writing the ledger are separate:
/// Parse only reads the file content; what Apply gets is the ledger handed over by the unified entry (the entry is responsible for lock, operator, saving and audit).
public interface ISpreadsheetImporter
{
    /// Read CSV / Excel XML content into data rows (the ledger is not touched). Throws ArgumentException when the content is empty or no data rows can be read.
    IReadOnlyList<SpreadsheetRow> Parse(string content);

    /// Write the data rows that were read into this book (with dryRun it only validates and gives a preview, and does not change the ledger).
    SpreadsheetImportResult Apply(GlBook gl, ImportEntityKind kind, IReadOnlyList<SpreadsheetRow> rows, bool dryRun);
}

// =============================================================================
// 3. PDF Rendering (Native Headless Browser + Print-Ready HTML Fallback)
// =============================================================================

public sealed record PdfRenderOptions(
    string PageSize = "A4",
    bool Landscape = false,
    string HeaderText = "",
    string FooterText = "");

public sealed record PdfRenderResult(
    string Format,
    string ContentType,
    byte[] Bytes,
    bool NativePdfUsed,
    string EngineName);

/// Renders HTML documents (including Khmer / CJK typography) to PDF bytes or print-ready HTML fallback.
public interface IPdfRenderer
{
    Task<PdfRenderResult> RenderHtmlAsync(
        string html,
        PdfRenderOptions? options = null,
        CancellationToken ct = default);
}

// =============================================================================
// 4. Configuration Packages (RapidStart)
// =============================================================================

public sealed record ConfigPackageSnapshot(
    string PackageCode,
    string Name,
    string Country,
    string Currency,
    DateTime ExportedAtUtc,
    List<Account> Accounts,
    List<Tax> Taxes,
    List<FiscalPosition> FiscalPositions,
    List<PaymentTerms> PaymentTerms,
    List<Location> Locations);

public sealed record ConfigPackageApplyResult(
    int BookId,
    string BookCode,
    string PackageCode,
    string PackageName,
    bool DryRun,
    int AccountsAdded,
    int AccountsSkipped,
    int TaxesAdded,
    int TaxesSkipped,
    int FiscalPositionsAdded,
    int FiscalPositionsSkipped,
    int PaymentTermsAdded,
    int PaymentTermsSkipped,
    int LocationsAdded,
    int LocationsSkipped,
    List<string> Details,
    DateTime AppliedAtUtc);

/// Exports and idempotently applies master configuration packages (RapidStart) across books.
/// Only does the technical work: does not check permissions or write audit (done in the application layer).
public interface IConfigPackageService
{
    ConfigPackageSnapshot ExportBookPackage(int bookId, string packageCode, string name);

    /// Apply the configuration package to the ledger handed over by the unified entry (with dryRun it only gives a preview and does not change the ledger). Lock, operator, saving and audit are the entry's responsibility.
    ConfigPackageApplyResult ApplyPackage(GlBook gl, int bookId, string bookCode, ConfigPackageSnapshot pkg, bool dryRun);
}
