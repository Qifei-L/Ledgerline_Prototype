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


class GlReportsTest(unittest.TestCase):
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
            },
        )
        self.cash_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "10100", "name": "Cash", "income_balance": "balance_sheet"},
        ).json()["id"]
        self.equity_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "30100", "name": "Share Capital", "income_balance": "balance_sheet"},
        ).json()["id"]
        self.exp_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "50100", "name": "Rent Expense", "income_balance": "income_statement"},
        ).json()["id"]

    def tearDown(self) -> None:
        app.dependency_overrides.clear()
        self.engine.dispose()

    def _post_voucher(self, voucher_no: str, posting_date: str, lines: list[dict[str, object]]) -> dict:
        v = self.client.post(
            "/api/v1/gl/vouchers",
            json={"voucher_no": voucher_no, "posting_date": posting_date, "lines": lines},
        )
        self.assertEqual(v.status_code, 201, v.text)
        p = self.client.post(
            f"/api/v1/gl/vouchers/{v.json()['id']}/post",
            json={"user_id": "tester", "creation_date": posting_date},
        )
        self.assertEqual(p.status_code, 200, p.text)
        return p.json()

    def test_trial_balance_account_ledger_and_find_entries(self) -> None:
        self._post_voucher(
            "JV-OPEN",
            "2026-01-05",
            [
                {"account_id": self.cash_id, "description": "Capital Injection", "amount": "10000.00"},
                {"account_id": self.equity_id, "description": "Capital Injection", "amount": "-10000.00"},
            ],
        )
        self._post_voucher(
            "JV-RENT1",
            "2026-02-10",
            [
                {"account_id": self.exp_id, "description": "Feb Rent", "amount": "1200.00"},
                {"account_id": self.cash_id, "description": "Feb Rent", "amount": "-1200.00"},
            ],
        )
        dup = self._post_voucher(
            "JV-RENT2",
            "2026-02-11",
            [
                {"account_id": self.exp_id, "description": "Duplicate Rent", "amount": "1200.00"},
                {"account_id": self.cash_id, "description": "Duplicate Rent", "amount": "-1200.00"},
            ],
        )
        rev = self.client.post(
            f"/api/v1/gl/transactions/{dup['transaction_no']}/reverse",
            json={"reversal_date": "2026-02-12", "use_correction": True, "user_id": "tester"},
        )
        self.assertEqual(rev.status_code, 200, rev.text)

        tb = self.client.get(
            "/api/v1/gl/reports/trial-balance",
            params={"from_date": "2026-02-01", "to_date": "2026-02-28"},
        ).json()
        self.assertTrue(tb["is_balanced"])
        self.assertEqual(Decimal(tb["total_period_debit"]), Decimal("1200.00"))
        self.assertEqual(Decimal(tb["total_period_credit"]), Decimal("1200.00"))

        ledger = self.client.get(
            f"/api/v1/gl/reports/account-ledger/{self.cash_id}",
            params={"from_date": "2026-02-01", "to_date": "2026-02-28"},
        ).json()
        self.assertEqual(Decimal(ledger["opening_balance"]), Decimal("10000.00"))
        self.assertEqual(Decimal(ledger["closing_balance"]), Decimal("8800.00"))
        self.assertEqual(len(ledger["lines"]), 3)

        found = self.client.get(
            "/api/v1/gl/reports/find-entries",
            params={"document_no": "JV-RENT2"},
        ).json()
        self.assertEqual(found["entry_count"], 4)
        self.assertEqual(len(found["registers"]), 2)
