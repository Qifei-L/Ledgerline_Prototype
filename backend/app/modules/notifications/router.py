from __future__ import annotations

import asyncio
from collections.abc import AsyncIterator

from fastapi import APIRouter, Depends, Query
from fastapi.responses import StreamingResponse
from sqlalchemy.orm import Session

from app.infra.db import get_db
from app.infra.events import DomainEvent, EventType, event_bus
from app.modules.notifications import service
from app.modules.notifications.schemas import (
    MarkAllReadOut,
    NotificationOut,
    UnreadCountOut,
)

router = APIRouter(prefix="/api/v1", tags=["Events & Notifications"])


# --- Domain Events (Recent & Live SSE Stream) ---


@router.get("/events/recent", response_model=list[DomainEvent])
def list_recent_events(
    event_type: EventType | None = None,
    domain: str | None = None,
    limit: int = Query(default=50, ge=1, le=200),
) -> list[DomainEvent]:
    return event_bus.recent_events(event_type=event_type, domain=domain, limit=limit)


@router.get("/events/stream")
async def stream_events(
    event_type: EventType | None = None,
    max_events: int | None = Query(default=None, ge=1, le=1000, description="可选最大推送条数（便于测试或短连接）"),
    heartbeat_seconds: float = Query(default=15.0, ge=0.05, le=60.0),
) -> StreamingResponse:
    """对外 SSE 实时事件流（text/event-stream），前端连接后实时接收过账、冲销、关账等事件。"""

    async def _gen() -> AsyncIterator[str]:
        sent = 0
        async with event_bus.subscribe_sse() as queue:
            yield ": connected\n\n"
            while True:
                try:
                    ev = await asyncio.wait_for(queue.get(), timeout=heartbeat_seconds)
                except asyncio.TimeoutError:
                    yield ": keepalive\n\n"
                    if max_events is not None:
                        break
                    continue

                if event_type is not None and ev.event_type != event_type:
                    continue

                yield f"id: {ev.event_id}\nevent: {ev.event_type.value}\ndata: {ev.model_dump_json()}\n\n"
                sent += 1
                if max_events is not None and sent >= max_events:
                    break

    return StreamingResponse(
        _gen(),
        media_type="text/event-stream",
        headers={
            "Cache-Control": "no-cache",
            "Connection": "keep-alive",
            "X-Accel-Buffering": "no",
        },
    )


# --- Persistent User Notifications (Read & Acknowledge Only) ---


@router.get("/notifications", response_model=list[NotificationOut])
def list_notifications(
    user_id: str | None = None,
    unread_only: bool = False,
    limit: int = Query(default=50, ge=1, le=200),
    db: Session = Depends(get_db),
) -> list[NotificationOut]:
    rows = service.list_notifications(db, user_id=user_id, unread_only=unread_only, limit=limit)
    return [NotificationOut.model_validate(r) for r in rows]


@router.get("/notifications/unread-count", response_model=UnreadCountOut)
def get_unread_count(
    user_id: str | None = None,
    db: Session = Depends(get_db),
) -> UnreadCountOut:
    return UnreadCountOut(
        user_id=user_id,
        unread_count=service.get_unread_count(db, user_id=user_id),
    )


@router.post("/notifications/read-all", response_model=MarkAllReadOut)
def mark_all_read(
    user_id: str | None = None,
    db: Session = Depends(get_db),
) -> MarkAllReadOut:
    updated = service.mark_all_as_read(db, user_id=user_id)
    return MarkAllReadOut(user_id=user_id, updated_count=updated)


@router.post("/notifications/{notification_id}/read", response_model=NotificationOut)
def mark_read(
    notification_id: int,
    db: Session = Depends(get_db),
) -> NotificationOut:
    return NotificationOut.model_validate(service.mark_as_read(db, notification_id))
