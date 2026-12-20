from __future__ import annotations

import threading
import time
import unittest
from collections.abc import Generator

from fastapi.testclient import TestClient
from sqlalchemy import create_engine
from sqlalchemy.orm import Session, sessionmaker
from sqlalchemy.pool import StaticPool

from app.infra.db import Base, attach_sqlite_pragmas, get_db
from app.infra.events import DomainEvent, EventType, event_bus, stage_event
from app.main import app
from app.modules.notifications import create_notification
from app.modules.notifications.schemas import NotificationCreate


class EventsAndNotificationsTest(unittest.TestCase):
    """验证事件总线解耦、事务回滚防脏事件、自动站内通知落库与 SSE 实时推流。"""

    def setUp(self) -> None:
        event_bus.clear_recent()
        self.engine = create_engine(
            "sqlite://",
            connect_args={"check_same_thread": False},
            poolclass=StaticPool,
        )
        attach_sqlite_pragmas(self.engine)
        Base.metadata.create_all(self.engine)
        self.SessionTesting = sessionmaker(
            bind=self.engine, autoflush=False, autocommit=False, expire_on_commit=False
        )

        def override_get_db() -> Generator[Session, None, None]:
            db = self.SessionTesting()
            try:
                yield db
                db.commit()
            except Exception:
                db.rollback()
                raise
            finally:
                db.close()

        app.dependency_overrides[get_db] = override_get_db
        self.client = TestClient(app)

    def tearDown(self) -> None:
        app.dependency_overrides.clear()
        self.engine.dispose()
        event_bus.clear_recent()

    def test_gl_post_and_reverse_emit_events_and_auto_notifications(self) -> None:
        self.client.put("/api/v1/gl/setup", json={"lcy_code": "USD"})
        cash_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "10100", "name": "Cash", "income_balance": "balance_sheet"},
        ).json()["id"]
        rev_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "40100", "name": "Revenue", "income_balance": "income_statement"},
        ).json()["id"]

        v = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "voucher_no": "JV-EVT-1",
                "posting_date": "2026-03-01",
                "lines": [
                    {"account_id": cash_id, "amount": "500.00"},
                    {"account_id": rev_id, "amount": "-500.00"},
                ],
            },
        ).json()
        vid = v["id"]

        # 过账 -> 自动触发 document_posted 事件 + 站内通知
        post_resp = self.client.post(f"/api/v1/gl/vouchers/{vid}/post", json={"user_id": "alice"})
        self.assertEqual(post_resp.status_code, 200)

        recent = self.client.get("/api/v1/events/recent", params={"domain": "gl"}).json()
        self.assertEqual(len(recent), 1)
        self.assertEqual(recent[0]["event_type"], "document_posted")
        self.assertEqual(recent[0]["actor"], "alice")
        self.assertEqual(recent[0]["route_hint"], f"/gl/vouchers/{vid}")

        # 站内通知已自动落库，未读数 = 1
        unread = self.client.get("/api/v1/notifications/unread-count", params={"user_id": "alice"}).json()
        self.assertEqual(unread["unread_count"], 1)
        notifs = self.client.get("/api/v1/notifications", params={"user_id": "alice"}).json()
        self.assertEqual(len(notifs), 1)
        self.assertEqual(notifs[0]["event_type"], "document_posted")
        self.assertEqual(notifs[0]["route_hint"], f"/gl/vouchers/{vid}")

        # 冲销 -> 再触发 document_reversed 事件 + 第二条通知
        rev_resp = self.client.post(
            f"/api/v1/gl/vouchers/{vid}/reverse",
            json={"reversal_date": "2026-03-02", "use_correction": True, "user_id": "alice"},
        )
        self.assertEqual(rev_resp.status_code, 200)
        self.assertEqual(
            self.client.get("/api/v1/notifications/unread-count", params={"user_id": "alice"}).json()["unread_count"],
            2,
        )

        # 单条标已读 + 全部标已读
        first_id = notifs[0]["id"]
        r1 = self.client.post(f"/api/v1/notifications/{first_id}/read")
        self.assertEqual(r1.status_code, 200)
        self.assertIsNotNone(r1.json()["read_at"])
        self.assertEqual(
            self.client.get(
                "/api/v1/notifications", params={"user_id": "alice", "unread_only": True}
            ).json().__len__(),
            1,
        )

        r_all = self.client.post("/api/v1/notifications/read-all", params={"user_id": "alice"})
        self.assertEqual(r_all.status_code, 200)
        self.assertEqual(r_all.json()["updated_count"], 1)
        self.assertEqual(
            self.client.get("/api/v1/notifications/unread-count", params={"user_id": "alice"}).json()["unread_count"],
            0,
        )

    def test_rolled_back_transaction_never_emits_events_or_notifications(self) -> None:
        db = self.SessionTesting()
        try:
            stage_event(
                db,
                DomainEvent(
                    event_type=EventType.DOCUMENT_POSTED,
                    domain="gl",
                    actor="bob",
                    summary="should be discarded on rollback",
                ),
            )
            db.rollback()
        finally:
            db.close()

        self.assertEqual(len(event_bus.recent_events()), 0)
        self.assertEqual(
            self.client.get("/api/v1/notifications", params={"user_id": "bob"}).json(), []
        )

    def test_internal_notification_and_sse_live_stream(self) -> None:
        # 外部 HTTP 不得伪造系统通知（POST /api/v1/notifications 已移除）
        self.assertEqual(
            self.client.post(
                "/api/v1/notifications",
                json={"user_id": "cfo", "title": "fake"},
            ).status_code,
            405,
        )

        # 后台线程在 SSE 连上后通过后端内部契约 create_notification 发送通知，验证实时 SSE 推送
        def _trigger() -> None:
            time.sleep(0.08)
            with self.SessionTesting() as db:
                create_notification(
                    db,
                    NotificationCreate(
                        user_id="cfo",
                        title="月结提醒",
                        body="请在周五前完成 3 月结账",
                        route_hint="/gl/periods",
                    ),
                )
                db.commit()

        t = threading.Thread(target=_trigger, daemon=True)
        t.start()

        with self.client.stream(
            "GET",
            "/api/v1/events/stream",
            params={"max_events": 1, "heartbeat_seconds": 2.0},
        ) as resp:
            self.assertEqual(resp.status_code, 200)
            self.assertIn("text/event-stream", resp.headers["content-type"])
            body = "".join(resp.iter_text())

        t.join(timeout=2.0)
        self.assertIn(": connected", body)
        self.assertIn("event: notification_created", body)
        self.assertIn("月结提醒", body)
