using System.Net;
using System.Net.Mail;
using System.Text;
using System.Text.RegularExpressions;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Microsoft.Extensions.Configuration;

namespace Ledgerline.Application.Platform;

/// Manages email accounts, per-book scenario templates, {{Token}} interpolation, and sent outbox history.
/// Only does the technical work: permissions and audit are in the application layer InfraIoApp.
public sealed class EmailService : IEmailService
{
    static readonly Regex TokenRegex = new(@"\{\{\s*([A-Za-z0-9_.-]+)\s*\}\}", RegexOptions.Compiled);

    readonly IMailSender _sender;
    readonly MultiBookManager _books;
    readonly object _gate = new();

    /// Where sender accounts, the book's scenario templates and sent records are kept: in memory by default; in postgres mode it switches to database tables.
    readonly IEmailStore _store;

    public EmailService(IMailSender sender, MultiBookManager books, IEmailStore? store = null)
    {
        _sender = sender;
        _books = books;
        _store = store ?? throw new ArgumentNullException(nameof(store));

        // Seed built-in DEFAULT account (no SMTP host configured -> safe local outbox mode)
        // If the database already has accounts (restart in postgres mode) they are not added again, otherwise what the administrator changed would be overwritten and what was deleted would come back.
        if (_store.Accounts().Count == 0)
        {
            _store.ApplyAccounts([new EmailAccount
            {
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
            }]);
        }
    }

    public IReadOnlyList<EmailAccount> ListAccounts()
    {
        lock (_gate)
        {
            return _store.Accounts()
                .OrderByDescending(a => a.IsDefault)
                .ThenBy(a => a.Code, StringComparer.OrdinalIgnoreCase)
                .Select(CloneAccount)
                .ToList();
        }
    }

