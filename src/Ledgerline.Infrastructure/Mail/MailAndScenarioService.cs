using System.Net;
using System.Net.Mail;
using System.Text;
using System.Text.RegularExpressions;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Microsoft.Extensions.Configuration;

namespace Ledgerline.Infrastructure.Mail;

public sealed record DispatchedEmail(string AccountCode, EmailMessage Message, DateTime DispatchedAtUtc);

/// Safe development mail sender that records deliveries in memory without contacting any external SMTP server.
public sealed class InMemoryOutboxMailSender : IMailSender
{
    readonly object _gate = new();
    readonly List<DispatchedEmail> _dispatched = [];

    public IReadOnlyList<DispatchedEmail> Dispatched
    {
        get
        {
            lock (_gate) return _dispatched.ToList();
        }
    }

    public Task<MailSendOutcome> SendAsync(EmailAccount account, EmailMessage message, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (message.To.Count == 0)
            return Task.FromResult(new MailSendOutcome("Failed", "收件人列表不能为空"));

        lock (_gate)
        {
            _dispatched.Add(new DispatchedEmail(account.Code, message, DateTime.UtcNow));
            if (_dispatched.Count > 2000)
                _dispatched.RemoveRange(0, _dispatched.Count - 2000);
        }

        return Task.FromResult(new MailSendOutcome("Sent"));
    }
}

/// Real SMTP mail sender backed by System.Net.Mail.SmtpClient.
/// Safely falls back to InMemoryOutboxMailSender when the EmailAccount has no SmtpHost configured.
public sealed class SmtpMailSender : IMailSender
{
    readonly IConfiguration? _configuration;
    readonly InMemoryOutboxMailSender _devFallback;

    public SmtpMailSender(IConfiguration? configuration = null, InMemoryOutboxMailSender? devFallback = null)
    {
        _configuration = configuration;
        _devFallback = devFallback ?? new InMemoryOutboxMailSender();
    }

    public async Task<MailSendOutcome> SendAsync(EmailAccount account, EmailMessage message, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (message.To.Count == 0)
            return new MailSendOutcome("Failed", "收件人列表不能为空");

        if (string.IsNullOrWhiteSpace(account.SmtpHost))
            return await _devFallback.SendAsync(account, message, ct);

        var streams = new List<MemoryStream>();
        try
        {
            using var mail = new MailMessage
            {
                From = string.IsNullOrWhiteSpace(account.DisplayName)
                    ? new MailAddress(message.From)
                    : new MailAddress(message.From, account.DisplayName, Encoding.UTF8),
                Subject = message.Subject,
                SubjectEncoding = Encoding.UTF8,
                Body = message.HtmlBody,
                BodyEncoding = Encoding.UTF8,
                IsBodyHtml = true
            };

            foreach (var addr in message.To.Where(a => !string.IsNullOrWhiteSpace(a)))
                mail.To.Add(addr.Trim());

            foreach (var addr in message.Cc.Where(a => !string.IsNullOrWhiteSpace(a)))
                mail.CC.Add(addr.Trim());

            if (message.Attachments is { Count: > 0 })
            {
                foreach (var att in message.Attachments)
                {
                    var ms = new MemoryStream(att.Content, writable: false);
                    streams.Add(ms);
                    var contentType = string.IsNullOrWhiteSpace(att.ContentType)
                        ? "application/octet-stream"
                        : att.ContentType;
                    mail.Attachments.Add(new Attachment(ms, att.FileName, contentType));
                }
            }

            using var client = new SmtpClient(account.SmtpHost.Trim(), account.SmtpPort > 0 ? account.SmtpPort : 587)
            {
                EnableSsl = account.UseSsl,
                DeliveryMethod = SmtpDeliveryMethod.Network,
                Timeout = 30_000
            };

            if (!string.IsNullOrWhiteSpace(account.Username))
            {
                var secret = ResolveSecret(account.SecretKeyName);
                client.UseDefaultCredentials = false;
                client.Credentials = new NetworkCredential(account.Username.Trim(), secret ?? "");
            }

            await client.SendMailAsync(mail, ct);
            return new MailSendOutcome("Sent");
        }
        finally
        {
            foreach (var ms in streams)
                ms.Dispose();
        }
    }

