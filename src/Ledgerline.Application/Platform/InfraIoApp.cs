using Ledgerline.Application.Governance;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Platform;

/// 配置包、批量导入、邮件的应用层入口：授权和审计在这里做，基础设施只做技术活，API 只转发。
/// 导入和应用配置包写账本时经统一入口 BookCommandExecutor。
public sealed class InfraIoApp(
    AccessControlService access,
    BookCommandExecutor exec,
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
            L.T("{0} mail account {1} ({2}, default={3}, enabled={4})", (r.Created ? L.T("Added") : L.T("Updated")), saved.Code, saved.FromAddress, saved.IsDefault, saved.Active), true, ip);
        return saved;
    }

    public bool DeleteMailAccount(int userId, int accountId, string? ip)
    {
        var actor = access.RequireActiveUser(userId);
        access.RequirePermission(userId, null, Permissions.SettingsManage);
        var removedCode = mail.DeleteAccount(accountId);
        access.Log(actor, null, AuditAction.MailAccountDeleted, removedCode, L.T("Deleted mail account #{0} ({1})", accountId, removedCode), true, ip);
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
            L.T("Updated mail scenario {1} of book {0} (account={2}, enabled={3})", book.Code, req.Scenario, saved.AccountCode, saved.Active), true, ip);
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
            L.T("Sent mail [{0}] to {1}, status={2}{3}", scenario, string.Join(", ", record.To), record.Status, (record.Error == null ? "" : L.T(", error={0}", record.Error))),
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
                throw new ForbiddenDomainException(L.T("Missing required permission: {0}", Permissions.ArWrite), Permissions.ArWrite);
            }
            return;
        }

        if (scenario == EmailScenario.ApprovalRequest)
        {
            if (!access.HasPermission(userId, bookId, Permissions.GlPost) &&
                !access.HasPermission(userId, bookId, Permissions.SettingsManage))
            {
                throw new ForbiddenDomainException(L.T("Missing required permission: {0}", Permissions.GlPost), Permissions.GlPost);
            }
            return;
        }

        access.RequirePermission(userId, bookId, Permissions.SettingsManage);
    }

    BookRecord RequireBook(int bookId) =>
        books.FindRecord(bookId) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));

    // ---------- 批量导入 ----------

    static ApprovalRequirement ImportNoApproval => L.Cached<ApprovalRequirement>(() => ApprovalRequirement.Exempt(L.T("Bulk import and applying configuration packages keep the original no-approval behavior")));

    /// 读文件是技术活，先做；写账本经统一入口：真导入走 Write（锁、操作人、保存由入口做），试导入走 Read。
    /// 审计沿用原来的那一行（入口不再另记）。
    public SpreadsheetImportResult Import(Caller c, ImportEntityKind kind, string content, bool dryRun)
    {
        var userId = c.UserId;
        var bookId = c.BookId;
        var actor = access.RequireActiveUser(userId);
        var permission = RequireImportPermission(userId, bookId, kind);
        var rec = RequireBook(bookId);
        var rows = importer.Parse(content);
        var result = dryRun
            ? exec.Read(c, permission, gl => importer.Apply(gl, kind, rows, true))
            : exec.Write(userId, bookId, permission, ImportNoApproval, c.Channel,
                gl => importer.Apply(gl, kind, rows, false), null, null, c.Ip, c.JobName);
        if (!dryRun)
        {
            var action = kind switch
            {
                ImportEntityKind.Accounts => AuditAction.ImportAccounts,
                ImportEntityKind.Contacts => AuditAction.ImportContacts,
                ImportEntityKind.Items => AuditAction.ImportItems,
                ImportEntityKind.ExchangeRates => AuditAction.ImportExchangeRates,
                ImportEntityKind.OpeningBalances => AuditAction.ImportOpeningBalances,
                _ => throw new ArgumentException(L.T("Unsupported import type: {0}", kind))
            };
            access.Log(actor, bookId, action, rec.Code,
                L.T("Bulk import {0}: {1} rows in total, {2} valid, {3} imported, {4} skipped, {5} errors", kind, result.TotalRows, result.ValidRows, result.ImportedCount, result.SkippedCount, result.Errors.Count),
                result.Errors.Count == 0, c.Ip);
        }
        return result;
    }

    /// 查导入权限，返回交给统一入口的那条权限。往来方三条里有任一条即可，交的是调用方实际有的那条（规则不变）。
    string RequireImportPermission(int userId, int bookId, ImportEntityKind kind)
    {
        if (kind == ImportEntityKind.Contacts)
        {
            if (access.HasPermission(userId, bookId, Permissions.SettingsManage)) return Permissions.SettingsManage;
            if (access.HasPermission(userId, bookId, Permissions.ArWrite)) return Permissions.ArWrite;
            if (access.HasPermission(userId, bookId, Permissions.ApWrite)) return Permissions.ApWrite;
            throw new ForbiddenDomainException(L.T("Missing required permission: {0}", Permissions.SettingsManage), Permissions.SettingsManage);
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
        return required;
    }

    // ---------- 配置包 ----------

    public ConfigPackageSnapshot ExportPackage(int userId, int bookId, string packageCode, string name, string? ip)
    {
        var actor = access.RequireActiveUser(userId);
        access.RequirePermission(userId, bookId, Permissions.SettingsRead);
        var snapshot = packages.ExportBookPackage(bookId, packageCode, name);
        access.Log(actor, bookId, AuditAction.ConfigPackageExported, snapshot.PackageCode,
            L.T("Exported configuration package {0} (accounts {1}, tax types {2}, tax mappings {3}, payment terms {4}, warehouses {5})", snapshot.PackageCode, snapshot.Accounts.Count, snapshot.Taxes.Count, snapshot.FiscalPositions.Count, snapshot.PaymentTerms.Count, snapshot.Locations.Count),
            true, ip);
        return snapshot;
    }

    /// 写账本经统一入口：真应用走 Write（锁、操作人、保存由入口做），试应用走 Read。审计沿用原来的那一行（入口不再另记）。
    public ConfigPackageApplyResult ApplyPackage(Caller c, ConfigPackageSnapshot pkg, bool dryRun)
    {
        var userId = c.UserId;
        var bookId = c.BookId;
        var actor = access.RequireActiveUser(userId);
        access.RequirePermission(userId, bookId, Permissions.SettingsManage);
        var rec = RequireBook(bookId);
        var r = dryRun
            ? exec.Read(c, Permissions.SettingsManage, gl => packages.ApplyPackage(gl, rec.Id, rec.Code, pkg, true))
            : exec.Write(userId, bookId, Permissions.SettingsManage, ImportNoApproval, c.Channel,
                gl => packages.ApplyPackage(gl, rec.Id, rec.Code, pkg, false), null, null, c.Ip, c.JobName);
        if (!dryRun)
        {
            access.Log(actor, bookId, AuditAction.ConfigPackageApplied, r.PackageCode,
                L.T("Applied configuration package {0} to book {1}: accounts +{2}, tax types +{3}, tax mappings +{4}, payment terms +{5}, warehouses +{6}", r.PackageCode, r.BookCode, r.AccountsAdded, r.TaxesAdded, r.FiscalPositionsAdded, r.PaymentTermsAdded, r.LocationsAdded),
                true, c.Ip);
        }
        return r;
    }
}