    public EmailAccountUpsertResult UpsertAccount(UpsertEmailAccountReq req)
    {
        var code = NormalizeCode(req.Code, L.T("Sender account code"));
        var displayName = string.IsNullOrWhiteSpace(req.DisplayName) ? code : req.DisplayName.Trim();
        var fromAddress = NormalizeEmail(req.FromAddress, L.T("Sender address"));
        var port = req.SmtpPort is > 0 and <= 65535 ? req.SmtpPort : throw new ArgumentException(L.T("The SMTP port must be between 1 and 65535"));

        EmailAccount saved;
        bool isNew;
        lock (_gate)
        {
            var accounts = _store.Accounts();
            var existing = accounts.FirstOrDefault(a => a.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
            isNew = existing == null;
            if (existing == null)
            {
                existing = new EmailAccount { Code = code };
                accounts.Add(existing);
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
                foreach (var a in accounts) a.IsDefault = false;
                existing.IsDefault = true;
            }
            else if (!accounts.Any(a => a.IsDefault && a.Active))
            {
                existing.IsDefault = existing.Active;
            }

            _store.ApplyAccounts(accounts);
            saved = CloneAccount(existing);
        }

        return new EmailAccountUpsertResult(saved, isNew);
    }

    public string DeleteAccount(int accountId)
    {
        string removedCode;
        lock (_gate)
        {
            var accounts = _store.Accounts();
            var acc = accounts.FirstOrDefault(a => a.Id == accountId)
                ?? throw new NotFoundDomainException(L.T("Mail account does not exist: #{0}", accountId));

            if (accounts.Count <= 1)
                throw new ArgumentException(L.T("The system must keep at least one mail account"));

            removedCode = acc.Code;
            accounts.Remove(acc);

            // Deleting an account and changing the default account are in the same transaction
            var changed = new List<EmailAccount>();
            if (acc.IsDefault)
            {
                var nextDefault = accounts.FirstOrDefault(a => a.Active) ?? accounts[0];
                nextDefault.IsDefault = true;
                changed.Add(nextDefault);
            }
            _store.ApplyAccounts(changed, accountId);
        }

        return removedCode;
    }

    public IReadOnlyList<EmailScenarioMapping> ListScenarios(int bookId)
    {
        RequireBook(bookId);

        lock (_gate)
        {
            var custom = _store.Scenarios(bookId).ToDictionary(s => s.Scenario);
            var result = new List<EmailScenarioMapping>();
            foreach (var scenario in Enum.GetValues<EmailScenario>())
            {
                if (custom.TryGetValue(scenario, out var own))
                    result.Add(CloneScenario(own));
                else
                    result.Add(BuildDefaultScenario(bookId, scenario));
            }
            return result;
        }
    }

    public EmailScenarioMapping UpsertScenario(int bookId, UpsertEmailScenarioReq req)
    {
        RequireBook(bookId);

        var accountCode = NormalizeCode(req.AccountCode, L.T("Sender account code"));
        var subject = string.IsNullOrWhiteSpace(req.SubjectTemplate)
            ? throw new ArgumentException(L.T("The mail subject template cannot be empty"))
            : req.SubjectTemplate.Trim();
        var body = string.IsNullOrWhiteSpace(req.BodyTemplate)
            ? throw new ArgumentException(L.T("The mail body template cannot be empty"))
            : req.BodyTemplate;

        EmailScenarioMapping saved;
        lock (_gate)
        {
            if (!_store.Accounts().Any(a => a.Code.Equals(accountCode, StringComparison.OrdinalIgnoreCase)))
                throw new NotFoundDomainException(L.T("Mail account not found: {0}", accountCode));

            var mapping = new EmailScenarioMapping
            {
                BookId = bookId,
                Scenario = req.Scenario,
                AccountCode = accountCode,
                SubjectTemplate = subject,
                BodyTemplate = body,
                Active = req.Active
            };
            _store.PutScenario(mapping);
            saved = CloneScenario(mapping);
        }

        return saved;
    }

    public async Task<SentEmailRecord> SendByScenarioAsync(
        string actorName,
        int bookId,
        EmailScenario scenario,
        List<string> to,
        Dictionary<string, string>? tokens = null,
        List<EmailAttachment>? attachments = null,
        List<string>? cc = null,
        CancellationToken ct = default)
    {
        var book = RequireBook(bookId);

        var recipients = NormalizeRecipients(to, required: true);
        var ccList = NormalizeRecipients(cc ?? [], required: false);

        EmailScenarioMapping mapping;
        EmailAccount account;
        lock (_gate)
        {
            mapping = _store.Scenarios(bookId).FirstOrDefault(s => s.Scenario == scenario) is { } custom
                ? CloneScenario(custom)
                : BuildDefaultScenario(bookId, scenario);

            if (!mapping.Active)
                throw new ArgumentException(L.T("Mail scenario {0} is deactivated in the current book", scenario));

            var accounts = _store.Accounts();
            var found = accounts.FirstOrDefault(a => a.Active && a.Code.Equals(mapping.AccountCode, StringComparison.OrdinalIgnoreCase))
                        ?? accounts.FirstOrDefault(a => a.Active && a.IsDefault)
                        ?? accounts.FirstOrDefault(a => a.Active)
                        ?? throw new ArgumentException(L.T("There is no enabled mail account"));
            account = CloneAccount(found);
        }

        var mergedTokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["CompanyName"] = book.Name,
            ["BookCode"] = book.Code,
            ["Currency"] = book.Currency,
            ["Date"] = DateTime.UtcNow.ToString("yyyy-MM-dd"),
            ["Actor"] = actorName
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
            record = _store.AddSent(new SentEmailRecord(
                Id: 0,
                BookId: bookId,
                Scenario: scenario.ToString(),
                AccountCode: account.Code,
                From: account.FromAddress,
                To: recipients,
                Subject: renderedSubject,
                Status: status,
                Error: error,
                SentAtUtc: DateTime.UtcNow,
                AttachmentNames: attNames), 5000);
        }

        return record;
    }

    public IReadOnlyList<SentEmailRecord> ListOutbox(int? bookId = null, int limit = 100)
    {
        if (bookId is int bid)
            RequireBook(bid);

        var take = Math.Clamp(limit, 1, 500);
        lock (_gate)
            return _store.ListSent(bookId, take);
    }

    // ---------- Helpers ----------

