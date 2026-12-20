"""P1 供应链与定价引擎全链路集成测试：
覆盖采购/销售价目表与客户价格组/折扣组最优价解析、自动带价（auto_price）、整单发票折扣计算、
实时单据统计面板（Statistics）、框架协议分批下推（Blanket Order → Make Order）、
采购超收容差（Over-Receipt Tolerance）以及批量合并收/发货开票（Combine Receipts / Shipments Batch）。
"""

from __future__ import annotations

import unittest
from decimal import Decimal

from fastapi.testclient import TestClient

from app.infra.db import Base, engine
from app.main import app


class P1SupplyChainPricingTest(unittest.TestCase):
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
        self.acct_ap = self._acct("2010", "Accounts Payable", "liability", "current_liability", "balance_sheet", direct=False)
        self.acct_grni = self._acct("2090", "GRNI Accrual", "liability", "current_liability", "balance_sheet", direct=False)
        self.acct_vat_out = self._acct("2210", "Output VAT", "liability", "current_liability", "balance_sheet", direct=False)
        self.acct_rev = self._acct("4010", "Sales Revenue", "revenue", "operating_revenue", "income_statement")
        self.acct_cogs = self._acct("5010", "COGS", "expense", "operating_expense", "income_statement")
        self.acct_adj = self._acct("5090", "Inventory Adj", "expense", "operating_expense", "income_statement")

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
                    "unit_price": "200",
                },
            ).status_code,
            201,
        )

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
                json={
                    "code": "VEND-1",
                    "name": "Alpha Supply",
                    "vendor_posting_group_code": "VDOM",
                    "vat_bus_group_code": "DOM",
                    "currency_code": "USD",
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
                },
            ).status_code,
            201,
        )

    def test_purchase_pricing_blanket_over_receipt_and_combine(self) -> None:
        # 1. Setup Purchase Price tiers, Line Discount & Invoice Discount
        self.assertEqual(
            self.client.post(
                "/api/v1/purchases/pricing/prices",
                json={"vendor_code": "VEND-1", "item_code": "SKU-1", "min_quantity": "1", "unit_cost": "100"},
            ).status_code,
            201,
        )
        self.assertEqual(
            self.client.post(
                "/api/v1/purchases/pricing/prices",
                json={
                    "vendor_code": "VEND-1",
                    "item_code": "SKU-1",
                    "min_quantity": "10",
                    "starting_date": "2026-01-01",
                    "ending_date": "2026-12-31",
                    "unit_cost": "90",
                },
            ).status_code,
            201,
        )
        self.assertEqual(
            self.client.post(
                "/api/v1/purchases/pricing/line-discounts",
                json={"vendor_code": "VEND-1", "item_code": "SKU-1", "min_quantity": "10", "discount_pct": "5"},
            ).status_code,
            201,
        )
        self.assertEqual(
            self.client.post(
                "/api/v1/purchases/pricing/invoice-discounts",
                json={"vendor_code": "VEND-1", "min_amount_lcy": "1000", "discount_pct": "2"},
            ).status_code,
            201,
        )

        # Verify resolve endpoint for qty 5 vs qty 15
        r5 = self.client.post(
            "/api/v1/purchases/pricing/resolve",
            json={"vendor_code": "VEND-1", "item_code": "SKU-1", "quantity": "5", "as_of_date": "2026-06-01"},
        )
        self.assertEqual(r5.status_code, 200, r5.text)
        self.assertEqual(Decimal(r5.json()["resolved_unit_cost"]), Decimal("100"))
        self.assertEqual(Decimal(r5.json()["resolved_line_discount_pct"]), Decimal("0"))

        r15 = self.client.post(
            "/api/v1/purchases/pricing/resolve",
            json={"vendor_code": "VEND-1", "item_code": "SKU-1", "quantity": "15", "as_of_date": "2026-06-01"},
        )
        self.assertEqual(r15.status_code, 200, r15.text)
        self.assertEqual(Decimal(r15.json()["resolved_unit_cost"]), Decimal("90"))
        self.assertEqual(Decimal(r15.json()["resolved_line_discount_pct"]), Decimal("5"))

        # 2. Create PO with auto_price=True & calculate invoice discount & check statistics
        po_res = self.client.post(
            "/api/v1/purchases/documents",
            json={
                "document_type": "order",
                "vendor_code": "VEND-1",
                "order_date": "2026-06-01",
                "auto_price": True,
                "lines": [{"line_type": "item", "item_code": "SKU-1", "location_code": "WH1", "quantity": "20", "unit_cost": "0"}],
            },
        )
        self.assertEqual(po_res.status_code, 201, po_res.text)
        po_no = po_res.json()["document_no"]
        ln = po_res.json()["lines"][0]
        self.assertEqual(Decimal(ln["unit_cost"]), Decimal("90"))
        self.assertEqual(Decimal(ln["line_discount_pct"]), Decimal("5"))
        # 20 * 90 = 1800, 5% line disc = 90 -> line_amount = 1710
        self.assertEqual(Decimal(ln["line_amount"]), Decimal("1710"))

        disc_res = self.client.post(f"/api/v1/purchases/documents/{po_no}/calculate-invoice-discount")
        self.assertEqual(disc_res.status_code, 200, disc_res.text)
        self.assertEqual(Decimal(disc_res.json()["invoice_discount_pct"]), Decimal("2"))
        self.assertEqual(Decimal(disc_res.json()["invoice_discount_amount_lcy"]), Decimal("34.20"))

        stat_res = self.client.get(f"/api/v1/purchases/documents/{po_no}/statistics")
        self.assertEqual(stat_res.status_code, 200, stat_res.text)
        st = stat_res.json()
        self.assertEqual(Decimal(st["subtotal_before_discount_lcy"]), Decimal("1800.00"))
        self.assertEqual(Decimal(st["line_discount_lcy"]), Decimal("90.00"))
        self.assertEqual(Decimal(st["invoice_discount_lcy"]), Decimal("34.20"))
        self.assertEqual(Decimal(st["net_excl_vat_lcy"]), Decimal("1675.80"))
        self.assertEqual(Decimal(st["estimated_vat_lcy"]), Decimal("167.58"))
        self.assertEqual(Decimal(st["total_incl_vat_lcy"]), Decimal("1843.38"))

        # 3. Blanket Order → Make Order (partial + final + guard against direct post)
        b_res = self.client.post(
            "/api/v1/purchases/documents",
            json={
                "document_type": "blanket_order",
                "vendor_code": "VEND-1",
                "order_date": "2026-06-02",
                "lines": [{"line_type": "item", "item_code": "SKU-1", "location_code": "WH1", "quantity": "100", "unit_cost": "85"}],
            },
        )
        self.assertEqual(b_res.status_code, 201, b_res.text)
        b_no = b_res.json()["document_no"]
        b_ln_no = b_res.json()["lines"][0]["line_no"]

        # Direct posting of blanket order must fail
        blk_post = self.client.post(f"/api/v1/purchases/documents/{b_no}/post", json={"receive": True, "invoice": True})
        self.assertEqual(blk_post.status_code, 409, blk_post.text)

        # Partial call-off 40
        mo1 = self.client.post(
            f"/api/v1/purchases/blanket-orders/{b_no}/make-order",
            json={"order_date": "2026-06-05", "qty_overrides": {str(b_ln_no): "40"}},
        )
        self.assertEqual(mo1.status_code, 201, mo1.text)
        self.assertEqual(mo1.json()["blanket_order_no"], b_no)
        self.assertEqual(Decimal(mo1.json()["lines"][0]["quantity"]), Decimal("40"))
        b_check1 = self.client.get(f"/api/v1/purchases/documents/{b_no}").json()
        self.assertEqual(b_check1["status"], "partially_posted")
        self.assertEqual(Decimal(b_check1["lines"][0]["quantity_ordered"]), Decimal("40"))

        # Over-call-off 70 (only 60 left) must fail
        mo_bad = self.client.post(
            f"/api/v1/purchases/blanket-orders/{b_no}/make-order",
            json={"qty_overrides": {str(b_ln_no): "70"}},
        )
        self.assertEqual(mo_bad.status_code, 422, mo_bad.text)

        # Final call-off remaining 60
        mo2 = self.client.post(f"/api/v1/purchases/blanket-orders/{b_no}/make-order", json={"order_date": "2026-06-10"})
        self.assertEqual(mo2.status_code, 201, mo2.text)
        self.assertEqual(Decimal(mo2.json()["lines"][0]["quantity"]), Decimal("60"))
        b_check2 = self.client.get(f"/api/v1/purchases/documents/{b_no}").json()
        self.assertEqual(b_check2["status"], "posted")

        # 4. Over-Receipt Tolerance (10% on qty 10 -> max 11)
        or_po = self.client.post(
            "/api/v1/purchases/documents",
            json={
                "document_type": "order",
                "vendor_code": "VEND-1",
                "order_date": "2026-06-12",
                "over_receipt_tolerance_pct": "10",
                "lines": [{"line_type": "item", "item_code": "SKU-1", "location_code": "WH1", "quantity": "10", "unit_cost": "100"}],
            },
        )
        self.assertEqual(or_po.status_code, 201, or_po.text)
        or_no = or_po.json()["document_no"]
        or_ln_no = or_po.json()["lines"][0]["line_no"]

        # 12 exceeds 10% tolerance -> 400
        bad_rec = self.client.post(
            f"/api/v1/purchases/documents/{or_no}/post",
            json={"receive": True, "invoice": False, "qty_to_receive_overrides": {str(or_ln_no): "12"}},
        )
        self.assertEqual(bad_rec.status_code, 422, bad_rec.text)

        # 11 within 10% tolerance -> succeeds and adjusts order qty to 11
        ok_rec = self.client.post(
            f"/api/v1/purchases/documents/{or_no}/post",
            json={"receive": True, "invoice": False, "qty_to_receive_overrides": {str(or_ln_no): "11"}},
        )
        self.assertEqual(ok_rec.status_code, 200, ok_rec.text)
        rec1_no = ok_rec.json()["posted_receipt_no"]
        self.assertIsNotNone(rec1_no)
        self.assertEqual(Decimal(ok_rec.json()["document"]["lines"][0]["quantity"]), Decimal("11"))
        self.assertEqual(Decimal(ok_rec.json()["document"]["lines"][0]["quantity_received"]), Decimal("11"))

        # 5. Receive a second PO, then Combine Receipts Batch with auto_post=True
        po2 = self.client.post(
            "/api/v1/purchases/documents",
            json={
                "document_type": "order",
                "vendor_code": "VEND-1",
                "order_date": "2026-06-13",
                "lines": [{"line_type": "item", "item_code": "SKU-1", "location_code": "WH1", "quantity": "5", "unit_cost": "100"}],
            },
        )
        self.assertEqual(po2.status_code, 201, po2.text)
        rec2 = self.client.post(
            f"/api/v1/purchases/documents/{po2.json()['document_no']}/post",
            json={"receive": True, "invoice": False},
        )
        self.assertEqual(rec2.status_code, 200, rec2.text)
        rec2_no = rec2.json()["posted_receipt_no"]

        comb = self.client.post(
            "/api/v1/purchases/receipts/combine-invoice",
            json={"posting_date": "2026-06-15", "vendor_code": "VEND-1", "auto_post": True},
        )
        self.assertEqual(comb.status_code, 200, comb.text)
        self.assertEqual(comb.json()["created_invoice_count"], 1)
        self.assertEqual(len(comb.json()["posted_invoice_nos"]), 1)
        # Combined qty = 11 + 5 = 16 @ 100 = 1600 net + 160 VAT = 1760 AP
        ap_bal = abs(self._gl_bal(self.acct_ap))
        self.assertEqual(ap_bal, Decimal("1760.00"))
        # GRNI should be completely cleared to 0.00
        self.assertEqual(self._gl_bal(self.acct_grni), Decimal("0.00"))

    def test_sales_pricing_groups_blanket_and_combine_shipments(self) -> None:
        # Seed inventory first via a posted purchase order (qty 50 @ 100)
        seed_po = self.client.post(
            "/api/v1/purchases/documents",
            json={
                "document_type": "order",
                "vendor_code": "VEND-1",
                "order_date": "2026-06-01",
                "lines": [{"line_type": "item", "item_code": "SKU-1", "location_code": "WH1", "quantity": "50", "unit_cost": "100"}],
            },
        )
        self.assertEqual(seed_po.status_code, 201, seed_po.text)
        self.assertEqual(
            self.client.post(f"/api/v1/purchases/documents/{seed_po.json()['document_no']}/post", json={"receive": True, "invoice": True}).status_code,
            200,
        )

        # 1. Setup Customer Price Group, Disc Group & assignment
        self.assertEqual(
            self.client.put("/api/v1/sales/pricing/customer-price-groups/VIP", json={"description": "VIP Wholesale"}).status_code,
            200,
        )
        self.assertEqual(
            self.client.put("/api/v1/sales/pricing/customer-disc-groups/TIER1", json={"description": "Tier 1 Disc"}).status_code,
            200,
        )
        self.assertEqual(
            self.client.put(
                "/api/v1/sales/pricing/customers/CUST-1/groups",
                json={"price_group_code": "VIP", "disc_group_code": "TIER1"},
            ).status_code,
            200,
        )

        # Add prices: all=200, price_group VIP=180, customer CUST-1 min_qty 10=165
        self.assertEqual(
            self.client.post(
                "/api/v1/sales/pricing/prices",
                json={"sales_type": "all", "item_code": "SKU-1", "min_quantity": "1", "unit_price": "200"},
            ).status_code,
            201,
        )
        self.assertEqual(
            self.client.post(
                "/api/v1/sales/pricing/prices",
                json={"sales_type": "price_group", "sales_code": "VIP", "item_code": "SKU-1", "min_quantity": "1", "unit_price": "180"},
            ).status_code,
            201,
        )
        self.assertEqual(
            self.client.post(
                "/api/v1/sales/pricing/prices",
                json={"sales_type": "customer", "sales_code": "CUST-1", "item_code": "SKU-1", "min_quantity": "10", "unit_price": "165"},
            ).status_code,
            201,
        )
        self.assertEqual(
            self.client.post(
                "/api/v1/sales/pricing/line-discounts",
                json={"sales_type": "disc_group", "sales_code": "TIER1", "item_code": "SKU-1", "min_quantity": "1", "discount_pct": "4"},
            ).status_code,
            201,
        )
        self.assertEqual(
            self.client.post(
                "/api/v1/sales/pricing/invoice-discounts",
                json={"customer_code": "CUST-1", "min_amount_lcy": "1000", "discount_pct": "3"},
            ).status_code,
            201,
        )

        # Resolve for qty 5 -> VIP group price 180, TIER1 disc 4%
        r5 = self.client.post(
            "/api/v1/sales/pricing/resolve",
            json={"customer_code": "CUST-1", "item_code": "SKU-1", "quantity": "5", "as_of_date": "2026-06-05"},
        )
        self.assertEqual(r5.status_code, 200, r5.text)
        self.assertEqual(Decimal(r5.json()["resolved_unit_price"]), Decimal("180"))
        self.assertEqual(Decimal(r5.json()["resolved_line_discount_pct"]), Decimal("4"))

        # 2. Create SO with auto_price=True (qty 10 -> customer price 165, disc 4%)
        so_res = self.client.post(
            "/api/v1/sales/documents",
            json={
                "document_type": "order",
                "customer_code": "CUST-1",
                "order_date": "2026-06-05",
                "auto_price": True,
                "lines": [{"line_type": "item", "item_code": "SKU-1", "location_code": "WH1", "quantity": "10", "unit_price": "0"}],
            },
        )
        self.assertEqual(so_res.status_code, 201, so_res.text)
        so_no = so_res.json()["document_no"]
        sln = so_res.json()["lines"][0]
        self.assertEqual(Decimal(sln["unit_price"]), Decimal("165"))
        self.assertEqual(Decimal(sln["line_discount_pct"]), Decimal("4"))
        # 10 * 165 = 1650, 4% line disc = 66 -> 1584
        self.assertEqual(Decimal(sln["line_amount"]), Decimal("1584"))

        disc = self.client.post(f"/api/v1/sales/documents/{so_no}/calculate-invoice-discount")
        self.assertEqual(disc.status_code, 200, disc.text)
        self.assertEqual(Decimal(disc.json()["invoice_discount_pct"]), Decimal("3"))
        # 3% of 1584 = 47.52
        self.assertEqual(Decimal(disc.json()["invoice_discount_amount_lcy"]), Decimal("47.52"))

        stat = self.client.get(f"/api/v1/sales/documents/{so_no}/statistics")
        self.assertEqual(stat.status_code, 200, stat.text)
        st = stat.json()
        self.assertEqual(Decimal(st["net_excl_vat_lcy"]), Decimal("1536.48"))
        self.assertEqual(Decimal(st["estimated_vat_lcy"]), Decimal("153.65"))
        self.assertEqual(Decimal(st["total_incl_vat_lcy"]), Decimal("1690.13"))

        # 3. Sales Blanket Order → Make Order
        sb = self.client.post(
            "/api/v1/sales/documents",
            json={
                "document_type": "blanket_order",
                "customer_code": "CUST-1",
                "order_date": "2026-06-06",
                "lines": [{"line_type": "item", "item_code": "SKU-1", "location_code": "WH1", "quantity": "20", "unit_price": "170"}],
            },
        )
        self.assertEqual(sb.status_code, 201, sb.text)
        sb_no = sb.json()["document_no"]
        sb_ln = sb.json()["lines"][0]["line_no"]

        self.assertEqual(
            self.client.post(f"/api/v1/sales/documents/{sb_no}/post", json={"ship": True, "invoice": True}).status_code,
            409,
        )

        smo1 = self.client.post(
            f"/api/v1/sales/blanket-orders/{sb_no}/make-order",
            json={"order_date": "2026-06-07", "qty_overrides": {str(sb_ln): "8"}},
        )
        self.assertEqual(smo1.status_code, 201, smo1.text)
        self.assertEqual(smo1.json()["blanket_order_no"], sb_no)

        smo2 = self.client.post(f"/api/v1/sales/blanket-orders/{sb_no}/make-order", json={"order_date": "2026-06-08"})
        self.assertEqual(smo2.status_code, 201, smo2.text)
        self.assertEqual(self.client.get(f"/api/v1/sales/documents/{sb_no}").json()["status"], "posted")

        # 4. Ship both call-off orders (8 + 12 = 20 @ 170), then Combine Shipments Batch with auto_post=True
        sh1 = self.client.post(
            f"/api/v1/sales/documents/{smo1.json()['document_no']}/post",
            json={"ship": True, "invoice": False},
        )
        self.assertEqual(sh1.status_code, 200, sh1.text)
        sh2 = self.client.post(
            f"/api/v1/sales/documents/{smo2.json()['document_no']}/post",
            json={"ship": True, "invoice": False},
        )
        self.assertEqual(sh2.status_code, 200, sh2.text)

        comb = self.client.post(
            "/api/v1/sales/shipments/combine-invoice",
            json={"posting_date": "2026-06-15", "customer_code": "CUST-1", "auto_post": True},
        )
        self.assertEqual(comb.status_code, 200, comb.text)
        self.assertEqual(comb.json()["created_invoice_count"], 1)
        self.assertEqual(len(comb.json()["posted_invoice_nos"]), 1)

        # Combined AR: 20 * 170 = 3400 + 340 VAT = 3740.00
        self.assertEqual(self._gl_bal(self.acct_ar), Decimal("3740.00"))


if __name__ == "__main__":
    unittest.main()
