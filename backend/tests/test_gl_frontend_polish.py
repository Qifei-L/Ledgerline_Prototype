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


class GlFrontendPolishTest(unittest.TestCase):
    """验收前端对接补齐的 5 项能力 + 7 条新路由（含 CORS、整单保存、维度/期间编辑、平行币报表视角）。"""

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

    def test_cors_preflight_for_react_dev_server(self) -> None:
        resp = self.client.options(
            "/api/v1/gl/setup",
            headers={
                "Origin": "http://localhost:5173",
                "Access-Control-Request-Method": "PUT",
            },
        )
        self.assertEqual(resp.status_code, 200)
        self.assertEqual(resp.headers.get("access-control-allow-origin"), "http://localhost:5173")

    def test_voucher_line_patch_and_whole_form_replace(self) -> None:
        self.client.put("/api/v1/gl/setup", json={"lcy_code": "USD"})
        cash_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "10100", "name": "Cash", "income_balance": "balance_sheet"},
        ).json()["id"]
        bank_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "10200", "name": "Bank", "income_balance": "balance_sheet"},
        ).json()["id"]
        rev_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "40100", "name": "Revenue", "income_balance": "income_statement"},
        ).json()["id"]

        v = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "voucher_no": "JV-EDIT-1",
                "posting_date": "2026-02-01",
                "description": "Draft",
                "lines": [
                    {"account_id": cash_id, "amount": "100.00", "description": "old"},
                    {"account_id": rev_id, "amount": "-80.00", "description": "wrong"},
                ],
            },
        ).json()
        vid = v["id"]
        line2_id = v["lines"][1]["id"]

        # 1. 单行原地 PATCH 修正金额与摘要
        patched_line = self.client.patch(
            f"/api/v1/gl/vouchers/{vid}/lines/{line2_id}",
            json={"amount": "-100.00", "description": "fixed"},
        )
        self.assertEqual(patched_line.status_code, 200)
        self.assertEqual(Decimal(patched_line.json()["amount"]), Decimal("-100.00"))
        self.assertEqual(patched_line.json()["description"], "fixed")

        # 2. 整单保存（原子替换全部草稿行）
        replaced = self.client.patch(
            f"/api/v1/gl/vouchers/{vid}",
            json={
                "description": "Updated whole voucher",
                "lines": [
                    {"account_id": bank_id, "amount": "250.00", "description": "bank in"},
                    {"account_id": rev_id, "amount": "-250.00", "description": "sales"},
                ],
            },
        )
        self.assertEqual(replaced.status_code, 200)
        body = replaced.json()
        self.assertEqual(body["description"], "Updated whole voucher")
        self.assertEqual(len(body["lines"]), 2)
        self.assertEqual(body["lines"][0]["account_id"], bank_id)
        self.assertEqual(Decimal(body["lines"][0]["amount"]), Decimal("250.00"))

        # 3. 过账后禁止再改单行或整单
        self.assertEqual(
            self.client.post(f"/api/v1/gl/vouchers/{vid}/post", json={"user_id": "acc"}).status_code,
            200,
        )
        new_line_id = body["lines"][0]["id"]
        self.assertEqual(
            self.client.patch(
                f"/api/v1/gl/vouchers/{vid}/lines/{new_line_id}",
                json={"amount": "300.00"},
            ).status_code,
            409,
        )

    def test_dimensions_crud_and_single_currency_get(self) -> None:
        self.client.put("/api/v1/gl/setup", json={"lcy_code": "USD"})
        exp_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "60100", "name": "Expense", "income_balance": "income_statement"},
        ).json()["id"]

        dim = self.client.post(
            "/api/v1/gl/dimensions", json={"code": "DEPT", "name": "Department"}
        ).json()
        dim_id = dim["id"]

        # GET /dimensions/{dimension_id}
        got_dim = self.client.get(f"/api/v1/gl/dimensions/{dim_id}")
        self.assertEqual(got_dim.status_code, 200)
        self.assertEqual(got_dim.json()["code"], "DEPT")

        # PATCH /dimensions/{dimension_id}
        upd_dim = self.client.patch(
            f"/api/v1/gl/dimensions/{dim_id}", json={"name": "Cost Center", "blocked": True}
        )
        self.assertEqual(upd_dim.status_code, 200)
        self.assertEqual(upd_dim.json()["name"], "Cost Center")
        self.assertTrue(upd_dim.json()["blocked"])
        # Re-enable
        self.client.patch(f"/api/v1/gl/dimensions/{dim_id}", json={"blocked": False})

        # PATCH /dimensions/{dimension_id}/values/{value_id}
        val = self.client.post(
            f"/api/v1/gl/dimensions/{dim_id}/values",
            json={"code": "RND", "name": "R&D"},
        ).json()
        upd_val = self.client.patch(
            f"/api/v1/gl/dimensions/{dim_id}/values/{val['id']}",
            json={"name": "Engineering", "blocked": True},
        )
        self.assertEqual(upd_val.status_code, 200)
        self.assertEqual(upd_val.json()["name"], "Engineering")
        self.assertTrue(upd_val.json()["blocked"])

        # DELETE /accounts/{account_id}/dimensions/{dimension_id}
        self.client.put(
            f"/api/v1/gl/accounts/{exp_id}/dimensions",
            json={"dimension_id": dim_id, "value_posting": "code_mandatory"},
        )
        self.assertEqual(
            len(self.client.get(f"/api/v1/gl/accounts/{exp_id}/dimensions").json()), 1
        )
        del_rule = self.client.delete(f"/api/v1/gl/accounts/{exp_id}/dimensions/{dim_id}")
        self.assertEqual(del_rule.status_code, 204)
        self.assertEqual(
            len(self.client.get(f"/api/v1/gl/accounts/{exp_id}/dimensions").json()), 0
        )

        # GET /currencies/{code}
        self.client.put("/api/v1/gl/currencies", json={"code": "EUR", "name": "Euro"})
        got_ccy = self.client.get("/api/v1/gl/currencies/eur")
        self.assertEqual(got_ccy.status_code, 200)
        self.assertEqual(got_ccy.json()["code"], "EUR")
        self.assertEqual(self.client.get("/api/v1/gl/currencies/JPY").status_code, 404)

    def test_single_month_period_close_and_reopen(self) -> None:
        self.client.put("/api/v1/gl/setup", json={"lcy_code": "USD"})
        cash_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "10100", "name": "Cash", "income_balance": "balance_sheet"},
        ).json()["id"]
        rev_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "40100", "name": "Revenue", "income_balance": "income_statement"},
        ).json()["id"]

        periods = self.client.post(
            "/api/v1/gl/periods/fiscal-year", json={"fiscal_year": 2026}
        ).json()
        jan_id = periods[0]["id"]

        # 关闭 1 月单月
        closed_jan = self.client.patch(f"/api/v1/gl/periods/{jan_id}", json={"closed": True})
        self.assertEqual(closed_jan.status_code, 200)
        self.assertTrue(closed_jan.json()["closed"])

        # 1 月过账应被拦截
        v = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "voucher_no": "JV-JAN-1",
                "posting_date": "2026-01-15",
                "lines": [
                    {"account_id": cash_id, "amount": "100.00"},
                    {"account_id": rev_id, "amount": "-100.00"},
                ],
            },
        ).json()
        self.assertEqual(
            self.client.post(
                f"/api/v1/gl/vouchers/{v['id']}/post", json={"user_id": "acc"}
            ).status_code,
            422,
        )

        # 反结账重开 1 月（未 date_locked） -> 过账成功
        reopen_jan = self.client.patch(f"/api/v1/gl/periods/{jan_id}", json={"closed": False})
        self.assertEqual(reopen_jan.status_code, 200)
        self.assertFalse(reopen_jan.json()["closed"])
        self.assertEqual(
            self.client.post(
                f"/api/v1/gl/vouchers/{v['id']}/post", json={"user_id": "acc"}
            ).status_code,
            200,
        )

        # 锁定后直接重开应被拒绝（422），显式同时解锁才允许
        self.client.patch(
            f"/api/v1/gl/periods/{jan_id}", json={"closed": True, "date_locked": True}
        )
        self.assertEqual(
            self.client.patch(f"/api/v1/gl/periods/{jan_id}", json={"closed": False}).status_code,
            422,
        )
        unlock_resp = self.client.patch(
            f"/api/v1/gl/periods/{jan_id}", json={"closed": False, "date_locked": False}
        )
        self.assertEqual(unlock_resp.status_code, 200)
        self.assertFalse(unlock_resp.json()["closed"])

    def test_parallel_currency_zero_drift_shortcut_and_report_views(self) -> None:
        # 场景：柬埔寨子公司 LCY=KHR，平行/系统币 ACY=USD
        self.client.put(
            "/api/v1/gl/setup",
            json={
                "lcy_code": "KHR",
                "amount_rounding_precision": "1",
                "additional_reporting_ccy": "USD",
                "acy_rounding_precision": "0.01",
            },
        )
        self.client.put(
            "/api/v1/gl/currencies",
            json={"code": "KHR", "name": "Cambodian Riel", "rounding_precision": "1"},
        )
        self.client.put(
            "/api/v1/gl/currencies",
            json={"code": "USD", "name": "US Dollar", "rounding_precision": "0.01"},
        )
        # 1 USD = 4075 KHR（故意使用不易整除的汇率，验证原币=USD时直取零误差）
        self.client.put(
            "/api/v1/gl/exchange-rates",
            json={
                "from_currency": "KHR",
                "to_currency": "USD",
                "rate_type": "M",
                "effective_date": "2026-01-01",
                "rate": "1",
                "ratio_from": 4075,
                "ratio_to": 1,
            },
        )

        bank_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "10200", "name": "USD Bank", "income_balance": "balance_sheet"},
        ).json()["id"]
        rev_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "40100", "name": "Sales", "income_balance": "income_statement"},
        ).json()["id"]

        # 原币就是 USD（等于 ACY），100.00 USD 折 KHR = 407500 KHR，不手填 acy_amount
        v = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "voucher_no": "JV-KH-1",
                "posting_date": "2026-01-10",
                "lines": [
                    {
                        "account_id": bank_id,
                        "amount": "407500",
                        "source_currency_code": "USD",
                        "source_amount": "100.00",
                    },
                    {
                        "account_id": rev_id,
                        "amount": "-407500",
                        "source_currency_code": "USD",
                        "source_amount": "-100.00",
                    },
                ],
            },
        ).json()
        posted = self.client.post(
            f"/api/v1/gl/vouchers/{v['id']}/post", json={"user_id": "cfo"}
        ).json()
        self.assertEqual(Decimal(posted["entries"][0]["acy_amount"]), Decimal("100.00"))
        self.assertEqual(Decimal(posted["entries"][1]["acy_amount"]), Decimal("-100.00"))

        # 试算平衡表切换 currency_view=lcy vs acy
        tb_lcy = self.client.get(
            "/api/v1/gl/reports/trial-balance",
            params={"from_date": "2026-01-01", "to_date": "2026-01-31", "currency_view": "lcy"},
        ).json()
        tb_acy = self.client.get(
            "/api/v1/gl/reports/trial-balance",
            params={"from_date": "2026-01-01", "to_date": "2026-01-31", "currency_view": "acy"},
        ).json()
        self.assertEqual(tb_lcy["currency_view"], "lcy")
        self.assertEqual(Decimal(tb_lcy["total_period_debit"]), Decimal("407500"))
        self.assertEqual(tb_acy["currency_view"], "acy")
        self.assertEqual(Decimal(tb_acy["total_period_debit"]), Decimal("100.00"))
        self.assertTrue(tb_acy["is_balanced"])

        # 明细账切换 currency_view=acy
        led_acy = self.client.get(
            f"/api/v1/gl/reports/account-ledger/{bank_id}",
            params={"from_date": "2026-01-01", "to_date": "2026-01-31", "currency_view": "acy"},
        ).json()
        self.assertEqual(led_acy["currency_view"], "acy")
        self.assertEqual(Decimal(led_acy["closing_balance"]), Decimal("100.00"))
        self.assertEqual(Decimal(led_acy["lines"][0]["debit_amount"]), Decimal("100.00"))
