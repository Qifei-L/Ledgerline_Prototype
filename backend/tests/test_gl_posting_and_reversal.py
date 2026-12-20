from __future__ import annotations

import unittest
from collections.abc import Generator
from decimal import Decimal

from fastapi.testclient import TestClient
from sqlalchemy import create_engine
from sqlalchemy.orm import Session, sessionmaker
from sqlalchemy.pool import StaticPool

from app.core.primitives import ConflictError
from app.core.state_machine import POSTABLE_DOCUMENT_SM, DocumentStatus
from app.infra.db import Base, attach_sqlite_pragmas, get_db
from app.main import app


class GlVoucherPostingAndReversalTest(unittest.TestCase):
    def setUp(self) -> None:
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

        self.client.put(
            "/api/v1/gl/setup",
            json={
                "lcy_code": "USD",
                "amount_rounding_precision": "0.01",
                "allow_posting_from": "2026-01-01",
                "allow_posting_to": "2026-12-31",
                "lock_date": "2025-12-31",
            },
        )
        self.cash_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "10100", "name": "Cash", "income_balance": "balance_sheet"},
        ).json()["id"]
        self.rev_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "40100", "name": "Sales Revenue", "income_balance": "income_statement"},
        ).json()["id"]
        self.ar_ctrl_id = self.client.post(
            "/api/v1/gl/accounts",
            json={
                "code": "11200",
                "name": "AR Control",
                "income_balance": "balance_sheet",
                "direct_posting": False,
            },
        ).json()["id"]

    def tearDown(self) -> None:
        app.dependency_overrides.clear()
        self.engine.dispose()

    def test_core_state_machine_transitions(self) -> None:
        self.assertTrue(POSTABLE_DOCUMENT_SM.is_editable(DocumentStatus.DRAFT))
        self.assertFalse(POSTABLE_DOCUMENT_SM.is_editable(DocumentStatus.POSTED))
        self.assertTrue(
            POSTABLE_DOCUMENT_SM.can_transition(DocumentStatus.DRAFT, DocumentStatus.POSTED)
        )
        self.assertTrue(
            POSTABLE_DOCUMENT_SM.can_transition(DocumentStatus.DRAFT, DocumentStatus.VOIDED)
        )
        self.assertTrue(
            POSTABLE_DOCUMENT_SM.can_transition(DocumentStatus.POSTED, DocumentStatus.REVERSED)
        )
        with self.assertRaises(ConflictError):
            POSTABLE_DOCUMENT_SM.require_transition(DocumentStatus.VOIDED, DocumentStatus.POSTED)
        with self.assertRaises(ConflictError):
            POSTABLE_DOCUMENT_SM.require_transition(DocumentStatus.REVERSED, DocumentStatus.POSTED)

    def test_preview_post_lock_and_storno_reversal(self) -> None:
        v = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "voucher_no": "JV-2026-0001",
                "posting_date": "2026-02-15",
                "description": "Cash Sale",
                "created_by": "alice",
                "lines": [
                    {"account_id": self.cash_id, "amount": "1250.50"},
                    {"account_id": self.rev_id, "amount": "-1250.50"},
                ],
            },
        )
        self.assertEqual(v.status_code, 201, v.text)
        voucher = v.json()
        vid = voucher["id"]
        self.assertEqual(voucher["status"], "draft")
        self.assertEqual([l["line_no"] for l in voucher["lines"]], [10000, 20000])

        # Preview does not mutate DB or status
        preview = self.client.post(f"/api/v1/gl/vouchers/{vid}/preview")
        self.assertEqual(preview.status_code, 200, preview.text)
        self.assertEqual(Decimal(preview.json()["total_debit"]), Decimal("1250.50"))
        self.assertEqual(len(self.client.get("/api/v1/gl/entries").json()), 0)

        # Post transitions draft -> posted and retains voucher lines read-only
        posted = self.client.post(
            f"/api/v1/gl/vouchers/{vid}/post",
            json={"user_id": "alice", "creation_date": "2026-02-15"},
        )
        self.assertEqual(posted.status_code, 200, posted.text)
        body = posted.json()
        tx_no = body["transaction_no"]
        self.assertEqual(body["voucher"]["status"], "posted")
        self.assertEqual(body["voucher"]["posted_transaction_no"], tx_no)
        self.assertEqual(len(body["voucher"]["lines"]), 2)
        self.assertEqual(body["gl_register"]["from_entry_no"], 1)
        self.assertEqual(body["gl_register"]["to_entry_no"], 2)

        # Posted voucher is strictly locked against edit, add line, void, or re-post
        self.assertEqual(
            self.client.patch(f"/api/v1/gl/vouchers/{vid}", json={"description": "Hack"}).status_code,
            409,
        )
        self.assertEqual(
            self.client.post(
                f"/api/v1/gl/vouchers/{vid}/lines",
                json={"account_id": self.cash_id, "amount": "10.00"},
            ).status_code,
            409,
        )
        self.assertEqual(self.client.post(f"/api/v1/gl/vouchers/{vid}/void").status_code, 409)
        self.assertEqual(
            self.client.post(f"/api/v1/gl/vouchers/{vid}/post", json={"user_id": "alice"}).status_code,
            409,
        )

        # Storno reversal flips voucher status posted -> reversed
        rev = self.client.post(
            f"/api/v1/gl/transactions/{tx_no}/reverse",
            json={
                "reversal_date": "2026-02-16",
                "use_correction": True,
                "user_id": "bob",
                "reason_code": "ERR",
            },
        )
        self.assertEqual(rev.status_code, 200, rev.text)
        rev_body = rev.json()
        self.assertEqual(rev_body["voucher"]["status"], "reversed")
        self.assertEqual(Decimal(rev_body["entries"][0]["debit_amount"]), Decimal("-1250.50"))
        self.assertEqual(Decimal(rev_body["entries"][1]["credit_amount"]), Decimal("-1250.50"))

        # Second reversal rejected
        rev2 = self.client.post(
            f"/api/v1/gl/transactions/{tx_no}/reverse",
            json={"reversal_date": "2026-02-16", "use_correction": True, "user_id": "bob"},
        )
        self.assertEqual(rev2.status_code, 409)

    def test_void_voucher_and_validation_guards(self) -> None:
        # Unbalanced voucher fails to post, remains draft, can be edited or voided
        v = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "voucher_no": "JV-BAD-1",
                "posting_date": "2026-03-01",
                "lines": [{"account_id": self.cash_id, "amount": "100.00"}],
            },
        ).json()
        vid = v["id"]
        self.assertEqual(
            self.client.post(f"/api/v1/gl/vouchers/{vid}/post", json={"user_id": "u"}).status_code,
            422,
        )

        # Void transitions draft -> voided, then locked
        voided = self.client.post(f"/api/v1/gl/vouchers/{vid}/void")
        self.assertEqual(voided.status_code, 200)
        self.assertEqual(voided.json()["status"], "voided")
        self.assertEqual(
            self.client.post(f"/api/v1/gl/vouchers/{vid}/post", json={"user_id": "u"}).status_code,
            409,
        )

        # Direct posting guard on control account
        v2 = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "voucher_no": "JV-CTRL-1",
                "posting_date": "2026-03-01",
                "lines": [
                    {"account_id": self.ar_ctrl_id, "amount": "50.00"},
                    {"account_id": self.rev_id, "amount": "-50.00"},
                ],
            },
        ).json()
        self.assertEqual(
            self.client.post(f"/api/v1/gl/vouchers/{v2['id']}/post", json={"user_id": "u"}).status_code,
            422,
        )


    def test_reverse_voucher_shortcut_endpoint(self) -> None:
        v = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "voucher_no": "JV-SHORTCUT-1",
                "posting_date": "2026-04-01",
                "description": "Shortcut Reversal Test",
                "lines": [
                    {"account_id": self.cash_id, "amount": "500.00"},
                    {"account_id": self.rev_id, "amount": "-500.00"},
                ],
            },
        ).json()
        vid = v["id"]

        # Draft voucher cannot be reversed (409)
        self.assertEqual(
            self.client.post(
                f"/api/v1/gl/vouchers/{vid}/reverse",
                json={"reversal_date": "2026-04-02", "use_correction": True, "user_id": "cfo"},
            ).status_code,
            409,
        )

        # Post then reverse directly by voucher_id
        self.assertEqual(
            self.client.post(f"/api/v1/gl/vouchers/{vid}/post", json={"user_id": "cfo"}).status_code,
            200,
        )
        rev = self.client.post(
            f"/api/v1/gl/vouchers/{vid}/reverse",
            json={"reversal_date": "2026-04-02", "use_correction": True, "user_id": "cfo"},
        )
        self.assertEqual(rev.status_code, 200, rev.text)
        self.assertEqual(rev.json()["voucher"]["status"], "reversed")
        self.assertEqual(Decimal(rev.json()["entries"][0]["debit_amount"]), Decimal("-500.00"))
