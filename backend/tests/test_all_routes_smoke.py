from __future__ import annotations

import unittest
from collections.abc import Generator

from fastapi.testclient import TestClient
from sqlalchemy import create_engine
from sqlalchemy.orm import Session, sessionmaker
from sqlalchemy.pool import StaticPool

from app.infra.db import Base, attach_sqlite_pragmas, get_db
from app.main import app
from app.modules.gl import resolve_dimension_set


class AllRoutesSmokeTest(unittest.TestCase):
    """补齐剩余 12 个路由的直接 HTTP 实测，确保 42/42 全部路由 100% 接通并通过验收。"""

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

    def tearDown(self) -> None:
        app.dependency_overrides.clear()
        self.engine.dispose()

    def test_remaining_12_routes_end_to_end(self) -> None:
        # 1. GET /health
        h = self.client.get("/health")
        self.assertEqual(h.status_code, 200)
        self.assertEqual(h.json(), {"status": "ok"})

        # Seed minimal master data
        self.client.put("/api/v1/gl/setup", json={"lcy_code": "USD"})
        cash_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "10100", "name": "Cash", "income_balance": "balance_sheet"},
        ).json()["id"]
        rev_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "40100", "name": "Revenue", "income_balance": "income_statement"},
        ).json()["id"]

        # 2-5. Dimensions & Account Default Dimensions GET routes
        dim_id = self.client.post(
            "/api/v1/gl/dimensions", json={"code": "DEPT", "name": "Department"}
        ).json()["id"]
        self.client.post(
            f"/api/v1/gl/dimensions/{dim_id}/values", json={"code": "HQ", "name": "Headquarters"}
        )
        with self.SessionTesting() as db:
            ds_id = resolve_dimension_set(db, {"DEPT": "HQ"})
            db.commit()
        self.client.put(
            f"/api/v1/gl/accounts/{rev_id}/dimensions",
            json={"dimension_id": dim_id, "value_posting": "optional"},
        )

        self.assertEqual(len(self.client.get("/api/v1/gl/dimensions").json()), 1)
        self.assertEqual(len(self.client.get(f"/api/v1/gl/dimensions/{dim_id}/values").json()), 1)
        self.assertEqual(
            self.client.get(f"/api/v1/gl/dimensions/sets/{ds_id}").json()["dimensions"],
            {"DEPT": "HQ"},
        )
        self.assertEqual(
            len(self.client.get(f"/api/v1/gl/accounts/{rev_id}/dimensions").json()), 1
        )

        # 6-7. Currencies & Exchange Rates GET routes
        self.client.put("/api/v1/gl/currencies", json={"code": "USD", "name": "US Dollar"})
        self.client.put("/api/v1/gl/currencies", json={"code": "EUR", "name": "Euro"})
        self.client.put(
            "/api/v1/gl/exchange-rates",
            json={
                "from_currency": "EUR",
                "to_currency": "USD",
                "rate_type": "M",
                "effective_date": "2026-01-01",
                "rate": "1.10",
            },
        )
        self.assertEqual(len(self.client.get("/api/v1/gl/currencies").json()), 2)
        self.assertEqual(len(self.client.get("/api/v1/gl/exchange-rates").json()), 1)

        # 8. Periods GET route
        self.client.post("/api/v1/gl/periods/fiscal-year", json={"fiscal_year": 2026})
        self.assertEqual(len(self.client.get("/api/v1/gl/periods", params={"fiscal_year": 2026}).json()), 12)

        # 9-12. Vouchers GET list/detail, DELETE line, and Registers GET route
        v = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "voucher_no": "JV-SMOKE-1",
                "posting_date": "2026-01-10",
                "lines": [
                    {"account_id": cash_id, "amount": "100.00"},
                    {"account_id": rev_id, "amount": "-100.00"},
                    {"account_id": rev_id, "amount": "-50.00"},
                ],
            },
        ).json()
        vid = v["id"]
        extra_line_id = v["lines"][2]["id"]

        self.assertEqual(len(self.client.get("/api/v1/gl/vouchers").json()), 1)
        self.assertEqual(self.client.get(f"/api/v1/gl/vouchers/{vid}").json()["voucher_no"], "JV-SMOKE-1")

        # Delete the extra unbalanced line -> now balanced -> post -> check registers
        del_resp = self.client.delete(f"/api/v1/gl/vouchers/{vid}/lines/{extra_line_id}")
        self.assertEqual(del_resp.status_code, 204)
        self.assertEqual(
            self.client.post(f"/api/v1/gl/vouchers/{vid}/post", json={"user_id": "cfo"}).status_code,
            200,
        )
        regs = self.client.get("/api/v1/gl/registers")
        self.assertEqual(regs.status_code, 200)
        self.assertEqual(len(regs.json()), 1)