    string? ResolveSecret(string secretKeyName)
    {
        if (string.IsNullOrWhiteSpace(secretKeyName))
            return null;

        var key = secretKeyName.Trim();
        var fromConfig = _configuration?[key] ?? _configuration?[$"Secrets:{key}"] ?? _configuration?[$"Mail:Secrets:{key}"];
        if (!string.IsNullOrEmpty(fromConfig))
            return fromConfig;

        return Environment.GetEnvironmentVariable(key);
    }
}

/// Manages email accounts, per-book scenario templates, {{Token}} interpolation, and sent outbox history.
public sealed class EmailService : IEmailService
{
    static readonly Regex TokenRegex = new(@"\{\{\s*([A-Za-z0-9_.-]+)\s*\}\}", RegexOptions.Compiled);

    readonly IMailSender _sender;
    readonly AccessControlService _access;
    readonly MultiBookManager _books;
    readonly object _gate = new();

    readonly List<EmailAccount> _accounts = [];
    readonly Dictionary<(int BookId, EmailScenario Scenario), EmailScenarioMapping> _scenarios = new();
    readonly List<SentEmailRecord> _outbox = [];
    int _nextAccountId = 1;
    int _nextOutboxId = 1;

    public EmailService(IMailSender sender, AccessControlService access, MultiBookManager books)
    {
        _sender = sender;
        _access = access;
        _books = books;

        // Seed built-in DEFAULT account (no SMTP host configured -> safe local outbox mode)
        _accounts.Add(new EmailAccount
        {
            Id = _nextAccountId++,
            Code = "DEFAULT",
            DisplayName = "Ledgerline Finance Mailer",
            FromAddress = "noreply@ledgerline.local",
            SmtpHost = "",
            SmtpPort = 587,
            UseSsl = true,
            Username = "",
            SecretKeyName = "SMTP_DEFAULT_PASSWORD",
            IsDefault = true,
            Active = true
        });
    }

    public IReadOnlyList<EmailAccount> ListAccounts(int actorUserId)
    {
        _access.RequirePermission(actorUserId, null, Permissions.SettingsRead);
        lock (_gate)
        {
            return _accounts
                .OrderByDescending(a => a.IsDefault)
                .ThenBy(a => a.Code, StringComparer.OrdinalIgnoreCase)
                .Select(CloneAccount)
                .ToList();
        }
    }

