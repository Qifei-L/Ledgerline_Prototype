using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Application.Platform;

/// 配置包、批量导入、邮件的应用层入口：授权和审计在这里做，基础设施只做技术活，API 只转发。
public sealed class InfraIoApp(
    AccessControlService access,
    MultiBookManager books,
    IConfigPackageService packages,
    ISpreadsheetImporter importer,
    IEmailService mail)
{
    // ---------- 邮件 ----------

    public IReadOnlyList<EmailAccount> MailAccounts(int userId)
    {
        access.RequirePermission(userId, null, Permissions.SettingsRead);
        return mail.ListAccounts();
    }

    public EmailAccount UpsertMailAccount(int userId, UpsertEmailAccountReq req, string? ip)
    {
        var actor = access.RequireActiveUser(userId);
        access.RequirePermission(userId, null, Permissions.SettingsManage);
        var r = mail.UpsertAccount(req);
        var saved = r.Account;
        access.Log(actor, null, r.Created ? AuditAction.MailAccountCreated : AuditAction.MailAccountUpdated, saved.Code,
            $"{(r.Created ? "新增" : "更新")}邮件账户 {saved.Code}（{saved.FromAddress}，默认={saved.IsDefault}，启用={saved.Active}）", true, ip);
        return saved;
    }

    public bool DeleteMailAccount(int userId, int accountId, string? ip)
    {
        var actor = access.RequireActiveUser(userId);
        access.RequirePermission(userId, null, Permissions.SettingsManage);
        var removedCode = mail.DeleteAccount(accountId);
        access.Log(actor, null, AuditAction.MailAccountDeleted, removedCode, $"删除邮件账户 #{accountId}（{removedCode}）", true, ip);
        return true;
    }

    public IReadOnlyList<EmailScenarioMapping> MailScenarios(int userId, int bookId)
    {
        access.RequirePermission(userId, bookId, Permissions.SettingsRead);
        return mail.ListScenarios(bookId);
    }

    public EmailScenarioMapping UpsertMailScenario(int userId, int bookId, UpsertEmailScenarioReq req, string? ip)
    {
        var actor = access.RequireActiveUser(userId);
        access.RequirePermission(userId, bookId, Permissions.SettingsManage);
        var saved = mail.UpsertScenario(bookId, req);
        var book = RequireBook(bookId);
        access.Log(actor, bookId, AuditAction.MailScenarioUpdated, $"{book.Code}:{req.Scenario}",
            $"更新账套 {book.Code} 邮件场景 {req.Scenario}（账户={saved.AccountCode}，启用={saved.Active}）", true, ip);
        return saved;
    }

    public async Task<SentEmailRecord> SendMailAsync(
        int userId,
        int bookId,
        EmailScenario scenario,
        List<string> to,
        Dictionary<string, string>? tokens,
        List<EmailAttachment>? attachments,
        List<string>? cc,
        string? ip,
        CancellationToken ct)
    {
        var actor = access.RequireActiveUser(userId);
        RequireSendPermission(userId, bookId, scenario);
        var record = await mail.SendByScenarioAsync(actor.DisplayName, bookId, scenario, to, tokens, attachments, cc, ct);
        var book = RequireBook(bookId);
        access.Log(actor, bookId, AuditAction.MailSent, $"{book.Code}:{scenario}",
            $"发送邮件 [{scenario}] 至 {string.Join(", ", record.To)}，状态={record.Status}{(record.Error == null ? "" : $"，错误={record.Error}")}",
            !record.Status.Equals("Failed", StringComparison.OrdinalIgnoreCase), ip);
        return record;
    }

    public IReadOnlyList<SentEmailRecord> MailOutbox(int userId, int? bookId, int limit)
    {
        access.RequirePermission(userId, bookId, Permissions.SettingsRead);
        return mail.ListOutbox(bookId, limit);
    }

    void RequireSendPermission(int userId, int bookId, EmailScenario scenario)
    {
        if (scenario is EmailScenario.SalesInvoice or EmailScenario.CustomerStatement or EmailScenario.Reminder)
        {
            if (!access.HasPermission(userId, bookId, Permissions.ArWrite) &&
                !access.HasPermission(userId, bookId, Permissions.SettingsManage))
            {
                throw new ForbiddenDomainException($"缺少所需权限：{Permissions.ArWrite}", Permissions.ArWrite);
            }
            return;
        }

        if (scenario == EmailScenario.ApprovalRequest)
        {
            if (!access.HasPermission(userId, bookId, Permissions.GlPost) &&
                !access.HasPermission(userId, bookId, Permissions.SettingsManage))
            {
                throw new ForbiddenDomainException($"缺少所需权限：{Permissions.GlPost}", Permissions.GlPost);
            }
            return;
        }

        access.RequirePermission(userId, bookId, Permissions.SettingsManage);
    }

    BookRecord RequireBook(int bookId) =>
        books.FindRecord(bookId) ?? throw new NotFoundDomainException($"账套不存在：#{bookId}");

    // ---------- 批量导入 ----------

    public SpreadsheetImportResult Import(int userId, int bookId, ImportEntityKind kind, string content, bool dryRun, string? ip)
    {
        var actor = access.RequireActiveUser(userId);
        RequireImportPermission(userId, bookId, kind);
        var result = importer.Import(bookId, kind, content, dryRun);
        if (!dryRun)
        {
            var rec = RequireBook(bookId);
            var action = kind switch
            {
                ImportEntityKind.Accounts => AuditAction.ImportAccounts,
                ImportEntityKind.Contacts => AuditAction.ImportContacts,
                ImportEntityKind.Items => AuditAction.ImportItems,
                ImportEntityKind.ExchangeRates => AuditAction.ImportExchangeRates,
                ImportEntityKind.OpeningBalances => AuditAction.ImportOpeningBalances,
                _ => throw new ArgumentException($"不支持的导入类型：{kind}")
            };
            access.Log(actor, bookId, action, rec.Code,
                $"批量导入 {kind}：总计 {result.TotalRows} 行，有效 {result.ValidRows}，已导入 {result.ImportedCount}，跳过 {result.SkippedCount}，错误 {result.Errors.Count}",
                result.Errors.Count == 0, ip);
        }
        return result;
    }

    void RequireImportPermission(int userId, int bookId, ImportEntityKind kind)
    {
        if (kind == ImportEntityKind.Contacts)
        {
            if (!access.HasPermission(userId, bookId, Permissions.SettingsManage) &&
                !access.HasPermission(userId, bookId, Permissions.ArWrite) &&
                !access.HasPermission(userId, bookId, Permissions.ApWrite))
            {
                throw new ForbiddenDomainException($"缺少所需权限：{Permissions.SettingsManage}", Permissions.SettingsManage);
            }
            return;
        }

        var required = kind switch
        {
            ImportEntityKind.Accounts => Permissions.GlCoaManage,
            ImportEntityKind.Items => Permissions.InventoryWrite,
            ImportEntityKind.ExchangeRates => Permissions.SettingsManage,
            ImportEntityKind.OpeningBalances => Permissions.GlPost,
            _ => Permissions.SettingsManage
        };
        access.RequirePermission(userId, bookId, required);
    }

    // ---------- 配置包 ----------

    public ConfigPackageSnapshot ExportPackage(int userId, int bookId, string packageCode, string name, string? ip)
    {
        var actor = access.RequireActiveUser(userId);
        access.RequirePermission(userId, bookId, Permissions.SettingsRead);
        var snapshot = packages.ExportBookPackage(bookId, packageCode, name);
        access.Log(actor, bookId, AuditAction.ConfigPackageExported, snapshot.PackageCode,
            $"导出配置包 {snapshot.PackageCode}（科目 {snapshot.Accounts.Count}、税种 {snapshot.Taxes.Count}、税务映射 {snapshot.FiscalPositions.Count}、付款条件 {snapshot.PaymentTerms.Count}、仓库 {snapshot.Locations.Count}）",
            true, ip);
        return snapshot;
    }

    public ConfigPackageApplyResult ApplyPackage(int userId, int bookId, ConfigPackageSnapshot pkg, bool dryRun, string? ip)
    {
        var actor = access.RequireActiveUser(userId);
        access.RequirePermission(userId, bookId, Permissions.SettingsManage);
        var r = packages.ApplyPackage(bookId, pkg, dryRun);
        if (!dryRun)
        {
            access.Log(actor, bookId, AuditAction.ConfigPackageApplied, r.PackageCode,
                $"应用配置包 {r.PackageCode} 至账套 {r.BookCode}：科目 +{r.AccountsAdded}，税种 +{r.TaxesAdded}，税务映射 +{r.FiscalPositionsAdded}，付款条件 +{r.PaymentTermsAdded}，仓库 +{r.LocationsAdded}",
                true, ip);
        }
        return r;
    }
}
