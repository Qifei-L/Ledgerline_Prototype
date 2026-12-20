from __future__ import annotations

from decimal import Decimal
import unittest

from fastapi.testclient import TestClient
from sqlalchemy import create_engine
from sqlalchemy.orm import sessionmaker
from sqlalchemy.pool import StaticPool

from app.infra.db import Base, get_db
from app.main import app


class P5ReportingCqrsPaginationTest(unittest.TestCase):
    def setUp(self) -> None:
        self.engine = create_engine(
            "sqlite://",
            connect_args={"check_same_thread": False},
            poolclass=StaticPool,
        )
        Base.metadata.create_all(self.engine)
        self.SessionLocal = sessionmaker(bind=self.engine, autoflush=False, autocommit=False)

        def override_get_db():
            db = self.SessionLocal()
            try:
                yield db
                db.commit()
            except Exception:
                db.rollback()
                raise
            finally:
                db.close()

        app.dependency_overrides[get_db] = override_get_db
        self.client = TestClient(app)

    def tearDown(self) -> None:
        app.dependency_overrides.clear()
        self.engine.dispose()

    def _must(self, resp):
        self.assertIn(resp.status_code, (200, 201), resp.text)
        return resp.json()

    def test_l5_reporting_predefined_clone_pagination_and_four_exports(self) -> None:
        # 1. 基础账套 + 科目
        self._must(self.client.put("/api/v1/company", json={"legal_name": "Ledgerline Cambodia Ltd."}))
        self._must(self.client.put("/api/v1/gl/setup", json={"lcy_code": "USD"}))

        def mk_acc(code, name, ib, cat):
            return self._must(
                self.client.post(
                    "/api/v1/gl/accounts",
                    json={"code": code, "name": name, "income_balance": ib, "account_category": cat},
                )
            )["id"]

        a_cash = mk_acc("1010", "Cash in Bank", "balance_sheet", "assets")
        a_ar = mk_acc("1120", "Accounts Receivable", "balance_sheet", "assets")
        a_fa = mk_acc("1610", "Showroom Equipment", "balance_sheet", "assets")
        a_ap = mk_acc("2110", "Accounts Payable", "balance_sheet", "liabilities")
        a_cap = mk_acc("3100", "Share Capital", "balance_sheet", "equity")
        a_rev = mk_acc("4100", "Sales Revenue", "income_statement", "income")
        a_cogs = mk_acc("5100", "Cost of Goods Sold", "income_statement", "cost_of_goods_sold")
        a_exp = mk_acc("6100", "Rent Expense", "income_statement", "expense")

        def post_v(pdate, desc, lines):
            v = self._must(
                self.client.post(
                    "/api/v1/journals/vouchers",
                    json={
                        "batch_code": "RPT",
                        "posting_date": pdate,
                        "description": desc,
                        "lines": [
                            {"account_type": "gl_account", "gl_account_id": aid, "amount": str(amt)}
                            for aid, amt in lines
                        ],
                    },
                )
            )
            self._must(self.client.post(f"/api/v1/journals/vouchers/{v['voucher_no']}/post", json={}))

        # 5 笔业务（现金科目共有 3 笔分录，用于测试滚动余额游标分页）
        post_v("2026-06-01", "Capital Injection", [(a_cash, "100000"), (a_cap, "-100000")])
        post_v("2026-06-05", "Buy Equipment", [(a_fa, "20000"), (a_cash, "-20000")])
        post_v("2026-06-10", "Vehicle Sale", [(a_ar, "50000"), (a_rev, "-50000")])
        post_v("2026-06-10", "Vehicle Cost", [(a_cogs, "30000"), (a_ap, "-30000")])
        post_v("2026-06-15", "Showroom Rent", [(a_exp, "5000"), (a_cash, "-5000")])

        # 2. 检查系统预定义 3 套核心报表自动就绪
        defs = self._must(self.client.get("/api/v1/reports/definitions"))
        self.assertEqual({d["code"] for d in defs}, {"STD-BS", "STD-IS", "STD-CF"})

        # 3. 运行 STD-IS（利润表）
        inc = self._must(
            self.client.get("/api/v1/reports/run/STD-IS?from_date=2026-06-01&to_date=2026-06-30")
        )
        self.assertEqual(Decimal(inc["summary"]["INCOME"]), Decimal("50000.00"))
        self.assertEqual(Decimal(inc["summary"]["COGS"]), Decimal("30000.00"))
        self.assertEqual(Decimal(inc["summary"]["GP"]), Decimal("20000.00"))
        self.assertEqual(Decimal(inc["summary"]["EXP"]), Decimal("5000.00"))
        self.assertEqual(Decimal(inc["summary"]["NI"]), Decimal("15000.00"))

        # 4. 运行 STD-BS（资产负债表，自动含未结转净利润 15,000）
        bs = self._must(self.client.get("/api/v1/reports/run/STD-BS?as_of_date=2026-06-30"))
        self.assertEqual(Decimal(bs["summary"]["ASSETS"]), Decimal("145000.00"))
        self.assertEqual(Decimal(bs["summary"]["LIAB"]), Decimal("30000.00"))
        self.assertEqual(Decimal(bs["summary"]["TOTAL_EQ"]), Decimal("115000.00"))
        self.assertEqual(Decimal(bs["summary"]["CURR_NI"]), Decimal("15000.00"))
        self.assertTrue(bs["summary"]["is_balanced"])
        self.assertEqual(Decimal(bs["summary"]["DIFF"]), Decimal("0.00"))

        # 5. 运行 STD-CF（现金流量表·间接法，完全由配置驱动！）
        cf = self._must(
            self.client.get("/api/v1/reports/run/STD-CF?from_date=2026-06-01&to_date=2026-06-30")
        )
        self.assertEqual(Decimal(cf["summary"]["OP_TOTAL"]), Decimal("-5000.00"))
        self.assertEqual(Decimal(cf["summary"]["INV_TOTAL"]), Decimal("-20000.00"))
        self.assertEqual(Decimal(cf["summary"]["FIN_TOTAL"]), Decimal("100000.00"))
        self.assertEqual(Decimal(cf["summary"]["NET_CASH_CHG"]), Decimal("75000.00"))
        self.assertEqual(Decimal(cf["summary"]["OPEN_CASH"]), Decimal("0.00"))
        self.assertEqual(Decimal(cf["summary"]["CLOSE_CASH"]), Decimal("75000.00"))
        self.assertTrue(cf["summary"]["is_reconciled"])

        # 6. 系统预定义不可直接修改，一键克隆 STD-IS -> CUSTOM-MARGIN-IS 并追加毛利率公式行
        r_forbid = self.client.put("/api/v1/reports/definitions/STD-IS", json={"name": "hack"})
        self.assertEqual(r_forbid.status_code, 422)

        cloned = self._must(
            self.client.post(
                "/api/v1/reports/definitions/STD-IS/clone",
                json={"new_code": "CUSTOM-MARGIN-IS", "new_name": "管理口径利润表（含毛利率）"},
            )
        )
        new_rows = cloned["rows"] + [
            {
                "row_no": "GP_PCT",
                "label": "毛利率 (%)",
                "row_type": "formula",
                "formula": "GP / INCOME * 100",
                "bold": True,
                "value_format": "percent",
            }
        ]
        self._must(
            self.client.put(
                "/api/v1/reports/definitions/CUSTOM-MARGIN-IS",
                json={"rows": new_rows},
            )
        )
        custom_res = self._must(
            self.client.get(
                "/api/v1/reports/run/CUSTOM-MARGIN-IS?from_date=2026-06-01&to_date=2026-06-30"
            )
        )
        self.assertEqual(Decimal(custom_res["summary"]["GP_PCT"]), Decimal("40.00"))

        # 7. 统一分页 + 游标深翻页 + 滚动余额校验（Cash 共 3 条分录，page_size=2 分 2 页）
        p1 = self._must(
            self.client.get(
                f"/api/v1/reports/account-ledger/{a_cash}?from_date=2026-06-01&to_date=2026-06-30&page_size=2"
            )
        )
        self.assertEqual(p1["page_info"]["total"], 3)
        self.assertTrue(p1["page_info"]["has_more"])
        self.assertIsNotNone(p1["page_info"]["next_cursor"])
        self.assertEqual(len(p1["items"]), 2)
        self.assertEqual(Decimal(p1["items"][0]["running_balance"]), Decimal("100000.00"))
        self.assertEqual(Decimal(p1["items"][1]["running_balance"]), Decimal("80000.00"))

        p2 = self._must(
            self.client.get(
                f"/api/v1/reports/account-ledger/{a_cash}?from_date=2026-06-01&to_date=2026-06-30"
                f"&page_size=2&cursor={p1['page_info']['next_cursor']}"
            )
        )
        self.assertFalse(p2["page_info"]["has_more"])
        self.assertEqual(len(p2["items"]), 1)
        # 第二页期初滚动余额应精确接上第一页末尾 80,000，扣 5,000 后得 75,000
        self.assertEqual(Decimal(p2["page_opening_balance"]), Decimal("80000.00"))
        self.assertEqual(Decimal(p2["items"][0]["running_balance"]), Decimal("75000.00"))
        # summary 永远为全量口径
        self.assertEqual(Decimal(p2["summary"]["closing_balance"]), Decimal("75000.00"))

        # 8. 试算平衡表分页（每页 3 个科目，summary 永远全量平衡）
        tb_p1 = self._must(
            self.client.get(
                "/api/v1/reports/trial-balance?from_date=2026-06-01&to_date=2026-06-30&page=1&page_size=3"
            )
        )
        self.assertEqual(len(tb_p1["items"]), 3)
        self.assertEqual(tb_p1["page_info"]["total"], 8)
        self.assertTrue(tb_p1["page_info"]["has_more"])
        self.assertTrue(tb_p1["summary"]["is_balanced"])

        # 9. PDF 行数熔断保护测试（总 3 行，设 max_pdf_rows=2 -> 返回 422）
        r_guard = self.client.get(
            f"/api/v1/reports/account-ledger/{a_cash}/export?from_date=2026-06-01&to_date=2026-06-30"
            "&format=pdf&max_pdf_rows=2"
        )
        self.assertEqual(r_guard.status_code, 422)

        # 10. 四格式导出全验证（html / pdf / xlsx / csv）覆盖自定义报表 + 试算 + 明细账
        for url in [
            "/api/v1/reports/run/STD-BS/export?as_of_date=2026-06-30",
            "/api/v1/reports/run/CUSTOM-MARGIN-IS/export?from_date=2026-06-01&to_date=2026-06-30",
            "/api/v1/reports/run/STD-CF/export?from_date=2026-06-01&to_date=2026-06-30",
            "/api/v1/reports/trial-balance/export?from_date=2026-06-01&to_date=2026-06-30",
            f"/api/v1/reports/account-ledger/{a_cash}/export?from_date=2026-06-01&to_date=2026-06-30",
        ]:
            r_html = self.client.get(f"{url}&format=html")
            self.assertEqual(r_html.status_code, 200, r_html.text)
            self.assertIn("Ledgerline Cambodia", r_html.text)

            r_pdf = self.client.get(f"{url}&format=pdf")
            self.assertEqual(r_pdf.status_code, 200, r_pdf.text)
            self.assertTrue(r_pdf.content.startswith(b"%PDF-"))

            r_xlsx = self.client.get(f"{url}&format=xlsx")
            self.assertEqual(r_xlsx.status_code, 200, r_xlsx.text)
            self.assertTrue(r_xlsx.content.startswith(b"PK"))

            r_csv = self.client.get(f"{url}&format=csv")
            self.assertEqual(r_csv.status_code, 200, r_csv.text)
            self.assertTrue(r_csv.content.startswith(b"\xef\xbb\xbf"))


    def test_universal_cross_module_dataset_base(self) -> None:
        self._must(self.client.put("/api/v1/company", json={"legal_name": "Ledgerline Cambodia Ltd."}))
        self._must(self.client.put("/api/v1/gl/setup", json={"lcy_code": "USD"}))

        a_ar = self._must(
            self.client.post(
                "/api/v1/gl/accounts",
                json={"code": "1120", "name": "Accounts Receivable", "income_balance": "balance_sheet", "account_category": "assets"},
            )
        )["id"]
        a_rev = self._must(
            self.client.post(
                "/api/v1/gl/accounts",
                json={"code": "4100", "name": "Sales Revenue", "income_balance": "income_statement", "account_category": "income"},
            )
        )["id"]

        # 建客户过账组与 2 个客户
        self._must(
            self.client.put(
                "/api/v1/receivables/posting-groups/DOM",
                json={"code": "DOM", "name": "Domestic", "receivables_account_id": a_ar, "sales_revenue_account_id": a_rev},
            )
        )
        self._must(
            self.client.post(
                "/api/v1/receivables/customers",
                json={"code": "C001", "name": "Phnom Penh Motors", "customer_posting_group_code": "DOM"},
            )
        )
        self._must(
            self.client.post(
                "/api/v1/receivables/customers",
                json={"code": "C002", "name": "Siem Reap Auto", "customer_posting_group_code": "DOM"},
            )
        )

        # 通过复合凭证过账 3 笔客户应收（C001 两笔共 3,000，C002 一笔 1,500）
        for cust, amt, pdate, desc in [
            ("C001", "1000.00", "2026-06-01", "Inv 1"),
            ("C001", "2000.00", "2026-06-05", "Inv 2"),
            ("C002", "1500.00", "2026-06-10", "Inv 3"),
        ]:
            v = self._must(
                self.client.post(
                    "/api/v1/journals/vouchers",
                    json={
                        "batch_code": "AR",
                        "posting_date": pdate,
                        "description": desc,
                        "lines": [
                            {"account_type": "customer", "subledger_code": cust, "amount": amt, "document_type": "invoice"},
                            {"account_type": "gl_account", "gl_account_id": a_rev, "amount": f"-{amt}"},
                        ],
                    },
                )
            )
            self._must(self.client.post(f"/api/v1/journals/vouchers/{v['voucher_no']}/post", json={}))

        # 1. 元数据自发现：可见 gl_entries 与 ar_ledger
        ds_list = self._must(self.client.get("/api/v1/reports/datasets"))
        self.assertTrue({"gl_entries", "ar_ledger"}.issubset({d["code"] for d in ds_list}))

        # 2. 跨模块 ar_ledger 筛选 + 分页 + 全量 summary
        ar_c1 = self._must(
            self.client.get(
                '/api/v1/reports/datasets/ar_ledger?filters={"customer_code":"C001"}&page=1&page_size=1'
            )
        )
        self.assertEqual(len(ar_c1["items"]), 1)
        self.assertEqual(ar_c1["page_info"]["total"], 2)
        self.assertTrue(ar_c1["page_info"]["has_more"])
        self.assertEqual(Decimal(ar_c1["summary"]["original_amount_lcy"]), Decimal("3000.00"))

        # 3. 动态 SQL GROUP BY 按客户汇总
        ar_grp = self._must(
            self.client.get("/api/v1/reports/datasets/ar_ledger?group_by=customer_code&sort_by=customer_code")
        )
        self.assertEqual(ar_grp["page_info"]["total"], 2)
        by_cust = {row["customer_code"]: row for row in ar_grp["items"]}
        self.assertEqual(by_cust["C001"]["row_count"], 2)
        self.assertEqual(Decimal(by_cust["C001"]["original_amount_lcy"]), Decimal("3000.00"))
        self.assertEqual(by_cust["C002"]["row_count"], 1)
        self.assertEqual(Decimal(by_cust["C002"]["original_amount_lcy"]), Decimal("1500.00"))

        # 4. 非法筛选字段防注入校验（应返回 422）
        r_bad = self.client.get('/api/v1/reports/datasets/ar_ledger?filters={"non_existent":"x"}')
        self.assertEqual(r_bad.status_code, 422)

        # 5. PDF 熔断保护 + 四格式流式导出全验证（明细与分组均支持）
        r_pdf_guard = self.client.get("/api/v1/reports/datasets/ar_ledger/export?format=pdf&max_pdf_rows=1")
        self.assertEqual(r_pdf_guard.status_code, 422)

        for fmt, magic in [("html", b"<"), ("pdf", b"%PDF-"), ("xlsx", b"PK"), ("csv", b"\xef\xbb\xbf")]:
            resp = self.client.get(f"/api/v1/reports/datasets/ar_ledger/export?group_by=customer_code&format={fmt}")
            self.assertEqual(resp.status_code, 200, resp.text)
            self.assertTrue(resp.content.startswith(magic), f"format={fmt} unexpected prefix")

    def test_all_8_datasets_and_cogs_split_reconciliation(self) -> None:
        self._must(self.client.put("/api/v1/company", json={"legal_name": "Ledgerline Cambodia Ltd."}))
        self._must(self.client.put("/api/v1/gl/setup", json={"lcy_code": "USD"}))
        self._must(self.client.post("/api/v1/uoms/seed"))
        self._must(self.client.put("/api/v1/gl/currencies", json={"code": "USD", "name": "US Dollar", "symbol": "$"}))

        # 1. 验证全部 8 个跨模块数据集均已注册且可正常查数
        ds_list = self._must(self.client.get("/api/v1/reports/datasets"))
        codes = {d["code"] for d in ds_list}
        expected = {
            "gl_entries",
            "ar_ledger",
            "ap_ledger",
            "bank_ledger",
            "item_ledger",
            "value_entries",
            "fa_ledger",
            "vat_entries",
        }
        self.assertEqual(codes, expected)
        for code in sorted(expected):
            r = self._must(self.client.get(f"/api/v1/reports/datasets/{code}?page=1&page_size=10"))
            self.assertEqual(r["dataset_code"], code)
            self.assertIn("page_info", r)

        # 2. 走一笔真实 采购入库(10台@1000=10000) + 到岸运费分摊(+2000 -> 单价1200) + 销售出库(4台 -> COGS=4800)
        def mk_acc(code, name, ib, cat):
            return self._must(
                self.client.post(
                    "/api/v1/gl/accounts",
                    json={"code": code, "name": name, "income_balance": ib, "account_category": cat},
                )
            )["id"]

        a_inv = mk_acc("1210", "Inventory", "balance_sheet", "assets")
        a_cogs = mk_acc("5100", "COGS", "income_statement", "cost_of_goods_sold")
        a_adj = mk_acc("5200", "Inv Adj", "income_statement", "cost_of_goods_sold")
        a_var = mk_acc("5300", "Inv Var", "income_statement", "cost_of_goods_sold")
        a_int = mk_acc("2190", "Inv Interim", "balance_sheet", "liabilities")

        self._must(
            self.client.put(
                "/api/v1/inventory/posting-groups/MERCH",
                json={
                    "code": "MERCH",
                    "name": "Merchandise",
                    "inventory_account_id": a_inv,
                    "cogs_account_id": a_cogs,
                    "adjustment_account_id": a_adj,
                    "variance_account_id": a_var,
                    "interim_account_id": a_int,
                },
            )
        )
        self._must(self.client.post("/api/v1/inventory/locations", json={"code": "WH1", "name": "Phnom Penh WH"}))
        self._must(
            self.client.post(
                "/api/v1/inventory/items",
                json={
                    "code": "MOTO-01",
                    "name": "Electric Scooter",
                    "base_uom_code": "PCS",
                    "costing_method": "fifo",
                    "inv_posting_group_code": "MERCH",
                },
            )
        )

        # 采购入库 10 台 @ 1,000 = 10,000
        rcpt = self._must(
            self.client.post(
                "/api/v1/inventory/journals/post",
                json={
                    "posting_date": "2026-06-01",
                    "entry_type": "purchase",
                    "document_type": "purchase_receipt",
                    "document_no": "PR-001",
                    "item_code": "MOTO-01",
                    "location_code": "WH1",
                    "quantity": "10",
                    "unit_cost": "1000.00",
                    "offset_gl_account_id": a_int,
                },
            )
        )
        # 到岸海运费分摊 +2,000（单位成本升至 1,200）
        self._must(
            self.client.post(
                "/api/v1/inventory/item-charges/post",
                json={
                    "posting_date": "2026-06-02",
                    "document_no": "LC-001",
                    "item_charge_code": "FREIGHT",
                    "total_charge_amount": "2000.00",
                    "offset_gl_account_id": a_int,
                    "allocation_basis": "quantity",
                    "target_inbound_entry_nos": [rcpt["ledger_entries"][0]["entry_no"]],
                },
            )
        )
        # 销售出库 4 台 -> COGS 应为 4 * 1,200 = 4,800
        self._must(
            self.client.post(
                "/api/v1/inventory/journals/post",
                json={
                    "posting_date": "2026-06-10",
                    "entry_type": "sale",
                    "document_type": "sales_shipment",
                    "document_no": "SH-001",
                    "item_code": "MOTO-01",
                    "location_code": "WH1",
                    "quantity": "4",
                },
            )
        )

        # 3. 查 COGS Split（按物料聚合 + 总账 COGS 科目核对）
        split_item = self._must(
            self.client.get("/api/v1/reports/cogs-split?from_date=2026-06-01&to_date=2026-06-30&group_by=item")
        )
        self.assertEqual(len(split_item["items"]), 1)
        row = split_item["items"][0]
        self.assertEqual(row["item_code"], "MOTO-01")
        self.assertEqual(Decimal(row["quantity"]), Decimal("4.00"))
        self.assertEqual(Decimal(row["unit_cost"]), Decimal("1200.00"))
        self.assertEqual(Decimal(row["total_cogs"]), Decimal("4800.00"))
        # 子账 COGS 与总账 COGS 统驭科目 100% 勾稽
        recon = split_item["gl_reconciliation"]
        self.assertEqual(Decimal(recon["gl_total_cogs"]), Decimal("4800.00"))
        self.assertEqual(Decimal(recon["subledger_posted_cogs"]), Decimal("4800.00"))
        self.assertEqual(Decimal(recon["difference"]), Decimal("0.00"))
        self.assertTrue(recon["is_reconciled"])

        # 4. 四格式导出全验证
        for fmt, magic in [("html", b"<"), ("pdf", b"%PDF-"), ("xlsx", b"PK"), ("csv", b"\xef\xbb\xbf")]:
            resp = self.client.get(
                f"/api/v1/reports/cogs-split/export?from_date=2026-06-01&to_date=2026-06-30&group_by=item&format={fmt}"
            )
            self.assertEqual(resp.status_code, 200, resp.text)
            self.assertTrue(resp.content.startswith(magic))

if __name__ == "__main__":
    unittest.main()