    public EmailAccount UpsertAccount(int actorUserId, UpsertEmailAccountReq req)
    {
        var actor = _access.RequireActiveUser(actorUserId);
        _access.RequirePermission(actorUserId, null, Permissions.SettingsManage);

        var code = NormalizeCode(req.Code, "发件账户代码");
        var displayName = string.IsNullOrWhiteSpace(req.DisplayName) ? code : req.DisplayName.Trim();
        var fromAddress = NormalizeEmail(req.FromAddress, "发件人地址");
        var port = req.SmtpPort is > 0 and <= 65535 ? req.SmtpPort : throw new ArgumentException("SMTP 端口必须在 1 ~ 65535 之间");

        EmailAccount saved;
        bool isNew;
        lock (_gate)
        {
            var existing = _accounts.FirstOrDefault(a => a.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
            isNew = existing == null;
            if (existing == null)
            {
                existing = new EmailAccount { Id = _nextAccountId++, Code = code };
                _accounts.Add(existing);
            }

            existing.DisplayName = displayName;
            existing.FromAddress = fromAddress;
            existing.SmtpHost = req.SmtpHost?.Trim() ?? "";
            existing.SmtpPort = port;
            existing.UseSsl = req.UseSsl;
            existing.Username = req.Username?.Trim() ?? "";
            existing.SecretKeyName = req.SecretKeyName?.Trim() ?? "";
            existing.Active = req.Active;

            if (req.IsDefault)
            {
                foreach (var a in _accounts) a.IsDefault = false;
                existing.IsDefault = true;
            }
            else if (!_accounts.Any(a => a.IsDefault && a.Active))
            {
                existing.IsDefault = existing.Active;
            }

            saved = CloneAccount(existing);
        }

        _access.Log(actor, null, isNew ? "mail.account.created" : "mail.account.updated", saved.Code,
            $"{(isNew ? "新增" : "更新")}邮件账户 {saved.Code}（{saved.FromAddress}，默认={saved.IsDefault}，启用={saved.Active}）", true, null);
        return saved;
    }

    public bool DeleteAccount(int actorUserId, int accountId)
    {
        var actor = _access.RequireActiveUser(actorUserId);
        _access.RequirePermission(actorUserId, null, Permissions.SettingsManage);

        string removedCode;
        lock (_gate)
        {
            var acc = _accounts.FirstOrDefault(a => a.Id == accountId)
                ?? throw new NotFoundDomainException($"邮件账户不存在：#{accountId}");

            if (_accounts.Count <= 1)
                throw new ArgumentException("系统至少需要保留一个邮件账户");

            removedCode = acc.Code;
            _accounts.Remove(acc);

            if (acc.IsDefault)
            {
                var nextDefault = _accounts.FirstOrDefault(a => a.Active) ?? _accounts[0];
                nextDefault.IsDefault = true;
            }
        }

        _access.Log(actor, null, "mail.account.deleted", removedCode, $"删除邮件账户 #{accountId}（{removedCode}）", true, null);
        return true;
    }

    public IReadOnlyList<EmailScenarioMapping> ListScenarios(int actorUserId, int bookId)
    {
        _access.RequirePermission(actorUserId, bookId, Permissions.SettingsRead);
        RequireBook(bookId);

        lock (_gate)
        {
            var result = new List<EmailScenarioMapping>();
            foreach (var scenario in Enum.GetValues<EmailScenario>())
            {
                if (_scenarios.TryGetValue((bookId, scenario), out var custom))
                    result.Add(CloneScenario(custom));
                else
                    result.Add(BuildDefaultScenario(bookId, scenario));
            }
            return result;
        }
    }

    public EmailScenarioMapping UpsertScenario(int actorUserId, int bookId, UpsertEmailScenarioReq req)
    {
        var actor = _access.RequireActiveUser(actorUserId);
        _access.RequirePermission(actorUserId, bookId, Permissions.SettingsManage);
        var book = RequireBook(bookId);

        var accountCode = NormalizeCode(req.AccountCode, "发件账户代码");
        var subject = string.IsNullOrWhiteSpace(req.SubjectTemplate)
            ? throw new ArgumentException("邮件主题模板不能为空")
            : req.SubjectTemplate.Trim();
        var body = string.IsNullOrWhiteSpace(req.BodyTemplate)
            ? throw new ArgumentException("邮件正文模板不能为空")
            : req.BodyTemplate;

        EmailScenarioMapping saved;
        lock (_gate)
        {
            if (!_accounts.Any(a => a.Code.Equals(accountCode, StringComparison.OrdinalIgnoreCase)))
                throw new NotFoundDomainException($"找不到邮件账户：{accountCode}");

            var mapping = new EmailScenarioMapping
            {
                BookId = bookId,
                Scenario = req.Scenario,
                AccountCode = accountCode,
                SubjectTemplate = subject,
                BodyTemplate = body,
                Active = req.Active
            };
            _scenarios[(bookId, req.Scenario)] = mapping;
            saved = CloneScenario(mapping);
        }

        _access.Log(actor, bookId, "mail.scenario.updated", $"{book.Code}:{req.Scenario}",
            $"更新账套 {book.Code} 邮件场景 {req.Scenario}（账户={saved.AccountCode}，启用={saved.Active}）", true, null);
        return saved;
    }

    public async Task<SentEmailRecord> SendByScenarioAsync(
        int actorUserId,
        int bookId,
        EmailScenario scenario,
        List<string> to,
        Dictionary<string, string>? tokens = null,
        List<EmailAttachment>? attachments = null,
        List<string>? cc = null,
        CancellationToken ct = default)
    {
        var actor = _access.RequireActiveUser(actorUserId);
        RequireSendPermission(actorUserId, bookId, scenario);
        var book = RequireBook(bookId);

        var recipients = NormalizeRecipients(to, required: true);
        var ccList = NormalizeRecipients(cc ?? [], required: false);

        EmailScenarioMapping mapping;
        EmailAccount account;
        lock (_gate)
        {
            mapping = _scenarios.TryGetValue((bookId, scenario), out var custom)
                ? CloneScenario(custom)
                : BuildDefaultScenario(bookId, scenario);

            if (!mapping.Active)
                throw new ArgumentException($"邮件场景 {scenario} 在当前账套已停用");

            var found = _accounts.FirstOrDefault(a => a.Active && a.Code.Equals(mapping.AccountCode, StringComparison.OrdinalIgnoreCase))
                        ?? _accounts.FirstOrDefault(a => a.Active && a.IsDefault)
                        ?? _accounts.FirstOrDefault(a => a.Active)
                        ?? throw new ArgumentException("没有可用的启用状态邮件账户");
            account = CloneAccount(found);
        }

        var mergedTokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["CompanyName"] = book.Name,
            ["BookCode"] = book.Code,
            ["Currency"] = book.Currency,
            ["Date"] = DateTime.UtcNow.ToString("yyyy-MM-dd"),
            ["Actor"] = actor.DisplayName
        };
        if (tokens != null)
        {
            foreach (var kv in tokens)
                mergedTokens[kv.Key] = kv.Value ?? "";
        }

        var renderedSubject = Interpolate(mapping.SubjectTemplate, mergedTokens, htmlEncode: false);
        var renderedBody = Interpolate(mapping.BodyTemplate, mergedTokens, htmlEncode: true);

        var msg = new EmailMessage(
            From: account.FromAddress,
            To: recipients,
            Cc: ccList,
            Subject: renderedSubject,
            HtmlBody: renderedBody,
            Attachments: attachments,
            Scenario: scenario.ToString(),
            BookId: bookId);

        string status;
        string? error = null;
        try
        {
            var outcome = await _sender.SendAsync(account, msg, ct);
            status = string.IsNullOrWhiteSpace(outcome.Status) ? "Sent" : outcome.Status;
            error = outcome.Error;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            status = "Failed";
            error = ex.Message;
        }

        var attNames = attachments?.Select(a => a.FileName).ToList() ?? [];
        SentEmailRecord record;
        lock (_gate)
        {
            record = new SentEmailRecord(
                Id: _nextOutboxId++,
                BookId: bookId,
                Scenario: scenario.ToString(),
                AccountCode: account.Code,
                From: account.FromAddress,
                To: recipients,
                Subject: renderedSubject,
                Status: status,
                Error: error,
                SentAtUtc: DateTime.UtcNow,
                AttachmentNames: attNames);
            _outbox.Add(record);
            if (_outbox.Count > 5000)
                _outbox.RemoveRange(0, _outbox.Count - 5000);
        }

        _access.Log(actor, bookId, "mail.sent", $"{book.Code}:{scenario}",
            $"发送邮件 [{scenario}] 至 {string.Join(", ", recipients)}，状态={status}{(error == null ? "" : $"，错误={error}")}",
            !status.Equals("Failed", StringComparison.OrdinalIgnoreCase), null);

        return record;
    }

