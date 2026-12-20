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
from app.modules.gl import resolve_dimension_set


class GlDimensionsTest(unittest.TestCase):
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
        self.exp_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "50100", "name": "Travel Expense", "income_balance": "income_statement"},
        ).json()["id"]

    def tearDown(self) -> None:
        app.dependency_overrides.clear()
        self.engine.dispose()

    def test_dimension_set_dedup_mandatory_rule_and_report_slicing(self) -> None:
        # 1. Create DEPT & PROJ dimensions and values
        dept = self.client.post(
            "/api/v1/gl/dimensions", json={"code": "dept", "name": "Department"}
        ).json()
        proj = self.client.post(
            "/api/v1/gl/dimensions", json={"code": "proj", "name": "Project"}
        ).json()

        self.client.post(
            f"/api/v1/gl/dimensions/{dept['id']}/values",
            json={"code": "sales", "name": "Sales"},
        )
        self.client.post(
            f"/api/v1/gl/dimensions/{dept['id']}/values",
            json={"code": "rd", "name": "R&D"},
        )
        self.client.post(
            f"/api/v1/gl/dimensions/{proj['id']}/values",
            json={"code": "p001", "name": "Project Alpha"},
        )

        # 2. Verify HTTP POST /dimensions/sets/resolve is closed, and internal resolve_dimension_set deduplicates
        self.assertIn(
            self.client.post(
                "/api/v1/gl/dimensions/sets/resolve",
                json={"dimensions": {"proj": "p001", "dept": "sales"}},
            ).status_code,
            (404, 405),
        )
        with self.SessionTesting() as db:
            ds_id1 = resolve_dimension_set(db, {"proj": "p001", "dept": "sales"})
            ds_id2 = resolve_dimension_set(db, {"DEPT": "SALES", "PROJ": "P001"})
            db.commit()
        self.assertEqual(ds_id1, ds_id2)
        ds1 = self.client.get(f"/api/v1/gl/dimensions/sets/{ds_id1}").json()
        self.assertEqual(ds1["signature"], "DEPT=SALES|PROJ=P001")

        # 3. Require DEPT dimension on 50100 Travel Expense (BC Default Dimension)
        rule = self.client.put(
            f"/api/v1/gl/accounts/{self.exp_id}/dimensions",
            json={"dimension_id": dept["id"], "value_posting": "code_mandatory"},
        )
        self.assertEqual(rule.status_code, 200, rule.text)

        # Posting 50100 without DEPT must fail with 422
        v_bad = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "voucher_no": "JV-NODIM",
                "posting_date": "2026-03-01",
                "lines": [
                    {"account_id": self.exp_id, "amount": "200.00"},
                    {"account_id": self.cash_id, "amount": "-200.00"},
                ],
            },
        ).json()
        self.assertEqual(
            self.client.post(
                f"/api/v1/gl/vouchers/{v_bad['id']}/post", json={"user_id": "cfo"}
            ).status_code,
            422,
        )

        # 4. Post two expenses: SALES+P001 ($600) and RD ($900)
        for vno, amt, dims in [
            ("JV-SALES-1", "600.00", {"DEPT": "SALES", "PROJ": "P001"}),
            ("JV-RD-1", "900.00", {"DEPT": "RD"}),
        ]:
            v = self.client.post(
                "/api/v1/gl/vouchers",
                json={
                    "voucher_no": vno,
                    "posting_date": "2026-03-10",
                    "lines": [
                        {"account_id": self.exp_id, "amount": amt, "dimensions": dims},
                        {"account_id": self.cash_id, "amount": f"-{amt}", "dimensions": dims},
                    ],
                },
            )
            self.assertEqual(v.status_code, 201, v.text)
            p = self.client.post(
                f"/api/v1/gl/vouchers/{v.json()['id']}/post", json={"user_id": "cfo"}
            )
            self.assertEqual(p.status_code, 200, p.text)

        # 5. Slice Trial Balance & Account Ledger by DEPT=SALES -> only $600 appears!
        tb_sales = self.client.get(
            "/api/v1/gl/reports/trial-balance",
            params={
                "from_date": "2026-03-01",
                "to_date": "2026-03-31",
                "dimension_code": "DEPT",
                "dimension_value_code": "SALES",
            },
        ).json()
        self.assertTrue(tb_sales["is_balanced"])
        rows = {r["account_code"]: r for r in tb_sales["rows"]}
        self.assertEqual(Decimal(rows["50100"]["period_debit"]), Decimal("600.00"))

        ledger_sales = self.client.get(
            f"/api/v1/gl/reports/account-ledger/{self.exp_id}",
            params={
                "from_date": "2026-03-01",
                "to_date": "2026-03-31",
                "dimension_code": "DEPT",
                "dimension_value_code": "SALES",
            },
        ).json()
        self.assertEqual(len(ledger_sales["lines"]), 1)
        self.assertEqual(Decimal(ledger_sales["closing_balance"]), Decimal("600.00"))
