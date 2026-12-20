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
from app.modules.foundation import seed_default_audit_codes, seed_default_uoms


class InventoryModuleTest(unittest.TestCase):
    """全面验证对标 Business Central 的存货子账：
    - 5 种成本计价法（FIFO / LIFO / Average / Standard / Specific）
    - 物料专属单位（Table 5404）与 Foundation 全局 UOM 换算 + 引用禁删守卫
    - 仓库×过账组科目矩阵（Table 5813）与跨仓调拨
    - Item Charge 落地成本分摊（在库资本化 + 已售自动调 COGS）
    - Revaluation 存货跌价重估
    - 负库存守卫、受控存货科目禁手工直记守卫、100% 存货子账与总账勾稽（GL Tie）
    """

    def setUp(self) -> None:
        self.engine = create_engine(
            "sqlite:///:memory:",
            connect_args={"check_same_thread": False},
            poolclass=StaticPool,
        )
        attach_sqlite_pragmas(self.engine)
        Base.metadata.create_all(bind=self.engine)
        self.SessionLocal = sessionmaker(bind=self.engine, autoflush=False, autocommit=False)

        def _override_db() -> Generator[Session, None, None]:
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

        # 初始化基础审计代码、国际标准计量单位与 GL 设置
        db = self.SessionLocal()
        try:
            seed_default_audit_codes(db)
            seed_default_uoms(db)
            db.commit()
        finally:
            db.close()

        self._setup_gl_and_inventory_master()

    def tearDown(self) -> None:
        app.dependency_overrides.clear()
        self.engine.dispose()

    def _setup_gl_and_inventory_master(self) -> None:
        # 1. GL Setup & USD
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
        # 2. 创建会计科目
        self.accts: dict[str, int] = {}
        for code, name, cat, sub, ib in [
            ("1010", "Cash / Bank", "asset", "current_asset", "balance_sheet"),
            ("1300", "Inventory - Main", "asset", "current_asset", "balance_sheet"),
            ("1305", "Inventory - Bonded", "asset", "current_asset", "balance_sheet"),
            ("2110", "Accounts Payable / GRNI", "liability", "current_liability", "balance_sheet"),
            ("5100", "Cost of Goods Sold", "expense", "operating_expense", "income_statement"),
            ("5200", "Inventory Adjustment / Reval", "expense", "operating_expense", "income_statement"),
            ("5210", "Purchase Price Variance", "expense", "operating_expense", "income_statement"),
        ]:
            r = self.client.post(
                "/api/v1/gl/accounts",
                json={
                    "code": code,
                    "name": name,
                    "category": cat,
                    "sub_category": sub,
                    "income_balance": ib,
                    "direct_posting": code not in ("1300", "1305"),
                },
            )
            self.assertEqual(r.status_code, 201, r.text)
            self.accts[code] = r.json()["id"]

        # 3. 仓库（MAIN & BONDED）
        for code, name in [("MAIN", "Phnom Penh Main Warehouse"), ("BONDED", "SEZ Bonded Warehouse")]:
            r = self.client.post("/api/v1/inventory/locations", json={"code": code, "name": name})
            self.assertEqual(r.status_code, 201, r.text)

        # 4. 存货过账组 + BONDED 仓科目覆盖（BC Table 5813）
        r_pg = self.client.put(
            "/api/v1/inventory/posting-groups/FINISHED",
            json={
                "code": "FINISHED",
                "name": "Finished Goods",
                "inventory_account_id": self.accts["1300"],
                "cogs_account_id": self.accts["5100"],
                "adjustment_account_id": self.accts["5200"],
                "variance_account_id": self.accts["5210"],
                "interim_account_id": self.accts["2110"],
            },
        )
        self.assertEqual(r_pg.status_code, 200, r_pg.text)

        r_ps = self.client.put(
            "/api/v1/inventory/posting-setups",
            json={
                "location_code": "BONDED",
                "inv_posting_group_code": "FINISHED",
                "inventory_account_id": self.accts["1305"],
            },
        )
        self.assertEqual(r_ps.status_code, 200, r_ps.text)

    def test_five_costing_methods_uom_transfer_item_charge_reval_and_gl_tie(self) -> None:
        # ------------------------------------------------------------------
        # A. FIFO + 物料专属辅助单位（1 BOX = 24 PCS）+ UOM 禁删守卫
        # ------------------------------------------------------------------
        r_fifo = self.client.post(
            "/api/v1/inventory/items",
            json={
                "code": "COLA",
                "name": "Cola Can",
                "base_uom_code": "PCS",
                "costing_method": "fifo",
                "inv_posting_group_code": "FINISHED",
            },
        )
        self.assertEqual(r_fifo.status_code, 201, r_fifo.text)
        self.client.put(
            "/api/v1/inventory/items/COLA/uoms",
            json={"uom_code": "BOX", "qty_per_base_uom": "24"},
        )
        # UOM 引用守卫：PCS 与 BOX 均不可删除（409）
        self.assertEqual(self.client.delete("/api/v1/uoms/PCS").status_code, 409)
        self.assertEqual(self.client.delete("/api/v1/uoms/BOX").status_code, 409)

        # 入库 1 BOX (= 24 PCS) @ $1.00 = $24；再入库 10 PCS @ $2.00 = $20
        r_in1 = self.client.post(
            "/api/v1/inventory/journals/post",
            json={
                "posting_date": "2026-04-01",
                "entry_type": "purchase",
                "document_no": "PO-001",
                "item_code": "COLA",
                "location_code": "MAIN",
                "uom_code": "BOX",
                "quantity": "1",
                "unit_cost": "1.00",
            },
        )
        self.assertEqual(r_in1.status_code, 201, r_in1.text)
        self.assertEqual(Decimal(r_in1.json()["ledger_entries"][0]["base_quantity"]), Decimal("24"))
        self.assertEqual(Decimal(r_in1.json()["ledger_entries"][0]["cost_amount_actual"]), Decimal("24"))

        r_in2 = self.client.post(
            "/api/v1/inventory/journals/post",
            json={
                "posting_date": "2026-04-02",
                "entry_type": "purchase",
                "document_no": "PO-002",
                "item_code": "COLA",
                "location_code": "MAIN",
                "quantity": "10",
                "unit_cost": "2.00",
            },
        )
        self.assertEqual(r_in2.status_code, 201, r_in2.text)

        # FIFO 出库 26 PCS -> 24 * $1 + 2 * $2 = $28
        r_out1 = self.client.post(
            "/api/v1/inventory/journals/post",
            json={
                "posting_date": "2026-04-03",
                "entry_type": "sale",
                "document_no": "SO-001",
                "item_code": "COLA",
                "location_code": "MAIN",
                "quantity": "26",
            },
        )
        self.assertEqual(r_out1.status_code, 201, r_out1.text)
        self.assertEqual(Decimal(r_out1.json()["ledger_entries"][0]["cost_amount_actual"]), Decimal("-28"))
        self.assertEqual(len(r_out1.json()["applications"]), 2)

        # 负库存守卫：仅剩 8 PCS，出库 9 PCS 必须报 409
        r_neg = self.client.post(
            "/api/v1/inventory/journals/post",
            json={
                "posting_date": "2026-04-03",
                "entry_type": "sale",
                "document_no": "SO-BAD",
                "item_code": "COLA",
                "location_code": "MAIN",
                "quantity": "9",
            },
        )
        self.assertEqual(r_neg.status_code, 409)

        # 已有台账分录后禁止修改成本计价法（409）
        self.assertEqual(
            self.client.patch("/api/v1/inventory/items/COLA", json={"costing_method": "average"}).status_code,
            409,
        )

        # 跨仓调拨 3 PCS 从 MAIN (1300) -> BONDED (1305)，携带 $2/PCS 成本 = $6
        r_trf = self.client.post(
            "/api/v1/inventory/transfers",
            json={
                "posting_date": "2026-04-04",
                "document_no": "TRF-001",
                "item_code": "COLA",
                "from_location_code": "MAIN",
                "to_location_code": "BONDED",
                "quantity": "3",
            },
        )
        self.assertEqual(r_trf.status_code, 201, r_trf.text)
        self.assertIsNotNone(r_trf.json()["gl_transaction_no"])
        self.assertEqual(Decimal(r_trf.json()["ledger_entries"][1]["cost_amount_actual"]), Decimal("6"))

        # ------------------------------------------------------------------
        # B. LIFO + Foundation 同分类自动换算（G -> KG）
        # ------------------------------------------------------------------
        self.client.post(
            "/api/v1/inventory/items",
            json={
                "code": "COFFEE",
                "name": "Coffee Beans",
                "base_uom_code": "KG",
                "costing_method": "lifo",
                "inv_posting_group_code": "FINISHED",
            },
        )
        # 入库 10 KG @ $10，再入库 10 KG @ $20，出库 15000 G (= 15 KG) -> LIFO COGS = 10*20 + 5*10 = $250
        self.client.post(
            "/api/v1/inventory/journals/post",
            json={
                "posting_date": "2026-04-01",
                "entry_type": "purchase",
                "item_code": "COFFEE",
                "location_code": "MAIN",
                "quantity": "10",
                "unit_cost": "10",
            },
        )
        self.client.post(
            "/api/v1/inventory/journals/post",
            json={
                "posting_date": "2026-04-02",
                "entry_type": "purchase",
                "item_code": "COFFEE",
                "location_code": "MAIN",
                "quantity": "10",
                "unit_cost": "20",
            },
        )
        r_lifo_out = self.client.post(
            "/api/v1/inventory/journals/post",
            json={
                "posting_date": "2026-04-05",
                "entry_type": "sale",
                "item_code": "COFFEE",
                "location_code": "MAIN",
                "uom_code": "G",
                "quantity": "15000",
            },
        )
        self.assertEqual(r_lifo_out.status_code, 201, r_lifo_out.text)
        self.assertEqual(Decimal(r_lifo_out.json()["ledger_entries"][0]["base_quantity"]), Decimal("-15"))
        self.assertEqual(Decimal(r_lifo_out.json()["ledger_entries"][0]["cost_amount_actual"]), Decimal("-250"))

        # ------------------------------------------------------------------
        # C. Average（移动加权平均）零尾差清空
        # ------------------------------------------------------------------
        self.client.post(
            "/api/v1/inventory/items",
            json={
                "code": "RICE",
                "name": "Jasmine Rice",
                "base_uom_code": "KG",
                "costing_method": "average",
                "inv_posting_group_code": "FINISHED",
            },
        )
        self.client.post(
            "/api/v1/inventory/journals/post",
            json={
                "posting_date": "2026-04-01",
                "entry_type": "purchase",
                "item_code": "RICE",
                "location_code": "MAIN",
                "quantity": "10",
                "unit_cost": "10",
            },
        )
        self.client.post(
            "/api/v1/inventory/journals/post",
            json={
                "posting_date": "2026-04-02",
                "entry_type": "purchase",
                "item_code": "RICE",
                "location_code": "MAIN",
                "quantity": "10",
                "unit_cost": "20",
            },
        )
        # 均价 $15，出库 15 KG -> $225；再清空最后 5 KG -> $75
        r_avg1 = self.client.post(
            "/api/v1/inventory/journals/post",
            json={
                "posting_date": "2026-04-05",
                "entry_type": "sale",
                "item_code": "RICE",
                "location_code": "MAIN",
                "quantity": "15",
            },
        )
        self.assertEqual(Decimal(r_avg1.json()["ledger_entries"][0]["cost_amount_actual"]), Decimal("-225"))
        r_avg2 = self.client.post(
            "/api/v1/inventory/journals/post",
            json={
                "posting_date": "2026-04-06",
                "entry_type": "sale",
                "item_code": "RICE",
                "location_code": "MAIN",
                "quantity": "5",
            },
        )
        self.assertEqual(Decimal(r_avg2.json()["ledger_entries"][0]["cost_amount_actual"]), Decimal("-75"))

        # ------------------------------------------------------------------
        # D. Standard Cost（标准成本 + 采购价格差异 PPV）
        # ------------------------------------------------------------------
        self.client.post(
            "/api/v1/inventory/items",
            json={
                "code": "WIDGET",
                "name": "Standard Widget",
                "base_uom_code": "PCS",
                "costing_method": "standard",
                "standard_cost": "12.00",
                "inv_posting_group_code": "FINISHED",
            },
        )
        # 实际采购价 $14 * 10 = $140 -> 存货 $120，PPV 差异 $20，AP $140
        r_std = self.client.post(
            "/api/v1/inventory/journals/post",
            json={
                "posting_date": "2026-04-06",
                "entry_type": "purchase",
                "item_code": "WIDGET",
                "location_code": "MAIN",
                "quantity": "10",
                "unit_cost": "14.00",
            },
        )
        self.assertEqual(r_std.status_code, 201, r_std.text)
        self.assertEqual(Decimal(r_std.json()["ledger_entries"][0]["cost_amount_actual"]), Decimal("120"))
        self.assertEqual(len(r_std.json()["value_entries"]), 2)  # direct_cost + variance

        # ------------------------------------------------------------------
        # E. Specific + Serial Tracking（序列号个别计价 + 防重入库）
        # ------------------------------------------------------------------
        self.client.post(
            "/api/v1/inventory/items",
            json={
                "code": "LAPTOP",
                "name": "Pro Laptop",
                "base_uom_code": "PCS",
                "costing_method": "specific",
                "tracking_policy": "serial",
                "inv_posting_group_code": "FINISHED",
            },
        )
        self.client.post(
            "/api/v1/inventory/journals/post",
            json={
                "posting_date": "2026-04-06",
                "entry_type": "purchase",
                "item_code": "LAPTOP",
                "location_code": "MAIN",
                "quantity": "1",
                "unit_cost": "500",
                "serial_no": "SN-001",
            },
        )
        self.client.post(
            "/api/v1/inventory/journals/post",
            json={
                "posting_date": "2026-04-06",
                "entry_type": "purchase",
                "item_code": "LAPTOP",
                "location_code": "MAIN",
                "quantity": "1",
                "unit_cost": "600",
                "serial_no": "SN-002",
            },
        )
        # 同序列号在库防重（409）
        r_dup_sn = self.client.post(
            "/api/v1/inventory/journals/post",
            json={
                "posting_date": "2026-04-06",
                "entry_type": "purchase",
                "item_code": "LAPTOP",
                "location_code": "MAIN",
                "quantity": "1",
                "unit_cost": "550",
                "serial_no": "SN-001",
            },
        )
        self.assertEqual(r_dup_sn.status_code, 409)
        # 指定出库 SN-002 -> 精确结转 $600
        r_sn_out = self.client.post(
            "/api/v1/inventory/journals/post",
            json={
                "posting_date": "2026-04-07",
                "entry_type": "sale",
                "item_code": "LAPTOP",
                "location_code": "MAIN",
                "quantity": "1",
                "serial_no": "SN-002",
            },
        )
        self.assertEqual(r_sn_out.status_code, 201, r_sn_out.text)
        self.assertEqual(Decimal(r_sn_out.json()["ledger_entries"][0]["cost_amount_actual"]), Decimal("-600"))

        # ------------------------------------------------------------------
        # F. BC Item Charge（落地成本分摊：在库资本化 + 已售自动调 COGS）+ Revaluation 重估
        # ------------------------------------------------------------------
        self.client.post(
            "/api/v1/inventory/items",
            json={
                "code": "MACHINE",
                "name": "Imported Machine",
                "base_uom_code": "PCS",
                "costing_method": "fifo",
                "inv_posting_group_code": "FINISHED",
            },
        )
        r_m_in = self.client.post(
            "/api/v1/inventory/journals/post",
            json={
                "posting_date": "2026-04-08",
                "entry_type": "purchase",
                "document_no": "IMP-001",
                "item_code": "MACHINE",
                "location_code": "MAIN",
                "quantity": "10",
                "unit_cost": "100",
            },
        )
        m_in_no = r_m_in.json()["ledger_entries"][0]["entry_no"]
        # 先售出 4 台（COGS $400，在库剩 6 台 = $600）
        self.client.post(
            "/api/v1/inventory/journals/post",
            json={
                "posting_date": "2026-04-09",
                "entry_type": "sale",
                "document_no": "SO-M1",
                "item_code": "MACHINE",
                "location_code": "MAIN",
                "quantity": "4",
            },
        )
        # 补录 $100 进口关税 Item Charge -> 6/10 ($60) 资本化进存货，4/10 ($40) 自动调整 COGS
        r_chg = self.client.post(
            "/api/v1/inventory/item-charges/post",
            json={
                "posting_date": "2026-04-10",
                "document_no": "DUTY-001",
                "item_charge_code": "CUSTOMS_DUTY",
                "total_charge_amount": "100.00",
                "offset_gl_account_id": self.accts["1010"],
                "allocation_basis": "amount",
                "target_inbound_entry_nos": [m_in_no],
            },
        )
        self.assertEqual(r_chg.status_code, 201, r_chg.text)
        self.assertEqual(len(r_chg.json()["value_entries"]), 2)

        # Revaluation：在库 6 台当前均价 $110 ($660)，跌价重估至 $90 ($540) -> 计提跌价 -$120
        r_rev = self.client.post(
            "/api/v1/inventory/revaluations/post",
            json={
                "posting_date": "2026-04-12",
                "document_no": "REVAL-001",
                "target_inbound_entry_no": m_in_no,
                "new_unit_cost": "90.00",
            },
        )
        self.assertEqual(r_rev.status_code, 201, r_rev.text)
        self.assertEqual(Decimal(r_rev.json()["value_entries"][0]["cost_amount_actual"]), Decimal("-120"))

        # ------------------------------------------------------------------
        # G. 受控存货科目禁手工直记守卫（422）+ 全库估值报表与 GL 100% 勾稽
        # ------------------------------------------------------------------
        r_manual = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "posting_date": "2026-04-15",
                "document_no": "JV-ILLEGAL",
                "description": "Try manual post to Inventory GL",
                "lines": [
                    {"account_id": self.accts["1300"], "amount": "50"},
                    {"account_id": self.accts["1010"], "amount": "-50"},
                ],
            },
        )
        if r_manual.status_code == 201:
            vid = r_manual.json()["id"]
            r_post = self.client.post(f"/api/v1/gl/vouchers/{vid}/post")
            self.assertEqual(r_post.status_code, 422, r_post.text)
        else:
            self.assertEqual(r_manual.status_code, 422, r_manual.text)

        # 试图把受控存货科目改回允许 direct_posting 也应被守卫拦截 (422)
        r_dp = self.client.patch(
            f"/api/v1/gl/accounts/{self.accts['1300']}",
            json={"direct_posting": True},
        )
        self.assertEqual(r_dp.status_code, 409, r_dp.text)

        # 存货估值与总账 100% 勾稽检查（1300 与 1305 两个存货科目差额必须全为 0）
        r_val = self.client.get(
            "/api/v1/inventory/reports/valuation",
            params={"as_of_date": "2026-04-30"},
        )
        self.assertEqual(r_val.status_code, 200, r_val.text)
        val_body = r_val.json()
        self.assertEqual(len(val_body["gl_tie"]), 2)
        for tie in val_body["gl_tie"]:
            self.assertTrue(tie["tied"], f"Inventory GL tie failed: {tie}")
            self.assertEqual(Decimal(tie["difference_lcy"]), Decimal("0"))


    def test_expected_cost_and_adjust_cost_chain_with_gl_tie(self) -> None:
        # 1. 创建 FIFO 物料 WIDGET
        r = self.client.post(
            "/api/v1/inventory/items",
            json={
                "code": "WIDGET",
                "name": "BC Expected Cost Widget",
                "item_type": "inventory",
                "base_uom_code": "PCS",
                "costing_method": "fifo",
                "inv_posting_group_code": "FINISHED",
            },
        )
        self.assertEqual(r.status_code, 201, r.text)

        # 2. 货到票未到：暂估入库 10 件 @ $100 -> 借 1300 存货 $1000 / 贷 2090 暂估应付 $1000
        r_rec = self.client.post(
            "/api/v1/inventory/journals/post",
            json={
                "posting_date": "2026-05-01",
                "entry_type": "purchase",
                "document_no": "PR-EXP-001",
                "item_code": "WIDGET",
                "location_code": "MAIN",
                "quantity": "10",
                "unit_cost": "100.00",
                "expected_cost": True,
            },
        )
        self.assertEqual(r_rec.status_code, 201, r_rec.text)
        rec_ile = r_rec.json()["ledger_entries"][0]
        rec_no = rec_ile["entry_no"]
        self.assertFalse(rec_ile["completely_invoiced"])
        self.assertEqual(Decimal(rec_ile["cost_amount_expected"]), Decimal("1000"))
        self.assertEqual(Decimal(rec_ile["cost_amount_actual"]), Decimal("0"))

        # 3. 发票还没到就先卖掉 4 件（按暂估单价 $100 结转 COGS $400）
        r_sale1 = self.client.post(
            "/api/v1/inventory/journals/post",
            json={
                "posting_date": "2026-05-02",
                "entry_type": "sale",
                "document_no": "SO-EXP-001",
                "item_code": "WIDGET",
                "location_code": "MAIN",
                "quantity": "4",
            },
        )
        self.assertEqual(r_sale1.status_code, 201, r_sale1.text)
        self.assertEqual(Decimal(r_sale1.json()["ledger_entries"][0]["cost_amount_actual"]), Decimal("-400"))

        # 4. 发票还没到又调拨 3 件到 BRANCH（跨科目 1300 -> 1305），再从 BRANCH 卖掉 2 件
        r_trf = self.client.post(
            "/api/v1/inventory/transfers",
            json={
                "posting_date": "2026-05-03",
                "document_no": "TRF-EXP-001",
                "item_code": "WIDGET",
                "from_location_code": "MAIN",
                "to_location_code": "BONDED",
                "quantity": "3",
            },
        )
        self.assertEqual(r_trf.status_code, 201, r_trf.text)

        r_sale2 = self.client.post(
            "/api/v1/inventory/journals/post",
            json={
                "posting_date": "2026-05-04",
                "entry_type": "sale",
                "document_no": "SO-EXP-002",
                "item_code": "WIDGET",
                "location_code": "BONDED",
                "quantity": "2",
            },
        )
        self.assertEqual(r_sale2.status_code, 201, r_sale2.text)
        self.assertEqual(Decimal(r_sale2.json()["ledger_entries"][0]["cost_amount_actual"]), Decimal("-200"))

        # 5. 发票到达：实际单价 $120（比暂估贵 $20/件），转正 10 件并冲销 2090 暂估应付
        r_fin = self.client.post(
            "/api/v1/inventory/expected-cost/finalize",
            json={
                "posting_date": "2026-05-08",
                "document_no": "PI-ACT-001",
                "target_entry_no": rec_no,
                "invoiced_quantity": "10",
                "actual_unit_cost": "120.00",
                "offset_gl_account_id": self.accts["1010"],
            },
        )
        self.assertEqual(r_fin.status_code, 201, r_fin.text)
        fin_ile = r_fin.json()["ledger_entries"][0]
        self.assertTrue(fin_ile["completely_invoiced"])
        self.assertEqual(Decimal(fin_ile["cost_amount_expected"]), Decimal("0"))
        self.assertEqual(Decimal(fin_ile["cost_amount_actual"]), Decimal("1200"))

        # 6. 运行 Adjust Cost 成本调整引擎：自动沿 Purchase -> Sale(4) + Purchase -> Transfer(3) -> Sale(2) 全链补差
        r_adj = self.client.post(
            "/api/v1/inventory/adjust-cost",
            json={"posting_date": "2026-05-09", "item_code": "WIDGET"},
        )
        self.assertEqual(r_adj.status_code, 200, r_adj.text)
        adj_body = r_adj.json()
        # 4*20=80 (MAIN sale) + 3*20=60 (Transfer) + 2*20=40 (BRANCH sale) => 3 applications adjusted
        self.assertEqual(adj_body["adjusted_applications"], 3)
        self.assertEqual(Decimal(adj_body["total_cost_delta_lcy"]), Decimal("180"))

        # 7. 验证期末存货估值与总账 100% 勾稽：MAIN 剩 3 件 @ $120 = $360，BRANCH 剩 1 件 @ $120 = $120，合计 $480
        r_val = self.client.get(
            "/api/v1/inventory/reports/valuation",
            params={"as_of_date": "2026-05-31"},
        )
        self.assertEqual(r_val.status_code, 200, r_val.text)
        val_body = r_val.json()
        self.assertEqual(Decimal(val_body["total_qty"]), Decimal("4"))
        self.assertEqual(Decimal(val_body["total_value_lcy"]), Decimal("480"))
        for tie in val_body["gl_tie"]:
            self.assertTrue(tie["tied"], f"Expected/Adjust Cost GL tie failed: {tie}")
            self.assertEqual(Decimal(tie["difference_lcy"]), Decimal("0"))

if __name__ == "__main__":
    unittest.main()
