from __future__ import annotations

from decimal import Decimal
import os
import tempfile
import unittest

from fastapi.testclient import TestClient

from app.infra.db import Base, engine
from app.main import app


class PurchasesAndPayablesTest(unittest.TestCase):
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
            ("1300", "Inventory", "asset", "current_asset", "balance_sheet", False),
            ("1450", "Input VAT Receivable", "asset", "current_asset", "balance_sheet", True),
            ("1600", "FA - Equipment Cost", "asset", "fixed_asset", "balance_sheet", False),
            ("1610", "FA - Accum Depr", "asset", "fixed_asset", "balance_sheet", False),
            ("2010", "Accounts Payable", "liability", "current_liability", "balance_sheet", False),
            ("2090", "GRNI / Expected Accrual", "liability", "current_liability", "balance_sheet", True),
            ("5100", "COGS", "expense", "operating_expense", "income_statement", True),
            ("5200", "Inventory Adjustment", "expense", "operating_expense", "income_statement", True),
            ("6100", "Office Expense", "expense", "operating_expense", "income_statement", True),
            ("6300", "Depreciation Expense", "expense", "operating_expense", "income_statement", True),
            ("7100", "FA Gain", "revenue", "other_income", "income_statement", True),
            ("7200", "FA Loss", "expense", "other_expense", "income_statement", True),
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

        # Tax: 10% Standard Input VAT (DOMESTIC × STD10)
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
                        "direction": "purchase",
                        "pct": "100",
                        "account_source": "fixed",
                        "gl_account_id": self.accts["1450"],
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

        # Inventory setup
        self.client.post("/api/v1/inventory/locations", json={"code": "MAIN", "name": "Main WH"})
        self.client.put(
            "/api/v1/inventory/posting-groups/TRADE",
            json={
                "code": "TRADE",
                "name": "Trading Goods",
                "inventory_account_id": self.accts["1300"],
                "cogs_account_id": self.accts["5100"],
                "adjustment_account_id": self.accts["5200"],
                "interim_account_id": self.accts["2090"],
            },
        )
        self.client.post(
            "/api/v1/inventory/items",
            json={
                "code": "PHONE",
                "name": "Smartphone X",
                "item_type": "inventory",
                "base_uom_code": "PCS",
                "costing_method": "fifo",
                "inv_posting_group_code": "TRADE",
                "vat_prod_group_code": "STD10",
            },
        )

        # Fixed Assets setup
        self.client.put(
            "/api/v1/assets/posting-groups/EQUIP",
            json={
                "code": "EQUIP",
                "name": "Equipment",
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
                "code": "SERVER-01",
                "name": "Rack Server",
                "fa_posting_group_code": "EQUIP",
                "books": [{"depreciation_book_code": "COMPANY", "no_of_depreciation_months": 36}],
            },
        )

        # Payables setup
        self.client.put(
            "/api/v1/payables/posting-groups/DOM-AP",
            json={"code": "DOM-AP", "name": "Domestic Vendors", "payables_account_id": self.accts["2010"]},
        )
        self.client.post(
            "/api/v1/payables/vendors",
            json={
                "code": "VEND-01",
                "name": "Cambodia Tech Supply Co.",
                "vendor_posting_group_code": "DOM-AP",
                "vat_bus_group_code": "DOMESTIC",
                "payment_terms_days": 30,
            },
        )

    def tearDown(self) -> None:
        if self._orig_db is not None:
            os.environ["LEDGERLINE_DATABASE_URL"] = self._orig_db
        self._tmp.cleanup()

    def test_po_receive_invoice_fa_credit_memo_payment_and_triple_gl_tie(self) -> None:
        # 1. 创建采购订单 PO-001：10 台 PHONE @ $100（含 10% 进项 VAT）
        r_po = self.client.post(
            "/api/v1/purchases/documents",
            json={
                "document_type": "order",
                "document_no": "PO-001",
                "vendor_code": "VEND-01",
                "order_date": "2026-06-01",
                "lines": [
                    {
                        "line_type": "item",
                        "item_code": "PHONE",
                        "location_code": "MAIN",
                        "quantity": "10",
                        "unit_cost": "100.00",
                    }
                ],
            },
        )
        self.assertEqual(r_po.status_code, 201, r_po.text)

        # 2. 第一步：仅收货（Expected Cost 暂估入库：借 1300 $1000 / 贷 2090 暂估应付 $1000）
        r_rec = self.client.post(
            "/api/v1/purchases/documents/PO-001/post",
            json={"posting_date": "2026-06-02", "receive": True, "invoice": False},
        )
        self.assertEqual(r_rec.status_code, 200, r_rec.text)
        self.assertEqual(r_rec.json()["document"]["status"], "partially_posted")

        # 3. 第二步：开票（实际单价涨至 $110 -> Net $1100 + VAT $110 = AP $1210；冲销 2090 暂估 $1000）
        r_inv = self.client.post(
            "/api/v1/purchases/documents/PO-001/post",
            json={
                "posting_date": "2026-06-05",
                "vendor_invoice_no": "SUP-INV-888",
                "receive": False,
                "invoice": True,
                "invoice_unit_cost_overrides": {"10000": "110.00"},
            },
        )
        self.assertEqual(r_inv.status_code, 200, r_inv.text)
        inv_body = r_inv.json()
        self.assertEqual(Decimal(inv_body["subtotal_lcy"]), Decimal("1100"))
        self.assertEqual(Decimal(inv_body["tax_amount_lcy"]), Decimal("110"))
        self.assertEqual(Decimal(inv_body["total_amount_lcy"]), Decimal("1210"))
        vle1_no = inv_body["vendor_ledger_entry_no"]

        # 4. 采购发票直接购置固定资产 SERVER-01 ($3,000) + 办公费 ($200)，无税 -> AP +$3,200
        r_fa_po = self.client.post(
            "/api/v1/purchases/documents",
            json={
                "document_type": "invoice",
                "document_no": "PI-FA-001",
                "vendor_code": "VEND-01",
                "order_date": "2026-06-06",
                "lines": [
                    {"line_type": "fixed_asset", "fa_code": "SERVER-01", "quantity": "1", "unit_cost": "3000.00"},
                    {"line_type": "gl_account", "gl_account_id": self.accts["6100"], "quantity": "1", "unit_cost": "200.00"},
                ],
            },
        )
        self.assertEqual(r_fa_po.status_code, 201, r_fa_po.text)
        r_fa_post = self.client.post(
            "/api/v1/purchases/documents/PI-FA-001/post",
            json={"posting_date": "2026-06-06", "receive": True, "invoice": True},
        )
        self.assertEqual(r_fa_post.status_code, 200, r_fa_post.text)

        # 5. 采购红字退货 2 台 PHONE @ $110 + 10% VAT = $242 冲减应付
        r_cm = self.client.post(
            "/api/v1/purchases/documents",
            json={
                "document_type": "credit_memo",
                "document_no": "PCM-001",
                "vendor_code": "VEND-01",
                "order_date": "2026-06-08",
                "lines": [
                    {
                        "line_type": "item",
                        "item_code": "PHONE",
                        "location_code": "MAIN",
                        "quantity": "2",
                        "unit_cost": "110.00",
                    }
                ],
            },
        )
        self.assertEqual(r_cm.status_code, 201, r_cm.text)
        r_cm_post = self.client.post(
            "/api/v1/purchases/documents/PCM-001/post",
            json={"posting_date": "2026-06-08", "receive": False, "invoice": True},
        )
        self.assertEqual(r_cm_post.status_code, 200, r_cm_post.text)

        # 6. 付款给供应商 $1,210 自动核销第一张采购发票
        r_pay = self.client.post(
            "/api/v1/payables/payments/post",
            json={
                "posting_date": "2026-06-15",
                "vendor_code": "VEND-01",
                "amount": "1210.00",
                "bank_gl_account_id": self.accts["1010"],
                "apply_to_entry_nos": [vle1_no],
            },
        )
        self.assertEqual(r_pay.status_code, 201, r_pay.text)
        self.assertEqual(Decimal(r_pay.json()["applied_amount_lcy"]), Decimal("1210"))

        # 7. AP 控制科目守卫检查（409）
        r_guard = self.client.patch(f"/api/v1/gl/accounts/{self.accts['2010']}", json={"direct_posting": True})
        self.assertEqual(r_guard.status_code, 409, r_guard.text)

        # 8. 三大子账同时与总账 100% 勾稽检查：Inventory + Fixed Assets + Accounts Payable 差额全为 0！
        r_inv_val = self.client.get("/api/v1/inventory/reports/valuation", params={"as_of_date": "2026-06-30"})
        self.assertEqual(r_inv_val.status_code, 200, r_inv_val.text)
        self.assertEqual(Decimal(r_inv_val.json()["total_qty"]), Decimal("8"))
        self.assertEqual(Decimal(r_inv_val.json()["total_value_lcy"]), Decimal("880"))
        for tie in r_inv_val.json()["gl_tie"]:
            self.assertTrue(tie["tied"], f"Inv tie failed: {tie}")

        r_fa_rep = self.client.get(
            "/api/v1/assets/reports/book-value",
            params={"as_of_date": "2026-06-30", "depreciation_book_code": "COMPANY"},
        )
        self.assertEqual(r_fa_rep.status_code, 200, r_fa_rep.text)
        self.assertEqual(Decimal(r_fa_rep.json()["total_acquisition_cost"]), Decimal("3000"))
        for tie in r_fa_rep.json()["gl_tie"]:
            self.assertTrue(tie["tied"], f"FA tie failed: {tie}")

        r_ap_aging = self.client.get("/api/v1/payables/reports/aging", params={"as_of_date": "2026-06-30"})
        self.assertEqual(r_ap_aging.status_code, 200, r_ap_aging.text)
        # AP 净余额：1210 + 3200 - 242 - 1210 = 2958
        self.assertEqual(Decimal(r_ap_aging.json()["total_payable_lcy"]), Decimal("2958"))
        for tie in r_ap_aging.json()["gl_tie"]:
            self.assertTrue(tie["tied"], f"AP tie failed: {tie}")


if __name__ == "__main__":
    unittest.main()
