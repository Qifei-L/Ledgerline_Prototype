using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace Ledgerline.Api;

public static class PlatformSetup
{
    /// Initializes platform seed data, activates event subscribers & telemetry, and enables auth middleware.
    public static WebApplication UseLedgerlinePlatform(this WebApplication app)
    {
        app.Services.GetRequiredService<PlatformSeeder>().EnsureSeeded();
        // Eagerly activate DomainEventBus subscribers (Notifications + Webhooks)
        _ = app.Services.GetRequiredService<INotificationService>();
        _ = app.Services.GetRequiredService<IWebhookService>();
        app.UseLedgerlineTelemetry();
        app.UseAuthentication();
        app.UseAuthorization();
        return app;
    }
}
