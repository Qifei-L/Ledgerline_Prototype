"""P0 财务闭环全链路集成测试：
覆盖采购/销售预付预收（Prepayment Invoice + 自动抵扣 + Prepayment Credit Memo）、
正负行混排（Negative Lines）、单据复制（Copy Document）、
过账即核销（applies_to_doc_no）与已过账发票一键取消/更正（Cancel & Correct + 核销阻断校验）。
"""

from __future__ import annotations

import unittest
from decimal import Decimal

from fastapi.testclient import TestClient

from app.infra.db import Base, engine
from app.main import app


class P0FinancialClosureTest(unittest.TestCase):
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

        self.acct_cash = self._acct("1010", "Cash", "asset", "current_asset", "balance_sheet")
        self.acct_ar = self._acct("1120", "Accounts Receivable", "asset", "current_asset", "balance_sheet", direct=False)
        self.acct_inv = self._acct("1200", "Inventory", "asset", "current_asset", "balance_sheet", direct=False)
        self.acct_vat_in = self._acct("1310", "Input VAT", "asset", "current_asset", "balance_sheet", direct=False)
        self.acct_prepmt_v = self._acct("1350", "Vendor Prepayments", "asset", "current_asset", "balance_sheet")
        self.acct_ap = self._acct("2010", "Accounts Payable", "liability", "current_liability", "balance_sheet", direct=False)
        self.acct_grni = self._acct("2090", "GRNI Accrual", "liability", "current_liability", "balance_sheet", direct=False)
        self.acct_vat_out = self._acct("2210", "Output VAT", "liability", "current_liability", "balance_sheet", direct=False)
        self.acct_prepmt_c = self._acct("2350", "Customer Prepayments", "liability", "current_liability", "balance_sheet")
        self.acct_rev = self._acct("4010", "Sales Revenue", "revenue", "operating_revenue", "income_statement")
        self.acct_cogs = self._acct("5010", "COGS", "expense", "operating_expense", "income_statement")
        self.acct_adj = self._acct("5090", "Inventory Adj", "expense", "operating_expense", "income_statement")
        self.acct_exp = self._acct("6010", "Service Expense", "expense", "operating_expense", "income_statement")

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

        # Inventory setup
        self.assertEqual(self.client.post("/api/v1/inventory/locations", json={"code": "WH1", "name": "Main WH"}).status_code, 201)
        self.assertEqual(
            self.client.put(
                "/api/v1/inventory/posting-groups/MERCH",
                json={
                    "code": "MERCH",
                    "name": "Merchandise",
                    "inventory_account_id": self.acct_inv,
                    "interim_account_id": self.acct_grni,
                    "cogs_account_id": self.acct_cogs,
                    "adjustment_account_id": self.acct_adj,
                },
            ).status_code,
            200,
        )
        self.assertEqual(
            self.client.post(
                "/api/v1/inventory/items",
                json={
                    "code": "SKU-1",
                    "name": "Widget A",
                    "base_uom_code": "PCS",
                    "costing_method": "fifo",
                    "inv_posting_group_code": "MERCH",
                    "vat_prod_group_code": "STD",
                    "unit_cost": "100",
                    "unit_price": "150",
                },
            ).status_code,
            201,
        )

        # Vendor & Customer posting groups WITH prepayment_account_id
        self.assertEqual(
            self.client.put(
                "/api/v1/payables/posting-groups/VPG-DOM",
                json={
                    "code": "VPG-DOM",
                    "name": "Domestic Vendors",
                    "payables_account_id": self.acct_ap,
                    "prepayment_account_id": self.acct_prepmt_v,
                },
            ).status_code,
            200,
        )
        self.assertEqual(
            self.client.post(
                "/api/v1/payables/vendors",
                json={
                    "code": "VEND-1",
                    "name": "Acme Supply",
                    "vendor_posting_group_code": "VPG-DOM",
                    "vat_bus_group_code": "DOM",
                    "payment_terms_days": 30,
                },
            ).status_code,
            201,
        )
        self.assertEqual(
            self.client.put(
                "/api/v1/receivables/posting-groups/CPG-DOM",
                json={
                    "code": "CPG-DOM",
                    "name": "Domestic Customers",
                    "receivables_account_id": self.acct_ar,
                    "sales_revenue_account_id": self.acct_rev,
                    "prepayment_account_id": self.acct_prepmt_c,
                },
            ).status_code,
            200,
        )
        self.assertEqual(
            self.client.post(
                "/api/v1/receivables/customers",
                json={
                    "code": "CUST-1",
                    "name": "Beta Corp",
                    "customer_posting_group_code": "CPG-DOM",
                    "vat_bus_group_code": "DOM",
                    "payment_terms_days": 30,
                },
            ).status_code,
            201,
        )

    def test_purchase_p0_prepayment_negative_lines_copy_and_cancel_correct(self) -> None:
        # 1) Purchase Order with 30% Prepayment
        r_po = self.client.post(
            "/api/v1/purchases/documents",
            json={
                "document_type": "order",
                "vendor_code": "VEND-1",
                "order_date": "2026-03-01",
                "posting_date": "2026-03-01",
                "vat_bus_group_code": "DOM",
                "prepayment_pct": "30",
                "lines": [
                    {
                        "line_type": "item",
                        "item_code": "SKU-1",
                        "location_code": "WH1",
                        "quantity": "10",
                        "unit_cost": "100",
                        "vat_prod_group_code": "STD",
                    }
                ],
            },
        )
        self.assertEqual(r_po.status_code, 201, r_po.text)
        po_no = r_po.json()["document_no"]

        # 2) Post 30% Prepayment Invoice -> 300 net + 30 VAT = 330 gross
        r_pp = self.client.post(
            f"/api/v1/purchases/documents/{po_no}/post-prepayment",
            json={"posting_date": "2026-03-02", "vendor_invoice_no": "V-PREPMT-001"},
        )
        self.assertEqual(r_pp.status_code, 200, r_pp.text)
        pp = r_pp.json()
        self.assertEqual(Decimal(pp["prepayment_net_lcy"]), Decimal("300.00"))
        self.assertEqual(Decimal(pp["prepayment_vat_lcy"]), Decimal("30.00"))
        self.assertEqual(Decimal(pp["prepayment_gross_lcy"]), Decimal("330.00"))
        self.assertEqual(len(pp["vat_entry_nos"]), 1)
        self.assertEqual(self._gl_bal(self.acct_prepmt_v), Decimal("300.00"))

        # 3) Post Final Receive + Invoice -> automatically deducts 300 net + 30 VAT = 330 gross
        r_fin = self.client.post(
            f"/api/v1/purchases/documents/{po_no}/post",
            json={"posting_date": "2026-03-10", "receive": True, "invoice": True, "vendor_invoice_no": "V-FINAL-001"},
        )
        self.assertEqual(r_fin.status_code, 200, r_fin.text)
        fin = r_fin.json()
        self.assertEqual(Decimal(fin["prepayment_deducted_lcy"]), Decimal("300.00"))
        self.assertEqual(Decimal(fin["net_payable_lcy"]), Decimal("770.00"))
        # Prepayment Asset completely cleared back to 0.00!
        self.assertEqual(self._gl_bal(self.acct_prepmt_v), Decimal("0.00"))
        # Total Input VAT = 30 + 100 - 30 = 100.00 (no double taxation!)
        self.assertEqual(self._gl_bal(self.acct_vat_in), Decimal("100.00"))
        # AP GL Tie = 0.00
        aging = self.client.get("/api/v1/payables/reports/aging?as_of_date=2026-03-31").json()
        self.assertTrue(all(row["tied"] for row in aging["gl_tie"]), aging)

        # 4) Prepayment Credit Memo on PO-2
        r_po2 = self.client.post(
            "/api/v1/purchases/documents",
            json={
                "document_type": "order",
                "vendor_code": "VEND-1",
                "order_date": "2026-03-05",
                "posting_date": "2026-03-05",
                "vat_bus_group_code": "DOM",
                "prepayment_pct": "50",
                "lines": [{"line_type": "gl_account", "gl_account_id": self.acct_exp, "quantity": "1", "unit_cost": "400", "vat_prod_group_code": "STD"}],
            },
        )
        po2_no = r_po2.json()["document_no"]
        r_pp2 = self.client.post(f"/api/v1/purchases/documents/{po2_no}/post-prepayment", json={"posting_date": "2026-03-05"})
        self.assertEqual(r_pp2.status_code, 200, r_pp2.text)
        self.assertEqual(self._gl_bal(self.acct_prepmt_v), Decimal("200.00"))

        r_pp2_cm = self.client.post(f"/api/v1/purchases/documents/{po2_no}/post-prepayment-credit-memo", json={"posting_date": "2026-03-06"})
        self.assertEqual(r_pp2_cm.status_code, 200, r_pp2_cm.text)
        self.assertTrue(r_pp2_cm.json()["is_credit_memo"])
        self.assertEqual(Decimal(r_pp2_cm.json()["order_prepayment_invoiced_lcy"]), Decimal("0.00"))
        self.assertEqual(Decimal(r_pp2_cm.json()["applied_amount_lcy"]), Decimal("220.00"))
        self.assertEqual(self._gl_bal(self.acct_prepmt_v), Decimal("0.00"))

        # 5) Negative Lines on Purchase Invoice (+1000 service, -200 rebate = 800 net + 80 VAT = 880 gross)
        r_neg = self.client.post(
            "/api/v1/purchases/documents",
            json={
                "document_type": "invoice",
                "vendor_code": "VEND-1",
                "vendor_invoice_no": "V-NEG-001",
                "order_date": "2026-03-12",
                "posting_date": "2026-03-12",
                "vat_bus_group_code": "DOM",
                "lines": [
                    {"line_type": "gl_account", "gl_account_id": self.acct_exp, "description": "Consulting", "quantity": "5", "unit_cost": "200", "vat_prod_group_code": "STD"},
                    {"line_type": "gl_account", "gl_account_id": self.acct_exp, "description": "Volume Rebate", "quantity": "-1", "unit_cost": "200", "vat_prod_group_code": "STD"},
                ],
            },
        )
        self.assertEqual(r_neg.status_code, 201, r_neg.text)
        neg_doc_no = r_neg.json()["document_no"]
        r_neg_post = self.client.post(
            f"/api/v1/purchases/documents/{neg_doc_no}/post",
            json={"posting_date": "2026-03-12", "receive": False, "invoice": True},
        )
        self.assertEqual(r_neg_post.status_code, 200, r_neg_post.text)
        neg_posted_no = r_neg_post.json()["posted_invoice_no"]
        self.assertEqual(Decimal(r_neg_post.json()["subtotal_lcy"]), Decimal("800.00"))
        self.assertEqual(Decimal(r_neg_post.json()["tax_amount_lcy"]), Decimal("80.00"))
        self.assertEqual(Decimal(r_neg_post.json()["total_amount_lcy"]), Decimal("880.00"))
        self.assertEqual(self._gl_bal(self.acct_exp), Decimal("800.00"))

        # 6) Copy Document from Posted Invoice -> New Draft Order
        r_copy = self.client.post(
            "/api/v1/purchases/documents/copy",
            json={
                "source_type": "posted_invoice",
                "source_document_no": neg_posted_no,
                "target_document_type": "order",
            },
        )
        self.assertEqual(r_copy.status_code, 201, r_copy.text)
        self.assertEqual(r_copy.json()["document_type"], "order")
        self.assertEqual(r_copy.json()["status"], "draft")
        self.assertEqual(len(r_copy.json()["lines"]), 2)

        # 7) Correct Posted Purchase Invoice (Cancel + Auto-Apply + Create Correction Draft)
        r_corr = self.client.post(
            f"/api/v1/purchases/invoices/{neg_posted_no}/correct",
            json={"posting_date": "2026-03-13", "reason": "Wrong unit rate"},
        )
        self.assertEqual(r_corr.status_code, 200, r_corr.text)
        corr = r_corr.json()
        self.assertEqual(corr["cancelled_invoice_no"], neg_posted_no)
        self.assertEqual(Decimal(corr["applied_amount_lcy"]), Decimal("880.00"))
        self.assertIsNotNone(corr["correction_draft"])
        self.assertEqual(corr["correction_draft"]["status"], "draft")
        # Expense completely reversed back to 0.00!
        self.assertEqual(self._gl_bal(self.acct_exp), Decimal("0.00"))
        # Re-cancelling must return 409 Conflict
        r_dup_cancel = self.client.post(
            f"/api/v1/purchases/invoices/{neg_posted_no}/cancel",
            json={"posting_date": "2026-03-13"},
        )
        self.assertEqual(r_dup_cancel.status_code, 409)

        # AP Aging GL Tie still 0.00
        aging2 = self.client.get("/api/v1/payables/reports/aging?as_of_date=2026-03-31").json()
        self.assertTrue(all(row["tied"] for row in aging2["gl_tie"]), aging2)

    def test_sales_p0_prepayment_negative_lines_copy_and_cancel_correct(self) -> None:
        # Seed inventory via a quick purchase first so SO can ship SKU-1
        r_seed = self.client.post(
            "/api/v1/purchases/documents",
            json={
                "document_type": "invoice",
                "vendor_code": "VEND-1",
                "vendor_invoice_no": "V-SEED-001",
                "order_date": "2026-03-01",
                "posting_date": "2026-03-01",
                "lines": [{"line_type": "item", "item_code": "SKU-1", "location_code": "WH1", "quantity": "20", "unit_cost": "100"}],
            },
        )
        self.client.post(f"/api/v1/purchases/documents/{r_seed.json()['document_no']}/post", json={"receive": True, "invoice": True})

        # 1) Sales Order with 40% Prepayment (10 * 150 = 1500 net + 150 VAT = 1650 gross)
        r_so = self.client.post(
            "/api/v1/sales/documents",
            json={
                "document_type": "order",
                "customer_code": "CUST-1",
                "order_date": "2026-03-02",
                "posting_date": "2026-03-02",
                "vat_bus_group_code": "DOM",
                "prepayment_pct": "40",
                "lines": [
                    {
                        "line_type": "item",
                        "item_code": "SKU-1",
                        "location_code": "WH1",
                        "quantity": "10",
                        "unit_price": "150",
                        "vat_prod_group_code": "STD",
                    }
                ],
            },
        )
        self.assertEqual(r_so.status_code, 201, r_so.text)
        so_no = r_so.json()["document_no"]

        # 2) Post 40% Sales Prepayment Invoice -> 600 net + 60 VAT = 660 gross
        r_pp = self.client.post(
            f"/api/v1/sales/documents/{so_no}/post-prepayment",
            json={"posting_date": "2026-03-03"},
        )
        self.assertEqual(r_pp.status_code, 200, r_pp.text)
        pp = r_pp.json()
        self.assertEqual(Decimal(pp["prepayment_net_lcy"]), Decimal("600.00"))
        self.assertEqual(Decimal(pp["prepayment_vat_lcy"]), Decimal("60.00"))
        self.assertEqual(Decimal(pp["prepayment_gross_lcy"]), Decimal("660.00"))
        self.assertEqual(self._gl_bal(self.acct_prepmt_c), Decimal("-600.00"))

        # 3) Post Final Ship + Invoice -> deducts 600 net + 60 VAT = 660 gross; net AR = 990
        r_fin = self.client.post(
            f"/api/v1/sales/documents/{so_no}/post",
            json={"posting_date": "2026-03-10", "ship": True, "invoice": True},
        )
        self.assertEqual(r_fin.status_code, 200, r_fin.text)
        fin = r_fin.json()
        self.assertEqual(Decimal(fin["prepayment_deducted_lcy"]), Decimal("600.00"))
        self.assertEqual(Decimal(fin["net_receivable_lcy"]), Decimal("990.00"))
        self.assertEqual(self._gl_bal(self.acct_prepmt_c), Decimal("0.00"))
        self.assertEqual(self._gl_bal(self.acct_vat_out), Decimal("-150.00"))

        # 4) Negative Lines on Sales Invoice (+1000 service, -100 allowance = 900 net + 90 VAT = 990 gross)
        r_neg = self.client.post(
            "/api/v1/sales/documents",
            json={
                "document_type": "invoice",
                "customer_code": "CUST-1",
                "order_date": "2026-03-12",
                "posting_date": "2026-03-12",
                "vat_bus_group_code": "DOM",
                "lines": [
                    {"line_type": "gl_account", "gl_account_id": self.acct_rev, "description": "Implementation", "quantity": "4", "unit_price": "250", "vat_prod_group_code": "STD"},
                    {"line_type": "gl_account", "gl_account_id": self.acct_rev, "description": "Promo Allowance", "quantity": "-1", "unit_price": "100", "vat_prod_group_code": "STD"},
                ],
            },
        )
        self.assertEqual(r_neg.status_code, 201, r_neg.text)
        r_neg_post = self.client.post(
            f"/api/v1/sales/documents/{r_neg.json()['document_no']}/post",
            json={"posting_date": "2026-03-12", "ship": False, "invoice": True},
        )
        self.assertEqual(r_neg_post.status_code, 200, r_neg_post.text)
        neg_posted_no = r_neg_post.json()["posted_invoice_no"]
        self.assertEqual(Decimal(r_neg_post.json()["subtotal_lcy"]), Decimal("900.00"))
        self.assertEqual(Decimal(r_neg_post.json()["tax_amount_lcy"]), Decimal("90.00"))
        self.assertEqual(Decimal(r_neg_post.json()["total_amount_lcy"]), Decimal("990.00"))

        # 5) Copy Document -> Quote
        r_copy = self.client.post(
            "/api/v1/sales/documents/copy",
            json={
                "source_type": "posted_invoice",
                "source_document_no": neg_posted_no,
                "target_document_type": "quote",
            },
        )
        self.assertEqual(r_copy.status_code, 201, r_copy.text)
        self.assertEqual(r_copy.json()["document_type"], "quote")
        self.assertEqual(len(r_copy.json()["lines"]), 2)

        # 6) Correct Posted Sales Invoice (Cancel + Auto-Apply + Correction Draft)
        r_corr = self.client.post(
            f"/api/v1/sales/invoices/{neg_posted_no}/correct",
            json={"posting_date": "2026-03-13", "reason": "Customer requested re-bill"},
        )
        self.assertEqual(r_corr.status_code, 200, r_corr.text)
        corr = r_corr.json()
        self.assertEqual(Decimal(corr["applied_amount_lcy"]), Decimal("990.00"))
        self.assertIsNotNone(corr["correction_draft"])

        # AR Aging GL Tie = 0.00!
        ar_aging = self.client.get("/api/v1/receivables/reports/aging?as_of_date=2026-03-31").json()
        self.assertTrue(all(row["tied"] for row in ar_aging["gl_tie"]), ar_aging)


if __name__ == "__main__":
    unittest.main()
