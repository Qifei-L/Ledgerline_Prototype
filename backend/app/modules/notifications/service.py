from __future__ import annotations

from datetime import datetime, timezone

from sqlalchemy import func, select, update
from sqlalchemy.orm import Session

from app.core.primitives import NotFoundError
from app.infra.events import DomainEvent, EventType, event_bus, stage_event
from app.modules.notifications.models import Notification
from app.modules.notifications.schemas import NotificationCreate

_EVENT_TITLES: dict[EventType, str] = {
    EventType.DOCUMENT_POSTED: "凭证已过账",
    EventType.DOCUMENT_REVERSED: "分录已冲销",
    EventType.PERIOD_UPDATED: "会计期间状态已变更",
    EventType.FISCAL_YEAR_CLOSED: "财年已关账",
    EventType.INCOME_STATEMENT_CLOSED: "年末损益已结转",
    EventType.FX_REVALUED: "期末外币重估已执行",
}

_SUBSCRIBED_TYPES: set[EventType] = set(_EVENT_TITLES.keys())


def create_notification(
    db: Session,
    payload: NotificationCreate,
    *,
    emit_event: bool = True,
) -> Notification:
    notif = Notification(
        user_id=payload.user_id.strip(),
        event_type=payload.event_type.strip(),
        title=payload.title.strip(),
        body=payload.body.strip(),
        record_kind=payload.record_kind,
        record_id=payload.record_id,
        route_hint=payload.route_hint,
    )
    db.add(notif)
    db.flush()
    db.refresh(notif)

    if emit_event:
        stage_event(
            db,
            DomainEvent(
                event_type=EventType.NOTIFICATION_CREATED,
                domain="notifications",
                actor=notif.user_id,
                summary=notif.title,
                record_kind=notif.record_kind,
                record_id=notif.record_id,
                route_hint=notif.route_hint,
                payload={"notification_id": notif.id, "user_id": notif.user_id},
            ),
        )
    return notif


def list_notifications(
    db: Session,
    *,
    user_id: str | None = None,
    unread_only: bool = False,
    limit: int = 50,
) -> list[Notification]:
    stmt = select(Notification)
    if user_id is not None and user_id.strip():
        stmt = stmt.where(Notification.user_id == user_id.strip())
    if unread_only:
        stmt = stmt.where(Notification.read_at.is_(None))
    stmt = stmt.order_by(Notification.id.desc()).limit(max(1, min(limit, 200)))
    return list(db.execute(stmt).scalars().all())


def get_unread_count(db: Session, *, user_id: str | None = None) -> int:
    stmt = select(func.count(Notification.id)).where(Notification.read_at.is_(None))
    if user_id is not None and user_id.strip():
        stmt = stmt.where(Notification.user_id == user_id.strip())
    return int(db.execute(stmt).scalar_one())


def mark_as_read(db: Session, notification_id: int) -> Notification:
    notif = db.get(Notification, notification_id)
    if notif is None:
        raise NotFoundError(f"通知 ID {notification_id} 不存在")
    if notif.read_at is None:
        notif.read_at = datetime.now(timezone.utc)
        db.flush()
        db.refresh(notif)
    return notif


def mark_all_as_read(db: Session, *, user_id: str | None = None) -> int:
    now = datetime.now(timezone.utc)
    stmt = update(Notification).where(Notification.read_at.is_(None)).values(read_at=now)
    if user_id is not None and user_id.strip():
        stmt = stmt.where(Notification.user_id == user_id.strip())
    result = db.execute(stmt)
    db.flush()
    return int(result.rowcount or 0)


def _handle_domain_event_in_tx(db: Session, ev: DomainEvent) -> None:
    """将总账等业务模块的领域事件自动落库为站内通知（与业务在同一事务内原子提交）。"""
    title = _EVENT_TITLES.get(ev.event_type)
    if title is None:
        return
    create_notification(
        db,
        NotificationCreate(
            user_id=ev.actor or "system",
            event_type=ev.event_type.value,
            title=title,
            body=ev.summary,
            record_kind=ev.record_kind,
            record_id=ev.record_id,
            route_hint=ev.route_hint,
        ),
        emit_event=False,
    )


def register_event_listeners() -> None:
    """幂等注册事件监听器：将站内通知模块挂载到全局 EventBus，业务模块对其完全无感知。"""
    event_bus.subscribe_in_tx(_handle_domain_event_in_tx, event_types=_SUBSCRIBED_TYPES)
