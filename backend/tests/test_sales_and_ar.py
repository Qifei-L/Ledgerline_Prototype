from __future__ import annotations

from decimal import Decimal
import os
import tempfile
import unittest

from fastapi.testclient import TestClient

from app.infra.db import Base, engine
from app.main import app


class SalesAndReceivablesTest(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory()
        self._orig_db = os.environ.get("LEDGERLINE_DATABASE_URL")
        Base.metadata.drop_all(bind=engine)
        Base.metadata.create_all(bind=engine)
        self.client = TestClient(app)

        self.client.put(
            "/api/v1/gl/setup",
            json={
                "lcy_code": "USD",
                "allow_posting_from": "2025-01-01",
                "allow_posting_to": "2027-12-31",
            },
        )
        self.client.put(
            "/api/v1/gl/currencies",
            json={"code": "USD", "name": "US Dollar", "rounding_precision": "0.01"},
        )
        self.client.post("/api/v1/uoms/seed")

        self.accts: dict[str, int] = {}
        for code, name, cat, sub, ib, dp in [
            ("1010", "Cash / Bank", "asset", "current_asset", "balance_sheet", True),
            ("1120", "Accounts Receivable", "asset", "current_asset", "balance_sheet", False),
            ("1300", "Inventory", "asset", "current_asset", "balance_sheet", False),
            ("1600", "FA - Vehicle Cost", "asset", "fixed_asset", "balance_sheet", False),
            ("1610", "FA - Accum Depr", "asset", "fixed_asset", "balance_sheet", False),
            ("2250", "Output VAT Payable", "liability", "current_liability", "balance_sheet", True),
            ("4010", "Sales Revenue", "revenue", "operating_revenue", "income_statement", True),
            ("4020", "Service Revenue", "revenue", "operating_revenue", "income_statement", True),
            ("5100", "COGS", "expense", "operating_expense", "income_statement", True),
            ("5200", "Inventory Adjustment", "expense", "operating_expense", "income_statement", True),
            ("6300", "Depreciation Expense", "expense", "operating_expense", "income_statement", True),
            ("7100", "FA Disposal Gain", "revenue", "other_income", "income_statement", True),
            ("7200", "FA Disposal Loss", "expense", "other_expense", "income_statement", True),
        ]:
            r = self.client.post(
                "/api/v1/gl/accounts",
                json={
                    "code": code,
                    "name": name,
                    "category": cat,
                    "sub_category": sub,
                    "income_balance": ib,
                    "direct_posting": dp,
                },
            )
            self.assertEqual(r.status_code, 201, r.text)
            self.accts[code] = r.json()["id"]

        # Tax: 10% Standard Output VAT (DOMESTIC × STD10)
        self.client.put("/api/v1/tax/bus-groups/DOMESTIC", json={"code": "DOMESTIC", "description": "Domestic"})
        self.client.put("/api/v1/tax/prod-groups/STD10", json={"code": "STD10", "description": "Standard 10%"})
        self.client.post(
            "/api/v1/tax/types",
            json={
                "code": "VAT10",
                "name": "VAT 10%",
                "kind": "vat",
                "rate_pct": "10",
                "allocations": [
                    {
                        "line_no": 1,
                        "direction": "sales",
                        "pct": "100",
                        "account_source": "fixed",
                        "gl_account_id": self.accts["2250"],
                    }
                ],
            },
        )
        self.client.put(
            "/api/v1/tax/posting-setups/DOMESTIC/STD10",
            json={
                "bus_group_code": "DOMESTIC",
                "prod_group_code": "STD10",
                "description": "Domestic Standard 10% VAT",
                "taxes": [{"seq": 1, "tax_type_code": "VAT10"}],
            },
        )

        # Inventory setup + Opening stock (10 units @ $100)
        self.client.post("/api/v1/inventory/locations", json={"code": "MAIN", "name": "Main WH"})
        self.client.put(
            "/api/v1/inventory/posting-groups/TRADE",
            json={
                "code": "TRADE",
                "name": "Trading Goods",
                "inventory_account_id": self.accts["1300"],
                "cogs_account_id": self.accts["5100"],
                "adjustment_account_id": self.accts["5200"],
            },
        )
        self.client.post(
            "/api/v1/inventory/items",
            json={
                "code": "TABLET",
                "name": "Pro Tablet",
                "item_type": "inventory",
                "base_uom_code": "PCS",
                "costing_method": "fifo",
                "inv_posting_group_code": "TRADE",
                "vat_prod_group_code": "STD10",
            },
        )
        self.client.post(
            "/api/v1/inventory/journals/post",
            json={
                "posting_date": "2026-07-01",
                "entry_type": "purchase",
                "document_no": "OPEN-001",
                "item_code": "TABLET",
                "location_code": "MAIN",
                "quantity": "10",
                "unit_cost": "100.00",
                "offset_gl_account_id": self.accts["1010"],
            },
        )

        # Fixed Asset setup: VAN-01 acquired at $5,000, depreciated $1,000 -> NBV $4,000
        self.client.put(
            "/api/v1/assets/posting-groups/VEH",
            json={
                "code": "VEH",
                "name": "Vehicles",
                "acquisition_cost_account_id": self.accts["1600"],
                "accumulated_depreciation_account_id": self.accts["1610"],
                "depreciation_expense_account_id": self.accts["6300"],
                "disposal_gain_account_id": self.accts["7100"],
                "disposal_loss_account_id": self.accts["7200"],
            },
        )
        self.client.put(
            "/api/v1/assets/depreciation-books/COMPANY",
            json={"code": "COMPANY", "name": "Company Book", "gl_integration": True, "is_default": True},
        )
        self.client.post(
            "/api/v1/assets/items",
            json={
                "code": "VAN-01",
                "name": "Delivery Van",
                "fa_posting_group_code": "VEH",
                "books": [
                    {
                        "depreciation_book_code": "COMPANY",
                        "depreciation_starting_date": "2026-06-01",
                        "no_of_depreciation_months": 5,
                    }
                ],
            },
        )
        self.client.post(
            "/api/v1/assets/acquisitions/post",
            json={
                "posting_date": "2026-06-01",
                "fa_code": "VAN-01",
                "amount": "5000.00",
                "offset_gl_account_id": self.accts["1010"],
            },
        )
        self.client.post(
            "/api/v1/assets/depreciation/run",
            json={"posting_date": "2026-06-30", "depreciation_book_code": "COMPANY", "months": 1},
        )

        # Receivables setup
        self.client.put(
            "/api/v1/receivables/posting-groups/DOM-AR",
            json={
                "code": "DOM-AR",
                "name": "Domestic Customers",
                "receivables_account_id": self.accts["1120"],
                "sales_revenue_account_id": self.accts["4010"],
            },
        )
        self.client.post(
            "/api/v1/receivables/customers",
            json={
                "code": "CUST-01",
                "name": "Phnom Penh Retail Group",
                "customer_posting_group_code": "DOM-AR",
                "vat_bus_group_code": "DOMESTIC",
                "payment_terms_days": 30,
                "credit_limit_lcy": "8000.00",
            },
        )

    def tearDown(self) -> None:
        if self._orig_db is not None:
            os.environ["LEDGERLINE_DATABASE_URL"] = self._orig_db
        self._tmp.cleanup()

    def test_so_ship_invoice_fa_sale_credit_memo_receipt_credit_limit_and_triple_gl_tie(self) -> None:
        # 1. 创建销售订单 SO-001：4 台 TABLET @ $200 + 10% VAT = $880
        r_so = self.client.post(
            "/api/v1/sales/documents",
            json={
                "document_type": "order",
                "document_no": "SO-001",
                "customer_code": "CUST-01",
                "order_date": "2026-07-02",
                "lines": [
                    {
                        "line_type": "item",
                        "item_code": "TABLET",
                        "location_code": "MAIN",
                        "quantity": "4",
                        "unit_price": "200.00",
                    }
                ],
            },
        )
        self.assertEqual(r_so.status_code, 201, r_so.text)

        # 2. 第一步：仅发货（暂估出库 4 台，结转 COGS $400）
        r_ship = self.client.post(
            "/api/v1/sales/documents/SO-001/post",
            json={"posting_date": "2026-07-03", "ship": True, "invoice": False},
        )
        self.assertEqual(r_ship.status_code, 200, r_ship.text)
        self.assertEqual(r_ship.json()["document"]["status"], "partially_posted")

        # 3. 第二步：开票（收入 $800 + 销项税 $80 = 应收 $880，同时转正 COGS）
        r_inv = self.client.post(
            "/api/v1/sales/documents/SO-001/post",
            json={"posting_date": "2026-07-04", "ship": False, "invoice": True},
        )
        self.assertEqual(r_inv.status_code, 200, r_inv.text)
        inv_body = r_inv.json()
        self.assertEqual(Decimal(inv_body["subtotal_lcy"]), Decimal("800"))
        self.assertEqual(Decimal(inv_body["tax_amount_lcy"]), Decimal("80"))
        self.assertEqual(Decimal(inv_body["total_amount_lcy"]), Decimal("880"))
        cle1_no = inv_body["customer_ledger_entry_no"]

        # 4. 销售发票直接出售固定资产 VAN-01（NBV $4000，以 $4500 售出 -> 利得 $500）+ 服务费 $500 -> AR +$5,000
        r_fa_si = self.client.post(
            "/api/v1/sales/documents",
            json={
                "document_type": "invoice",
                "document_no": "SI-FA-001",
                "customer_code": "CUST-01",
                "order_date": "2026-07-05",
                "lines": [
                    {"line_type": "fixed_asset", "fa_code": "VAN-01", "quantity": "1", "unit_price": "4500.00"},
                    {"line_type": "gl_account", "gl_account_id": self.accts["4020"], "quantity": "1", "unit_price": "500.00"},
                ],
            },
        )
        self.assertEqual(r_fa_si.status_code, 201, r_fa_si.text)
        r_fa_post = self.client.post(
            "/api/v1/sales/documents/SI-FA-001/post",
            json={"posting_date": "2026-07-05", "ship": True, "invoice": True},
        )
        self.assertEqual(r_fa_post.status_code, 200, r_fa_post.text)

        # 5. 客户信用额度超限拦截（当前应收 880 + 5000 = 5880，信用额度 8000，再开一张 $3000 发票应报 409）
        self.client.post(
            "/api/v1/sales/documents",
            json={
                "document_type": "invoice",
                "document_no": "SI-OVER-001",
                "customer_code": "CUST-01",
                "order_date": "2026-07-06",
                "lines": [
                    {"line_type": "gl_account", "gl_account_id": self.accts["4020"], "quantity": "1", "unit_price": "3000.00"}
                ],
            },
        )
        r_over = self.client.post(
            "/api/v1/sales/documents/SI-OVER-001/post",
            json={"posting_date": "2026-07-06", "ship": True, "invoice": True},
        )
        self.assertEqual(r_over.status_code, 409, r_over.text)

        # 6. 销售红字退货 1 台 TABLET @ $200 + 10% VAT = -$220 冲减应收，库存恢复为 7 台
        self.client.post(
            "/api/v1/sales/documents",
            json={
                "document_type": "credit_memo",
                "document_no": "SCM-001",
                "customer_code": "CUST-01",
                "order_date": "2026-07-08",
                "lines": [
                    {
                        "line_type": "item",
                        "item_code": "TABLET",
                        "location_code": "MAIN",
                        "quantity": "1",
                        "unit_price": "200.00",
                    }
                ],
            },
        )
        r_cm_post = self.client.post(
            "/api/v1/sales/documents/SCM-001/post",
            json={"posting_date": "2026-07-08", "ship": False, "invoice": True},
        )
        self.assertEqual(r_cm_post.status_code, 200, r_cm_post.text)

        # 7. 客户收款 $880 核销第一张销售发票
        r_rcp = self.client.post(
            "/api/v1/receivables/receipts/post",
            json={
                "posting_date": "2026-07-15",
                "customer_code": "CUST-01",
                "amount": "880.00",
                "bank_gl_account_id": self.accts["1010"],
                "apply_to_entry_nos": [cle1_no],
            },
        )
        self.assertEqual(r_rcp.status_code, 201, r_rcp.text)
        self.assertEqual(Decimal(r_rcp.json()["applied_amount_lcy"]), Decimal("880"))

        # 8. AR 控制科目守卫检查（409）
        r_guard = self.client.patch(f"/api/v1/gl/accounts/{self.accts['1120']}", json={"direct_posting": True})
        self.assertEqual(r_guard.status_code, 409, r_guard.text)

        # 9. 三大子账同时与总账 100% 勾稽检查：Inventory + Fixed Assets + Accounts Receivable 差额全为 0！
        r_inv_val = self.client.get("/api/v1/inventory/reports/valuation", params={"as_of_date": "2026-07-31"})
        self.assertEqual(r_inv_val.status_code, 200, r_inv_val.text)
        self.assertEqual(Decimal(r_inv_val.json()["total_qty"]), Decimal("7"))
        self.assertEqual(Decimal(r_inv_val.json()["total_value_lcy"]), Decimal("700"))
        for tie in r_inv_val.json()["gl_tie"]:
            self.assertTrue(tie["tied"], f"Inv tie failed: {tie}")

        r_fa_rep = self.client.get(
            "/api/v1/assets/reports/book-value",
            params={"as_of_date": "2026-07-31", "depreciation_book_code": "COMPANY"},
        )
        self.assertEqual(r_fa_rep.status_code, 200, r_fa_rep.text)
        self.assertEqual(Decimal(r_fa_rep.json()["total_book_value"]), Decimal("0"))
        for tie in r_fa_rep.json()["gl_tie"]:
            self.assertTrue(tie["tied"], f"FA tie failed: {tie}")

        r_ar_aging = self.client.get("/api/v1/receivables/reports/aging", params={"as_of_date": "2026-07-31"})
        self.assertEqual(r_ar_aging.status_code, 200, r_ar_aging.text)
        # AR 净余额：880 + 5000 - 220 - 880 = 4780
        self.assertEqual(Decimal(r_ar_aging.json()["total_receivable_lcy"]), Decimal("4780"))
        for tie in r_ar_aging.json()["gl_tie"]:
            self.assertTrue(tie["tied"], f"AR tie failed: {tie}")


if __name__ == "__main__":
    unittest.main()
