from __future__ import annotations

import asyncio
from collections import deque
from collections.abc import AsyncIterator, Callable
from contextlib import asynccontextmanager
from datetime import datetime, timezone
from enum import Enum
import threading
from typing import Any
from uuid import uuid4

from pydantic import BaseModel, Field
from sqlalchemy import event as sa_event
from sqlalchemy.orm import Session


class EventType(str, Enum):
    DOCUMENT_POSTED = "document_posted"
    DOCUMENT_REVERSED = "document_reversed"
    PERIOD_UPDATED = "period_updated"
    FISCAL_YEAR_CLOSED = "fiscal_year_closed"
    INCOME_STATEMENT_CLOSED = "income_statement_closed"
    FX_REVALUED = "fx_revalued"
    NOTIFICATION_CREATED = "notification_created"


class DomainEvent(BaseModel):
    """强类型跨模块领域事件，各业务模块只需发布事件，彻底解耦通知/审计/SSE 推送。"""

    event_id: str = Field(default_factory=lambda: uuid4().hex)
    event_type: EventType
    domain: str
    occurred_at: datetime = Field(default_factory=lambda: datetime.now(timezone.utc))
    actor: str = "system"
    summary: str
    record_kind: str | None = None
    record_id: str | None = None
    route_hint: str | None = None
    payload: dict[str, Any] = Field(default_factory=dict)


InTxHandler = Callable[[Session, DomainEvent], None]
PostCommitHandler = Callable[[DomainEvent], None]


class EventBus:
    """
    轻量级进程内事件总线：
    - subscribe_in_tx: 在数据库事务提交前同步执行（适合站内通知、审计日志等需与业务原子落库的订阅者）；
    - subscribe_post_commit: 仅在数据库事务真正提交后执行（适合外部回调、缓存失效）；
    - subscribe_sse: 桥接 FastAPI 同步路由线程池与异步 SSE 推送流，支持多客户端实时订阅。
    """

    def __init__(self, history_size: int = 200) -> None:
        self._lock = threading.Lock()
        self._in_tx_handlers: list[tuple[frozenset[EventType] | None, InTxHandler]] = []
        self._post_commit_handlers: list[tuple[frozenset[EventType] | None, PostCommitHandler]] = []
        self._sse_subscribers: set[tuple[asyncio.AbstractEventLoop, asyncio.Queue[DomainEvent]]] = set()
        self._recent: deque[DomainEvent] = deque(maxlen=history_size)

    def subscribe_in_tx(
        self,
        handler: InTxHandler,
        *,
        event_types: set[EventType] | None = None,
    ) -> None:
        key = frozenset(event_types) if event_types is not None else None
        with self._lock:
            if any(h is handler for _, h in self._in_tx_handlers):
                return
            self._in_tx_handlers.append((key, handler))

    def subscribe_post_commit(
        self,
        handler: PostCommitHandler,
        *,
        event_types: set[EventType] | None = None,
    ) -> None:
        key = frozenset(event_types) if event_types is not None else None
        with self._lock:
            if any(h is handler for _, h in self._post_commit_handlers):
                return
            self._post_commit_handlers.append((key, handler))

    def dispatch_in_tx(self, db: Session, ev: DomainEvent) -> None:
        with self._lock:
            handlers = list(self._in_tx_handlers)
        for allowed, handler in handlers:
            if allowed is None or ev.event_type in allowed:
                handler(db, ev)

    def publish(self, ev: DomainEvent) -> None:
        with self._lock:
            self._recent.append(ev)
            handlers = list(self._post_commit_handlers)
            sse_subs = list(self._sse_subscribers)

        for allowed, handler in handlers:
            if allowed is None or ev.event_type in allowed:
                handler(ev)

        for loop, queue in sse_subs:
            if loop.is_closed():
                continue
            loop.call_soon_threadsafe(self._safe_put, queue, ev)

    @staticmethod
    def _safe_put(queue: asyncio.Queue[DomainEvent], ev: DomainEvent) -> None:
        if queue.full():
            try:
                queue.get_nowait()
            except asyncio.QueueEmpty:
                pass
        try:
            queue.put_nowait(ev)
        except asyncio.QueueFull:
            pass

    @asynccontextmanager
    async def subscribe_sse(self, maxsize: int = 128) -> AsyncIterator[asyncio.Queue[DomainEvent]]:
        loop = asyncio.get_running_loop()
        queue: asyncio.Queue[DomainEvent] = asyncio.Queue(maxsize=maxsize)
        entry = (loop, queue)
        with self._lock:
            self._sse_subscribers.add(entry)
        try:
            yield queue
        finally:
            with self._lock:
                self._sse_subscribers.discard(entry)

    def recent_events(
        self,
        *,
        event_type: EventType | None = None,
        domain: str | None = None,
        limit: int = 50,
    ) -> list[DomainEvent]:
        with self._lock:
            items = list(self._recent)
        if event_type is not None:
            items = [e for e in items if e.event_type == event_type]
        if domain is not None:
            norm = domain.strip().lower()
            items = [e for e in items if e.domain.lower() == norm]
        items.reverse()
        return items[: max(1, min(limit, 200))]

    def clear_recent(self) -> None:
        with self._lock:
            self._recent.clear()


event_bus = EventBus()


# ---------------------------------------------------------------------------
# 事务级事件暂存与提交后安全派发（回滚自动丢弃，绝不产生脏通知）
# ---------------------------------------------------------------------------

_STAGED_KEY = "_ledgerline_staged_events"
_COMMITTED_KEY = "_ledgerline_committed_events"


def stage_event(db: Session, ev: DomainEvent) -> None:
    """在当前数据库事务内暂存事件：提交前触发原子订阅者，提交后才对外广播。"""
    db.info.setdefault(_STAGED_KEY, []).append(ev)


@sa_event.listens_for(Session, "before_commit")
def _on_before_commit(session: Session) -> None:
    committed: list[DomainEvent] = session.info.setdefault(_COMMITTED_KEY, [])
    # 循环消费暂存队列，允许事务内订阅者（如站内通知）继续产出派生事件，并限制轮次防死循环
    rounds = 0
    while session.info.get(_STAGED_KEY) and rounds < 8:
        rounds += 1
        batch: list[DomainEvent] = session.info.pop(_STAGED_KEY)
        for ev in batch:
            committed.append(ev)
            event_bus.dispatch_in_tx(session, ev)


@sa_event.listens_for(Session, "after_commit")
def _on_after_commit(session: Session) -> None:
    committed: list[DomainEvent] = session.info.pop(_COMMITTED_KEY, [])
    session.info.pop(_STAGED_KEY, None)
    for ev in committed:
        event_bus.publish(ev)


@sa_event.listens_for(Session, "after_rollback")
def _on_after_rollback(session: Session) -> None:
    session.info.pop(_STAGED_KEY, None)
    session.info.pop(_COMMITTED_KEY, None)
