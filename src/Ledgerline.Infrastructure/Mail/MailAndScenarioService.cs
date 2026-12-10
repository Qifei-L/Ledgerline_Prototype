using System.Net;
using System.Net.Mail;
using System.Text;
using System.Text.RegularExpressions;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Microsoft.Extensions.Configuration;

namespace Ledgerline.Infrastructure.Mail;

public sealed record DispatchedEmail(string AccountCode, EmailMessage Message, DateTime DispatchedAtUtc);

/// Where the outbox is kept: append-only, keeping at most the latest keep mails. In memory by default; in postgres mode replaced by tables of the management database.
public interface IOutboxMailStore
{
    void Add(DispatchedEmail mail, int keep);
    IReadOnlyList<DispatchedEmail> List();
}

public sealed class MemoryOutboxMailStore : IOutboxMailStore
{
    readonly object _gate = new();
    readonly List<DispatchedEmail> _items = [];

    public void Add(DispatchedEmail mail, int keep)
    {
        lock (_gate)
        {
            _items.Add(mail);
            if (_items.Count > keep)
                _items.RemoveRange(0, _items.Count - keep);
        }
    }

    public IReadOnlyList<DispatchedEmail> List()
    {
        lock (_gate) return _items.ToList();
    }
}

/// Safe development mail sender that records deliveries in memory without contacting any external SMTP server.
public sealed class InMemoryOutboxMailSender : IMailSender
{
    readonly IOutboxMailStore _store;

    public InMemoryOutboxMailSender(IOutboxMailStore? store = null)
    {
        _store = store ?? new MemoryOutboxMailStore();
    }

    public IReadOnlyList<DispatchedEmail> Dispatched => _store.List();

    public Task<MailSendOutcome> SendAsync(EmailAccount account, EmailMessage message, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (message.To.Count == 0)
            return Task.FromResult(new MailSendOutcome("Failed", L.T("The recipient list cannot be empty")));

        _store.Add(new DispatchedEmail(account.Code, message, DateTime.UtcNow), 2000);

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
            return new MailSendOutcome("Failed", L.T("The recipient list cannot be empty"));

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
