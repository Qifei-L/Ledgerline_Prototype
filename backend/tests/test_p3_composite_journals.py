"""P3 跨子账一般日记账（app/modules/journals/）全链路集成测试：
覆盖 AR/AP 往来对冲（单凭证自动核销双方发票）、含税费用自动拆税 + 银行子账同步落盘、
沙箱预览过账（preview-posting）、月末计提次月自动冲回（auto_reverse_date）与批次批量过账（Batch Post）。
"""

from __future__ import annotations

import unittest
from decimal import Decimal

from fastapi.testclient import TestClient

from app.infra.db import Base, engine
from app.main import app


class P3CompositeJournalsTest(unittest.TestCase):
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

        self.acct_bank = self._acct("1010", "Bank USD", "asset", "current_asset", "balance_sheet", direct=False)
        self.acct_ar = self._acct("1120", "Accounts Receivable", "asset", "current_asset", "balance_sheet", direct=False)
        self.acct_vat_in = self._acct("1310", "Input VAT", "asset", "current_asset", "balance_sheet", direct=False)
        self.acct_ap = self._acct("2010", "Accounts Payable", "liability", "current_liability", "balance_sheet", direct=False)
        self.acct_accrued = self._acct("2150", "Accrued Expenses", "liability", "current_liability", "balance_sheet")
        self.acct_vat_out = self._acct("2210", "Output VAT", "liability", "current_liability", "balance_sheet", direct=False)
        self.acct_rev = self._acct("4010", "Sales Revenue", "revenue", "operating_revenue", "income_statement")
        self.acct_exp = self._acct("6010", "Operating Expense", "expense", "operating_expense", "income_statement")

        # Bank Posting Group + Bank Account subledger
        self.assertIn(
            self.client.put(
                "/api/v1/bank/posting-groups/BPG-USD",
                json={"code": "BPG-USD", "name": "USD Operating Banks", "gl_account_id": self.acct_bank},
            ).status_code,
            (200, 201),
        )
        self.assertEqual(
            self.client.post(
                "/api/v1/bank/accounts",
                json={"code": "BANK-USD", "name": "Main Operating USD", "currency_code": "USD", "posting_group_code": "BPG-USD"},
            ).status_code,
            201,
        )

        # Tax 10%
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

        # Vendor & Customer
        self.assertEqual(
            self.client.put(
                "/api/v1/payables/posting-groups/VDOM",
                json={"code": "VDOM", "name": "Domestic Vendors", "payables_account_id": self.acct_ap},
            ).status_code,
            200,
        )
        self.assertEqual(
            self.client.post(
                "/api/v1/payables/vendors",
                json={"code": "VEND-1", "name": "Dual Partner Ltd", "vendor_posting_group_code": "VDOM", "vat_bus_group_code": "DOM"},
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
                json={"code": "CUST-1", "name": "Dual Partner Ltd", "customer_posting_group_code": "CDOM", "vat_bus_group_code": "DOM"},
            ).status_code,
            201,
        )

    def test_ar_ap_netting_vat_bank_and_batch_auto_reverse(self) -> None:
        # 1. Create open Purchase Invoice ($550) & Sales Invoice ($550)
        pi_draft = self.client.post(
            "/api/v1/purchases/documents",
            json={
                "document_type": "invoice",
                "vendor_code": "VEND-1",
                "order_date": "2026-06-01",
                "lines": [{"line_type": "gl_account", "gl_account_id": self.acct_exp, "quantity": "1", "unit_cost": "500", "vat_prod_group_code": "STD"}],
            },
        )
        self.assertEqual(pi_draft.status_code, 201, pi_draft.text)
        pi_no = self.client.post(
            f"/api/v1/purchases/documents/{pi_draft.json()['document_no']}/post",
            json={"receive": False, "invoice": True},
        ).json()["posted_invoice_no"]

        si_draft = self.client.post(
            "/api/v1/sales/documents",
            json={
                "document_type": "invoice",
                "customer_code": "CUST-1",
                "order_date": "2026-06-01",
                "lines": [{"line_type": "gl_account", "gl_account_id": self.acct_rev, "quantity": "1", "unit_price": "500", "vat_prod_group_code": "STD"}],
            },
        )
        self.assertEqual(si_draft.status_code, 201, si_draft.text)
        si_no = self.client.post(
            f"/api/v1/sales/documents/{si_draft.json()['document_no']}/post",
            json={"ship": False, "invoice": True},
        ).json()["posted_invoice_no"]

        # 2. AR/AP Netting Composite Voucher (Dr AP VEND-1 550 / Cr AR CUST-1 550, auto-apply both!)
        net_v = self.client.post(
            "/api/v1/journals/vouchers",
            json={
                "batch_code": "NETTING",
                "posting_date": "2026-06-10",
                "description": "AR/AP Bilateral Netting",
                "lines": [
                    {"account_type": "vendor", "subledger_code": "VEND-1", "amount": "550", "applies_to_doc_no": pi_no},
                    {"account_type": "customer", "subledger_code": "CUST-1", "amount": "-550", "applies_to_doc_no": si_no},
                ],
            },
        )
        self.assertEqual(net_v.status_code, 201, net_v.text)
        net_vno = net_v.json()["voucher_no"]

        # Preview first
        prev = self.client.post(f"/api/v1/journals/vouchers/{net_vno}/preview-posting", json={})
        self.assertEqual(prev.status_code, 200, prev.text)
        self.assertTrue(prev.json()["balanced"])
        self.assertEqual(prev.json()["vendor_entry_count"], 1)
        self.assertEqual(prev.json()["customer_entry_count"], 1)

        # Post Netting
        net_post = self.client.post(f"/api/v1/journals/vouchers/{net_vno}/post", json={})
        self.assertEqual(net_post.status_code, 200, net_post.text)
        self.assertEqual(len(net_post.json()["applied_entries"]), 2)
        self.assertEqual(self._gl_bal(self.acct_ap), Decimal("0.00"))
        self.assertEqual(self._gl_bal(self.acct_ar), Decimal("0.00"))
        self.assertEqual(len(self.client.get("/api/v1/payables/ledger-entries?open_only=true").json()), 0)
        self.assertEqual(len(self.client.get("/api/v1/receivables/ledger-entries?open_only=true").json()), 0)

        # 3. VAT-inclusive Expense + Bank Subledger Payment in one Composite Voucher
        exp_v = self.client.post(
            "/api/v1/journals/vouchers",
            json={
                "batch_code": "EXPENSES",
                "posting_date": "2026-06-15",
                "description": "Direct Bank Fee / Travel Expense incl. 10% VAT",
                "lines": [
                    {
                        "account_type": "gl_account",
                        "gl_account_id": self.acct_exp,
                        "amount": "110",
                        "vat_bus_group_code": "DOM",
                        "vat_prod_group_code": "STD",
                        "vat_direction": "purchase",
                        "prices_include_vat": True,
                    },
                    {"account_type": "bank_account", "subledger_code": "BANK-USD", "amount": "-110"},
                ],
            },
        )
        self.assertEqual(exp_v.status_code, 201, exp_v.text)
        exp_post = self.client.post(f"/api/v1/journals/vouchers/{exp_v.json()['voucher_no']}/post", json={})
        self.assertEqual(exp_post.status_code, 200, exp_post.text)
        self.assertEqual(len(exp_post.json()["vat_entry_nos"]), 1)
        self.assertEqual(len(exp_post.json()["bank_ledger_entry_nos"]), 1)
        # Expense = 500 (from PI) + 100 (net of 110) = 600; Input VAT = 50 + 10 = 60; Bank = -110
        self.assertEqual(self._gl_bal(self.acct_exp), Decimal("600.00"))
        self.assertEqual(self._gl_bal(self.acct_vat_in), Decimal("60.00"))
        self.assertEqual(self._gl_bal(self.acct_bank), Decimal("-110.00"))

        # 4. Month-end Batch Post with Auto-Reverse Accrual + AR Write-off
        v_acc = self.client.post(
            "/api/v1/journals/vouchers",
            json={
                "batch_code": "MONTHEND",
                "posting_date": "2026-06-30",
                "auto_reverse_date": "2026-07-01",
                "auto_post_reversal": True,
                "description": "June Utility Accrual",
                "lines": [
                    {"account_type": "gl_account", "gl_account_id": self.acct_exp, "amount": "300"},
                    {"account_type": "gl_account", "gl_account_id": self.acct_accrued, "amount": "-300"},
                ],
            },
        )
        self.assertEqual(v_acc.status_code, 201, v_acc.text)

        v_adj = self.client.post(
            "/api/v1/journals/vouchers",
            json={
                "batch_code": "MONTHEND",
                "posting_date": "2026-06-30",
                "description": "Opening / Adjustment AR",
                "lines": [
                    {"account_type": "customer", "subledger_code": "CUST-1", "amount": "200", "due_date": "2026-07-30"},
                    {"account_type": "gl_account", "gl_account_id": self.acct_rev, "amount": "-200"},
                ],
            },
        )
        self.assertEqual(v_adj.status_code, 201, v_adj.text)

        bpost = self.client.post("/api/v1/journals/batches/MONTHEND/post", json={})
        self.assertEqual(bpost.status_code, 200, bpost.text)
        self.assertEqual(bpost.json()["posted_count"], 2)
        acc_res = bpost.json()["results"][0]
        self.assertIsNotNone(acc_res["reversal_voucher_no"])
        self.assertIsNotNone(acc_res["reversal_gl_transaction_no"])
        # Because accrual auto-reversed on July 1, cumulative Accrued Expenses = 0.00!
        self.assertEqual(self._gl_bal(self.acct_accrued), Decimal("0.00"))
        # AR GL Tie check
        ar_aging = self.client.get("/api/v1/receivables/reports/aging?as_of_date=2026-07-15").json()
        self.assertTrue(all(row["tied"] for row in ar_aging["gl_tie"]))
        self.assertEqual(Decimal(ar_aging["total_receivable_lcy"]), Decimal("200"))


    def test_fx_conversion_copy_reverse_export_and_single_openapi_surface(self) -> None:
        # Setup EUR currency & exchange rate 1 EUR = 1.10 USD
        self.assertEqual(
            self.client.put(
                "/api/v1/gl/currencies",
                json={"code": "EUR", "name": "Euro", "rounding_precision": "0.01"},
            ).status_code,
            200,
        )
        self.assertEqual(
            self.client.put(
                "/api/v1/gl/exchange-rates",
                json={"from_currency": "EUR", "to_currency": "USD", "effective_date": "2026-06-01", "rate_type": "M", "rate": "1.10"},
            ).status_code,
            200,
        )

        # 1. Create FX composite voucher (EUR 100 expense / Bank USD -110 auto-converted!)
        v = self.client.post(
            "/api/v1/journals/vouchers",
            json={
                "batch_code": "FX",
                "posting_date": "2026-06-15",
                "description": "EUR Software Subscription",
                "lines": [
                    {"account_type": "gl_account", "gl_account_id": self.acct_exp, "source_currency_code": "EUR", "source_amount": "100"},
                    {"account_type": "bank_account", "subledger_code": "BANK-USD", "source_currency_code": "EUR", "source_amount": "-100"},
                ],
            },
        )
        self.assertEqual(v.status_code, 201, v.text)
        vno = v.json()["voucher_no"]
        self.assertEqual(Decimal(v.json()["lines"][0]["amount"]), Decimal("110.00"))
        self.assertEqual(v.json()["lines"][0]["source_currency_code"], "EUR")

        # Post it
        p_res = self.client.post(f"/api/v1/journals/vouchers/{vno}/post", json={})
        self.assertEqual(p_res.status_code, 200, p_res.text)
        self.assertEqual(self._gl_bal(self.acct_exp), Decimal("110.00"))
        self.assertEqual(self._gl_bal(self.acct_bank), Decimal("-110.00"))

        # 2. Export printable HTML
        exp = self.client.get(f"/api/v1/journals/vouchers/{vno}/export")
        self.assertEqual(exp.status_code, 200, exp.text)
        self.assertIn("text/html", exp.headers["content-type"])
        self.assertIn(vno, exp.text)
        self.assertIn("EUR", exp.text)

        # 3. Copy posted voucher into a new draft
        cp = self.client.post(
            f"/api/v1/journals/vouchers/{vno}/copy",
            json={"posting_date": "2026-07-01", "batch_code": "JULY"},
        )
        self.assertEqual(cp.status_code, 201, cp.text)
        self.assertEqual(cp.json()["status"], "draft")
        self.assertEqual(cp.json()["batch_code"], "JULY")
        self.assertEqual(len(cp.json()["lines"]), 2)

        # 4. Reverse posted voucher -> balances return to 0.00 & duplicate reverse blocked
        rev = self.client.post(
            f"/api/v1/journals/vouchers/{vno}/reverse",
            json={"posting_date": "2026-06-20", "reason": "Duplicate booking"},
        )
        self.assertEqual(rev.status_code, 200, rev.text)
        self.assertEqual(self._gl_bal(self.acct_exp), Decimal("0.00"))
        self.assertEqual(self._gl_bal(self.acct_bank), Decimal("0.00"))
        self.assertEqual(self.client.get(f"/api/v1/journals/vouchers/{vno}").json()["status"], "reversed")
        self.assertEqual(
            self.client.post(f"/api/v1/journals/vouchers/{vno}/reverse", json={}).status_code,
            409,
        )

        # 5. OpenAPI schema exposes ONLY /api/v1/journals/vouchers*, NOT legacy /api/v1/gl/vouchers*
        paths = app.openapi()["paths"]
        self.assertFalse(any(k.startswith("/api/v1/gl/vouchers") for k in paths))
        self.assertIn("/api/v1/journals/vouchers", paths)
        self.assertIn("/api/v1/journals/vouchers/{voucher_no}/copy", paths)
        self.assertIn("/api/v1/journals/vouchers/{voucher_no}/reverse", paths)
        self.assertIn("/api/v1/journals/vouchers/{voucher_no}/export", paths)


    def test_fixed_asset_composite_voucher_payment_batch_and_bank_gl_tie(self) -> None:
        # 1. Create Fixed Asset GL accounts, posting group, depreciation book & asset card
        fa_cost = self._acct("1500", "Fixed Assets", "asset", "fixed_asset", "balance_sheet", direct=False)
        fa_accum = self._acct("1510", "Accum Depr", "asset", "fixed_asset", "balance_sheet", direct=False)
        fa_depr = self._acct("6200", "Depr Expense", "expense", "operating_expense", "income_statement")
        fa_gain = self._acct("7010", "Disposal Gain", "income", "other_income", "income_statement")
        fa_loss = self._acct("7020", "Disposal Loss", "expense", "operating_expense", "income_statement")

        r = self.client.put(
            "/api/v1/assets/posting-groups/VEH-FA",
            json={
                "code": "VEH-FA",
                "name": "Vehicles FA",
                "acquisition_cost_account_id": fa_cost,
                "accumulated_depreciation_account_id": fa_accum,
                "depreciation_expense_account_id": fa_depr,
                "disposal_gain_account_id": fa_gain,
                "disposal_loss_account_id": fa_loss,
            },
        )
        self.assertEqual(r.status_code, 200, r.text)

        r = self.client.put(
            "/api/v1/assets/depreciation-books/COMPANY",
            json={"code": "COMPANY", "name": "Company Book", "gl_integration": True, "is_default": True},
        )
        self.assertEqual(r.status_code, 200, r.text)

        r = self.client.post(
            "/api/v1/assets/items",
            json={
                "code": "FA-DEMO-01",
                "name": "Showroom Demo Car",
                "fa_posting_group_code": "VEH-FA",
            },
        )
        self.assertEqual(r.status_code, 201, r.text)
        r = self.client.put(
            "/api/v1/assets/items/FA-DEMO-01/books",
            json={
                "depreciation_book_code": "COMPANY",
                "depreciation_method": "straight_line",
                "no_of_depreciation_months": 60,
                "salvage_value": "2000.00",
            },
        )
        self.assertEqual(r.status_code, 200, r.text)

        # 2. Acquire FA via Composite Journal (fixed_asset + bank_account) -> single atomic tx
        v = self.client.post(
            "/api/v1/journals/vouchers",
            json={
                "voucher_no": "CJ-FA-001",
                "batch_code": "CAPEX",
                "posting_date": "2026-02-01",
                "description": "Cash acquisition of Showroom Demo Car",
                "lines": [
                    {
                        "account_type": "fixed_asset",
                        "subledger_code": "FA-DEMO-01",
                        "subledger_doc_type": "acquisition",
                        "depreciation_book_code": "COMPANY",
                        "amount": "20000.00",
                        "description": "Acquire FA-DEMO-01",
                    },
                    {
                        "account_type": "bank_account",
                        "subledger_code": "BANK-USD",
                        "amount": "-20000.00",
                        "description": "Wire transfer for FA-DEMO-01",
                    },
                ],
            },
        )
        self.assertEqual(v.status_code, 201, v.text)

        prev = self.client.post("/api/v1/journals/vouchers/CJ-FA-001/preview-posting", json={})
        self.assertEqual(prev.status_code, 200, prev.text)
        self.assertEqual(prev.json()["fa_entry_count"], 1)
        self.assertEqual(prev.json()["bank_entry_count"], 1)
        self.assertTrue(prev.json()["balanced"])

        posted = self.client.post("/api/v1/journals/vouchers/CJ-FA-001/post", json={})
        self.assertEqual(posted.status_code, 200, posted.text)
        self.assertEqual(len(posted.json()["fa_ledger_entry_nos"]), 1)
        self.assertEqual(len(posted.json()["bank_ledger_entry_nos"]), 1)

        # Verify FA Book Value & Bank GL-Tie are BOTH 100% tied
        fa_rep = self.client.get("/api/v1/assets/reports/book-value?as_of_date=2026-02-28&depreciation_book_code=COMPANY")
        self.assertEqual(fa_rep.status_code, 200, fa_rep.text)
        self.assertEqual(Decimal(fa_rep.json()["rows"][0]["acquisition_cost"]), Decimal("20000.00"))
        self.assertTrue(all(t["tied"] for t in fa_rep.json()["gl_tie"]))

        bank_tie = self.client.get("/api/v1/bank/reports/gl-tie?as_of_date=2026-02-28")
        self.assertEqual(bank_tie.status_code, 200, bank_tie.text)
        self.assertTrue(bank_tie.json()["all_tied"])
        self.assertEqual(Decimal(bank_tie.json()["total_subledger_lcy"]), Decimal("-20000.00"))
        self.assertEqual(Decimal(bank_tie.json()["total_gl_lcy"]), Decimal("-20000.00"))

        # 3. Create open Vendor Invoice via Composite Journal, then run L5 Payment Batch from Suggestion
        inv = self.client.post(
            "/api/v1/journals/vouchers",
            json={
                "voucher_no": "VINV-SUGG-01",
                "batch_code": "AP",
                "posting_date": "2026-02-05",
                "description": "Vendor Freight Invoice",
                "lines": [
                    {"account_type": "gl_account", "gl_account_id": self.acct_exp, "amount": "5000.00"},
                    {
                        "account_type": "vendor",
                        "subledger_code": "VEND-1",
                        "subledger_doc_type": "invoice",
                        "due_date": "2026-02-20",
                        "amount": "-5000.00",
                    },
                ],
            },
        )
        self.assertEqual(inv.status_code, 201, inv.text)
        self.assertEqual(self.client.post("/api/v1/journals/vouchers/VINV-SUGG-01/post", json={}).status_code, 200)

        batch_res = self.client.post(
            "/api/v1/journals/payments/from-suggestion",
            json={
                "bank_account_code": "BANK-USD",
                "batch_code": "AP-PAY-FEB",
                "posting_date": "2026-02-25",
                "last_payment_date": "2026-02-28",
                "auto_post": True,
            },
        )
        self.assertEqual(batch_res.status_code, 201, batch_res.text)
        bdata = batch_res.json()
        self.assertEqual(bdata["voucher_count"], 1)
        self.assertEqual(bdata["posted_count"], 1)
        self.assertEqual(Decimal(bdata["total_payment_lcy"]), Decimal("5000.00"))
        self.assertEqual(len(bdata["post_results"][0]["applied_entries"]), 1)

        # Verify AP is fully paid (0.00) and Bank GL-Tie is still 100% tied (-25000.00)
        ap_aging = self.client.get("/api/v1/payables/reports/aging?as_of_date=2026-02-28")
        self.assertEqual(ap_aging.status_code, 200, ap_aging.text)
        self.assertEqual(Decimal(ap_aging.json()["total_payable_lcy"]), Decimal("0"))

        bank_tie2 = self.client.get("/api/v1/bank/reports/gl-tie?as_of_date=2026-02-28")
        self.assertEqual(bank_tie2.status_code, 200, bank_tie2.text)
        self.assertTrue(bank_tie2.json()["all_tied"])
        self.assertEqual(Decimal(bank_tie2.json()["total_subledger_lcy"]), Decimal("-25000.00"))
        self.assertEqual(Decimal(bank_tie2.json()["total_gl_lcy"]), Decimal("-25000.00"))

        # 4. Standalone FA acquisition MUST NOT bypass bank control account direct_posting=False guard
        bad_fa = self.client.post(
            "/api/v1/assets/acquisitions/post",
            json={
                "fa_code": "FA-DEMO-01",
                "depreciation_book_code": "COMPANY",
                "posting_date": "2026-02-10",
                "amount": "1000.00",
                "offset_gl_account_id": self.acct_bank,
                "description": "Illegal direct bypass of bank control account",
            },
        )
        self.assertEqual(bad_fa.status_code, 422, bad_fa.text)

        # 5. Legacy cross-bank AP/AR routes are hidden from public OpenAPI (unified under /api/v1/journals/*)
        openapi_paths = app.openapi()["paths"]
        self.assertNotIn("/api/v1/payables/payments/post", openapi_paths)
        self.assertNotIn("/api/v1/payables/payments/execute-batch", openapi_paths)
        self.assertNotIn("/api/v1/receivables/receipts/post", openapi_paths)
        self.assertIn("/api/v1/journals/payments/from-suggestion", openapi_paths)
        self.assertIn("/api/v1/bank/reports/gl-tie", openapi_paths)


    def test_reversal_ownership_deleted_legacy_routes_and_subledger_guards(self) -> None:
        # 1. Legacy L2 GL transaction reverse & L3 bank posting/reversal routes are physically removed (404)
        for path in [
            "/api/v1/gl/transactions/1/reverse",
            "/api/v1/bank/transactions/post",
            "/api/v1/bank/transfers/post",
            "/api/v1/bank/entries/1/reverse",
        ]:
            self.assertEqual(self.client.post(path, json={}).status_code, 404, path)

        # 2. Applied AP payment reversal is BLOCKED (409) until unapplied, then succeeds & marks gl_register.reversed=True
        self.assertEqual(
            self.client.post(
                "/api/v1/journals/vouchers",
                json={
                    "voucher_no": "VINV-REV-01",
                    "posting_date": "2026-03-01",
                    "lines": [
                        {"account_type": "gl_account", "gl_account_id": self.acct_exp, "amount": "500.00"},
                        {"account_type": "vendor", "subledger_code": "VEND-1", "subledger_doc_type": "invoice", "amount": "-500.00"},
                    ],
                },
            ).status_code,
            201,
        )
        self.assertEqual(self.client.post("/api/v1/journals/vouchers/VINV-REV-01/post", json={}).status_code, 200)

        self.assertEqual(
            self.client.post(
                "/api/v1/journals/vouchers",
                json={
                    "voucher_no": "VPAY-REV-01",
                    "posting_date": "2026-03-02",
                    "lines": [
                        {"account_type": "vendor", "subledger_code": "VEND-1", "subledger_doc_type": "payment", "applies_to_doc_no": "VINV-REV-01", "amount": "500.00"},
                        {"account_type": "bank_account", "subledger_code": "BANK-USD", "amount": "-500.00"},
                    ],
                },
            ).status_code,
            201,
        )
        self.assertEqual(self.client.post("/api/v1/journals/vouchers/VPAY-REV-01/post", json={}).status_code, 200)

        # Attempt to reverse while applied -> 409 Conflict
        blocked_ap = self.client.post("/api/v1/journals/vouchers/VPAY-REV-01/reverse", json={"posting_date": "2026-03-03"})
        self.assertEqual(blocked_ap.status_code, 409, blocked_ap.text)

        # Unapply first -> now reversal succeeds!
        apps = self.client.get("/api/v1/payables/applications?vendor_code=VEND-1").json()
        self.assertEqual(len(apps), 1)
        self.assertEqual(
            self.client.post(
                f"/api/v1/payables/applications/{apps[0]['entry_no']}/unapply",
                json={"unapply_date": "2026-03-03", "reason": "Unapply before reversal"},
            ).status_code,
            200,
        )
        ok_ap = self.client.post("/api/v1/journals/vouchers/VPAY-REV-01/reverse", json={"posting_date": "2026-03-03"})
        self.assertEqual(ok_ap.status_code, 200, ok_ap.text)

        # Double reversal (-REV-REV) MUST be blocked with 409!
        rev_vno = ok_ap.json()["voucher_no"]
        dbl = self.client.post(f"/api/v1/journals/vouchers/{rev_vno}/reverse", json={"posting_date": "2026-03-04"})
        self.assertEqual(dbl.status_code, 409, dbl.text)

        # GL register for VPAY-REV-01 MUST be marked reversed=True
        regs = self.client.get("/api/v1/gl/registers").json()
        self.assertTrue(any(r["reversed"] for r in regs))

        # 3. Depreciated Fixed Asset acquisition reversal MUST be blocked with 409
        fa_cost = self._acct("1501", "FA Cost Guard", "asset", "fixed_asset", "balance_sheet", direct=False)
        fa_acc = self._acct("1511", "FA Acc Guard", "asset", "fixed_asset", "balance_sheet", direct=False)
        fa_dep = self._acct("6201", "FA Dep Guard", "expense", "operating_expense", "income_statement")
        fa_g = self._acct("7011", "FA Gain Guard", "income", "other_income", "income_statement")
        fa_l = self._acct("7021", "FA Loss Guard", "expense", "operating_expense", "income_statement")
        self.client.put("/api/v1/assets/posting-groups/FA-G", json={
            "code": "FA-G", "name": "FA Guard",
            "acquisition_cost_account_id": fa_cost, "accumulated_depreciation_account_id": fa_acc,
            "depreciation_expense_account_id": fa_dep, "disposal_gain_account_id": fa_g, "disposal_loss_account_id": fa_l,
        })
        self.client.put("/api/v1/assets/depreciation-books/COMPANY", json={"code": "COMPANY", "name": "Company", "gl_integration": True, "is_default": True})
        self.client.post("/api/v1/assets/items", json={"code": "FA-GUARD-1", "name": "Demo", "fa_posting_group_code": "FA-G"})
        self.client.put("/api/v1/assets/items/FA-GUARD-1/books", json={"depreciation_book_code": "COMPANY", "depreciation_method": "straight_line", "no_of_depreciation_months": 12, "salvage_value": "0"})

        self.assertEqual(
            self.client.post(
                "/api/v1/journals/vouchers",
                json={
                    "voucher_no": "FA-ACQ-GUARD",
                    "posting_date": "2026-03-01",
                    "lines": [
                        {"account_type": "fixed_asset", "subledger_code": "FA-GUARD-1", "subledger_doc_type": "acquisition", "depreciation_book_code": "COMPANY", "amount": "12000.00"},
                        {"account_type": "bank_account", "subledger_code": "BANK-USD", "amount": "-12000.00"},
                    ],
                },
            ).status_code,
            201,
        )
        self.assertEqual(self.client.post("/api/v1/journals/vouchers/FA-ACQ-GUARD/post", json={}).status_code, 200)
        self.assertEqual(
            self.client.post(
                "/api/v1/assets/depreciation/run",
                json={"depreciation_book_code": "COMPANY", "posting_date": "2026-03-31", "months": 1},
            ).status_code,
            201,
        )
        bad_fa_rev = self.client.post("/api/v1/journals/vouchers/FA-ACQ-GUARD/reverse", json={"posting_date": "2026-03-31"})
        self.assertEqual(bad_fa_rev.status_code, 409, bad_fa_rev.text)

        # 4. Reconciled Bank entry reversal MUST be blocked with 409
        self.assertEqual(
            self.client.post(
                "/api/v1/journals/vouchers",
                json={
                    "voucher_no": "BANK-REC-GUARD",
                    "posting_date": "2026-03-05",
                    "lines": [
                        {"account_type": "bank_account", "subledger_code": "BANK-USD", "amount": "777.00"},
                        {"account_type": "gl_account", "gl_account_id": self.acct_rev, "amount": "-777.00"},
                    ],
                },
            ).status_code,
            201,
        )
        p_rec = self.client.post("/api/v1/journals/vouchers/BANK-REC-GUARD/post", json={})
        self.assertEqual(p_rec.status_code, 200, p_rec.text)
        ble_no = p_rec.json()["bank_ledger_entry_nos"][0]
        bank_id = self.client.get("/api/v1/bank/accounts").json()[0]["id"]
        recon = self.client.post(
            "/api/v1/bank/reconciliations",
            json={
                "bank_account_id": bank_id,
                "statement_no": "STMT-GUARD-01",
                "statement_date": "2026-03-10",
                "statement_ending_balance": "777.00",
                "lines": [{"transaction_date": "2026-03-05", "description": "Deposit 777", "statement_amount": "777.00"}],
            },
        )
        self.assertEqual(recon.status_code, 201, recon.text)
        rid = recon.json()["id"]
        rline_id = recon.json()["lines"][0]["id"]
        self.assertEqual(
            self.client.post(f"/api/v1/bank/reconciliations/{rid}/match", json={"line_id": rline_id, "entry_no": ble_no}).status_code,
            200,
        )
        r_post_rec = self.client.post(f"/api/v1/bank/reconciliations/{rid}/post")
        self.assertEqual(r_post_rec.status_code, 200, r_post_rec.text)
        bad_bank_rev = self.client.post("/api/v1/journals/vouchers/BANK-REC-GUARD/reverse", json={"posting_date": "2026-03-10"})
        self.assertEqual(bad_bank_rev.status_code, 409, bad_bank_rev.text)


    def test_foreign_currency_bank_posting_reconciliation_and_currency_guard(self) -> None:
        # Setup KHR & EUR currencies + exchange rates (4,100 KHR = 1 USD; 1 EUR = 1.10 USD)
        self.assertEqual(
            self.client.put("/api/v1/gl/currencies", json={"code": "KHR", "name": "Cambodian Riel", "rounding_precision": "1"}).status_code,
            200,
        )
        self.assertEqual(
            self.client.put("/api/v1/gl/currencies", json={"code": "EUR", "name": "Euro", "rounding_precision": "0.01"}).status_code,
            200,
        )
        self.assertEqual(
            self.client.put(
                "/api/v1/gl/exchange-rates",
                json={"from_currency": "KHR", "to_currency": "USD", "effective_date": "2026-06-01", "rate_type": "M", "rate": "0.000243902439"},
            ).status_code,
            200,
        )
        self.assertEqual(
            self.client.put(
                "/api/v1/gl/exchange-rates",
                json={"from_currency": "EUR", "to_currency": "USD", "effective_date": "2026-06-01", "rate_type": "M", "rate": "1.10"},
            ).status_code,
            200,
        )
        acct_bank_khr = self.client.post(
            "/api/v1/gl/accounts",
            json={
                "code": "1012",
                "name": "ABA Bank KHR",
                "account_type": "posting",
                "income_balance": "balance_sheet",
                "category": "assets",
                "direct_posting": False,
            },
        ).json()["id"]
        self.assertEqual(
            self.client.put(
                "/api/v1/bank/posting-groups/BANK-KHR-PG",
                json={"code": "BANK-KHR-PG", "name": "ABA KHR PG", "gl_account_id": acct_bank_khr},
            ).status_code,
            200,
        )
        bank_khr = self.client.post(
            "/api/v1/bank/accounts",
            json={"code": "BANK-KHR", "name": "ABA Bank (KHR)", "posting_group_code": "BANK-KHR-PG", "currency_code": "KHR"},
        )
        self.assertEqual(bank_khr.status_code, 201, bank_khr.text)
        bank_khr_id = bank_khr.json()["id"]

        # 1. Normal accountant posts KHR -4,100,000 -> BankLedgerEntry.amount = -4,100,000 KHR, amount_lcy = -1,000.00 USD
        v_ok = self.client.post(
            "/api/v1/journals/vouchers",
            json={
                "batch_code": "FXBANK",
                "posting_date": "2026-06-15",
                "description": "EDC Electricity KHR",
                "lines": [
                    {"account_type": "gl_account", "gl_account_id": self.acct_exp, "source_currency_code": "KHR", "source_amount": "4100000"},
                    {"account_type": "bank_account", "subledger_code": "BANK-KHR", "source_currency_code": "KHR", "source_amount": "-4100000"},
                ],
            },
        )
        self.assertEqual(v_ok.status_code, 201, v_ok.text)
        v_ok_no = v_ok.json()["voucher_no"]
        p_ok = self.client.post(f"/api/v1/journals/vouchers/{v_ok_no}/post", json={})
        self.assertEqual(p_ok.status_code, 200, p_ok.text)

        entries = self.client.get(f"/api/v1/bank/entries?bank_account_id={bank_khr_id}").json()
        self.assertEqual(len(entries), 1)
        self.assertEqual(entries[0]["currency_code"], "KHR")
        self.assertEqual(Decimal(entries[0]["amount"]), Decimal("-4100000"))
        self.assertEqual(Decimal(entries[0]["amount_lcy"]), Decimal("-1000.00"))

        # Real ABA KHR bank statement (-4,100,000 KHR) auto-matches cleanly!
        recon = self.client.post(
            "/api/v1/bank/reconciliations",
            json={
                "bank_account_id": bank_khr_id,
                "statement_no": "ABA-KHR-202606",
                "statement_date": "2026-06-30",
                "balance_last_statement": "0",
                "statement_ending_balance": "-4100000",
                "lines": [{"transaction_date": "2026-06-15", "description": "EDC Bill", "statement_amount": "-4100000"}],
            },
        )
        self.assertEqual(recon.status_code, 201, recon.text)
        rid = recon.json()["id"]
        auto = self.client.post(f"/api/v1/bank/reconciliations/{rid}/auto-match")
        self.assertEqual(auto.status_code, 200, auto.text)
        self.assertEqual(auto.json()["lines"][0]["matched_entry_no"], entries[0]["entry_no"])

        # 2A. Missing KHR (LCY-only USD) on BANK-KHR -> rejected 422 on post
        v_no_ccy = self.client.post(
            "/api/v1/journals/vouchers",
            json={
                "batch_code": "FXBANK",
                "posting_date": "2026-06-16",
                "description": "Forgot KHR",
                "lines": [
                    {"account_type": "gl_account", "gl_account_id": self.acct_exp, "amount": "1000"},
                    {"account_type": "bank_account", "subledger_code": "BANK-KHR", "amount": "-1000"},
                ],
            },
        )
        self.assertEqual(v_no_ccy.status_code, 201, v_no_ccy.text)
        p_no_ccy = self.client.post(f"/api/v1/journals/vouchers/{v_no_ccy.json()['voucher_no']}/post", json={})
        self.assertEqual(p_no_ccy.status_code, 422, p_no_ccy.text)

        # 2B. Wrong currency (EUR) on BANK-KHR -> rejected 422 on post
        v_eur = self.client.post(
            "/api/v1/journals/vouchers",
            json={
                "batch_code": "FXBANK",
                "posting_date": "2026-06-17",
                "description": "Wrong EUR on KHR bank",
                "lines": [
                    {"account_type": "gl_account", "gl_account_id": self.acct_exp, "source_currency_code": "EUR", "source_amount": "1000"},
                    {"account_type": "bank_account", "subledger_code": "BANK-KHR", "source_currency_code": "EUR", "source_amount": "-1000"},
                ],
            },
        )
        self.assertEqual(v_eur.status_code, 201, v_eur.text)
        p_eur = self.client.post(f"/api/v1/journals/vouchers/{v_eur.json()['voucher_no']}/post", json={})
        self.assertEqual(p_eur.status_code, 422, p_eur.text)

        # Bank GL-Tie stays tied
        tie = self.client.get("/api/v1/bank/reports/gl-tie?as_of_date=2026-06-30").json()
        self.assertTrue(tie["all_tied"])

if __name__ == "__main__":
    unittest.main()
