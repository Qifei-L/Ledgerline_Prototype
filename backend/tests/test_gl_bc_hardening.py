from __future__ import annotations

from decimal import Decimal
import os
import unittest

from fastapi.testclient import TestClient
from sqlalchemy import create_engine
from sqlalchemy.orm import sessionmaker
from sqlalchemy.pool import StaticPool

from app.infra.db import Base, get_db
from app.main import app


class GlBcHardeningTest(unittest.TestCase):
    """对照 BC Table 15/17/81/98、Codeunit 11/12/13/179 与 Rust ledger/accounting 的 9 项加固回归测试。"""

    def setUp(self) -> None:
        self.engine = create_engine(
            "sqlite:///:memory:",
            connect_args={"check_same_thread": False},
            poolclass=StaticPool,
        )
        Base.metadata.create_all(bind=self.engine)
        self.SessionLocal = sessionmaker(bind=self.engine, autoflush=False, autocommit=False)

        def _override_db():
            db = self.SessionLocal()
            try:
                yield db
                db.commit()
            except Exception:
                db.rollback()
                raise
            finally:
                db.close()

        app.dependency_overrides[get_db] = _override_db
        self.client = TestClient(app)
        self._orig_mode = os.environ.get("LEDGERLINE_AUTH_MODE")
        os.environ["LEDGERLINE_AUTH_MODE"] = "solo"

        # 基础设置：LCY=USD, ACY=KHR + EUR 汇率 1.10
        self.assertEqual(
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
            ).status_code,
            200,
        )
        for ccy in [
            {"code": "USD", "name": "US Dollar", "rounding_precision": "0.01"},
            {"code": "KHR", "name": "Cambodian Riel", "rounding_precision": "1"},
            {"code": "EUR", "name": "Euro", "rounding_precision": "0.01"},
        ]:
            self.assertEqual(self.client.put("/api/v1/gl/currencies", json=ccy).status_code, 200)
        for rate in [
            {"from_currency": "USD", "to_currency": "KHR", "rate_type": "M", "effective_date": "2026-01-01", "rate": "4000"},
            {"from_currency": "EUR", "to_currency": "USD", "rate_type": "M", "effective_date": "2026-01-01", "rate": "1.10"},
        ]:
            self.assertEqual(self.client.put("/api/v1/gl/exchange-rates", json=rate).status_code, 200)

    def tearDown(self) -> None:
        if self._orig_mode is None:
            os.environ.pop("LEDGERLINE_AUTH_MODE", None)
        else:
            os.environ["LEDGERLINE_AUTH_MODE"] = self._orig_mode
        app.dependency_overrides.clear()
        Base.metadata.drop_all(bind=self.engine)
        self.engine.dispose()

    def _mk_acc(self, **kwargs) -> int:
        r = self.client.post("/api/v1/gl/accounts", json=kwargs)
        self.assertEqual(r.status_code, 201, r.text)
        return r.json()["id"]

    def test_coa_and_gl_setup_hardening_items_1_to_4(self) -> None:
        # Item 2: 非记账科目禁开外币重估；损益类科目禁开外币重估；本位币科目禁开外币重估
        self.assertEqual(
            self.client.post(
                "/api/v1/gl/accounts",
                json={"code": "H100", "name": "Assets Header", "account_type": "heading", "income_balance": "balance_sheet", "source_currency_code": "EUR", "source_currency_revaluation": True},
            ).status_code,
            422,
        )
        self.assertEqual(
            self.client.post(
                "/api/v1/gl/accounts",
                json={"code": "4010", "name": "Bad FX Rev", "income_balance": "income_statement", "source_currency_code": "EUR", "source_currency_revaluation": True},
            ).status_code,
            422,
        )
        self.assertEqual(
            self.client.post(
                "/api/v1/gl/accounts",
                json={"code": "1015", "name": "Bad LCY Reval", "income_balance": "balance_sheet", "source_currency_code": "USD", "source_currency_revaluation": True},
            ).status_code,
            422,
        )

        # Item 3: 已被银行过账组引用的总账科目（即使0分录）禁止删除（IoC 守卫）
        bank_ctrl = self._mk_acc(code="1010", name="Bank USD Ctrl", income_balance="balance_sheet", account_category="assets", direct_posting=False)
        self.assertEqual(
            self.client.put("/api/v1/bank/posting-groups/PG-USD", json={"code": "PG-USD", "name": "USD PG", "gl_account_id": bank_ctrl}).status_code,
            200,
        )
        r_del_bound = self.client.delete(f"/api/v1/gl/accounts/{bank_ctrl}")
        self.assertEqual(r_del_bound.status_code, 409, r_del_bound.text)

        # Item 1 & Item 4: 过账一笔分录后，锁定科目关键属性与 GL Setup 的 LCY/ACY
        acc_ar = self._mk_acc(code="1100", name="AR EUR", income_balance="balance_sheet", source_currency_code="EUR", source_currency_revaluation=True)
        acc_rev = self._mk_acc(code="4000", name="Revenue", income_balance="income_statement")

        v = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "posting_date": "2026-03-10",
                "description": "EUR invoice",
                "lines": [
                    {"account_id": acc_ar, "source_currency_code": "EUR", "source_amount": "100.00"},  # Item 9 自动折算 110.00 USD
                    {"account_id": acc_rev, "amount": "-110.00"},
                ],
            },
        )
        self.assertEqual(v.status_code, 201, v.text)
        self.assertEqual(Decimal(v.json()["lines"][0]["amount"]), Decimal("110.00"))
        self.assertEqual(self.client.post(f"/api/v1/gl/vouchers/{v.json()['id']}/post", json={"user_id": "cfo"}).status_code, 200)

        # Item 1: 已有分录的科目禁止改 account_type / income_balance / source_currency_code
        self.assertEqual(self.client.patch(f"/api/v1/gl/accounts/{acc_ar}", json={"account_type": "heading"}).status_code, 409)
        self.assertEqual(self.client.patch(f"/api/v1/gl/accounts/{acc_ar}", json={"income_balance": "income_statement"}).status_code, 409)
        self.assertEqual(self.client.patch(f"/api/v1/gl/accounts/{acc_ar}", json={"source_currency_code": "KHR"}).status_code, 409)

        # Item 4: 已有分录后禁止改 lcy_code 或关闭/更换已启用的 additional_reporting_ccy
        self.assertEqual(
            self.client.put("/api/v1/gl/setup", json={"lcy_code": "EUR", "amount_rounding_precision": "0.01"}).status_code,
            409,
        )
        self.assertEqual(
            self.client.put("/api/v1/gl/setup", json={"lcy_code": "USD", "amount_rounding_precision": "0.01", "additional_reporting_ccy": None}).status_code,
            409,
        )

    def test_posting_guards_reversal_guards_check_and_copy_items_5_to_9(self) -> None:
        acc_eur_only = self._mk_acc(
            code="1101",
            name="AR EUR Only",
            income_balance="balance_sheet",
            source_currency_code="EUR",
            source_currency_posting="same_currency",
        )
        acc_debit_only = self._mk_acc(
            code="6100",
            name="Expense Debit Only",
            income_balance="income_statement",
            debit_credit="debit",
        )
        acc_cash = self._mk_acc(code="1000", name="Cash", income_balance="balance_sheet")

        # Item 7: GET /vouchers/{id}/check 一次性返回全部校验错误（不遇错即停）
        v_bad = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "posting_date": "2026-03-10",
                "description": "Multi-error draft",
                "lines": [
                    {"account_id": acc_eur_only, "amount": "100.00", "source_currency_code": "KHR", "source_amount": "400000"},  # 币种错
                    {"account_id": acc_debit_only, "amount": "-50.00"},  # 仅借方科目填贷方 + 借贷不平
                ],
            },
        ).json()
        chk = self.client.get(f"/api/v1/gl/vouchers/{v_bad['id']}/check").json()
        self.assertFalse(chk["is_valid"])
        self.assertGreaterEqual(len(chk["errors"]), 3)  # 至少同时抓出：币种锁 + 借贷方向锁 + 借贷不平

        # Item 5: 过账时同样强制拦截单币种锁与借贷方向锁
        self.assertEqual(self.client.post(f"/api/v1/gl/vouchers/{v_bad['id']}/post", json={"user_id": "cfo"}).status_code, 422)

        # Item 9 + 正常过账 + Item 8 复制凭证（正向与反向抄录）
        v_ok = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "posting_date": "2026-03-15",
                "description": "Valid EUR entry",
                "lines": [
                    {"account_id": acc_eur_only, "source_currency_code": "EUR", "source_amount": "200.00"},
                    {"account_id": acc_cash, "amount": "-220.00"},
                ],
            },
        ).json()
        chk_ok = self.client.get(f"/api/v1/gl/vouchers/{v_ok['id']}/check").json()
        self.assertTrue(chk_ok["is_valid"], chk_ok["errors"])
        r_posted = self.client.post(f"/api/v1/gl/vouchers/{v_ok['id']}/post", json={"user_id": "cfo"})
        self.assertEqual(r_posted.status_code, 200, r_posted.text)
        tx_no = r_posted.json()["transaction_no"]

        # Item 8: 复制已过账凭证为反向草稿（用于下月冲回计提等场景）
        r_copy = self.client.post(
            f"/api/v1/gl/vouchers/{v_ok['id']}/copy",
            json={"posting_date": "2026-04-01", "reverse_signs": True},
        )
        self.assertEqual(r_copy.status_code, 201, r_copy.text)
        copied = r_copy.json()
        self.assertEqual(copied["status"], "draft")
        self.assertEqual(copied["posting_date"], "2026-04-01")
        self.assertEqual(Decimal(copied["lines"][0]["amount"]), Decimal("-220.00"))
        self.assertEqual(Decimal(copied["lines"][0]["source_amount"]), Decimal("-200.00"))

        # Item 6a: 冲销日期早于原过账日期（2026-03-14 < 2026-03-15）必须拒绝
        r_early_rev = self.client.post(
            f"/api/v1/gl/transactions/{tx_no}/reverse",
            json={"reversal_date": "2026-03-14", "user_id": "cfo"},
        )
        self.assertEqual(r_early_rev.status_code, 422, r_early_rev.text)

        # 正常冲销（2026-03-20）成功
        r_rev = self.client.post(
            f"/api/v1/gl/transactions/{tx_no}/reverse",
            json={"reversal_date": "2026-03-20", "user_id": "cfo"},
        )
        self.assertEqual(r_rev.status_code, 200, r_rev.text)
        rev_tx_no = r_rev.json()["transaction_no"]

        # Item 6b: 禁止对“冲销分录本身”再次冲销（409）
        r_rev_rev = self.client.post(
            f"/api/v1/gl/transactions/{rev_tx_no}/reverse",
            json={"reversal_date": "2026-03-21", "user_id": "cfo"},
        )
        self.assertEqual(r_rev_rev.status_code, 409, r_rev_rev.text)


if __name__ == "__main__":
    unittest.main()
