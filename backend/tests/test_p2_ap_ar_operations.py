"""P2 AP/AR 财务运营闭环全链路集成测试：
覆盖 AP/AR 审计安全反核销（Unapply + 解锁已过账发票取消）、供应商/客户往来对账单（Statement + 账龄）、
智能付款建议（含贷项抵扣与现金预算上限）+ 批量付款执行、以及应收逾期催款提醒（分级催款、利息与手续费入账）。
"""

from __future__ import annotations

import unittest
from decimal import Decimal

from fastapi.testclient import TestClient

from app.infra.db import Base, engine
from app.main import app


class P2ApArOperationsTest(unittest.TestCase):
    def setUp(self) -> None:
        Base.metadata.drop_all(bind=engine)
        Base.metadata.create_all(bind=engine)
        self.client = TestClient(app)
        self._bootstrap()

    def _acct(self, code: str, name: str, cat: str, sub: str, ib: str, direct: bool = True) -> int:
        r = self.client.post(
            "/api/v1/gl/accounts",
            json={
                "code": code,
                "name": name,
                "category": cat,
                "sub_category": sub,
                "income_balance": ib,
                "direct_posting": direct,
            },
        )
        self.assertEqual(r.status_code, 201, r.text)
        return r.json()["id"]

    def _gl_bal(self, account_id: int) -> Decimal:
        r = self.client.get("/api/v1/gl/reports/trial-balance?from_date=2025-01-01&to_date=2027-12-31")
        self.assertEqual(r.status_code, 200, r.text)
        for row in r.json()["rows"]:
            if row["account_id"] == account_id:
                return Decimal(str(row["closing_balance"]))
        return Decimal("0")

    def _bootstrap(self) -> None:
        self.client.put(
            "/api/v1/gl/setup",
            json={"lcy_code": "USD", "allow_posting_from": "2025-01-01", "allow_posting_to": "2027-12-31"},
        )
        self.client.put(
            "/api/v1/gl/currencies",
            json={"code": "USD", "name": "US Dollar", "rounding_precision": "0.01"},
        )
        self.client.post("/api/v1/uoms/seed")

        self.acct_bank = self._acct("1010", "Bank USD", "asset", "current_asset", "balance_sheet")
        self.acct_ar = self._acct("1120", "Accounts Receivable", "asset", "current_asset", "balance_sheet", direct=False)
        self.acct_vat_in = self._acct("1310", "Input VAT", "asset", "current_asset", "balance_sheet", direct=False)
        self.acct_ap = self._acct("2010", "Accounts Payable", "liability", "current_liability", "balance_sheet", direct=False)
        self.acct_vat_out = self._acct("2210", "Output VAT", "liability", "current_liability", "balance_sheet", direct=False)
        self.acct_rev = self._acct("4010", "Sales Revenue", "revenue", "operating_revenue", "income_statement")
        self.acct_int_inc = self._acct("4910", "Finance Charge & Interest Income", "revenue", "other_revenue", "income_statement")
        self.acct_exp = self._acct("6010", "Operating Expense", "expense", "operating_expense", "income_statement")

        self.client.put("/api/v1/tax/bus-groups/DOM", json={"code": "DOM", "description": "Domestic"})
        self.client.put("/api/v1/tax/prod-groups/STD", json={"code": "STD", "description": "Standard 10%"})
        self.client.post(
            "/api/v1/tax/types",
            json={
                "code": "VAT10",
                "name": "Standard VAT 10%",
                "kind": "vat",
                "rate_pct": "10",
                "allocations": [
                    {"line_no": 1, "direction": "purchase", "pct": "100", "account_source": "fixed", "gl_account_id": self.acct_vat_in},
                    {"line_no": 2, "direction": "sales", "pct": "100", "account_source": "fixed", "gl_account_id": self.acct_vat_out},
                ],
            },
        )
        self.client.put(
            "/api/v1/tax/posting-setups/DOM/STD",
            json={"bus_group_code": "DOM", "prod_group_code": "STD", "description": "Std", "taxes": [{"seq": 1, "tax_type_code": "VAT10"}]},
        )

        self.assertEqual(
            self.client.put(
                "/api/v1/payables/posting-groups/VDOM",
                json={"code": "VDOM", "name": "Domestic Vendors", "payables_account_id": self.acct_ap},
            ).status_code,
            200,
        )
        for vcode, vname in [("VEND-1", "Alpha Supply"), ("VEND-2", "Omega Logistics")]:
            self.assertEqual(
                self.client.post(
                    "/api/v1/payables/vendors",
                    json={
                        "code": vcode,
                        "name": vname,
                        "vendor_posting_group_code": "VDOM",
                        "vat_bus_group_code": "DOM",
                        "currency_code": "USD",
                        "payment_terms_days": 30,
                    },
                ).status_code,
                201,
            )

        self.assertEqual(
            self.client.put(
                "/api/v1/receivables/posting-groups/CDOM",
                json={
                    "code": "CDOM",
                    "name": "Domestic Customers",
                    "receivables_account_id": self.acct_ar,
                    "sales_revenue_account_id": self.acct_rev,
                },
            ).status_code,
            200,
        )
        self.assertEqual(
            self.client.post(
                "/api/v1/receivables/customers",
                json={
                    "code": "CUST-1",
                    "name": "Beta Retail",
                    "customer_posting_group_code": "CDOM",
                    "vat_bus_group_code": "DOM",
                    "currency_code": "USD",
                    "payment_terms_days": 30,
                    "email": "ap@betaretail.test",
                },
            ).status_code,
            201,
        )

    def _post_purchase_inv(self, vendor_code: str, posting_date: str, amount: str) -> tuple[str, int]:
        cr = self.client.post(
            "/api/v1/purchases/documents",
            json={
                "document_type": "invoice",
                "vendor_code": vendor_code,
                "order_date": posting_date,
                "posting_date": posting_date,
                "lines": [
                    {
                        "line_type": "gl_account",
                        "gl_account_id": self.acct_exp,
                        "description": "Services",
                        "quantity": "1",
                        "unit_cost": amount,
                        "vat_prod_group_code": "STD",
                    }
                ],
            },
        )
        self.assertEqual(cr.status_code, 201, cr.text)
        post = self.client.post(
            f"/api/v1/purchases/documents/{cr.json()['document_no']}/post",
            json={"receive": False, "invoice": True},
        )
        self.assertEqual(post.status_code, 200, post.text)
        return post.json()["posted_invoice_no"], post.json()["vendor_ledger_entry_no"]

    def _post_sales_inv(self, customer_code: str, posting_date: str, amount: str) -> tuple[str, int]:
        cr = self.client.post(
            "/api/v1/sales/documents",
            json={
                "document_type": "invoice",
                "customer_code": customer_code,
                "order_date": posting_date,
                "posting_date": posting_date,
                "lines": [
                    {
                        "line_type": "gl_account",
                        "gl_account_id": self.acct_rev,
                        "description": "Consulting",
                        "quantity": "1",
                        "unit_price": amount,
                        "vat_prod_group_code": "STD",
                    }
                ],
            },
        )
        self.assertEqual(cr.status_code, 201, cr.text)
        post = self.client.post(
            f"/api/v1/sales/documents/{cr.json()['document_no']}/post",
            json={"ship": False, "invoice": True},
        )
        self.assertEqual(post.status_code, 200, post.text)
        return post.json()["posted_invoice_no"], post.json()["customer_ledger_entry_no"]

    def test_ap_unapply_statement_suggest_and_batch_pay(self) -> None:
        # 1. Post 2 invoices for VEND-1 (1100 due 2026-05-01, 550 due 2026-06-09) & 1 for VEND-2 (440 due 2026-06-14)
        inv1_no, inv1_eno = self._post_purchase_inv("VEND-1", "2026-04-01", "1000")
        _inv2_no, _inv2_eno = self._post_purchase_inv("VEND-1", "2026-05-10", "500")
        _inv3_no, inv3_eno = self._post_purchase_inv("VEND-2", "2026-05-15", "400")

        # 2. Pay VEND-1 1100 (auto-applies to inv1) -> verify cancel is blocked while applied
        pay1 = self.client.post(
            "/api/v1/payables/payments/post",
            json={
                "posting_date": "2026-04-25",
                "vendor_code": "VEND-1",
                "amount": "1100",
                "bank_gl_account_id": self.acct_bank,
            },
        )
        self.assertEqual(pay1.status_code, 201, pay1.text)
        self.assertEqual(pay1.json()["applied_entry_nos"], [inv1_eno])

        blocked_cancel = self.client.post(
            f"/api/v1/purchases/invoices/{inv1_no}/cancel",
            json={"posting_date": "2026-05-02", "reason": "Wrong vendor"},
        )
        self.assertEqual(blocked_cancel.status_code, 409, blocked_cancel.text)

        # 3. List applications & Unapply -> unlocks cancel!
        apps = self.client.get("/api/v1/payables/applications?vendor_code=VEND-1")
        self.assertEqual(apps.status_code, 200, apps.text)
        self.assertEqual(len(apps.json()), 1)
        app_no = apps.json()[0]["entry_no"]

        unapp = self.client.post(
            f"/api/v1/payables/applications/{app_no}/unapply",
            json={"unapply_date": "2026-05-02", "reason": "Need to cancel invoice"},
        )
        self.assertEqual(unapp.status_code, 200, unapp.text)
        self.assertTrue(unapp.json()["source_open"])
        self.assertTrue(unapp.json()["target_open"])
        self.assertEqual(Decimal(unapp.json()["target_remaining_lcy"]), Decimal("-1100"))

        # Duplicate unapply must fail with 409
        dup_unapp = self.client.post(
            f"/api/v1/payables/applications/{app_no}/unapply",
            json={"reason": "Retry"},
        )
        self.assertEqual(dup_unapp.status_code, 409, dup_unapp.text)

        # Now cancel inv1 succeeds!
        ok_cancel = self.client.post(
            f"/api/v1/purchases/invoices/{inv1_no}/cancel",
            json={"posting_date": "2026-05-02", "reason": "Cancelled after unapply"},
        )
        self.assertEqual(ok_cancel.status_code, 200, ok_cancel.text)

        # 4. Vendor Statement for VEND-1 (from 2026-05-01 to 2026-06-30)
        # Before May 1: +1100 inv1, -1100 payment => opening = 0.00
        # May: -1100 cancel CM (debit), +550 inv2 (credit) => closing = -550 (vendor owes us 550 unapplied payment credit!)
        stmt = self.client.get(
            "/api/v1/payables/vendors/VEND-1/statement?from_date=2026-05-01&to_date=2026-06-30"
        )
        self.assertEqual(stmt.status_code, 200, stmt.text)
        st = stmt.json()
        self.assertEqual(Decimal(st["opening_balance_lcy"]), Decimal("0"))
        self.assertEqual(Decimal(st["period_credits_lcy"]), Decimal("550"))
        self.assertEqual(Decimal(st["period_debits_lcy"]), Decimal("1100"))
        self.assertEqual(Decimal(st["closing_balance_lcy"]), Decimal("-550"))

        # 5. Suggest Vendor Payments:
        # VEND-1 has 550 open invoice AND 1100 unapplied payment credit -> net_vendor_credits=True excludes VEND-1!
        # VEND-2 has 440 open invoice due 2026-06-14.
        sug_cap = self.client.post(
            "/api/v1/payables/payments/suggest",
            json={"last_payment_date": "2026-06-20", "max_total_lcy": "300", "net_vendor_credits": True},
        )
        self.assertEqual(sug_cap.status_code, 200, sug_cap.text)
        self.assertTrue(sug_cap.json()["budget_capped"])
        self.assertEqual(sug_cap.json()["vendor_count"], 1)
        self.assertEqual(sug_cap.json()["vendors"][0]["vendor_code"], "VEND-2")
        self.assertEqual(Decimal(sug_cap.json()["total_suggested_lcy"]), Decimal("300"))

        sug_full = self.client.post(
            "/api/v1/payables/payments/suggest",
            json={"last_payment_date": "2026-06-20", "vendor_code": "VEND-2"},
        )
        self.assertEqual(sug_full.status_code, 200, sug_full.text)
        self.assertFalse(sug_full.json()["budget_capped"])
        self.assertEqual(Decimal(sug_full.json()["total_suggested_lcy"]), Decimal("440"))

        # 6. Execute Batch Payment for VEND-2
        batch = self.client.post(
            "/api/v1/payables/payments/execute-batch",
            json={
                "posting_date": "2026-06-20",
                "bank_gl_account_id": self.acct_bank,
                "items": [{"vendor_code": "VEND-2", "amount": "440", "apply_to_entry_nos": [inv3_eno]}],
            },
        )
        self.assertEqual(batch.status_code, 201, batch.text)
        self.assertEqual(batch.json()["payment_count"], 1)
        self.assertEqual(Decimal(batch.json()["total_paid_lcy"]), Decimal("440"))

        # AP Aging GL Tie check
        aging = self.client.get("/api/v1/payables/reports/aging?as_of_date=2026-06-20").json()
        self.assertTrue(all(row["tied"] for row in aging["gl_tie"]))

    def test_ar_unapply_statement_and_reminders_dunning(self) -> None:
        # 1. Post 2 sales invoices for CUST-1: 1100 due 2026-05-01, 550 due 2026-06-14
        _inv1_no, inv1_eno = self._post_sales_inv("CUST-1", "2026-04-01", "1000")
        _inv2_no, _inv2_eno = self._post_sales_inv("CUST-1", "2026-05-15", "500")

        # 2. Post partial receipt 500 -> applies to inv1 (600 left)
        rcp = self.client.post(
            "/api/v1/receivables/receipts/post",
            json={
                "posting_date": "2026-05-10",
                "customer_code": "CUST-1",
                "amount": "500",
                "bank_gl_account_id": self.acct_bank,
            },
        )
        self.assertEqual(rcp.status_code, 201, rcp.text)
        rcp_eno = rcp.json()["receipt_entry"]["entry_no"]

        # 3. Unapply & verify restored remaining, then re-apply
        apps = self.client.get("/api/v1/receivables/applications?customer_code=CUST-1").json()
        self.assertEqual(len(apps), 1)
        app_no = apps[0]["entry_no"]

        unapp = self.client.post(
            f"/api/v1/receivables/applications/{app_no}/unapply",
            json={"unapply_date": "2026-05-11", "reason": "Re-allocate receipt"},
        )
        self.assertEqual(unapp.status_code, 200, unapp.text)
        self.assertEqual(Decimal(unapp.json()["target_remaining_lcy"]), Decimal("1100"))
        self.assertEqual(Decimal(unapp.json()["source_remaining_lcy"]), Decimal("-500"))
        self.assertEqual(
            self.client.post(f"/api/v1/receivables/applications/{app_no}/unapply", json={}).status_code,
            409,
        )

        # Re-apply 500 to inv1
        reapp = self.client.post(
            "/api/v1/receivables/apply",
            json={"posting_date": "2026-05-11", "source_entry_no": rcp_eno, "target_entry_no": inv1_eno},
        )
        self.assertEqual(reapp.status_code, 200, reapp.text)

        # 4. Customer Statement (2026-05-01 to 2026-07-01)
        stmt = self.client.get(
            "/api/v1/receivables/customers/CUST-1/statement?from_date=2026-05-01&to_date=2026-07-01"
        )
        self.assertEqual(stmt.status_code, 200, stmt.text)
        st = stmt.json()
        self.assertEqual(Decimal(st["opening_balance_lcy"]), Decimal("1100"))
        self.assertEqual(Decimal(st["period_debits_lcy"]), Decimal("550"))
        self.assertEqual(Decimal(st["period_credits_lcy"]), Decimal("500"))
        self.assertEqual(Decimal(st["closing_balance_lcy"]), Decimal("1150"))
        self.assertEqual(Decimal(st["aging"]["total_lcy"]), Decimal("1150"))

        # 5. Suggest Customer Reminders as of 2026-07-15 (grace 5 days, 12% APR, $25 fee)
        sug = self.client.post(
            "/api/v1/receivables/reminders/suggest",
            json={
                "as_of_date": "2026-07-15",
                "grace_days": 5,
                "interest_rate_annual_pct": "12",
                "reminder_fee_lcy": "25",
            },
        )
        self.assertEqual(sug.status_code, 200, sug.text)
        self.assertEqual(sug.json()["customer_count"], 1)
        cs = sug.json()["customers"][0]
        self.assertEqual(cs["reminder_level"], 3)
        self.assertEqual(Decimal(cs["overdue_principal_lcy"]), Decimal("1150"))
        self.assertGreater(Decimal(cs["interest_lcy"]), Decimal("0"))
        self.assertEqual(Decimal(cs["fee_lcy"]), Decimal("25.00"))
        expected_charge = Decimal(cs["interest_lcy"]) + Decimal("25.00")

        # 6. Issue Customer Reminders WITH GL + AR posting of interest & fee
        iss = self.client.post(
            "/api/v1/receivables/reminders/issue",
            json={
                "posting_date": "2026-07-15",
                "grace_days": 5,
                "interest_rate_annual_pct": "12",
                "reminder_fee_lcy": "25",
                "post_fee_and_interest": True,
                "interest_income_account_id": self.acct_int_inc,
            },
        )
        self.assertEqual(iss.status_code, 201, iss.text)
        self.assertEqual(iss.json()["issued_count"], 1)
        rem = iss.json()["reminders"][0]
        self.assertIsNotNone(rem["gl_transaction_no"])
        self.assertIsNotNone(rem["charge_ledger_entry_no"])

        # List issued reminders
        lst = self.client.get("/api/v1/receivables/reminders?customer_code=CUST-1")
        self.assertEqual(lst.status_code, 200, lst.text)
        self.assertEqual(len(lst.json()), 1)

        # Verify AR GL Balance == 1150 + expected_charge & AR Aging GL Tie = True
        self.assertEqual(self._gl_bal(self.acct_ar), Decimal("1150") + expected_charge)
        aging = self.client.get("/api/v1/receivables/reports/aging?as_of_date=2026-07-15").json()
        self.assertTrue(all(row["tied"] for row in aging["gl_tie"]))


if __name__ == "__main__":
    unittest.main()