    public IReadOnlyList<SentEmailRecord> ListOutbox(int actorUserId, int? bookId = null, int limit = 100)
    {
        _access.RequirePermission(actorUserId, bookId, Permissions.SettingsRead);
        if (bookId is int bid)
            RequireBook(bid);

        var take = Math.Clamp(limit, 1, 500);
        lock (_gate)
        {
            IEnumerable<SentEmailRecord> query = _outbox;
            if (bookId is int filterBookId)
                query = query.Where(r => r.BookId == filterBookId);

            return query
                .OrderByDescending(r => r.SentAtUtc)
                .ThenByDescending(r => r.Id)
                .Take(take)
                .ToList();
        }
    }

    // ---------- Helpers ----------

    BookRecord RequireBook(int bookId) =>
        _books.FindRecord(bookId) ?? throw new NotFoundDomainException($"账套不存在：#{bookId}");

    void RequireSendPermission(int actorUserId, int bookId, EmailScenario scenario)
    {
        if (scenario is EmailScenario.SalesInvoice or EmailScenario.CustomerStatement or EmailScenario.Reminder)
        {
            if (!_access.HasPermission(actorUserId, bookId, Permissions.ArWrite) &&
                !_access.HasPermission(actorUserId, bookId, Permissions.SettingsManage))
            {
                throw new ForbiddenDomainException($"缺少所需权限：{Permissions.ArWrite}", Permissions.ArWrite);
            }
            return;
        }

        if (scenario == EmailScenario.ApprovalRequest)
        {
            if (!_access.HasPermission(actorUserId, bookId, Permissions.GlPost) &&
                !_access.HasPermission(actorUserId, bookId, Permissions.SettingsManage))
            {
                throw new ForbiddenDomainException($"缺少所需权限：{Permissions.GlPost}", Permissions.GlPost);
            }
            return;
        }

        _access.RequirePermission(actorUserId, bookId, Permissions.SettingsManage);
    }

