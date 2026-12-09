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

/// 保存后的账户，Created = 这次是新增。
public sealed record EmailAccountUpsertResult(EmailAccount Account, bool Created);

/// Manages email accounts, per-book scenario templates, token interpolation, and outbox history.
/// 只做技术活，不查权限、不记审计（在应用层做）。
public interface IEmailService
{
    IReadOnlyList<EmailAccount> ListAccounts();
    EmailAccountUpsertResult UpsertAccount(UpsertEmailAccountReq req);
    /// 删掉的账户代码。
    string DeleteAccount(int accountId);
    IReadOnlyList<EmailScenarioMapping> ListScenarios(int bookId);
    EmailScenarioMapping UpsertScenario(int bookId, UpsertEmailScenarioReq req);
    /// actorName 填进模板里的 {{Actor}}。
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

/// 从导入文件里读出的一行：表格里的行号，和「规整后的表头 → 单元格」。只是文件内容，不碰账本。
public sealed record SpreadsheetRow(int RowNumber, IReadOnlyDictionary<string, string> Values);

/// Validates and imports CSV (RFC 4180) or Excel SpreadsheetML XML batches into a book.
/// 只做技术活，不查权限、不记审计（在应用层做）。读文件和写账本分开：
/// Parse 只读文件内容；Apply 拿到的是统一入口交来的账本（锁、操作人、保存、审计都由入口负责）。
public interface ISpreadsheetImporter
{
    /// 把 CSV / Excel XML 内容读成数据行（不碰账本）。内容为空或读不出数据行时抛 ArgumentException。
    IReadOnlyList<SpreadsheetRow> Parse(string content);

    /// 把读好的数据行写进这本账（dryRun 时只校验、出预览，不改账本）。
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
/// 只做技术活，不查权限、不记审计（在应用层做）。
public interface IConfigPackageService
{
    ConfigPackageSnapshot ExportBookPackage(int bookId, string packageCode, string name);

    /// 把配置包应用到统一入口交来的账本（dryRun 时只出预览，不改账本）。锁、操作人、保存、审计都由入口负责。
    ConfigPackageApplyResult ApplyPackage(GlBook gl, int bookId, string bookCode, ConfigPackageSnapshot pkg, bool dryRun);
}
