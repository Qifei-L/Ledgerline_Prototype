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

    static readonly ApprovalRequirement ImportNoApproval = ApprovalRequirement.Exempt("批量导入、应用配置包，沿用原来不走审批");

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
                _ => throw new ArgumentException($"不支持的导入类型：{kind}")
            };
            access.Log(actor, bookId, action, rec.Code,
                $"批量导入 {kind}：总计 {result.TotalRows} 行，有效 {result.ValidRows}，已导入 {result.ImportedCount}，跳过 {result.SkippedCount}，错误 {result.Errors.Count}",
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
            throw new ForbiddenDomainException($"缺少所需权限：{Permissions.SettingsManage}", Permissions.SettingsManage);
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
            $"导出配置包 {snapshot.PackageCode}（科目 {snapshot.Accounts.Count}、税种 {snapshot.Taxes.Count}、税务映射 {snapshot.FiscalPositions.Count}、付款条件 {snapshot.PaymentTerms.Count}、仓库 {snapshot.Locations.Count}）",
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
                $"应用配置包 {r.PackageCode} 至账套 {r.BookCode}：科目 +{r.AccountsAdded}，税种 +{r.TaxesAdded}，税务映射 +{r.FiscalPositionsAdded}，付款条件 +{r.PaymentTermsAdded}，仓库 +{r.LocationsAdded}",
                true, c.Ip);
        }
        return r;
    }
}
