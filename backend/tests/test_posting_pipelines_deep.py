"""BC Codeunit 90/80 7阶段过账管线深度集成测试：
覆盖 Quote转Order、Release/Reopen/Void、Preview Posting(Savepoint零污染)、
分批收发货、Undo Receipt/Shipment、Get Receipt/Shipment Lines 合并开票、
三级折扣 + 不可抵扣进项税资本化 + 预提税(WHT) + 单一 gl_transaction_no 铁律 + 税账落库校验。
"""

from __future__ import annotations

import unittest
from decimal import Decimal

from fastapi.testclient import TestClient

from app.infra.db import Base, SessionLocal, engine
from app.main import app


class PostingPipelinesDeepTest(unittest.TestCase):
    def setUp(self) -> None:
        Base.metadata.drop_all(bind=engine)
        Base.metadata.create_all(bind=engine)
        self.client = TestClient(app)
        self._bootstrap_erp_data()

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

    def _bootstrap_erp_data(self) -> None:
        # 1) GL Setup, Currency, UOMs
        self.client.put(
            "/api/v1/gl/setup",
            json={"lcy_code": "USD", "allow_posting_from": "2025-01-01", "allow_posting_to": "2027-12-31"},
        )
        self.client.put(
            "/api/v1/gl/currencies",
            json={"code": "USD", "name": "US Dollar", "rounding_precision": "0.01"},
        )
        self.client.post("/api/v1/uoms/seed")

        # 2) Chart of Accounts
        self.acct_cash = self._acct("1010", "Cash", "asset", "current_asset", "balance_sheet")
        self.acct_ar = self._acct("1120", "Accounts Receivable", "asset", "current_asset", "balance_sheet", direct=False)
        self.acct_inv = self._acct("1200", "Inventory", "asset", "current_asset", "balance_sheet", direct=False)
        self.acct_vat_in = self._acct("1310", "Input VAT", "asset", "current_asset", "balance_sheet", direct=False)
        self.acct_ap = self._acct("2010", "Accounts Payable", "liability", "current_liability", "balance_sheet", direct=False)
        self.acct_grni = self._acct("2090", "GRNI Accrual", "liability", "current_liability", "balance_sheet", direct=False)
        self.acct_vat_out = self._acct("2210", "Output VAT", "liability", "current_liability", "balance_sheet", direct=False)
        self.acct_wht_pay = self._acct("2220", "WHT Payable", "liability", "current_liability", "balance_sheet", direct=False)
        self.acct_rev = self._acct("4010", "Sales Revenue", "revenue", "operating_revenue", "income_statement")
        self.acct_cogs = self._acct("5010", "COGS", "expense", "operating_expense", "income_statement")
        self.acct_adj = self._acct("5090", "Inventory Adj", "expense", "operating_expense", "income_statement")
        self.acct_exp = self._acct("6010", "Consulting Expense", "expense", "operating_expense", "income_statement")

        # 3) Tax Setup: VAT10 (10% deductible), VAT10_ND (10% with 50% non-deductible), WHT15 (15% payable)
        self.client.put("/api/v1/tax/bus-groups/DOM", json={"code": "DOM", "description": "Domestic"})
        self.client.put("/api/v1/tax/prod-groups/STD", json={"code": "STD", "description": "Standard"})
        self.client.put("/api/v1/tax/prod-groups/MIXED", json={"code": "MIXED", "description": "50% Non-Deductible"})

        r_t1 = self.client.post(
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
        self.assertEqual(r_t1.status_code, 201, r_t1.text)

        r_t2 = self.client.post(
            "/api/v1/tax/types",
            json={
                "code": "VAT10_MIX",
                "name": "VAT 10% (50% Non-Deductible)",
                "kind": "vat",
                "rate_pct": "10",
                "non_deductible_pct": "50",
                "allocations": [
                    {"line_no": 1, "direction": "purchase", "pct": "50", "account_source": "fixed", "gl_account_id": self.acct_vat_in},
                    {"line_no": 2, "direction": "purchase", "pct": "50", "account_source": "line_account"},
                ],
            },
        )
        self.assertEqual(r_t2.status_code, 201, r_t2.text)

        r_t3 = self.client.post(
            "/api/v1/tax/types",
            json={
                "code": "WHT15",
                "name": "WHT Services 15%",
                "kind": "wht",
                "rate_pct": "15",
                "allocations": [
                    {"line_no": 1, "direction": "purchase", "pct": "100", "account_source": "fixed", "gl_account_id": self.acct_wht_pay},
                ],
            },
        )
        self.assertEqual(r_t3.status_code, 201, r_t3.text)

        self.assertEqual(
            self.client.put(
                "/api/v1/tax/posting-setups/DOM/STD",
                json={"bus_group_code": "DOM", "prod_group_code": "STD", "description": "Std", "taxes": [{"seq": 1, "tax_type_code": "VAT10"}]},
            ).status_code,
            200,
        )
        self.assertEqual(
            self.client.put(
                "/api/v1/tax/posting-setups/DOM/MIXED",
                json={"bus_group_code": "DOM", "prod_group_code": "MIXED", "description": "Mixed", "taxes": [{"seq": 1, "tax_type_code": "VAT10_MIX"}]},
            ).status_code,
            200,
        )

        # 4) Inventory Setup
        self.assertEqual(
            self.client.post("/api/v1/inventory/locations", json={"code": "MAIN", "name": "Main WH"}).status_code,
            201,
        )
        self.assertEqual(
            self.client.put(
                "/api/v1/inventory/posting-groups/GOODS",
                json={
                    "code": "GOODS",
                    "name": "Finished Goods",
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
                    "code": "SKU-A",
                    "name": "Widget Alpha",
                    "costing_method": "fifo",
                    "base_uom_code": "PCS",
                    "inv_posting_group_code": "GOODS",
                    "vat_prod_group_code": "STD",
                    "unit_cost": "100",
                    "unit_price": "200",
                },
            ).status_code,
            201,
        )

        # 5) Vendor & Customer Setup
        self.assertEqual(
            self.client.put(
                "/api/v1/payables/posting-groups/DOM-V",
                json={"code": "DOM-V", "name": "Domestic Vendors", "payables_account_id": self.acct_ap},
            ).status_code,
            200,
        )
        self.assertEqual(
            self.client.post(
                "/api/v1/payables/vendors",
                json={
                    "code": "V-01",
                    "name": "Alpha Supply Co.",
                    "vendor_posting_group_code": "DOM-V",
                    "vat_bus_group_code": "DOM",
                    "payment_terms_days": 30,
                },
            ).status_code,
            201,
        )
        self.assertEqual(
            self.client.put(
                "/api/v1/receivables/posting-groups/DOM-C",
                json={
                    "code": "DOM-C",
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
                    "code": "C-01",
                    "name": "Beta Retail Ltd.",
                    "customer_posting_group_code": "DOM-C",
                    "vat_bus_group_code": "DOM",
                    "payment_terms_days": 30,
                    "credit_limit_lcy": "50000",
                },
            ).status_code,
            201,
        )

    def test_purchase_quote_partial_receive_undo_get_receipt_lines_item_charge_and_preview(self) -> None:
        # 1) Create Purchase Quote -> Update -> Release -> Reopen -> Release -> Convert to Order
        rq = self.client.post(
            "/api/v1/purchases/documents",
            json={
                "document_type": "quote",
                "document_no": "PQ-100",
                "vendor_code": "V-01",
                "order_date": "2026-07-01",
                "lines": [
                    {
                        "line_type": "item",
                        "item_code": "SKU-A",
                        "location_code": "MAIN",
                        "quantity": "10",
                        "unit_cost": "100",
                    }
                ],
            },
        )
        self.assertEqual(rq.status_code, 201, rq.text)
        self.assertEqual(
            self.client.patch("/api/v1/purchases/documents/PQ-100", json={"description": "Q3 Stock Order"}).status_code,
            200,
        )
        self.assertEqual(self.client.post("/api/v1/purchases/documents/PQ-100/release").status_code, 200)
        self.assertEqual(self.client.post("/api/v1/purchases/documents/PQ-100/reopen").status_code, 200)
        self.assertEqual(self.client.post("/api/v1/purchases/documents/PQ-100/release").status_code, 200)

        # Quote cannot be posted directly (409)
        self.assertEqual(
            self.client.post("/api/v1/purchases/documents/PQ-100/post", json={"receive": True, "invoice": True}).status_code,
            409,
        )

        # Convert Quote -> Order
        ro = self.client.post("/api/v1/purchases/documents/PQ-100/convert-to-order")
        self.assertEqual(ro.status_code, 201, ro.text)
        po_no = ro.json()["document_no"]
        self.assertEqual(ro.json()["source_quote_no"], "PQ-100")

        # 2) Preview Posting (Receive 6/10) -> verify balanced=True AND zero DB mutation!
        r_prev = self.client.post(
            f"/api/v1/purchases/documents/{po_no}/preview-posting",
            json={
                "posting_date": "2026-07-02",
                "receive": True,
                "invoice": False,
                "qty_to_receive_overrides": {"10000": "6"},
            },
        )
        self.assertEqual(r_prev.status_code, 200, r_prev.text)
        prev = r_prev.json()
        self.assertTrue(prev["balanced"])
        self.assertEqual(Decimal(prev["total_debit_lcy"]), Decimal("600"))
        self.assertEqual(Decimal(prev["total_credit_lcy"]), Decimal("600"))
        # Confirm DB untouched: still 0 receipts and PO still draft
        self.assertEqual(len(self.client.get("/api/v1/purchases/receipts").json()), 0)
        self.assertEqual(self.client.get(f"/api/v1/purchases/documents/{po_no}").json()["status"], "draft")

        # 3) Partial Receive #1: 6 units -> then UNDO RECEIPT!
        r_rec1 = self.client.post(
            f"/api/v1/purchases/documents/{po_no}/post",
            json={
                "posting_date": "2026-07-02",
                "receive": True,
                "invoice": False,
                "qty_to_receive_overrides": {"10000": "6"},
            },
        )
        self.assertEqual(r_rec1.status_code, 200, r_rec1.text)
        rcpt1_no = r_rec1.json()["posted_receipt_no"]
        self.assertIsNotNone(rcpt1_no)

        r_undo = self.client.post(
            f"/api/v1/purchases/receipts/{rcpt1_no}/undo",
            json={"posting_date": "2026-07-02", "reason": "Wrong batch received"},
        )
        self.assertEqual(r_undo.status_code, 200, r_undo.text)
        self.assertEqual(r_undo.json()["reversed_line_nos"], [10000])
        # Verify archive has correction line (immutable!) and PO qty_received rolled back to 0
        rcpt1_detail = self.client.get(f"/api/v1/purchases/receipts/{rcpt1_no}").json()
        self.assertEqual(len(rcpt1_detail["lines"]), 2)
        self.assertTrue(rcpt1_detail["lines"][1]["is_correction"])
        self.assertEqual(
            Decimal(self.client.get(f"/api/v1/purchases/documents/{po_no}").json()["lines"][0]["quantity_received"]),
            Decimal("0"),
        )

        # 4) Re-Receive in 2 batches: 4 units (Receipt A) + 6 units (Receipt B)
        r_ra = self.client.post(
            f"/api/v1/purchases/documents/{po_no}/post",
            json={"posting_date": "2026-07-03", "receive": True, "invoice": False, "qty_to_receive_overrides": {"10000": "4"}},
        )
        self.assertEqual(r_ra.status_code, 200, r_ra.text)
        rcpt_a = r_ra.json()["posted_receipt_no"]
        ile_a = r_ra.json()["received_item_entry_nos"][0]

        r_rb = self.client.post(
            f"/api/v1/purchases/documents/{po_no}/post",
            json={"posting_date": "2026-07-04", "receive": True, "invoice": False, "qty_to_receive_overrides": {"10000": "6"}},
        )
        self.assertEqual(r_rb.status_code, 200, r_rb.text)
        rcpt_b = r_rb.json()["posted_receipt_no"]

        # 5) Create ONE consolidated Purchase Invoice + Get Receipt Lines (rcpt_a + rcpt_b) + Freight Item Charge!
        r_ci = self.client.post(
            "/api/v1/purchases/documents",
            json={
                "document_type": "invoice",
                "document_no": "PI-CONSOL-01",
                "vendor_code": "V-01",
                "vendor_invoice_no": "VINV-2026-999",
                "order_date": "2026-07-05",
                "lines": [
                    {
                        "line_type": "item_charge",
                        "description": "Inbound Freight",
                        "quantity": "1",
                        "unit_cost": "100",
                        "applies_to_item_entry_no": ile_a,
                    }
                ],
            },
        )
        self.assertEqual(r_ci.status_code, 201, r_ci.text)
        r_grl = self.client.post(
            "/api/v1/purchases/documents/PI-CONSOL-01/get-receipt-lines",
            json={"receipt_nos": [rcpt_a, rcpt_b]},
        )
        self.assertEqual(r_grl.status_code, 200, r_grl.text)
        self.assertEqual(len(r_grl.json()["lines"]), 3)  # 1 item_charge + 2 receipt lines

        # Post consolidated invoice -> MUST emit ONE single gl_transaction_no!
        r_post = self.client.post(
            "/api/v1/purchases/documents/PI-CONSOL-01/post",
            json={"posting_date": "2026-07-05", "receive": False, "invoice": True},
        )
        self.assertEqual(r_post.status_code, 200, r_post.text)
        pb = r_post.json()
        self.assertIsNotNone(pb["gl_transaction_no"])
        self.assertEqual(len(pb["vat_entry_nos"]), 2)  # 2 item lines with VAT10
        # 400 + 600 + 100(freight) = 1100 subtotal; VAT = 40 + 60 = 100; Total = 1200
        self.assertEqual(Decimal(pb["subtotal_lcy"]), Decimal("1100"))
        self.assertEqual(Decimal(pb["tax_amount_lcy"]), Decimal("100"))
        self.assertEqual(Decimal(pb["total_amount_lcy"]), Decimal("1200"))

        # Duplicate vendor_invoice_no MUST be blocked with 409!
        self.client.post(
            "/api/v1/purchases/documents",
            json={
                "document_type": "invoice",
                "document_no": "PI-DUP-01",
                "vendor_code": "V-01",
                "vendor_invoice_no": "VINV-2026-999",
                "order_date": "2026-07-06",
                "lines": [{"line_type": "gl_account", "gl_account_id": self.acct_exp, "quantity": "1", "unit_cost": "50"}],
            },
        )
        r_dup = self.client.post(
            "/api/v1/purchases/documents/PI-DUP-01/post",
            json={"posting_date": "2026-07-06", "receive": False, "invoice": True},
        )
        self.assertEqual(r_dup.status_code, 409)

        # Verify Inventory Valuation GL tie == 0.00 & AP Aging GL tie == 0.00
        inv_val = self.client.get("/api/v1/inventory/reports/valuation?as_of_date=2026-07-31").json()
        self.assertTrue(all(Decimal(x["difference_lcy"]) == 0 for x in inv_val["gl_tie"]), inv_val["gl_tie"])
        ap_age = self.client.get("/api/v1/payables/reports/aging?as_of_date=2026-07-31").json()
        self.assertTrue(all(Decimal(x["difference_lcy"]) == 0 for x in ap_age["gl_tie"]), ap_age["gl_tie"])

    def test_three_level_discount_non_deductible_vat_wht_and_tax_subledger_tie(self) -> None:
        # Consulting invoice: 1000 gross, 10% line discount -> 900, 10% invoice discount -> 810 net
        # MIXED VAT (10% total = 81: 50% deductible = 40.50, 50% non-deductible = 40.50 capitalized into Expense!)
        # WHT15 (15% on 810 net = 121.50)
        # Expense Dr = 810 + 40.50 = 850.50; Input VAT Dr = 40.50; WHT Cr = 121.50; AP Cr = 891.00 - 121.50 = 769.50
        r = self.client.post(
            "/api/v1/purchases/documents",
            json={
                "document_type": "invoice",
                "document_no": "PI-WHT-01",
                "vendor_code": "V-01",
                "vendor_invoice_no": "CONS-2026-01",
                "order_date": "2026-07-10",
                "invoice_discount_pct": "10",
                "wht_tax_type_code": "WHT15",
                "lines": [
                    {
                        "line_type": "gl_account",
                        "gl_account_id": self.acct_exp,
                        "description": "Advisory Fee",
                        "quantity": "1",
                        "unit_cost": "1000",
                        "line_discount_pct": "10",
                        "vat_prod_group_code": "MIXED",
                    }
                ],
            },
        )
        self.assertEqual(r.status_code, 201, r.text)

        rp = self.client.post(
            "/api/v1/purchases/documents/PI-WHT-01/post",
            json={"posting_date": "2026-07-10", "receive": False, "invoice": True},
        )
        self.assertEqual(rp.status_code, 200, rp.text)
        b = rp.json()
        self.assertEqual(Decimal(b["subtotal_lcy"]), Decimal("810"))
        self.assertEqual(Decimal(b["invoice_discount_lcy"]), Decimal("90"))
        self.assertEqual(Decimal(b["tax_amount_lcy"]), Decimal("40.5"))
        self.assertEqual(Decimal(b["non_deductible_vat_lcy"]), Decimal("40.5"))
        self.assertEqual(Decimal(b["wht_amount_lcy"]), Decimal("121.5"))
        self.assertEqual(Decimal(b["total_amount_lcy"]), Decimal("891"))
        self.assertEqual(Decimal(b["net_payable_lcy"]), Decimal("769.5"))
        self.assertEqual(len(b["vat_entry_nos"]), 1)
        self.assertIsNotNone(b["wht_entry_no"])

        # Verify Tax sub-ledger actually recorded VatEntry & WhtEntry!
        vat_list = self.client.get("/api/v1/tax/vat-entries").json()
        self.assertEqual(len(vat_list), 1)
        self.assertEqual(Decimal(vat_list[0]["vat_amount"]), Decimal("40.5"))
        self.assertEqual(Decimal(vat_list[0]["non_deductible_amount"]), Decimal("40.5"))

        wht_list = self.client.get("/api/v1/tax/wht-entries").json()
        self.assertEqual(len(wht_list), 1)
        self.assertEqual(Decimal(wht_list[0]["wht_amount"]), Decimal("121.5"))

        # Verify AP Aging GL tie == 0.00!
        ap_age = self.client.get("/api/v1/payables/reports/aging?as_of_date=2026-07-31").json()
        self.assertEqual(Decimal(ap_age["total_payable_lcy"]), Decimal("769.5"))
        self.assertTrue(all(Decimal(x["difference_lcy"]) == 0 for x in ap_age["gl_tie"]), ap_age["gl_tie"])

    def test_sales_quote_partial_ship_undo_get_shipment_lines_and_preview(self) -> None:
        # Seed 20 units of SKU-A @ $100
        self.assertEqual(
            self.client.post(
                "/api/v1/inventory/journals/post",
                json={
                    "posting_date": "2026-07-01",
                    "entry_type": "positive_adjmt",
                    "document_no": "INIT-STK",
                    "item_code": "SKU-A",
                    "location_code": "MAIN",
                    "quantity": "20",
                    "unit_cost": "100",
                },
            ).status_code,
            201,
        )

        # 1) Create Sales Quote -> Convert to Order
        rq = self.client.post(
            "/api/v1/sales/documents",
            json={
                "document_type": "quote",
                "document_no": "SQ-200",
                "customer_code": "C-01",
                "order_date": "2026-07-02",
                "lines": [
                    {
                        "line_type": "item",
                        "item_code": "SKU-A",
                        "location_code": "MAIN",
                        "quantity": "10",
                        "unit_price": "200",
                    }
                ],
            },
        )
        self.assertEqual(rq.status_code, 201, rq.text)
        ro = self.client.post("/api/v1/sales/documents/SQ-200/convert-to-order")
        self.assertEqual(ro.status_code, 201, ro.text)
        so_no = ro.json()["document_no"]

        # 2) Partial Ship 4/10 -> Undo Shipment!
        rs1 = self.client.post(
            f"/api/v1/sales/documents/{so_no}/post",
            json={"posting_date": "2026-07-03", "ship": True, "invoice": False, "qty_to_ship_overrides": {"10000": "4"}},
        )
        self.assertEqual(rs1.status_code, 200, rs1.text)
        ship1_no = rs1.json()["posted_shipment_no"]

        r_undo = self.client.post(
            f"/api/v1/sales/shipments/{ship1_no}/undo",
            json={"posting_date": "2026-07-03", "reason": "Customer delayed delivery"},
        )
        self.assertEqual(r_undo.status_code, 200, r_undo.text)
        self.assertEqual(
            Decimal(self.client.get(f"/api/v1/sales/documents/{so_no}").json()["lines"][0]["quantity_shipped"]),
            Decimal("0"),
        )

        # 3) Re-Ship in 2 batches (3 + 7) -> Get Shipment Lines into ONE Consolidated Sales Invoice
        rs_a = self.client.post(
            f"/api/v1/sales/documents/{so_no}/post",
            json={"posting_date": "2026-07-04", "ship": True, "invoice": False, "qty_to_ship_overrides": {"10000": "3"}},
        )
        rs_b = self.client.post(
            f"/api/v1/sales/documents/{so_no}/post",
            json={"posting_date": "2026-07-05", "ship": True, "invoice": False, "qty_to_ship_overrides": {"10000": "7"}},
        )
        ship_a = rs_a.json()["posted_shipment_no"]
        ship_b = rs_b.json()["posted_shipment_no"]

        self.assertEqual(
            self.client.post(
                "/api/v1/sales/documents",
                json={
                    "document_type": "invoice",
                    "document_no": "SI-CONSOL-01",
                    "customer_code": "C-01",
                    "order_date": "2026-07-06",
                    "invoice_discount_pct": "5",
                    "lines": [
                        {
                            "line_type": "gl_account",
                            "gl_account_id": self.acct_rev,
                            "description": "Delivery Fee",
                            "quantity": "1",
                            "unit_price": "100",
                            "vat_prod_group_code": "STD",
                        }
                    ],
                },
            ).status_code,
            201,
        )
        r_gsl = self.client.post(
            "/api/v1/sales/documents/SI-CONSOL-01/get-shipment-lines",
            json={"shipment_nos": [ship_a, ship_b]},
        )
        self.assertEqual(r_gsl.status_code, 200, r_gsl.text)
        self.assertEqual(len(r_gsl.json()["lines"]), 3)

        # Preview Posting before actual post -> balanced & zero DB mutation
        r_prev = self.client.post(
            "/api/v1/sales/documents/SI-CONSOL-01/preview-posting",
            json={"posting_date": "2026-07-06", "ship": False, "invoice": True},
        )
        self.assertEqual(r_prev.status_code, 200, r_prev.text)
        self.assertTrue(r_prev.json()["balanced"])
        self.assertEqual(len(self.client.get("/api/v1/sales/invoices").json()), 0)

        # Post consolidated sales invoice
        r_post = self.client.post(
            "/api/v1/sales/documents/SI-CONSOL-01/post",
            json={"posting_date": "2026-07-06", "ship": False, "invoice": True},
        )
        self.assertEqual(r_post.status_code, 200, r_post.text)
        sb = r_post.json()
        # 100 + 600 + 1400 = 2100; 5% inv discount = 105 -> 1995 net; 10% VAT = 199.5 -> 2194.5 total
        self.assertEqual(Decimal(sb["subtotal_lcy"]), Decimal("1995"))
        self.assertEqual(Decimal(sb["invoice_discount_lcy"]), Decimal("105"))
        self.assertEqual(Decimal(sb["tax_amount_lcy"]), Decimal("199.5"))
        self.assertEqual(Decimal(sb["total_amount_lcy"]), Decimal("2194.5"))
        self.assertEqual(len(sb["vat_entry_nos"]), 3)

        # Verify AR Aging GL tie == 0.00!
        ar_age = self.client.get("/api/v1/receivables/reports/aging?as_of_date=2026-07-31").json()
        self.assertEqual(Decimal(ar_age["total_receivable_lcy"]), Decimal("2194.5"))
        self.assertTrue(all(Decimal(x["difference_lcy"]) == 0 for x in ar_age["gl_tie"]), ar_age["gl_tie"])


if __name__ == "__main__":
    unittest.main()