    BookRecord RequireBook(int bookId) =>
        _books.FindRecord(bookId) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));

    static string NormalizeCode(string? raw, string label)
    {
        var code = raw?.Trim().ToUpperInvariant() ?? "";
        if (code == "") throw new ArgumentException(L.T("{0} cannot be empty", label));
        return code;
    }

    static string NormalizeEmail(string? raw, string label)
    {
        var email = raw?.Trim() ?? "";
        if (email == "" || !email.Contains('@'))
            throw new ArgumentException(L.T("The format of {0} is incorrect: {1}", label, raw));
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
                throw new ArgumentException(L.T("Invalid recipient email address: {0}", email));
        }

        if (required && list.Count == 0)
            throw new ArgumentException(L.T("At least one recipient email address is required"));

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
            SubjectTemplate = L.T("[{{CompanyName}}] Sales invoice {{DocNo}}"),
            BodyTemplate = L.T("<div style=\"font-family:sans-serif;line-height:1.6\"><h3>Sales invoice</h3><p>Dear {{CustomerName}},</p><p>Please find attached Invoice <strong>{{DocNo}}</strong> for <strong>{{Currency}} {{Amount}}</strong>, due on <strong>{{DueDate}}</strong>.</p><p style=\"color:#64748b\">{{CompanyName}} ({{BookCode}})</p></div>"),
            Active = true
        },
        EmailScenario.CustomerStatement => new EmailScenarioMapping
        {
            BookId = bookId,
            Scenario = scenario,
            AccountCode = "DEFAULT",
            SubjectTemplate = L.T("[{{CompanyName}}] Customer statement ({{Period}})"),
            BodyTemplate = L.T("<div style=\"font-family:sans-serif;line-height:1.6\"><h3>Customer statement</h3><p>Dear {{CustomerName}},</p><p>Your statement for period {{Period}} (as of {{Date}}) shows a closing balance of <strong>{{Currency}} {{Balance}}</strong>.</p><p style=\"color:#64748b\">{{CompanyName}} ({{BookCode}})</p></div>"),
            Active = true
        },
        EmailScenario.Reminder => new EmailScenarioMapping
        {
            BookId = bookId,
            Scenario = scenario,
            AccountCode = "DEFAULT",
            SubjectTemplate = L.T("[{{CompanyName}}] Payment reminder {{DocNo}}"),
            BodyTemplate = L.T("<div style=\"font-family:sans-serif;line-height:1.6\"><h3>Payment reminder</h3><p>Dear {{CustomerName}},</p><p>Invoice <strong>{{DocNo}}</strong> was due on <strong>{{DueDate}}</strong> with an overdue balance of <strong>{{Currency}} {{OverdueAmount}}</strong>. Please arrange settlement promptly.</p><p style=\"color:#64748b\">{{CompanyName}} ({{BookCode}})</p></div>"),
            Active = true
        },
        EmailScenario.ApprovalRequest => new EmailScenarioMapping
        {
            BookId = bookId,
            Scenario = scenario,
            AccountCode = "DEFAULT",
            SubjectTemplate = L.T("[{{CompanyName}}] Approval required: {{DocNo}}"),
            BodyTemplate = L.T("<div style=\"font-family:sans-serif;line-height:1.6\"><h3>Approval request</h3><p>Document <strong>{{DocNo}}</strong> ({{Currency}} {{Amount}}) submitted by {{Requester}} is awaiting your approval. Sign in to approve it.</p><p style=\"color:#64748b\">{{CompanyName}} ({{BookCode}})</p></div>"),
            Active = true
        },
        EmailScenario.BackupAlert => new EmailScenarioMapping
        {
            BookId = bookId,
            Scenario = scenario,
            AccountCode = "DEFAULT",
            SubjectTemplate = L.T("[{{CompanyName}}] Backup alert ({{BookCode}})"),
            BodyTemplate = L.T("<div style=\"font-family:sans-serif;line-height:1.6\"><h3>Backup notification</h3><p>Backup status for book <strong>{{BookCode}}</strong> ({{CompanyName}}): <strong>{{Status}}</strong>, time: {{Date}}. {{Message}}</p></div>"),
            Active = true
        },
        EmailScenario.PasswordReset => new EmailScenarioMapping
        {
            BookId = bookId,
            Scenario = scenario,
            AccountCode = "DEFAULT",
            SubjectTemplate = L.T("[{{CompanyName}}] Password reset"),
            BodyTemplate = L.T("<div style=\"font-family:sans-serif;line-height:1.6\"><h3>Password reset</h3><p>Your reset code/link: <strong>{{ResetToken}}</strong> (valid for {{ExpiresMinutes}} minutes).</p></div>"),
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

