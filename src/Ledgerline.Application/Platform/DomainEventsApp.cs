using System.Text.Json;
using Ledgerline.Domain.Platform;

namespace Ledgerline.Application.Platform;

public sealed record PublishDomainEventReq(
    string EventType,
    int? BookId = null,
    string? EntityType = null,
    string? EntityId = null,
    string? PayloadJson = null);

/// The application-layer entry of the domain event bus: queries and manual publishing of events both check user and permissions here, and the API only forwards.
/// When no book is specified only a valid user is required; when a book is specified, books:read of that book is required.
public sealed class DomainEventsApp(AccessControlService access, IDomainEventBus eventBus)
{
    public IReadOnlyList<DomainEvent> Recent(int userId, int? bookId, string? eventTypePrefix, int? limit)
    {
        access.RequireActiveUser(userId);
        if (bookId is int bid)
            access.RequirePermission(userId, bid, Permissions.BooksRead);
        return eventBus.QueryRecent(bookId, eventTypePrefix, limit ?? 100);
    }

    public DomainEvent Publish(int userId, int? routeBookId, PublishDomainEventReq req)
    {
        access.RequireActiveUser(userId);

        var eventType = AccessControlService.NormalizeRequired(req.EventType, L.T("Event type (EventType)"));
        var targetBookId = req.BookId ?? routeBookId;
        if (targetBookId is int bid)
            access.RequirePermission(userId, bid, Permissions.BooksRead);

        var payloadJson = string.IsNullOrWhiteSpace(req.PayloadJson) ? "{}" : req.PayloadJson.Trim();
        try
        {
            using var _ = JsonDocument.Parse(payloadJson);
        }
        catch (JsonException ex)
        {
            throw new ArgumentException(L.T("PayloadJson is not valid JSON: {0}", ex.Message));
        }

        return eventBus.Publish(new DomainEvent
        {
            EventType = eventType,
            BookId = targetBookId,
            EntityType = req.EntityType?.Trim() ?? "",
            EntityId = req.EntityId?.Trim() ?? "",
            PayloadJson = payloadJson,
            ActorUserId = userId,
            OccurredAtUtc = DateTime.UtcNow
        });
    }
}
