from __future__ import annotations

import unittest
from collections.abc import Generator
from decimal import Decimal

from fastapi.testclient import TestClient
from sqlalchemy import create_engine
from sqlalchemy.orm import Session, sessionmaker
from sqlalchemy.pool import StaticPool

from app.infra.db import Base, attach_sqlite_pragmas, get_db
from app.main import app


class GlPeriodsAndClosingTest(unittest.TestCase):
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
                "allow_posting_to": "2027-12-31",
            },
        )
        self.cash_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "10100", "name": "Cash", "income_balance": "balance_sheet"},
        ).json()["id"]
        self.re_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "32000", "name": "Retained Earnings", "income_balance": "balance_sheet"},
        ).json()["id"]
        self.rev_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "40100", "name": "Sales Revenue", "income_balance": "income_statement"},
        ).json()["id"]
        self.exp_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "50100", "name": "Rent Expense", "income_balance": "income_statement"},
        ).json()["id"]

    def tearDown(self) -> None:
        app.dependency_overrides.clear()
        self.engine.dispose()

    def _post_voucher(self, voucher_no: str, posting_date: str, lines: list[dict[str, object]]) -> int:
        v = self.client.post(
            "/api/v1/gl/vouchers",
            json={"voucher_no": voucher_no, "posting_date": posting_date, "lines": lines},
        )
        self.assertEqual(v.status_code, 201, v.text)
        p = self.client.post(
            f"/api/v1/gl/vouchers/{v.json()['id']}/post",
            json={"user_id": "cfo", "creation_date": posting_date},
        )
        self.assertEqual(p.status_code, 200, p.text)
        return p.json()["transaction_no"]

    def test_fiscal_year_close_and_income_statement_closing(self) -> None:
        # 1. Create 12 monthly periods for 2026 & 2027
        p2026 = self.client.post("/api/v1/gl/periods/fiscal-year", json={"fiscal_year": 2026})
        self.assertEqual(p2026.status_code, 201, p2026.text)
        self.assertEqual(len(p2026.json()), 12)
        self.assertTrue(p2026.json()[0]["new_fiscal_year"])
        self.assertEqual(p2026.json()[-1]["end_date"], "2026-12-31")

        p2027 = self.client.post("/api/v1/gl/periods/fiscal-year", json={"fiscal_year": 2027})
        self.assertEqual(p2027.status_code, 201, p2027.text)

        # Cannot close 2027 while 2026 is still open
        self.assertEqual(self.client.post("/api/v1/gl/periods/2027/close").status_code, 422)

        # 2. Post 2026 revenue (25,000) and rent expense (3,500) -> net income = 21,500
        self._post_voucher(
            "JV-2026-REV",
            "2026-06-15",
            [
                {"account_id": self.cash_id, "amount": "25000.00"},
                {"account_id": self.rev_id, "amount": "-25000.00"},
            ],
        )
        self._post_voucher(
            "JV-2026-EXP",
            "2026-09-01",
            [
                {"account_id": self.exp_id, "amount": "3500.00"},
                {"account_id": self.cash_id, "amount": "-3500.00"},
            ],
        )

        # Cannot run Close Income Statement before closing fiscal year 2026
        early_close = self.client.post(
            "/api/v1/gl/closing/close-income-statement",
            json={
                "fiscal_year": 2026,
                "retained_earnings_account_id": self.re_id,
                "voucher_no": "CLS-2026",
                "user_id": "cfo",
            },
        )
        self.assertEqual(early_close.status_code, 422)

        # 3. Close fiscal year 2026
        closed = self.client.post("/api/v1/gl/periods/2026/close")
        self.assertEqual(closed.status_code, 200, closed.text)
        self.assertTrue(all(p["closed"] and p["date_locked"] for p in closed.json()))

        # Normal voucher into closed 2026 period is now rejected
        late_v = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "voucher_no": "JV-LATE",
                "posting_date": "2026-10-01",
                "lines": [
                    {"account_id": self.exp_id, "amount": "100.00"},
                    {"account_id": self.cash_id, "amount": "-100.00"},
                ],
            },
        ).json()
        self.assertEqual(
            self.client.post(
                f"/api/v1/gl/vouchers/{late_v['id']}/post", json={"user_id": "cfo"}
            ).status_code,
            422,
        )

        # 4. Run Close Income Statement (draft first -> inspect -> post)
        cls_res = self.client.post(
            "/api/v1/gl/closing/close-income-statement",
            json={
                "fiscal_year": 2026,
                "retained_earnings_account_id": self.re_id,
                "voucher_no": "CLS-2026",
                "user_id": "cfo",
                "auto_post": False,
            },
        )
        self.assertEqual(cls_res.status_code, 200, cls_res.text)
        cls_body = cls_res.json()
        self.assertEqual(Decimal(cls_body["net_income"]), Decimal("21500.00"))
        self.assertEqual(cls_body["closed_account_count"], 2)
        self.assertEqual(cls_body["voucher"]["status"], "draft")
        self.assertTrue(cls_body["voucher"]["is_closing_entry"])
        self.assertEqual(cls_body["voucher"]["source_code"], "CLSINCOME")
        self.assertEqual(len(cls_body["voucher"]["lines"]), 3)

        # Post the closing voucher (allowed even though 2026 is closed because is_closing_entry=True)
        vid = cls_body["voucher"]["id"]
        post_cls = self.client.post(
            f"/api/v1/gl/vouchers/{vid}/post",
            json={"user_id": "cfo", "creation_date": "2026-12-31"},
        )
        self.assertEqual(post_cls.status_code, 200, post_cls.text)
        self.assertEqual(post_cls.json()["voucher"]["status"], "posted")

        # 5. Verify 2026 full-year Trial Balance (default exclude_closing_entries=True) preserves P&L!
        tb_2026 = self.client.get(
            "/api/v1/gl/reports/trial-balance",
            params={"from_date": "2026-01-01", "to_date": "2026-12-31"},
        ).json()
        self.assertTrue(tb_2026["is_balanced"])
        rows_2026 = {r["account_code"]: r for r in tb_2026["rows"]}
        self.assertEqual(Decimal(rows_2026["40100"]["closing_balance"]), Decimal("-25000.00"))
        self.assertEqual(Decimal(rows_2026["50100"]["closing_balance"]), Decimal("3500.00"))
        self.assertNotIn("32000", rows_2026)

        # 6. Verify 2027 Jan Trial Balance opening carries net profit into Retained Earnings & zeros P&L!
        tb_2027 = self.client.get(
            "/api/v1/gl/reports/trial-balance",
            params={"from_date": "2027-01-01", "to_date": "2027-01-31"},
        ).json()
        self.assertTrue(tb_2027["is_balanced"])
        rows_2027 = {r["account_code"]: r for r in tb_2027["rows"]}
        self.assertEqual(Decimal(rows_2027["10100"]["opening_balance"]), Decimal("21500.00"))
        self.assertEqual(Decimal(rows_2027["32000"]["opening_balance"]), Decimal("-21500.00"))
        self.assertNotIn("40100", rows_2027)
        self.assertNotIn("50100", rows_2027)

        # 7. Running Close Income Statement again finds 0 remaining P&L balance
        cls_again = self.client.post(
            "/api/v1/gl/closing/close-income-statement",
            json={
                "fiscal_year": 2026,
                "retained_earnings_account_id": self.re_id,
                "voucher_no": "CLS-2026-2",
                "user_id": "cfo",
            },
        )
        self.assertEqual(cls_again.status_code, 422)
