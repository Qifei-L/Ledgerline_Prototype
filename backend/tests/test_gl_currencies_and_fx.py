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


class GlCurrenciesAndFxTest(unittest.TestCase):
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

        # Configure LCY = USD + SAP B1 System Currency (ACY) = KHR (rounding 1)
        self.client.put(
            "/api/v1/gl/setup",
            json={
                "lcy_code": "USD",
                "amount_rounding_precision": "0.01",
                "additional_reporting_ccy": "KHR",
                "acy_rounding_precision": "1",
                "allow_posting_from": "2026-01-01",
                "allow_posting_to": "2026-12-31",
            },
        )

        # Accounts
        self.eur_bank_id = self.client.post(
            "/api/v1/gl/accounts",
            json={
                "code": "10200",
                "name": "EUR Bank",
                "income_balance": "balance_sheet",
                "source_currency_code": "EUR",
                "source_currency_revaluation": True,
            },
        ).json()["id"]
        self.eur_ap_id = self.client.post(
            "/api/v1/gl/accounts",
            json={
                "code": "22000",
                "name": "EUR Accounts Payable",
                "income_balance": "balance_sheet",
                "source_currency_code": "EUR",
                "source_currency_revaluation": True,
            },
        ).json()["id"]
        self.fx_adj_id = self.client.post(
            "/api/v1/gl/accounts",
            json={
                "code": "10299",
                "name": "FX Valuation Adjustment (BS)",
                "income_balance": "balance_sheet",
            },
        ).json()["id"]
        self.capital_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "30100", "name": "Capital", "income_balance": "balance_sheet"},
        ).json()["id"]
        self.exp_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "50100", "name": "Office Expense", "income_balance": "income_statement"},
        ).json()["id"]
        self.fx_gain_id = self.client.post(
            "/api/v1/gl/accounts",
            json={
                "code": "49100",
                "name": "Unrealized FX Gain",
                "income_balance": "income_statement",
            },
        ).json()["id"]
        self.fx_loss_id = self.client.post(
            "/api/v1/gl/accounts",
            json={
                "code": "59100",
                "name": "Unrealized FX Loss",
                "income_balance": "income_statement",
            },
        ).json()["id"]

        # Currencies
        self.client.put("/api/v1/gl/currencies", json={"code": "USD", "name": "US Dollar"})
        self.client.put(
            "/api/v1/gl/currencies",
            json={"code": "KHR", "name": "Cambodian Riel", "rounding_precision": "1"},
        )
        self.client.put(
            "/api/v1/gl/currencies",
            json={
                "code": "EUR",
                "name": "Euro",
                "unrealized_gain_account_id": self.fx_gain_id,
                "unrealized_loss_account_id": self.fx_loss_id,
            },
        )
        self.client.put(
            "/api/v1/gl/currencies",
            json={"code": "JPY", "name": "Japanese Yen", "rounding_precision": "1"},
        )

        # SAP TCURR Exchange Rates: M (daily) & CLOSING (month-end)
        self.client.put(
            "/api/v1/gl/exchange-rates",
            json={
                "from_currency": "USD",
                "to_currency": "KHR",
                "rate_type": "M",
                "effective_date": "2026-01-01",
                "rate": "4050",
            },
        )
        self.client.put(
            "/api/v1/gl/exchange-rates",
            json={
                "from_currency": "EUR",
                "to_currency": "USD",
                "rate_type": "M",
                "effective_date": "2026-01-01",
                "rate": "1.08",
            },
        )
        self.client.put(
            "/api/v1/gl/exchange-rates",
            json={
                "from_currency": "EUR",
                "to_currency": "USD",
                "rate_type": "CLOSING",
                "effective_date": "2026-01-31",
                "rate": "1.10",
            },
        )
        # 100 JPY = 0.65 USD (ratio_from = 100)
        self.client.put(
            "/api/v1/gl/exchange-rates",
            json={
                "from_currency": "JPY",
                "to_currency": "USD",
                "rate_type": "M",
                "effective_date": "2026-01-01",
                "rate": "0.65",
                "ratio_from": 100,
                "ratio_to": 1,
            },
        )

    def tearDown(self) -> None:
        app.dependency_overrides.clear()
        self.engine.dispose()

    def test_tcurr_convert_system_currency_and_sap_fagl_fcv_revaluation(self) -> None:
        # 1. Ratio conversion check: 10,000 JPY -> 65.00 USD
        conv = self.client.get(
            "/api/v1/gl/exchange-rates/convert",
            params={
                "amount": "10000",
                "from_currency": "JPY",
                "to_currency": "USD",
                "as_of_date": "2026-01-15",
                "rate_type": "M",
            },
        ).json()
        self.assertEqual(Decimal(conv["converted_amount"]), Decimal("65.00"))

        # 2. Post EUR Bank (+10,000 EUR @ 1.08 = +10,800 USD) -> auto-translates ACY (KHR = 43,740,000)
        v1 = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "voucher_no": "JV-EUR-1",
                "posting_date": "2026-01-10",
                "lines": [
                    {
                        "account_id": self.eur_bank_id,
                        "amount": "10800.00",
                        "source_currency_code": "EUR",
                        "source_amount": "10000.00",
                    },
                    {"account_id": self.capital_id, "amount": "-10800.00"},
                ],
            },
        ).json()
        p1 = self.client.post(
            f"/api/v1/gl/vouchers/{v1['id']}/post", json={"user_id": "cfo"}
        )
        self.assertEqual(p1.status_code, 200, p1.text)
        # Verify System Currency (KHR) auto-populated on gl_entry!
        self.assertEqual(Decimal(p1.json()["entries"][0]["acy_amount"]), Decimal("43740000"))
        self.assertEqual(Decimal(p1.json()["entries"][1]["acy_amount"]), Decimal("-43740000"))

        # Post EUR AP (-5,000 EUR @ 1.08 = -5,400 USD)
        v2 = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "voucher_no": "JV-EUR-2",
                "posting_date": "2026-01-15",
                "lines": [
                    {"account_id": self.exp_id, "amount": "5400.00"},
                    {
                        "account_id": self.eur_ap_id,
                        "amount": "-5400.00",
                        "source_currency_code": "EUR",
                        "source_amount": "-5000.00",
                    },
                ],
            },
        ).json()
        self.assertEqual(
            self.client.post(
                f"/api/v1/gl/vouchers/{v2['id']}/post", json={"user_id": "cfo"}
            ).status_code,
            200,
        )

        # 3. SAP FAGL_FCV with lowest_value (draft only): skips +200 Bank gain, keeps -100 AP loss
        reval_lv = self.client.post(
            "/api/v1/gl/fx/revalue",
            json={
                "valuation_date": "2026-01-31",
                "voucher_no": "FX-LV-01",
                "rate_type": "CLOSING",
                "valuation_method": "lowest_value",
                "adjustment_account_id": self.fx_adj_id,
                "user_id": "cfo",
                "auto_post": False,
            },
        )
        self.assertEqual(reval_lv.status_code, 200, reval_lv.text)
        lv_body = reval_lv.json()
        self.assertEqual(Decimal(lv_body["total_unrealized_gain"]), Decimal("0"))
        self.assertEqual(Decimal(lv_body["total_unrealized_loss"]), Decimal("100.00"))
        self.assertEqual(len(lv_body["details"]), 1)

        # 4. SAP FAGL_FCV with always + BS Adjustment Account + Next-Month Day-1 Auto-Reversal (auto_post=True)
        reval_full = self.client.post(
            "/api/v1/gl/fx/revalue",
            json={
                "valuation_date": "2026-01-31",
                "reversal_date": "2026-02-01",
                "voucher_no": "FX-202601",
                "rate_type": "CLOSING",
                "valuation_method": "always",
                "adjustment_account_id": self.fx_adj_id,
                "user_id": "cfo",
                "auto_post": True,
            },
        )
        self.assertEqual(reval_full.status_code, 200, reval_full.text)
        full_body = reval_full.json()
        self.assertEqual(Decimal(full_body["total_unrealized_gain"]), Decimal("200.00"))
        self.assertEqual(Decimal(full_body["total_unrealized_loss"]), Decimal("100.00"))
        self.assertEqual(Decimal(full_body["net_fx_impact"]), Decimal("100.00"))
        self.assertEqual(full_body["valuation_voucher"]["status"], "posted")
        self.assertEqual(full_body["reversal_voucher"]["status"], "posted")

        # On 2026-01-31: EUR Bank remains clean historical cost (10,800), FX Adj holds net +100
        tb_jan = self.client.get(
            "/api/v1/gl/reports/trial-balance",
            params={"from_date": "2026-01-01", "to_date": "2026-01-31"},
        ).json()
        self.assertTrue(tb_jan["is_balanced"])
        rows_jan = {r["account_code"]: r for r in tb_jan["rows"]}
        self.assertEqual(Decimal(rows_jan["10200"]["closing_balance"]), Decimal("10800.00"))
        self.assertEqual(Decimal(rows_jan["10299"]["closing_balance"]), Decimal("100.00"))
        self.assertEqual(Decimal(rows_jan["49100"]["closing_balance"]), Decimal("-200.00"))
        self.assertEqual(Decimal(rows_jan["59100"]["closing_balance"]), Decimal("100.00"))

        # On 2026-02-01 after auto-reversal: FX Adj, Unrealized Gain & Loss all net back to 0!
        tb_feb = self.client.get(
            "/api/v1/gl/reports/trial-balance",
            params={"from_date": "2026-02-01", "to_date": "2026-02-28"},
        ).json()
        self.assertTrue(tb_feb["is_balanced"])
        rows_feb = {r["account_code"]: r for r in tb_feb["rows"]}
        self.assertEqual(Decimal(rows_feb["10299"]["closing_balance"]), Decimal("0.00"))
        self.assertEqual(Decimal(rows_feb["49100"]["closing_balance"]), Decimal("0.00"))
        self.assertEqual(Decimal(rows_feb["59100"]["closing_balance"]), Decimal("0.00"))
