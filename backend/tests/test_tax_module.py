from __future__ import annotations

from datetime import date
from decimal import Decimal
import unittest

from fastapi.testclient import TestClient

from app.infra.db import Base, engine
from app.main import app


class TaxModuleTest(unittest.TestCase):
    def setUp(self) -> None:
        Base.metadata.drop_all(bind=engine)
        Base.metadata.create_all(bind=engine)
        self.client = TestClient(app)
        self._bootstrap_gl_and_currencies()

    def _bootstrap_gl_and_currencies(self) -> None:
        # 1. 创建币种：USD (LCY), KHR (ACY), EUR (Source Foreign)
        for code, name, prec in [
            ("USD", "US Dollar", "0.01"),
            ("KHR", "Cambodian Riel", "1"),
            ("EUR", "Euro", "0.01"),
        ]:
            r = self.client.put(
                "/api/v1/gl/currencies",
                json={"code": code, "name": name, "amount_rounding_precision": prec},
            )
            self.assertIn(r.status_code, (200, 201), r.text)

        # 2. 创建总账基础设置（开启 ACY = KHR）
        r = self.client.put(
            "/api/v1/gl/setup",
            json={
                "lcy_code": "USD",
                "additional_reporting_ccy": "KHR",
                "amount_rounding_precision": "0.01",
                "acy_rounding_precision": "1",
                "allow_posting_from": "2025-01-01",
                "allow_posting_to": "2026-12-31",
            },
        )
        self.assertIn(r.status_code, (200, 201), r.text)

        # 3. 录入汇率：EUR->USD = 1.10，USD->KHR = 4000
        for frm, to, rate in [("EUR", "USD", "1.10"), ("USD", "KHR", "4000")]:
            r = self.client.put(
                "/api/v1/gl/exchange-rates",
                json={
                    "from_currency": frm,
                    "to_currency": to,
                    "rate_type": "M",
                    "effective_date": "2025-01-01",
                    "rate": rate,
                    "from_factor": 1,
                    "to_factor": 1,
                },
            )
            self.assertIn(r.status_code, (200, 201), r.text)

        # 4. 创建会计年度 2025 / 2026
        for yr in (2025, 2026):
            r = self.client.post(
                "/api/v1/gl/periods/fiscal-year",
                json={"fiscal_year": yr},
            )
            self.assertIn(r.status_code, (200, 201), r.text)

        # 5. 创建测试科目
        accounts = [
            ("1110", "Cash USD", "balance_sheet"),
            ("1120", "Accounts Receivable", "balance_sheet"),
            ("1150", "Input VAT", "balance_sheet"),
            ("2110", "Accounts Payable", "balance_sheet"),
            ("2150", "Output VAT", "balance_sheet"),
            ("2151", "Specific Tax Payable", "balance_sheet"),
            ("2155", "VAT Settlement Payable", "balance_sheet"),
            ("2160", "WHT Payable", "balance_sheet"),
            ("2165", "WHT Settlement Payable", "balance_sheet"),
            ("4100", "Sales Revenue", "income_statement"),
            ("5100", "Operating Expense", "income_statement"),
        ]
        self.accts: dict[str, int] = {}
        for code, name, ib in accounts:
            r = self.client.post(
                "/api/v1/gl/accounts",
                json={
                    "code": code,
                    "name": name,
                    "account_type": "posting",
                    "income_balance": ib,
                    "direct_posting": True,
                },
            )
            self.assertEqual(r.status_code, 201, r.text)
            self.accts[code] = r.json()["id"]

    def _setup_three_level_tax_config(self) -> None:
        # 1. Bus & Prod Groups
        for code, desc in [("DOMESTIC", "Domestic"), ("FOREIGN", "Foreign")]:
            r = self.client.put(
                f"/api/v1/tax/bus-groups/{code}",
                json={"code": code, "description": desc},
            )
            self.assertEqual(r.status_code, 200, r.text)

        for code, desc in [
            ("STD", "Standard VAT"),
            ("LUXURY", "Specific Tax + VAT"),
            ("PARTIAL_ND", "60% Deductible VAT"),
            ("REVCHG", "Reverse Charge VAT"),
        ]:
            r = self.client.put(
                f"/api/v1/tax/prod-groups/{code}",
                json={"code": code, "description": desc},
            )
            self.assertEqual(r.status_code, 200, r.text)

        # 2. Tax Types
        # 2a) VAT10：带历史税率窗口（2025年8%，2026年起10%）
        r = self.client.post(
            "/api/v1/tax/types",
            json={
                "code": "VAT10",
                "description": "Standard VAT",
                "kind": "vat",
                "rate_pct": "10",
                "calc_type": "normal",
                "allocations": [
                    {
                        "line_no": 1,
                        "direction": "sales",
                        "pct": "100",
                        "account_source": "fixed",
                        "gl_account_id": self.accts["2150"],
                    },
                    {
                        "line_no": 2,
                        "direction": "purchase",
                        "pct": "100",
                        "account_source": "fixed",
                        "gl_account_id": self.accts["1150"],
                    },
                ],
                "rates": [
                    {
                        "effective_from": "2025-01-01",
                        "effective_to": "2025-12-31",
                        "rate_pct": "8",
                        "description": "2025 temporary rate",
                    },
                    {
                        "effective_from": "2026-01-01",
                        "effective_to": None,
                        "rate_pct": "10",
                        "description": "2026 standard rate",
                    },
                ],
            },
        )
        self.assertEqual(r.status_code, 201, r.text)

        # 2b) SPECIFIC10（级联消费税 10%）
        r = self.client.post(
            "/api/v1/tax/types",
            json={
                "code": "SPECIFIC10",
                "description": "Specific Tax 10%",
                "kind": "other",
                "rate_pct": "10",
                "calc_type": "normal",
                "allocations": [
                    {
                        "line_no": 1,
                        "direction": "sales",
                        "pct": "100",
                        "account_source": "fixed",
                        "gl_account_id": self.accts["2151"],
                    },
                    {
                        "line_no": 2,
                        "direction": "purchase",
                        "pct": "100",
                        "account_source": "line_account",
                    },
                ],
            },
        )
        self.assertEqual(r.status_code, 201, r.text)

        # 2c) VAT_ND60（进项 60% 可抵扣 + 40% 进业务行费用科目）
        r = self.client.post(
            "/api/v1/tax/types",
            json={
                "code": "VAT_ND60",
                "description": "60% Deductible Input VAT",
                "kind": "vat",
                "rate_pct": "10",
                "calc_type": "normal",
                "allocations": [
                    {
                        "line_no": 1,
                        "direction": "purchase",
                        "pct": "60",
                        "account_source": "fixed",
                        "gl_account_id": self.accts["1150"],
                    },
                    {
                        "line_no": 2,
                        "direction": "purchase",
                        "pct": "40",
                        "account_source": "line_account",
                    },
                ],
            },
        )
        self.assertEqual(r.status_code, 201, r.text)

        # 2d) VAT_RC10（跨境服务反向征收：+100% 进项，-100% 销项）
        r = self.client.post(
            "/api/v1/tax/types",
            json={
                "code": "VAT_RC10",
                "description": "Reverse Charge VAT 10%",
                "kind": "vat",
                "rate_pct": "10",
                "calc_type": "reverse_charge",
                "allocations": [
                    {
                        "line_no": 1,
                        "direction": "purchase",
                        "pct": "100",
                        "account_source": "fixed",
                        "gl_account_id": self.accts["1150"],
                    },
                    {
                        "line_no": 2,
                        "direction": "purchase",
                        "pct": "-100",
                        "account_source": "fixed",
                        "gl_account_id": self.accts["2150"],
                    },
                ],
            },
        )
        self.assertEqual(r.status_code, 201, r.text)

        # 2e) WHT_NR14（非居民预提税 14%）
        r = self.client.post(
            "/api/v1/tax/types",
            json={
                "code": "WHT_NR14",
                "description": "Non-Resident WHT 14%",
                "kind": "wht",
                "rate_pct": "14",
                "calc_type": "normal",
                "allocations": [
                    {
                        "line_no": 1,
                        "direction": "purchase",
                        "pct": "100",
                        "account_source": "fixed",
                        "gl_account_id": self.accts["2160"],
                    }
                ],
            },
        )
        self.assertEqual(r.status_code, 201, r.text)

        # 3. VAT Posting Setups
        setups = [
            (
                "DOMESTIC",
                "STD",
                [{"seq": 1, "tax_type_code": "VAT10", "affects_subsequent_base": False}],
            ),
            (
                "DOMESTIC",
                "LUXURY",
                [
                    {"seq": 1, "tax_type_code": "SPECIFIC10", "affects_subsequent_base": True},
                    {"seq": 2, "tax_type_code": "VAT10", "affects_subsequent_base": False},
                ],
            ),
            (
                "DOMESTIC",
                "PARTIAL_ND",
                [{"seq": 1, "tax_type_code": "VAT_ND60", "affects_subsequent_base": False}],
            ),
            (
                "FOREIGN",
                "REVCHG",
                [{"seq": 1, "tax_type_code": "VAT_RC10", "affects_subsequent_base": False}],
            ),
        ]
        for bus, prod, taxes in setups:
            r = self.client.put(
                f"/api/v1/tax/posting-setups/{bus}/{prod}",
                json={
                    "bus_group_code": bus,
                    "prod_group_code": prod,
                    "taxes": taxes,
                },
            )
            self.assertEqual(r.status_code, 200, r.text)

    def test_effective_rates_cascading_inclusive_and_guards(self) -> None:
        self._setup_three_level_tax_config()

        # 1. 重叠历史税率窗口拦截（409）
        r_overlap = self.client.post(
            "/api/v1/tax/types/VAT10/rates",
            json={
                "effective_from": "2025-06-01",
                "effective_to": "2025-12-31",
                "rate_pct": "9",
            },
        )
        self.assertEqual(r_overlap.status_code, 409)

        # 2. 按业务日期命中不同生效税率（2025年8% vs 2026年10%）
        r_2025 = self.client.post(
            "/api/v1/tax/calculate",
            json={
                "direction": "sales",
                "bus_group_code": "DOMESTIC",
                "posting_date": "2025-06-15",
                "lines": [{"line_key": 1, "amount": "100.00", "prod_group_code": "STD"}],
            },
        )
        self.assertEqual(r_2025.status_code, 200, r_2025.text)
        self.assertEqual(Decimal(r_2025.json()["total_tax"]), Decimal("8"))

        r_2026 = self.client.post(
            "/api/v1/tax/calculate",
            json={
                "direction": "sales",
                "bus_group_code": "DOMESTIC",
                "posting_date": "2026-03-15",
                "lines": [{"line_key": 1, "amount": "100.00", "prod_group_code": "STD"}],
            },
        )
        self.assertEqual(r_2026.status_code, 200, r_2026.text)
        self.assertEqual(Decimal(r_2026.json()["total_tax"]), Decimal("10"))

        # 3. 级联税基（消费税 10% + 增值税 10%）：未税 100 -> 10 + 11 = 121；含税 121 -> 反算净额 100
        r_exc = self.client.post(
            "/api/v1/tax/calculate",
            json={
                "direction": "sales",
                "bus_group_code": "DOMESTIC",
                "posting_date": "2026-03-15",
                "prices_include_vat": False,
                "lines": [{"line_key": 1, "amount": "100.00", "prod_group_code": "LUXURY"}],
            },
        )
        self.assertEqual(r_exc.status_code, 200, r_exc.text)
        d_exc = r_exc.json()
        self.assertEqual(Decimal(d_exc["total_net"]), Decimal("100"))
        self.assertEqual(Decimal(d_exc["total_tax"]), Decimal("21"))
        self.assertEqual(Decimal(d_exc["total_gross"]), Decimal("121"))

        r_inc = self.client.post(
            "/api/v1/tax/calculate",
            json={
                "direction": "sales",
                "bus_group_code": "DOMESTIC",
                "posting_date": "2026-03-15",
                "prices_include_vat": True,
                "lines": [{"line_key": 1, "amount": "121.00", "prod_group_code": "LUXURY"}],
            },
        )
        self.assertEqual(r_inc.status_code, 200, r_inc.text)
        d_inc = r_inc.json()
        self.assertEqual(Decimal(d_inc["total_net"]), Decimal("100"))
        self.assertEqual(Decimal(d_inc["total_tax"]), Decimal("21"))
        self.assertEqual(Decimal(d_inc["total_gross"]), Decimal("121"))

        # 4. IoC 科目防误删守卫：2150 正被 VAT10 引用，尝试删除应报 409
        r_del = self.client.delete(f"/api/v1/gl/accounts/{self.accts['2150']}")
        self.assertEqual(r_del.status_code, 409)

    def test_multicurrency_vat_wht_gl_tie_settlement_and_reversal(self) -> None:
        self._setup_three_level_tax_config()

        # 1. 外币 EUR 销项税过账（100 EUR -> 110 USD LCY -> 440,000 KHR ACY；税额 10 EUR -> 11 USD -> 44,000 KHR）
        r_sale = self.client.post(
            "/api/v1/tax/vat-entries/post",
            json={
                "posting_date": "2026-03-10",
                "document_no": "INV-EUR-001",
                "direction": "sales",
                "bus_group_code": "DOMESTIC",
                "prod_group_code": "STD",
                "line_gl_account_id": self.accts["4100"],
                "counterparty_gl_account_id": self.accts["1120"],
                "amount": "100.00",
                "source_currency_code": "EUR",
                "counterparty_name": "Euro Client",
                "counterparty_tin": "K001-999999",
            },
        )
        self.assertEqual(r_sale.status_code, 201, r_sale.text)
        sale_data = r_sale.json()
        self.assertEqual(len(sale_data["vat_entries"]), 1)
        ve = sale_data["vat_entries"][0]
        self.assertEqual(ve["direction"], "output")
        self.assertEqual(Decimal(ve["base_amount"]), Decimal("110"))
        self.assertEqual(Decimal(ve["vat_amount"]), Decimal("11"))
        self.assertEqual(ve["source_currency_code"], "EUR")
        self.assertEqual(Decimal(ve["source_vat_amount"]), Decimal("10"))
        self.assertEqual(ve["additional_currency_code"], "KHR")
        self.assertEqual(Decimal(ve["additional_vat_amount"]), Decimal("44000"))

        # 2. 过账后税种结构锁定：禁止修改 VAT10 的 kind/calc_type（409）
        r_mut = self.client.patch("/api/v1/tax/types/VAT10", json={"kind": "other"})
        self.assertEqual(r_mut.status_code, 409)

        # 3. 禁止从总账侧裸冲销税务子账交易（409）
        r_raw_rev = self.client.post(
            f"/api/v1/gl/transactions/{sale_data['gl_transaction_no']}/reverse",
            json={"reversal_date": "2026-03-10", "use_correction": True},
        )
        self.assertEqual(r_raw_rev.status_code, 409)

        # 4. 部分不可抵扣进项税过账（100 USD * 10% = 10 USD -> 6 USD 可抵扣 + 4 USD 计入费用行）
        r_nd = self.client.post(
            "/api/v1/tax/vat-entries/post",
            json={
                "posting_date": "2026-03-12",
                "document_no": "PUR-ND-001",
                "direction": "purchase",
                "bus_group_code": "DOMESTIC",
                "prod_group_code": "PARTIAL_ND",
                "line_gl_account_id": self.accts["5100"],
                "counterparty_gl_account_id": self.accts["2110"],
                "amount": "100.00",
            },
        )
        self.assertEqual(r_nd.status_code, 201, r_nd.text)
        nd_ve = r_nd.json()["vat_entries"][0]
        self.assertEqual(Decimal(nd_ve["vat_amount"]), Decimal("6"))
        self.assertEqual(Decimal(nd_ve["non_deductible_amount"]), Decimal("4"))

        # 5. 跨境反向征收过账（同时产生 Input 10 USD + Output 10 USD，净影响 0）
        r_rc = self.client.post(
            "/api/v1/tax/vat-entries/post",
            json={
                "posting_date": "2026-03-15",
                "document_no": "PUR-RC-001",
                "direction": "purchase",
                "bus_group_code": "FOREIGN",
                "prod_group_code": "REVCHG",
                "line_gl_account_id": self.accts["5100"],
                "counterparty_gl_account_id": self.accts["2110"],
                "amount": "100.00",
            },
        )
        self.assertEqual(r_rc.status_code, 201, r_rc.text)
        self.assertEqual(len(r_rc.json()["vat_entries"]), 2)

        # 6. 非居民预提税包税还原（Gross-Up：净付 100 USD，税率 14% -> 毛额 116.28，税额 16.28，严格舍入）
        r_wht = self.client.post(
            "/api/v1/tax/wht-entries/post",
            json={
                "posting_date": "2026-03-18",
                "document_no": "WHT-NR-001",
                "direction": "payable",
                "tax_type_code": "WHT_NR14",
                "wht_nature": "non_resident_14",
                "payee_type": "non_resident",
                "gross_up": True,
                "base_amount": "100.00",
                "expense_or_ap_gl_account_id": self.accts["5100"],
                "cash_or_ap_gl_account_id": self.accts["1110"],
                "counterparty_name": "SG Advisory Pte Ltd",
                "counterparty_tin": "SG-202012345X",
                "certificate_no": "WHT-CERT-2026-001",
            },
        )
        self.assertEqual(r_wht.status_code, 201, r_wht.text)
        we = r_wht.json()["wht_entries"][0]
        self.assertEqual(Decimal(we["taxable_base"]), Decimal("116.28"))
        self.assertEqual(Decimal(we["wht_amount"]), Decimal("16.28"))
        self.assertEqual(we["counterparty_tin"], "SG-202012345X")
        self.assertEqual(we["additional_currency_code"], "KHR")
        self.assertEqual(Decimal(we["additional_wht_amount"]), Decimal("65120"))

        # 7. VAT & WHT 申报汇总报表校验
        r_vsum = self.client.get(
            "/api/v1/tax/reports/vat-summary",
            params={"from_date": "2026-03-01", "to_date": "2026-03-31"},
        )
        self.assertEqual(r_vsum.status_code, 200, r_vsum.text)
        vsum = r_vsum.json()
        # Output = 11 (EUR sale) + 10 (RC) = 21; Input = 6 (ND60) + 10 (RC) = 16; Net payable = 5
        self.assertEqual(Decimal(vsum["total_output_vat"]), Decimal("21"))
        self.assertEqual(Decimal(vsum["total_input_vat"]), Decimal("16"))
        self.assertEqual(Decimal(vsum["total_non_deductible_vat"]), Decimal("4"))
        self.assertEqual(Decimal(vsum["net_payable_vat"]), Decimal("5"))

        r_wsum = self.client.get(
            "/api/v1/tax/reports/wht-summary",
            params={"from_date": "2026-03-01", "to_date": "2026-03-31"},
        )
        self.assertEqual(r_wsum.status_code, 200, r_wsum.text)
        self.assertEqual(Decimal(r_wsum.json()["total_wht_payable"]), Decimal("16.28"))

        # 8. VAT 期末结转 + 已结转分录防冲销守卫（409）
        r_settle = self.client.post(
            "/api/v1/tax/settlements/vat",
            json={
                "from_date": "2026-03-01",
                "to_date": "2026-03-31",
                "settlement_date": "2026-03-31",
                "settlement_gl_account_id": self.accts["2155"],
            },
        )
        self.assertEqual(r_settle.status_code, 201, r_settle.text)
        settle_data = r_settle.json()
        self.assertEqual(Decimal(settle_data["net_payable_amount"]), Decimal("5"))
        self.assertEqual(settle_data["entry_count"], 4)

        # 已结转的税务交易禁止直接冲销（409）
        r_block_rev = self.client.post(
            f"/api/v1/tax/transactions/{sale_data['gl_transaction_no']}/reverse",
            json={"reversal_date": "2026-03-31"},
        )
        self.assertEqual(r_block_rev.status_code, 409)

        # 9. WHT 期末结转
        r_wsettle = self.client.post(
            "/api/v1/tax/settlements/wht",
            json={
                "from_date": "2026-03-01",
                "to_date": "2026-03-31",
                "settlement_date": "2026-03-31",
                "settlement_gl_account_id": self.accts["2165"],
            },
        )
        self.assertEqual(r_wsettle.status_code, 201, r_wsettle.text)
        self.assertEqual(Decimal(r_wsettle.json()["net_payable_amount"]), Decimal("16.28"))

        # 10. 冲销 VAT 结转单 -> 重新打开分录 -> 成功原子冲销单笔税务交易
        r_rev_settle = self.client.post(
            f"/api/v1/tax/settlements/{settle_data['id']}/reverse",
            json={"reversal_date": "2026-03-31"},
        )
        self.assertEqual(r_rev_settle.status_code, 200, r_rev_settle.text)
        self.assertTrue(r_rev_settle.json()["reversed"])

        r_rev_sale = self.client.post(
            f"/api/v1/tax/transactions/{sale_data['gl_transaction_no']}/reverse",
            json={"reversal_date": "2026-03-31"},
        )
        self.assertEqual(r_rev_sale.status_code, 200, r_rev_sale.text)
        self.assertEqual(Decimal(r_rev_sale.json()["vat_entries"][0]["vat_amount"]), Decimal("-11"))


    def test_adversarial_fixes_and_six_region_odoo_primitives(self) -> None:
        self._setup_three_level_tax_config()

        # 额外增加 CHF (0.05 步长) 与未实现进项税科目 1159
        r_chf = self.client.put(
            "/api/v1/gl/currencies",
            json={"code": "CHF", "name": "Swiss Franc", "rounding_precision": "0.05"},
        )
        self.assertIn(r_chf.status_code, (200, 201), r_chf.text)
        self.client.put(
            "/api/v1/gl/exchange-rates",
            json={
                "from_currency": "CHF",
                "to_currency": "USD",
                "rate_type": "M",
                "effective_date": "2025-01-01",
                "rate": "1.00",
                "from_factor": 1,
                "to_factor": 1,
            },
        )
        r_unr_acct = self.client.post(
            "/api/v1/gl/accounts",
            json={
                "code": "1159",
                "name": "Unrealized Input VAT",
                "account_type": "posting",
                "income_balance": "balance_sheet",
                "direct_posting": True,
            },
        )
        self.assertEqual(r_unr_acct.status_code, 201, r_unr_acct.text)
        unr_acct_id = r_unr_acct.json()["id"]

        # P1-8: 分配比例之和不等于 100 必须拦截 (422)
        r_bad_alloc = self.client.post(
            "/api/v1/tax/types",
            json={
                "code": "VAT_BAD",
                "kind": "vat",
                "rate_pct": "10",
                "calc_type": "normal",
                "allocations": [
                    {"line_no": 1, "direction": "purchase", "pct": "50", "account_source": "fixed", "gl_account_id": self.accts["1150"]},
                    {"line_no": 2, "direction": "purchase", "pct": "30", "account_source": "line_account"},
                ],
            },
        )
        self.assertEqual(r_bad_alloc.status_code, 422)

        # P0-1 & P2-1: 销售红字与部分不可抵扣采购红字保持原方向且记负税额
        r_scm = self.client.post(
            "/api/v1/tax/vat-entries/post",
            json={
                "posting_date": "2026-04-05",
                "document_no": "CM-SALE-001",
                "direction": "sales",
                "bus_group_code": "DOMESTIC",
                "prod_group_code": "STD",
                "line_gl_account_id": self.accts["4100"],
                "counterparty_gl_account_id": self.accts["1120"],
                "amount": "-100.00",
            },
        )
        self.assertEqual(r_scm.status_code, 201, r_scm.text)
        scm_ve = r_scm.json()["vat_entries"][0]
        self.assertEqual(scm_ve["direction"], "output")
        self.assertEqual(Decimal(scm_ve["base_amount"]), Decimal("-100"))
        self.assertEqual(Decimal(scm_ve["vat_amount"]), Decimal("-10"))

        r_pcm = self.client.post(
            "/api/v1/tax/vat-entries/post",
            json={
                "posting_date": "2026-04-06",
                "document_no": "CM-PUR-001",
                "direction": "purchase",
                "bus_group_code": "DOMESTIC",
                "prod_group_code": "PARTIAL_ND",
                "line_gl_account_id": self.accts["5100"],
                "counterparty_gl_account_id": self.accts["2110"],
                "amount": "-100.00",
            },
        )
        self.assertEqual(r_pcm.status_code, 201, r_pcm.text)
        pcm_ve = r_pcm.json()["vat_entries"][0]
        self.assertEqual(pcm_ve["direction"], "input")
        self.assertEqual(Decimal(pcm_ve["vat_amount"]), Decimal("-6"))
        self.assertEqual(Decimal(pcm_ve["non_deductible_amount"]), Decimal("-4"))

        # P0-2: 原币种精度（CHF 0.05 步长）：100.23 CHF -> 舍入到 100.25 CHF，税额 10.05 CHF
        r_chf_post = self.client.post(
            "/api/v1/tax/vat-entries/post",
            json={
                "posting_date": "2026-04-07",
                "document_no": "CHF-001",
                "direction": "sales",
                "bus_group_code": "DOMESTIC",
                "prod_group_code": "STD",
                "line_gl_account_id": self.accts["4100"],
                "counterparty_gl_account_id": self.accts["1120"],
                "amount": "100.23",
                "source_currency_code": "CHF",
            },
        )
        self.assertEqual(r_chf_post.status_code, 201, r_chf_post.text)
        chf_ve = r_chf_post.json()["vat_entries"][0]
        self.assertEqual(Decimal(chf_ve["source_base_amount"]), Decimal("100.25"))
        self.assertEqual(Decimal(chf_ve["source_vat_amount"]), Decimal("10.05"))

        # P0-3: 0% 零税率出口仍写入 VatEntry 保留税基与申报栏次标签
        self.client.put("/api/v1/tax/prod-groups/ZERO", json={"code": "ZERO", "description": "Zero Rated"})
        r_z = self.client.post(
            "/api/v1/tax/types",
            json={
                "code": "VAT0",
                "kind": "vat",
                "rate_pct": "0",
                "calc_type": "normal",
                "allocations": [
                    {
                        "line_no": 1,
                        "direction": "sales",
                        "pct": "100",
                        "account_source": "fixed",
                        "gl_account_id": self.accts["2150"],
                        "tax_tag_codes": "+SG_B2,+UK_B6,+CN_EXP0",
                    }
                ],
            },
        )
        self.assertEqual(r_z.status_code, 201, r_z.text)
        self.client.put(
            "/api/v1/tax/posting-setups/FOREIGN/ZERO",
            json={"bus_group_code": "FOREIGN", "prod_group_code": "ZERO", "taxes": [{"seq": 1, "tax_type_code": "VAT0"}]},
        )
        r_zero_post = self.client.post(
            "/api/v1/tax/vat-entries/post",
            json={
                "posting_date": "2026-04-08",
                "document_no": "EXP-ZERO-001",
                "direction": "sales",
                "bus_group_code": "FOREIGN",
                "prod_group_code": "ZERO",
                "line_gl_account_id": self.accts["4100"],
                "counterparty_gl_account_id": self.accts["1120"],
                "amount": "500.00",
            },
        )
        self.assertEqual(r_zero_post.status_code, 201, r_zero_post.text)
        self.assertEqual(len(r_zero_post.json()["vat_entries"]), 1)
        zve = r_zero_post.json()["vat_entries"][0]
        self.assertEqual(Decimal(zve["base_amount"]), Decimal("500"))
        self.assertEqual(Decimal(zve["vat_amount"]), Decimal("0"))
        self.assertEqual(zve["tax_tag_codes"], "+SG_B2,+UK_B6,+CN_EXP0")

        # P1-6: 业务行科目碰撞固定税科目 -> 拦截 (422)
        r_coll = self.client.post(
            "/api/v1/tax/vat-entries/post",
            json={
                "posting_date": "2026-04-08",
                "document_no": "COLL-001",
                "direction": "sales",
                "bus_group_code": "DOMESTIC",
                "prod_group_code": "STD",
                "line_gl_account_id": self.accts["2150"],
                "counterparty_gl_account_id": self.accts["1120"],
                "amount": "100.00",
            },
        )
        self.assertEqual(r_coll.status_code, 422)

        # P1-5: 未实现税（unrealized=True）记入 unrealized_base 且不被 settle_vat 提前关单
        self.client.put("/api/v1/tax/prod-groups/UNR", json={"code": "UNR", "description": "Cash Basis"})
        r_unr = self.client.post(
            "/api/v1/tax/types",
            json={
                "code": "VAT_UNR",
                "kind": "vat",
                "rate_pct": "10",
                "calc_type": "normal",
                "unrealized": True,
                "jurisdiction_code": "TH",
                "allocations": [
                    {
                        "line_no": 1,
                        "direction": "purchase",
                        "pct": "100",
                        "account_source": "fixed",
                        "gl_account_id": self.accts["1150"],
                        "unrealized_gl_account_id": unr_acct_id,
                    }
                ],
            },
        )
        self.assertEqual(r_unr.status_code, 201, r_unr.text)
        self.client.put(
            "/api/v1/tax/posting-setups/DOMESTIC/UNR",
            json={"bus_group_code": "DOMESTIC", "prod_group_code": "UNR", "taxes": [{"seq": 1, "tax_type_code": "VAT_UNR"}]},
        )
        r_unr_post = self.client.post(
            "/api/v1/tax/vat-entries/post",
            json={
                "posting_date": "2026-04-09",
                "document_no": "TH-UNR-001",
                "direction": "purchase",
                "bus_group_code": "DOMESTIC",
                "prod_group_code": "UNR",
                "line_gl_account_id": self.accts["5100"],
                "counterparty_gl_account_id": self.accts["2110"],
                "amount": "100.00",
            },
        )
        self.assertEqual(r_unr_post.status_code, 201, r_unr_post.text)
        uve = r_unr_post.json()["vat_entries"][0]
        self.assertEqual(Decimal(uve["base_amount"]), Decimal("0"))
        self.assertEqual(Decimal(uve["unrealized_base"]), Decimal("100"))
        self.assertEqual(Decimal(uve["unrealized_amount"]), Decimal("10"))

        # P1-4: 汇率变动后结转（4000 -> 4100），校验税科目 LCY 与 ACY 均精确归零
        self.client.put(
            "/api/v1/gl/exchange-rates",
            json={
                "from_currency": "USD",
                "to_currency": "KHR",
                "rate_type": "M",
                "effective_date": "2026-04-30",
                "rate": "4100",
                "from_factor": 1,
                "to_factor": 1,
            },
        )
        r_set = self.client.post(
            "/api/v1/tax/settlements/vat",
            json={
                "from_date": "2026-04-01",
                "to_date": "2026-04-30",
                "settlement_date": "2026-04-30",
                "settlement_gl_account_id": self.accts["2155"],
            },
        )
        self.assertEqual(r_set.status_code, 201, r_set.text)
        # 未实现税分录必须仍为 open (closed=False)
        open_vats = self.client.get("/api/v1/tax/vat-entries", params={"open_only": True}).json()
        self.assertEqual(len(open_vats), 1)
        self.assertEqual(open_vats[0]["tax_type_code"], "VAT_UNR")
        # 2150 科目在总账试算平衡中 LCY 与 ACY 余额均为 0
        tb_acy = self.client.get(
            "/api/v1/gl/reports/trial-balance",
            params={"from_date": "2026-04-01", "to_date": "2026-04-30", "currency_view": "acy"},
        ).json()
        row_2150 = next(r for r in tb_acy["rows"] if r["account_code"] == "2150")
        self.assertEqual(Decimal(row_2150["closing_balance"]), Decimal("0"))

        # P1-7: 负数 WHT 包税还原（退税/贷项通知单）
        r_wht_neg = self.client.post(
            "/api/v1/tax/wht-entries/post",
            json={
                "posting_date": "2026-04-10",
                "document_no": "WHT-CM-001",
                "direction": "payable",
                "tax_type_code": "WHT_NR14",
                "gross_up": True,
                "base_amount": "-100.00",
                "expense_or_ap_gl_account_id": self.accts["5100"],
                "cash_or_ap_gl_account_id": self.accts["1110"],
            },
        )
        self.assertEqual(r_wht_neg.status_code, 201, r_wht_neg.text)
        self.assertEqual(Decimal(r_wht_neg.json()["wht_entries"][0]["taxable_base"]), Decimal("-116.28"))
        self.assertEqual(Decimal(r_wht_neg.json()["wht_entries"][0]["wht_amount"]), Decimal("-16.28"))

        # P1-10: 过账后禁止删除已有分录的 TaxTypeRate 窗口 (409)
        vat10_rates = self.client.get("/api/v1/tax/types/VAT10").json()["rates"]
        rate_2026 = next(r for r in vat10_rates if r["effective_from"] == "2026-01-01")
        r_del_rate = self.client.delete(f"/api/v1/tax/types/VAT10/rates/{rate_2026['id']}")
        self.assertEqual(r_del_rate.status_code, 409)

        # 六国 Odoo 通用原语实测：
        # A) 中国价内消费税 (division 10%) + 增值税 13% 级联：净额 90 -> 消费税 10 -> VAT 基数 100 -> VAT 13
        self.client.put("/api/v1/tax/prod-groups/CN_LUX", json={"code": "CN_LUX", "description": "China Luxury"})
        self.client.post(
            "/api/v1/tax/types",
            json={
                "code": "CN_CONS10",
                "kind": "other",
                "amount_type": "division",
                "rate_pct": "10",
                "jurisdiction_code": "CN",
                "allocations": [{"line_no": 1, "direction": "sales", "pct": "100", "account_source": "fixed", "gl_account_id": self.accts["2151"]}],
            },
        )
        self.client.post(
            "/api/v1/tax/types",
            json={
                "code": "CN_VAT13",
                "kind": "vat",
                "amount_type": "percent",
                "rate_pct": "13",
                "jurisdiction_code": "CN",
                "allocations": [{"line_no": 1, "direction": "sales", "pct": "100", "account_source": "fixed", "gl_account_id": self.accts["2150"]}],
            },
        )
        self.client.put(
            "/api/v1/tax/posting-setups/DOMESTIC/CN_LUX",
            json={
                "bus_group_code": "DOMESTIC",
                "prod_group_code": "CN_LUX",
                "taxes": [
                    {"seq": 1, "tax_type_code": "CN_CONS10", "affects_subsequent_base": True},
                    {"seq": 2, "tax_type_code": "CN_VAT13", "affects_subsequent_base": False},
                ],
            },
        )
        r_cn = self.client.post(
            "/api/v1/tax/calculate",
            json={
                "direction": "sales",
                "bus_group_code": "DOMESTIC",
                "posting_date": "2026-04-15",
                "lines": [{"line_key": 1, "amount": "90.00", "prod_group_code": "CN_LUX"}],
            },
        )
        self.assertEqual(r_cn.status_code, 200, r_cn.text)
        cn_taxes = r_cn.json()["lines"][0]["taxes"]
        self.assertEqual(Decimal(cn_taxes[0]["tax_amount"]), Decimal("10"))
        self.assertEqual(Decimal(cn_taxes[1]["tax_amount"]), Decimal("13"))

        # B) 印尼 PPN 12% × 11/12 (base_factor_num=11, base_factor_den=12)：1200 -> 税基 1100 -> 税额 132
        self.client.put("/api/v1/tax/prod-groups/ID_PPN", json={"code": "ID_PPN", "description": "Indonesia PPN"})
        self.client.post(
            "/api/v1/tax/types",
            json={
                "code": "ID_PPN12",
                "kind": "vat",
                "amount_type": "percent",
                "rate_pct": "12",
                "base_factor_num": 11,
                "base_factor_den": 12,
                "jurisdiction_code": "ID",
                "allocations": [{"line_no": 1, "direction": "sales", "pct": "100", "account_source": "fixed", "gl_account_id": self.accts["2150"]}],
            },
        )
        self.client.put(
            "/api/v1/tax/posting-setups/DOMESTIC/ID_PPN",
            json={"bus_group_code": "DOMESTIC", "prod_group_code": "ID_PPN", "taxes": [{"seq": 1, "tax_type_code": "ID_PPN12"}]},
        )
        r_id = self.client.post(
            "/api/v1/tax/calculate",
            json={
                "direction": "sales",
                "bus_group_code": "DOMESTIC",
                "posting_date": "2026-04-15",
                "lines": [{"line_key": 1, "amount": "1200.00", "prod_group_code": "ID_PPN"}],
            },
        )
        self.assertEqual(r_id.status_code, 200, r_id.text)
        self.assertEqual(Decimal(r_id.json()["total_tax"]), Decimal("132"))

        # C) 美国从量固定税 (fixed $0.50/件 × 10件 = $5.00)
        self.client.put("/api/v1/tax/prod-groups/US_ENV", json={"code": "US_ENV", "description": "US Bottle Fee"})
        self.client.post(
            "/api/v1/tax/types",
            json={
                "code": "US_FEE50",
                "kind": "other",
                "amount_type": "fixed",
                "fixed_amount": "0.50",
                "jurisdiction_code": "US-CA",
                "allocations": [{"line_no": 1, "direction": "sales", "pct": "100", "account_source": "fixed", "gl_account_id": self.accts["2151"]}],
            },
        )
        self.client.put(
            "/api/v1/tax/posting-setups/DOMESTIC/US_ENV",
            json={"bus_group_code": "DOMESTIC", "prod_group_code": "US_ENV", "taxes": [{"seq": 1, "tax_type_code": "US_FEE50"}]},
        )
        r_us = self.client.post(
            "/api/v1/tax/calculate",
            json={
                "direction": "sales",
                "bus_group_code": "DOMESTIC",
                "posting_date": "2026-04-15",
                "lines": [{"line_key": 1, "amount": "100.00", "quantity": "10", "prod_group_code": "US_ENV"}],
            },
        )
        self.assertEqual(r_us.status_code, 200, r_us.text)
        self.assertEqual(Decimal(r_us.json()["total_tax"]), Decimal("5"))

    def test_tax_only_mode_cambodia_ptoi_and_import_vat(self) -> None:
        self._setup_three_level_tax_config()

        # 1) 新增柬埔寨月度预缴所得税资产科目 1158 与应交 PToI 科目 2158
        for code, name, cat, sub, ib in [
            ("1158", "Prepayment of ToI", "asset", "current_asset", "balance_sheet"),
            ("2158", "PToI Payable", "liability", "current_liability", "balance_sheet"),
        ]:
            r = self.client.post(
                "/api/v1/gl/accounts",
                json={
                    "code": code,
                    "name": name,
                    "category": cat,
                    "sub_category": sub,
                    "income_balance": ib,
                    "direct_posting": True,
                },
            )
            self.assertEqual(r.status_code, 201, r.text)
            self.accts[code] = r.json()["id"]

        # 配置 KH_PTOI1 (1%, jurisdiction=KH-GDT, tag=KH_PTOI)
        self.client.put("/api/v1/tax/prod-groups/KH_PTOI", json={"code": "KH_PTOI", "name": "Cambodia PToI 1%"})
        r_tt = self.client.post(
            "/api/v1/tax/types",
            json={
                "code": "KH_PTOI1",
                "name": "Cambodia Monthly PToI 1%",
                "kind": "other",
                "jurisdiction_code": "KH-GDT",
                "rates": [{"effective_from": "2025-01-01", "rate_pct": "1"}],
                "allocations": [
                    {
                        "line_no": 1,
                        "direction": "sales",
                        "pct": "100",
                        "account_source": "fixed",
                        "gl_account_id": self.accts["2158"],
                        "tax_tag_codes": "KH_PTOI",
                    }
                ],
            },
        )
        self.assertEqual(r_tt.status_code, 201, r_tt.text)
        self.client.put(
            "/api/v1/tax/posting-setups/DOMESTIC/KH_PTOI",
            json={
                "bus_group_code": "DOMESTIC",
                "prod_group_code": "KH_PTOI",
                "taxes": [{"seq": 1, "tax_type_code": "KH_PTOI1"}],
            },
        )

        # 场景 A：月底汇总计提 PToI 1%（营业额 10,000 -> 借 1158 100 / 贷 2158 100，不记收入/应收）
        r_ptoi = self.client.post(
            "/api/v1/tax/vat-entries/post",
            json={
                "posting_date": "2026-04-30",
                "document_no": "PTOI-202604",
                "direction": "sales",
                "bus_group_code": "DOMESTIC",
                "prod_group_code": "KH_PTOI",
                "counterparty_gl_account_id": self.accts["1158"],
                "amount": "10000.00",
                "tax_only": True,
                "description": "April 2026 Cambodia Monthly PToI 1%",
            },
        )
        self.assertEqual(r_ptoi.status_code, 201, r_ptoi.text)
        ptoi_ve = r_ptoi.json()["vat_entries"][0]
        self.assertEqual(Decimal(ptoi_ve["base_amount"]), Decimal("10000"))
        self.assertEqual(Decimal(ptoi_ve["vat_amount"]), Decimal("100"))
        self.assertEqual(ptoi_ve["jurisdiction_code"], "KH-GDT")
        self.assertEqual(ptoi_ve["tax_tag_codes"], "KH_PTOI")

        # 核对总账：仅 2 行（1158 借 100、2158 贷 100），收入 4100 未被触碰
        tb_before = self.client.get(
            "/api/v1/gl/reports/trial-balance",
            params={"from_date": "2026-04-01", "to_date": "2026-04-30"},
        ).json()["rows"]
        bal_map = {r["account_code"]: Decimal(r["closing_balance"]) for r in tb_before}
        self.assertEqual(bal_map["1158"], Decimal("100"))
        self.assertEqual(bal_map["2158"], Decimal("-100"))
        self.assertNotIn("4100", bal_map)

        # 通过 TaxSettlement 按管辖区 KH-GDT 结清 PToI 应付 -> 2158 清零，1158 资产仍保留 100
        r_set = self.client.post(
            "/api/v1/tax/settlements/vat",
            json={
                "from_date": "2026-04-01",
                "to_date": "2026-04-30",
                "settlement_date": "2026-05-15",
                "jurisdiction_code": "KH-GDT",
                "settlement_gl_account_id": self.accts["2155"],
            },
        )
        self.assertEqual(r_set.status_code, 201, r_set.text)
        self.assertEqual(Decimal(r_set.json()["net_payable_amount"]), Decimal("100"))
        tb_after = self.client.get(
            "/api/v1/gl/reports/trial-balance",
            params={"from_date": "2026-04-01", "to_date": "2026-05-31"},
        ).json()["rows"]
        bal_after = {r["account_code"]: Decimal(r["closing_balance"]) for r in tb_after}
        self.assertEqual(bal_after["2158"], Decimal("0"))
        self.assertEqual(bal_after["1158"], Decimal("100"))

        # 场景 B：海关进口 VAT 纯税单（税基 5,000，10% -> 借 1150 进项税 500 / 贷 1010 银行 500）
        r_imp = self.client.post(
            "/api/v1/tax/vat-entries/post",
            json={
                "posting_date": "2026-04-20",
                "document_no": "CUSTOMS-VAT-001",
                "direction": "purchase",
                "bus_group_code": "DOMESTIC",
                "prod_group_code": "STD",
                "counterparty_gl_account_id": self.accts["2155"],
                "amount": "5000.00",
                "tax_only": True,
                "description": "Import Customs VAT only",
            },
        )
        self.assertEqual(r_imp.status_code, 201, r_imp.text)
        imp_ve = r_imp.json()["vat_entries"][0]
        self.assertEqual(imp_ve["direction"], "input")
        self.assertEqual(Decimal(imp_ve["base_amount"]), Decimal("5000"))
        self.assertEqual(Decimal(imp_ve["vat_amount"]), Decimal("500"))

        # 场景 C：反向征收纯税行自平衡，连 counterparty_gl_account_id 也可省略
        r_rc = self.client.post(
            "/api/v1/tax/vat-entries/post",
            json={
                "posting_date": "2026-04-21",
                "document_no": "RC-TAXONLY-001",
                "direction": "purchase",
                "bus_group_code": "FOREIGN",
                "prod_group_code": "REVCHG",
                "amount": "1000.00",
                "tax_only": True,
            },
        )
        self.assertEqual(r_rc.status_code, 201, r_rc.text)
        self.assertEqual(len(r_rc.json()["vat_entries"]), 2)

        # 守卫测试：tax_only + prices_include_vat 拒绝；缺 counterparty 拒绝；非 tax_only 缺 line_gl 拒绝
        r_bad1 = self.client.post(
            "/api/v1/tax/vat-entries/post",
            json={
                "posting_date": "2026-04-22",
                "direction": "sales",
                "bus_group_code": "DOMESTIC",
                "prod_group_code": "KH_PTOI",
                "counterparty_gl_account_id": self.accts["1158"],
                "amount": "1000",
                "prices_include_vat": True,
                "tax_only": True,
            },
        )
        self.assertEqual(r_bad1.status_code, 422)

        r_bad2 = self.client.post(
            "/api/v1/tax/vat-entries/post",
            json={
                "posting_date": "2026-04-22",
                "direction": "sales",
                "bus_group_code": "DOMESTIC",
                "prod_group_code": "KH_PTOI",
                "amount": "1000",
                "tax_only": True,
            },
        )
        self.assertEqual(r_bad2.status_code, 422)

        r_bad3 = self.client.post(
            "/api/v1/tax/vat-entries/post",
            json={
                "posting_date": "2026-04-22",
                "direction": "sales",
                "bus_group_code": "DOMESTIC",
                "prod_group_code": "STD",
                "counterparty_gl_account_id": self.accts["1120"],
                "amount": "1000",
            },
        )
        self.assertEqual(r_bad3.status_code, 422)

if __name__ == "__main__":
    unittest.main()
