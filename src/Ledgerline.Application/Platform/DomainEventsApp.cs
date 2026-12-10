using System.Text.Json;
using Ledgerline.Domain.Platform;

namespace Ledgerline.Application.Platform;

public sealed record PublishDomainEventReq(
    string EventType,
    int? BookId = null,
    string? EntityType = null,
    string? EntityId = null,
    string? PayloadJson = null);

/// 领域事件总线的应用层入口：查询和手动发布事件都在这里查用户和权限，API 只转发。
/// 不指定账套时只要求是有效用户；指定账套时要求该账套的 books:read。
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
