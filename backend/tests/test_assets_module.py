from __future__ import annotations

from decimal import Decimal
import os
from pathlib import Path
import tempfile
import unittest

from fastapi.testclient import TestClient

from app.infra.db import Base, engine
from app.main import app


class FixedAssetsModuleTest(unittest.TestCase):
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

        self.accts: dict[str, int] = {}
        for code, name, cat, sub, ib, dp in [
            ("1010", "Cash / Bank", "asset", "current_asset", "balance_sheet", True),
            ("1600", "FA - Machinery Cost", "asset", "fixed_asset", "balance_sheet", False),
            ("1610", "FA - Accum Depr", "asset", "fixed_asset", "balance_sheet", False),
            ("6300", "Depreciation Expense", "expense", "operating_expense", "income_statement", True),
            ("6310", "FA Maintenance Expense", "expense", "operating_expense", "income_statement", True),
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

        self.client.put("/api/v1/assets/classes/TANGIBLE", json={"code": "TANGIBLE", "name": "Tangible Assets"})
        self.client.put(
            "/api/v1/assets/posting-groups/MACH",
            json={
                "code": "MACH",
                "name": "Machinery & Equipment",
                "acquisition_cost_account_id": self.accts["1600"],
                "accumulated_depreciation_account_id": self.accts["1610"],
                "depreciation_expense_account_id": self.accts["6300"],
                "disposal_gain_account_id": self.accts["7100"],
                "disposal_loss_account_id": self.accts["7200"],
                "maintenance_expense_account_id": self.accts["6310"],
            },
        )
        self.client.put(
            "/api/v1/assets/subclasses/CNC",
            json={
                "code": "CNC",
                "name": "CNC Machines",
                "fa_class_code": "TANGIBLE",
                "default_fa_posting_group_code": "MACH",
            },
        )
        self.client.put(
            "/api/v1/assets/depreciation-books/COMPANY",
            json={"code": "COMPANY", "name": "IFRS Company Book", "gl_integration": True, "is_default": True},
        )
        self.client.put(
            "/api/v1/assets/depreciation-books/TAX",
            json={"code": "TAX", "name": "Cambodia Tax Book", "gl_integration": False, "is_default": False},
        )

    def tearDown(self) -> None:
        if self._orig_db is not None:
            os.environ["LEDGERLINE_DATABASE_URL"] = self._orig_db
        self._tmp.cleanup()

    def test_full_fa_lifecycle_multi_book_disposal_guards_and_gl_tie(self) -> None:
        # 1. 创建两台固定资产：CNC-01 (直线法 60个月, 残值 $2000; 税务账簿 DDB) 和 LAPTOP-01 (直线法 24个月)
        r1 = self.client.post(
            "/api/v1/assets/items",
            json={
                "code": "CNC-01",
                "name": "5-Axis CNC Lathe",
                "fa_subclass_code": "CNC",
                "serial_no": "SN-CNC-999",
                "books": [
                    {
                        "depreciation_book_code": "COMPANY",
                        "depreciation_method": "straight_line",
                        "depreciation_starting_date": "2026-01-01",
                        "no_of_depreciation_months": 60,
                        "salvage_value": "2000.00",
                    },
                    {
                        "depreciation_book_code": "TAX",
                        "depreciation_method": "declining_balance_2",
                        "depreciation_starting_date": "2026-01-01",
                        "no_of_depreciation_months": 60,
                        "salvage_value": "0.00",
                    },
                ],
            },
        )
        self.assertEqual(r1.status_code, 201, r1.text)

        r2 = self.client.post(
            "/api/v1/assets/items",
            json={
                "code": "LAPTOP-01",
                "name": "Engineering Workstation",
                "fa_posting_group_code": "MACH",
                "books": [
                    {
                        "depreciation_book_code": "COMPANY",
                        "depreciation_method": "straight_line",
                        "depreciation_starting_date": "2026-01-01",
                        "no_of_depreciation_months": 24,
                        "salvage_value": "0.00",
                    }
                ],
            },
        )
        self.assertEqual(r2.status_code, 201, r2.text)

        # 2. 购置入账：CNC-01 $14,000（财务账簿 + 税务账簿），LAPTOP-01 $2,400
        for fa_code, book_code, amt, offset in [
            ("CNC-01", "COMPANY", "14000.00", self.accts["1010"]),
            ("CNC-01", "TAX", "14000.00", None),
            ("LAPTOP-01", "COMPANY", "2400.00", self.accts["1010"]),
        ]:
            ra = self.client.post(
                "/api/v1/assets/acquisitions/post",
                json={
                    "posting_date": "2026-01-01",
                    "fa_code": fa_code,
                    "depreciation_book_code": book_code,
                    "amount": amt,
                    "offset_gl_account_id": offset,
                },
            )
            self.assertEqual(ra.status_code, 201, ra.text)

        # 3. 批量计提 2026-01 折旧（COMPANY）：CNC-01 = (14000-2000)/60 = $200, LAPTOP-01 = 2400/24 = $100 -> 合计 $300
        rd = self.client.post(
            "/api/v1/assets/depreciation/run",
            json={"posting_date": "2026-01-31", "depreciation_book_code": "COMPANY", "months": 1},
        )
        self.assertEqual(rd.status_code, 201, rd.text)
        self.assertEqual(rd.json()["assets_depreciated"], 2)
        self.assertEqual(Decimal(rd.json()["total_depreciation_lcy"]), Decimal("300"))

        # 税务账簿平行计提 DDB 折旧（不进总账）：14000 * (2/5) / 12 = $466.67
        rd_tax = self.client.post(
            "/api/v1/assets/depreciation/run",
            json={"posting_date": "2026-01-31", "depreciation_book_code": "TAX", "months": 1},
        )
        self.assertEqual(rd_tax.status_code, 201, rd_tax.text)
        self.assertIsNone(rd_tax.json()["gl_transaction_no"])
        self.assertEqual(Decimal(rd_tax.json()["total_depreciation_lcy"]), Decimal("466.67"))

        # 4. 减值 $500 + 维修保养 $150
        r_wd = self.client.post(
            "/api/v1/assets/write-downs/post",
            json={
                "posting_date": "2026-02-10",
                "fa_code": "CNC-01",
                "depreciation_book_code": "COMPANY",
                "amount": "500.00",
            },
        )
        self.assertEqual(r_wd.status_code, 201, r_wd.text)
        self.assertEqual(Decimal(r_wd.json()["book_value_after"]), Decimal("13300"))

        r_mnt = self.client.post(
            "/api/v1/assets/maintenance/post",
            json={
                "posting_date": "2026-02-12",
                "fa_code": "CNC-01",
                "amount": "150.00",
                "offset_gl_account_id": self.accts["1010"],
            },
        )
        self.assertEqual(r_mnt.status_code, 201, r_mnt.text)

        # 5. 出售处置 LAPTOP-01：原值 2400，累计折旧 -100，账面净值 2300；以 $2,500 出售 -> 处置利得 +$200
        r_disp = self.client.post(
            "/api/v1/assets/disposals/post",
            json={
                "posting_date": "2026-02-20",
                "fa_code": "LAPTOP-01",
                "proceeds_amount": "2500.00",
                "proceeds_gl_account_id": self.accts["1010"],
            },
        )
        self.assertEqual(r_disp.status_code, 201, r_disp.text)
        self.assertEqual(Decimal(r_disp.json()["book_value_after"]), Decimal("0"))
        self.assertEqual(Decimal(r_disp.json()["disposal_gain_loss"]), Decimal("200"))

        # 6. 控制科目守卫：禁止开启 direct_posting (409)
        r_guard = self.client.patch(f"/api/v1/gl/accounts/{self.accts['1600']}", json={"direct_posting": True})
        self.assertEqual(r_guard.status_code, 409, r_guard.text)

        # 7. 固定资产净值表与总账 100% 勾稽检查（原值 1600 与 累计折旧 1610 差额必须全为 0）
        r_rep = self.client.get(
            "/api/v1/assets/reports/book-value",
            params={"as_of_date": "2026-02-28", "depreciation_book_code": "COMPANY"},
        )
        self.assertEqual(r_rep.status_code, 200, r_rep.text)
        rep = r_rep.json()
        self.assertEqual(Decimal(rep["total_acquisition_cost"]), Decimal("14000"))
        self.assertEqual(Decimal(rep["total_book_value"]), Decimal("13300"))
        self.assertEqual(len(rep["gl_tie"]), 2)
        for tie in rep["gl_tie"]:
            self.assertTrue(tie["tied"], f"FA GL tie failed: {tie}")
            self.assertEqual(Decimal(tie["difference_lcy"]), Decimal("0"))


if __name__ == "__main__":
    unittest.main()