    static string NormalizeCode(string? raw, string label)
    {
        var code = raw?.Trim().ToUpperInvariant() ?? "";
        if (code == "") throw new ArgumentException($"{label}不能为空");
        return code;
    }

    static string NormalizeEmail(string? raw, string label)
    {
        var email = raw?.Trim() ?? "";
        if (email == "" || !email.Contains('@'))
            throw new ArgumentException($"{label}格式不正确：{raw}");
        return email;
    }

    static List<string> NormalizeRecipients(IEnumerable<string> rawList, bool required)
    {
        var list = rawList
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var email in list)
        {
            if (!email.Contains('@'))
                throw new ArgumentException($"无效的收件邮箱地址：{email}");
        }

        if (required && list.Count == 0)
            throw new ArgumentException("至少需要填写一个收件人邮箱");

        return list;
    }

    static string Interpolate(string template, Dictionary<string, string> tokens, bool htmlEncode)
    {
        return TokenRegex.Replace(template, m =>
        {
            var key = m.Groups[1].Value;
            if (!tokens.TryGetValue(key, out var val))
                return m.Value;
            return htmlEncode ? WebUtility.HtmlEncode(val) : val;
        });
    }

    static EmailAccount CloneAccount(EmailAccount a) => new()
    {
        Id = a.Id,
        Code = a.Code,
        DisplayName = a.DisplayName,
        FromAddress = a.FromAddress,
        SmtpHost = a.SmtpHost,
        SmtpPort = a.SmtpPort,
        UseSsl = a.UseSsl,
        Username = a.Username,
        SecretKeyName = a.SecretKeyName,
        IsDefault = a.IsDefault,
        Active = a.Active
    };

    static EmailScenarioMapping CloneScenario(EmailScenarioMapping s) => new()
    {
        BookId = s.BookId,
        Scenario = s.Scenario,
        AccountCode = s.AccountCode,
        SubjectTemplate = s.SubjectTemplate,
        BodyTemplate = s.BodyTemplate,
        Active = s.Active
    };

    static EmailScenarioMapping BuildDefaultScenario(int bookId, EmailScenario scenario) => scenario switch
    {
        EmailScenario.SalesInvoice => new EmailScenarioMapping
        {
            BookId = bookId,
            Scenario = scenario,
            AccountCode = "DEFAULT",
            SubjectTemplate = "[{{CompanyName}}] 销售发票 / Sales Invoice {{DocNo}}",
            BodyTemplate = "<div style=\"font-family:sans-serif;line-height:1.6\">"
                           + "<h3>销售发票通知 / Sales Invoice</h3>"
                           + "<p>尊敬的 {{CustomerName}} / Dear {{CustomerName}},</p>"
                           + "<p>附上发票 <strong>{{DocNo}}</strong>，金额 <strong>{{Currency}} {{Amount}}</strong>，到期日 <strong>{{DueDate}}</strong>。</p>"
                           + "<p>Please find attached Invoice <strong>{{DocNo}}</strong> for <strong>{{Currency}} {{Amount}}</strong>, due on <strong>{{DueDate}}</strong>.</p>"
                           + "<p style=\"color:#64748b\">{{CompanyName}} ({{BookCode}})</p></div>",
            Active = true
        },
        EmailScenario.CustomerStatement => new EmailScenarioMapping
        {
            BookId = bookId,
            Scenario = scenario,
            AccountCode = "DEFAULT",
            SubjectTemplate = "[{{CompanyName}}] 客户对账单 / Customer Statement ({{Period}})",
            BodyTemplate = "<div style=\"font-family:sans-serif;line-height:1.6\">"
                           + "<h3>客户对账单 / Customer Statement</h3>"
                           + "<p>尊敬的 {{CustomerName}} / Dear {{CustomerName}},</p>"
                           + "<p>截至 {{Date}}（期间 {{Period}}），您的期末余额为 <strong>{{Currency}} {{Balance}}</strong>，请查收明细对账单。</p>"
                           + "<p>Your statement for period {{Period}} shows a closing balance of <strong>{{Currency}} {{Balance}}</strong>.</p>"
                           + "<p style=\"color:#64748b\">{{CompanyName}} ({{BookCode}})</p></div>",
            Active = true
        },
        EmailScenario.Reminder => new EmailScenarioMapping
        {
            BookId = bookId,
            Scenario = scenario,
            AccountCode = "DEFAULT",
            SubjectTemplate = "[{{CompanyName}}] 逾期账款催款通知 / Payment Reminder {{DocNo}}",
            BodyTemplate = "<div style=\"font-family:sans-serif;line-height:1.6\">"
                           + "<h3>逾期付款提醒 / Payment Reminder</h3>"
                           + "<p>尊敬的 {{CustomerName}} / Dear {{CustomerName}},</p>"
                           + "<p>单据 <strong>{{DocNo}}</strong> 已于 <strong>{{DueDate}}</strong> 到期，尚欠金额 <strong>{{Currency}} {{OverdueAmount}}</strong>，请尽快安排付款。</p>"
                           + "<p>Invoice <strong>{{DocNo}}</strong> was due on <strong>{{DueDate}}</strong> with an overdue balance of <strong>{{Currency}} {{OverdueAmount}}</strong>. Please arrange settlement promptly.</p>"
                           + "<p style=\"color:#64748b\">{{CompanyName}} ({{BookCode}})</p></div>",
            Active = true
        },
        EmailScenario.ApprovalRequest => new EmailScenarioMapping
        {
            BookId = bookId,
            Scenario = scenario,
            AccountCode = "DEFAULT",
            SubjectTemplate = "[{{CompanyName}}] 待审批提醒 / Approval Required: {{DocNo}}",
            BodyTemplate = "<div style=\"font-family:sans-serif;line-height:1.6\">"
                           + "<h3>单据审批请求 / Approval Request</h3>"
                           + "<p>单据 <strong>{{DocNo}}</strong>（金额 {{Currency}} {{Amount}}）由 {{Requester}} 提交，请登录系统审批。</p>"
                           + "<p>Document <strong>{{DocNo}}</strong> ({{Currency}} {{Amount}}) submitted by {{Requester}} is awaiting your approval.</p>"
                           + "<p style=\"color:#64748b\">{{CompanyName}} ({{BookCode}})</p></div>",
            Active = true
        },
        EmailScenario.BackupAlert => new EmailScenarioMapping
        {
            BookId = bookId,
            Scenario = scenario,
            AccountCode = "DEFAULT",
            SubjectTemplate = "[{{CompanyName}}] 账套备份通知 / Backup Alert ({{BookCode}})",
            BodyTemplate = "<div style=\"font-family:sans-serif;line-height:1.6\">"
                           + "<h3>账套备份状态 / Backup Notification</h3>"
                           + "<p>账套 <strong>{{BookCode}}</strong>（{{CompanyName}}）备份状态：<strong>{{Status}}</strong>，时间：{{Date}}。</p>"
                           + "<p>Backup status for book <strong>{{BookCode}}</strong>: <strong>{{Status}}</strong>. {{Message}}</p></div>",
            Active = true
        },
        EmailScenario.PasswordReset => new EmailScenarioMapping
        {
            BookId = bookId,
            Scenario = scenario,
            AccountCode = "DEFAULT",
            SubjectTemplate = "[{{CompanyName}}] 密码重置通知 / Password Reset",
            BodyTemplate = "<div style=\"font-family:sans-serif;line-height:1.6\">"
                           + "<h3>密码重置 / Password Reset</h3>"
                           + "<p>您的账号重置验证码 / 链接：<strong>{{ResetToken}}</strong>（有效期 {{ExpiresMinutes}} 分钟）。</p>"
                           + "<p>Use reset code <strong>{{ResetToken}}</strong> within {{ExpiresMinutes}} minutes.</p></div>",
            Active = true
        },
        _ => new EmailScenarioMapping
        {
            BookId = bookId,
            Scenario = EmailScenario.General,
            AccountCode = "DEFAULT",
            SubjectTemplate = "[{{CompanyName}}] {{Subject}}",
            BodyTemplate = "<div style=\"font-family:sans-serif;line-height:1.6\"><p>{{Message}}</p>"
                           + "<p style=\"color:#64748b\">{{CompanyName}} ({{BookCode}})</p></div>",
            Active = true
        }
    };
}
