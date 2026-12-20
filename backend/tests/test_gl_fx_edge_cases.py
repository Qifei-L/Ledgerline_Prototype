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


class GlFxEdgeCasesTest(unittest.TestCase):
    """外币刁钻边界测试集：覆盖 7 类真实跨境账务高发深坑。"""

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

        # LCY = USD (0.01), System Currency = EUR (0.01)
        self.client.put(
            "/api/v1/gl/setup",
            json={
                "lcy_code": "USD",
                "amount_rounding_precision": "0.01",
                "additional_reporting_ccy": "EUR",
                "acy_rounding_precision": "0.01",
                "allow_posting_from": "2026-01-01",
                "allow_posting_to": "2026-12-31",
            },
        )
        self.cash_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "10100", "name": "USD Cash", "income_balance": "balance_sheet"},
        ).json()["id"]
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
        self.fx_adj_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "10299", "name": "FX Adj BS", "income_balance": "balance_sheet"},
        ).json()["id"]
        self.exp_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "50100", "name": "General Expense", "income_balance": "income_statement"},
        ).json()["id"]
        self.fx_gain_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "49100", "name": "FX Gain", "income_balance": "income_statement"},
        ).json()["id"]
        self.fx_loss_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "59100", "name": "FX Loss", "income_balance": "income_statement"},
        ).json()["id"]

        # Currencies: USD, EUR, CHF (0.05 Rappen rounding!)
        self.client.put("/api/v1/gl/currencies", json={"code": "USD", "name": "US Dollar"})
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
            json={"code": "CHF", "name": "Swiss Franc", "rounding_precision": "0.05"},
        )

        # Rates: USD->EUR M=0.9133 (triggers 0.01 3-line penny drift!)
        self.client.put(
            "/api/v1/gl/exchange-rates",
            json={
                "from_currency": "USD",
                "to_currency": "EUR",
                "rate_type": "M",
                "effective_date": "2026-01-01",
                "rate": "0.9133",
            },
        )
        # Multi-date EUR->USD M rates to test effective_date picking + inverse lookup
        self.client.put(
            "/api/v1/gl/exchange-rates",
            json={
                "from_currency": "EUR",
                "to_currency": "USD",
                "rate_type": "M",
                "effective_date": "2026-01-01",
                "rate": "1.05",
            },
        )
        self.client.put(
            "/api/v1/gl/exchange-rates",
            json={
                "from_currency": "EUR",
                "to_currency": "USD",
                "rate_type": "M",
                "effective_date": "2026-01-15",
                "rate": "1.08",
            },
        )
        self.client.put(
            "/api/v1/gl/exchange-rates",
            json={
                "from_currency": "EUR",
                "to_currency": "USD",
                "rate_type": "M",
                "effective_date": "2026-02-01",
                "rate": "1.20",
            },
        )
        # CHF rate for 0.05 step rounding check
        self.client.put(
            "/api/v1/gl/exchange-rates",
            json={
                "from_currency": "USD",
                "to_currency": "CHF",
                "rate_type": "M",
                "effective_date": "2026-01-01",
                "rate": "0.883",
            },
        )

    def tearDown(self) -> None:
        app.dependency_overrides.clear()
        self.engine.dispose()

    def test_1_three_line_acy_penny_drift_auto_absorbed_and_manual_imbalance_rejected(self) -> None:
        # 3 x +10.00 USD = 3 x 9.13 = 27.39 EUR vs -30.00 USD = -27.40 EUR (drift = -0.01 EUR)
        v = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "voucher_no": "JV-PENNY-1",
                "posting_date": "2026-01-10",
                "lines": [
                    {"account_id": self.exp_id, "amount": "10.00"},
                    {"account_id": self.exp_id, "amount": "10.00"},
                    {"account_id": self.exp_id, "amount": "10.00"},
                    {"account_id": self.cash_id, "amount": "-30.00"},
                ],
            },
        ).json()
        p = self.client.post(f"/api/v1/gl/vouchers/{v['id']}/post", json={"user_id": "cfo"})
        self.assertEqual(p.status_code, 200, p.text)
        acy_sum = sum(Decimal(e["acy_amount"]) for e in p.json()["entries"])
        self.assertEqual(acy_sum, Decimal("0.00"))
        # Largest line (-30.00 USD) absorbed the +0.01 drift -> -27.39 EUR
        self.assertEqual(Decimal(p.json()["entries"][-1]["acy_amount"]), Decimal("-27.39"))

        # Manual unbalanced acy_amount MUST still be rejected with 422!
        v_bad = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "voucher_no": "JV-MAN-BAD",
                "posting_date": "2026-01-10",
                "lines": [
                    {"account_id": self.exp_id, "amount": "10.00", "acy_amount": "9.13"},
                    {"account_id": self.cash_id, "amount": "-10.00", "acy_amount": "-9.14"},
                ],
            },
        ).json()
        self.assertEqual(
            self.client.post(f"/api/v1/gl/vouchers/{v_bad['id']}/post", json={"user_id": "cfo"}).status_code,
            422,
        )

    def test_2_zero_foreign_balance_clears_leftover_lcy_residual(self) -> None:
        # In: +10,000 EUR @ 1.08 = +10,800 USD; Out: -10,000 EUR @ 1.12 = -11,200 USD
        # Now EUR balance == 0, but book LCY == -400.00 USD!
        for vno, dt, eur, usd in [
            ("JV-EUR-IN", "2026-01-05", "10000.00", "10800.00"),
            ("JV-EUR-OUT", "2026-01-20", "-10000.00", "-11200.00"),
        ]:
            v = self.client.post(
                "/api/v1/gl/vouchers",
                json={
                    "voucher_no": vno,
                    "posting_date": dt,
                    "lines": [
                        {
                            "account_id": self.eur_bank_id,
                            "amount": usd,
                            "source_currency_code": "EUR",
                            "source_amount": eur,
                        },
                        {"account_id": self.cash_id, "amount": str(-Decimal(usd))},
                    ],
                },
            ).json()
            self.assertEqual(
                self.client.post(f"/api/v1/gl/vouchers/{v['id']}/post", json={"user_id": "cfo"}).status_code,
                200,
            )

        # Even without CLOSING rate (since target_lcy for 0 EUR is 0!), reval clears -400 USD -> 0 USD!
        reval = self.client.post(
            "/api/v1/gl/fx/revalue",
            json={
                "valuation_date": "2026-01-31",
                "voucher_no": "FX-ZERO-CLR",
                "rate_type": "CLOSING",
                "valuation_method": "always",
                "user_id": "cfo",
                "auto_post": True,
            },
        )
        self.assertEqual(reval.status_code, 200, reval.text)
        body = reval.json()
        self.assertEqual(Decimal(body["total_unrealized_gain"]), Decimal("400.00"))
        self.assertEqual(Decimal(body["details"][0]["foreign_balance"]), Decimal("0.00"))
        self.assertEqual(Decimal(body["details"][0]["revalued_lcy_balance"]), Decimal("0"))

        # EUR Bank LCY closing balance is now cleanly 0.00!
        tb = self.client.get(
            "/api/v1/gl/reports/trial-balance",
            params={"from_date": "2026-01-01", "to_date": "2026-01-31", "include_zero": True},
        ).json()
        rows = {r["account_code"]: r for r in tb["rows"]}
        self.assertEqual(Decimal(rows["10200"]["closing_balance"]), Decimal("0.00"))

    def test_3_rate_dates_inverse_lookup_005_rounding_missing_closing_and_dup_reval_guard(self) -> None:
        # Effective date picking: 2026-01-20 picks 1.08 (not 1.05 or future 1.20)
        r_mid = self.client.get(
            "/api/v1/gl/exchange-rates/convert",
            params={
                "amount": "100",
                "from_currency": "EUR",
                "to_currency": "USD",
                "as_of_date": "2026-01-20",
                "rate_type": "M",
            },
        ).json()
        self.assertEqual(Decimal(r_mid["converted_amount"]), Decimal("108.00"))

        # Before earliest effective date -> 404
        r_old = self.client.get(
            "/api/v1/gl/exchange-rates/convert",
            params={
                "amount": "100",
                "from_currency": "EUR",
                "to_currency": "USD",
                "as_of_date": "2025-12-31",
                "rate_type": "M",
            },
        )
        self.assertEqual(r_old.status_code, 404)

        # CHF 0.05 step rounding: 10.00 USD * 0.883 = 8.83 -> rounds to 8.85 CHF; inverse CHF->USD works too
        r_chf = self.client.get(
            "/api/v1/gl/exchange-rates/convert",
            params={
                "amount": "10.00",
                "from_currency": "USD",
                "to_currency": "CHF",
                "as_of_date": "2026-01-10",
                "rate_type": "M",
            },
        ).json()
        self.assertEqual(Decimal(r_chf["converted_amount"]), Decimal("8.85"))

        r_inv = self.client.get(
            "/api/v1/gl/exchange-rates/convert",
            params={
                "amount": "8.83",
                "from_currency": "CHF",
                "to_currency": "USD",
                "as_of_date": "2026-01-10",
                "rate_type": "M",
            },
        ).json()
        self.assertEqual(Decimal(r_inv["converted_amount"]), Decimal("10.00"))

        # Post open EUR balance (+1,000 EUR @ 1.08 = 1,080 USD)
        v = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "voucher_no": "JV-OPEN-EUR",
                "posting_date": "2026-01-15",
                "lines": [
                    {
                        "account_id": self.eur_bank_id,
                        "amount": "1080.00",
                        "source_currency_code": "EUR",
                        "source_amount": "1000.00",
                    },
                    {"account_id": self.cash_id, "amount": "-1080.00"},
                ],
            },
        ).json()
        self.assertEqual(
            self.client.post(f"/api/v1/gl/vouchers/{v['id']}/post", json={"user_id": "cfo"}).status_code,
            200,
        )

        # Missing CLOSING rate MUST fail with 404 (never silently fall back to M!)
        miss = self.client.post(
            "/api/v1/gl/fx/revalue",
            json={
                "valuation_date": "2026-01-31",
                "voucher_no": "FX-MISS",
                "rate_type": "CLOSING",
                "adjustment_account_id": self.fx_adj_id,
                "user_id": "cfo",
            },
        )
        self.assertEqual(miss.status_code, 404)

        # Add CLOSING rate 1.15 -> first posted revaluation with adjustment_account_id succeeds
        self.client.put(
            "/api/v1/gl/exchange-rates",
            json={
                "from_currency": "EUR",
                "to_currency": "USD",
                "rate_type": "CLOSING",
                "effective_date": "2026-01-31",
                "rate": "1.15",
            },
        )
        ok = self.client.post(
            "/api/v1/gl/fx/revalue",
            json={
                "valuation_date": "2026-01-31",
                "voucher_no": "FX-OK-1",
                "rate_type": "CLOSING",
                "adjustment_account_id": self.fx_adj_id,
                "user_id": "cfo",
                "auto_post": True,
            },
        )
        self.assertEqual(ok.status_code, 200, ok.text)

        # Accidental second revaluation on same date with adjustment_account_id -> blocked 409!
        dup = self.client.post(
            "/api/v1/gl/fx/revalue",
            json={
                "valuation_date": "2026-01-31",
                "voucher_no": "FX-DUP-2",
                "rate_type": "CLOSING",
                "adjustment_account_id": self.fx_adj_id,
                "user_id": "cfo",
                "auto_post": True,
            },
        )
        self.assertEqual(dup.status_code, 409)
