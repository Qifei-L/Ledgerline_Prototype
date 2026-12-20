from __future__ import annotations

from decimal import Decimal
import io
import os
from pathlib import Path
import unittest

from fastapi.testclient import TestClient
from pypdf import PdfReader
from sqlalchemy import create_engine
from sqlalchemy.orm import sessionmaker
from sqlalchemy.pool import StaticPool

from app.infra.db import Base, get_db
from app.main import app


def _extract_pdf_text(pdf_bytes: bytes) -> str:
    reader = PdfReader(io.BytesIO(pdf_bytes))
    return "\n".join(page.extract_text() or "" for page in reader.pages)


class E2EMultiCurrencyFullCycleTest(unittest.TestCase):
    """
    综合端到端多币种全周期测试（柬埔寨/跨境真实场景）：
    - 本位币 LCY = USD，平行报告币 ACY = KHR，同时存在 KHR 与 EUR 外币业务及月中/月末汇率波动；
    - 串联 Company + No. Series + Audit Codes + GL + Multi-Currency + Bank（过账组/划拨/对账）
      + Notes/Comments + FX Revaluation + AI/MCP Gateway + PDF 报表导出。
    """

    def setUp(self) -> None:
        self.engine = create_engine(
            "sqlite:///:memory:",
            connect_args={"check_same_thread": False},
            poolclass=StaticPool,
        )
        Base.metadata.create_all(bind=self.engine)
        self.SessionLocal = sessionmaker(bind=self.engine, autoflush=False, autocommit=False)

        def _override_db():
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
        self._orig_mode = os.environ.get("LEDGERLINE_AUTH_MODE")
        os.environ["LEDGERLINE_AUTH_MODE"] = "solo"

    def tearDown(self) -> None:
        if self._orig_mode is None:
            os.environ.pop("LEDGERLINE_AUTH_MODE", None)
        else:
            os.environ["LEDGERLINE_AUTH_MODE"] = self._orig_mode
        app.dependency_overrides.clear()
        Base.metadata.drop_all(bind=self.engine)
        self.engine.dispose()

    def _create_account(
        self,
        code: str,
        name: str,
        *,
        income_balance: str,
        category: str,
        direct_posting: bool = True,
        source_currency_code: str | None = None,
        source_currency_revaluation: bool = False,
    ) -> int:
        payload = {
            "code": code,
            "name": name,
            "account_type": "posting",
            "income_balance": income_balance,
            "account_category": category,
            "direct_posting": direct_posting,
            "source_currency_code": source_currency_code,
            "source_currency_revaluation": source_currency_revaluation,
        }
        r = self.client.post("/api/v1/gl/accounts", json=payload)
        self.assertEqual(r.status_code, 201, r.text)
        return r.json()["id"]

    def test_full_multicurrency_cycle_and_pdf_exports(self) -> None:
        # 1. 公司信息 + 默认打印模板 + 编号序列
        r_co = self.client.put(
            "/api/v1/company",
            json={
                "name": "Ledgerline Cambodia Co., Ltd.",
                "display_name": "Ledgerline Cambodia Co., Ltd.",
                "tax_registration_no": "K009-902600123",
                "country_region": "KH",
                "city": "Phnom Penh",
                "address": "St. 271, Sangkat Tuek Thla, Phnom Penh",
            },
        )
        self.assertEqual(r_co.status_code, 200, r_co.text)
        self.assertEqual(self.client.post("/api/v1/templates/seed-defaults").status_code, 200)
        self.assertEqual(
            self.client.post(
                "/api/v1/no-series",
                json={
                    "code": "JV-2026",
                    "description": "General Journal 2026",
                    "doc_type": "journal_voucher",
                    "prefix": "JV-",
                    "date_format": "YYYYMM",
                    "separator": "-",
                    "padding": 4,
                    "start_no": 1,
                },
            ).status_code,
            201,
        )

        # 2. 科目表（含多币种银行控制科目、外币应收、SAP 估值调整科目、未实现汇兑损益）
        acc_bank_usd = self._create_account("1010", "Bank USD Control", income_balance="balance_sheet", category="assets", direct_posting=False)
        acc_bank_khr = self._create_account("1011", "Bank KHR Control", income_balance="balance_sheet", category="assets", direct_posting=False, source_currency_code="KHR", source_currency_revaluation=True)
        acc_bank_eur = self._create_account("1012", "Bank EUR Control", income_balance="balance_sheet", category="assets", direct_posting=False, source_currency_code="EUR", source_currency_revaluation=True)
        acc_fx_adj = self._create_account("1019", "FX Valuation Adjustment (BS)", income_balance="balance_sheet", category="assets", direct_posting=True)
        acc_ar_eur = self._create_account("1100", "Accounts Receivable - EUR", income_balance="balance_sheet", category="assets", direct_posting=True, source_currency_code="EUR", source_currency_revaluation=True)
        acc_rev = self._create_account("4000", "Cross-Border Advisory Revenue", income_balance="income_statement", category="income")
        acc_fx_gain = self._create_account("4900", "Unrealized FX Gain", income_balance="income_statement", category="income")
        acc_fee = self._create_account("6100", "Bank & Vendor Charges", income_balance="income_statement", category="expense")
        acc_fx_loss = self._create_account("6900", "Unrealized FX Loss", income_balance="income_statement", category="expense")

        # 3. 币种与 SAP TCURR 动态汇率（LCY=USD，平行报告币 ACY=KHR，业务外币=KHR & EUR）
        for ccy in [
            {"code": "USD", "name": "US Dollar", "rounding_precision": "0.01"},
            {"code": "KHR", "name": "Cambodian Riel", "rounding_precision": "1", "unrealized_gain_account_id": acc_fx_gain, "unrealized_loss_account_id": acc_fx_loss},
            {"code": "EUR", "name": "Euro", "rounding_precision": "0.01", "unrealized_gain_account_id": acc_fx_gain, "unrealized_loss_account_id": acc_fx_loss},
        ]:
            r_c = self.client.put("/api/v1/gl/currencies", json=ccy)
            self.assertEqual(r_c.status_code, 200, r_c.text)

        # 日常汇率 (M) 与月末重估汇率 (CLOSING)
        for rate in [
            {"from_currency": "USD", "to_currency": "KHR", "rate_type": "M", "effective_date": "2026-01-01", "rate": "4000"},
            {"from_currency": "EUR", "to_currency": "USD", "rate_type": "M", "effective_date": "2026-01-01", "rate": "1.08"},
            {"from_currency": "EUR", "to_currency": "USD", "rate_type": "M", "effective_date": "2026-03-15", "rate": "1.10"},
            # 3 月 31 日期末重估汇率（CLOSING）：KHR 贬值到 4100/USD；EUR 升值到 1.12 USD
            {"from_currency": "USD", "to_currency": "KHR", "rate_type": "CLOSING", "effective_date": "2026-03-31", "rate": "4100"},
            {"from_currency": "EUR", "to_currency": "USD", "rate_type": "CLOSING", "effective_date": "2026-03-31", "rate": "1.12"},
        ]:
            r = self.client.put("/api/v1/gl/exchange-rates", json=rate)
            self.assertEqual(r.status_code, 200, r.text)

        # 4. GL Setup（启用平行币 ACY = KHR）
        r_setup = self.client.put(
            "/api/v1/gl/setup",
            json={
                "lcy_code": "USD",
                "amount_rounding_precision": "0.01",
                "additional_reporting_ccy": "KHR",
                "acy_rounding_precision": "1",
                "allow_posting_from": "2026-01-01",
                "allow_posting_to": "2026-12-31",
                "default_voucher_no_series": "JV-2026",
            },
        )
        self.assertEqual(r_setup.status_code, 200, r_setup.text)

        # 5. 银行过账组 + 3 个多币种银行账户（USD / KHR / EUR）
        for code, name, gl_id in [
            ("PG-USD", "USD Bank Group", acc_bank_usd),
            ("PG-KHR", "KHR Bank Group", acc_bank_khr),
            ("PG-EUR", "EUR Bank Group", acc_bank_eur),
        ]:
            self.assertEqual(
                self.client.put(
                    f"/api/v1/bank/posting-groups/{code}",
                    json={"code": code, "name": name, "gl_account_id": gl_id},
                ).status_code,
                200,
            )

        bank_usd = self.client.post("/api/v1/bank/accounts", json={"code": "ABA-USD", "name": "ABA USD Main", "bank_name": "ABA Bank", "posting_group_code": "PG-USD"}).json()["id"]
        bank_khr = self.client.post("/api/v1/bank/accounts", json={"code": "ABA-KHR", "name": "ABA KHR Local", "bank_name": "ABA Bank", "currency_code": "KHR", "posting_group_code": "PG-KHR"}).json()["id"]
        bank_eur = self.client.post("/api/v1/bank/accounts", json={"code": "HSBC-EUR", "name": "HSBC EUR Treasury", "bank_name": "HSBC", "currency_code": "EUR", "posting_group_code": "PG-EUR"}).json()["id"]

        # 6. 多币种银行交易 + 跨币种划拨 + 银行对账
        # (a) USD 收款 +10,000 USD
        self.assertEqual(
            self.client.post(
                "/api/v1/bank/transactions/post",
                json={"bank_account_id": bank_usd, "posting_date": "2026-03-02", "document_type": "receipt", "document_no": "BNK-USD-01", "amount": "10000.00", "counterpart_gl_account_id": acc_rev, "description": "USD Retainer Receipt"},
            ).status_code,
            201,
        )
        # (b) KHR 收款 +8,000,000 KHR (按 4000 = 2,000.00 USD)
        self.assertEqual(
            self.client.post(
                "/api/v1/bank/transactions/post",
                json={"bank_account_id": bank_khr, "posting_date": "2026-03-04", "document_type": "receipt", "document_no": "BNK-KHR-01", "amount": "8000000", "counterpart_gl_account_id": acc_rev, "description": "Local KHR Service Receipt"},
            ).status_code,
            201,
        )
        # (c) 跨币种划拨：USD -> KHR（500 USD -> 2,000,000 KHR）
        self.assertEqual(
            self.client.post(
                "/api/v1/bank/transfers/post",
                json={"from_bank_account_id": bank_usd, "to_bank_account_id": bank_khr, "posting_date": "2026-03-08", "document_no": "TRF-0308", "amount": "500.00", "to_amount": "2000000", "description": "FX Transfer USD to KHR"},
            ).status_code,
            201,
        )
        # (d) EUR 银行收款 +5,000 EUR（3月15日汇率 1.10 -> 5,500.00 USD）
        r_eur_in = self.client.post(
            "/api/v1/bank/transactions/post",
            json={"bank_account_id": bank_eur, "posting_date": "2026-03-15", "document_type": "receipt", "document_no": "BNK-EUR-01", "amount": "5000.00", "counterpart_gl_account_id": acc_rev, "description": "EU Client Wire (EUR 5,000 @ 1.10)"},
        )
        self.assertEqual(r_eur_in.status_code, 201, r_eur_in.text)
        eur_in_tx_no = r_eur_in.json()["gl_transaction_no"]
        # (e) USD 银行扣手续费 -25 USD
        self.assertEqual(
            self.client.post(
                "/api/v1/bank/transactions/post",
                json={"bank_account_id": bank_usd, "posting_date": "2026-03-20", "document_type": "payment", "document_no": "BNK-USD-02", "amount": "-25.00", "counterpart_gl_account_id": acc_fee, "description": "SWIFT Transfer Fee"},
            ).status_code,
            201,
        )
        # (f) EUR 银行付款 -1,000 EUR（3月22日汇率 1.10 -> -1,100.00 USD）
        self.assertEqual(
            self.client.post(
                "/api/v1/bank/transactions/post",
                json={"bank_account_id": bank_eur, "posting_date": "2026-03-22", "document_type": "payment", "document_no": "BNK-EUR-02", "amount": "-1000.00", "counterpart_gl_account_id": acc_fee, "description": "EU Cloud & Compliance Fee (EUR 1,000 @ 1.10)"},
            ).status_code,
            201,
        )
        # (g) ABA-USD 银行对账单自动匹配并过账（10000 - 500 - 25 = 9475.00）
        r_rec = self.client.post(
            "/api/v1/bank/reconciliations",
            json={
                "bank_account_id": bank_usd,
                "statement_no": "ABA-2026-03",
                "statement_date": "2026-03-31",
                "statement_ending_balance": "9475.00",
                "lines": [
                    {"transaction_date": "2026-03-02", "description": "Retainer", "statement_amount": "10000.00"},
                    {"transaction_date": "2026-03-08", "description": "FX Transfer Out", "statement_amount": "-500.00"},
                    {"transaction_date": "2026-03-20", "description": "SWIFT Fee", "statement_amount": "-25.00"},
                ],
            },
        )
        self.assertEqual(r_rec.status_code, 201, r_rec.text)
        rec_id = r_rec.json()["id"]
        self.assertEqual(self.client.post(f"/api/v1/bank/reconciliations/{rec_id}/auto-match").status_code, 200)
        self.assertEqual(self.client.post(f"/api/v1/bank/reconciliations/{rec_id}/post").status_code, 200)

        # 7. 外币手工记账凭证（3月10日 EUR 2,000 @ 1.08 = 2,160.00 USD）+ 可打印批注 vs 内部便签
        r_v = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "posting_date": "2026-03-10",
                "document_date": "2026-03-10",
                "description": "EUR Advisory Invoice #INV-2026-031 (EUR 2,000 @ 1.08)",
                "lines": [
                    {"account_id": acc_ar_eur, "amount": "2160.00", "source_currency_code": "EUR", "source_amount": "2000.00", "description": "AR - EU Client (EUR 2,000)"},
                    {"account_id": acc_rev, "amount": "-2160.00", "description": "Advisory Revenue (EUR Invoice)"},
                ],
            },
        )
        self.assertEqual(r_v.status_code, 201, r_v.text)
        voucher_id = r_v.json()["id"]
        r_post = self.client.post(f"/api/v1/gl/vouchers/{voucher_id}/post", json={"user_id": "cfo"})
        self.assertEqual(r_post.status_code, 200, r_post.text)

        # 添加一条对外打印批注（comment）和一条仅供内部查看的便签（note）
        self.client.post("/api/v1/notes", json={"entity_type": "journal_voucher", "entity_id": str(voucher_id), "kind": "comment", "content": "Approved by Finance Director - EUR Invoice #INV-2026-031"})
        self.client.post("/api/v1/notes", json={"entity_type": "journal_voucher", "entity_id": str(voucher_id), "kind": "note", "content": "SECRET INTERNAL NOTE - MUST NOT APPEAR ON PDF"})

        # 8. 月末外币重估（SAP FAGL_FCV：2026-03-31 估值调整科目 1019 + 次月 1 日自动冲回）：
        #   - 1011 Bank KHR: 10,000,000 KHR @ 4000 = 2,500.00 USD -> @ 4100 = 2,439.02 USD (汇兑损失 -60.98 USD)
        #   - 1012 Bank EUR:  4,000 EUR @ 1.10 = 4,400.00 USD -> @ 1.12 = 4,480.00 USD (汇兑收益 +80.00 USD)
        #   - 1100 AR EUR:    2,000 EUR @ 1.08 = 2,160.00 USD -> @ 1.12 = 2,240.00 USD (汇兑收益 +80.00 USD)
        r_fx = self.client.post(
            "/api/v1/gl/fx/revalue",
            json={
                "valuation_date": "2026-03-31",
                "reversal_date": "2026-04-01",
                "voucher_no": "FX-202603",
                "rate_type": "CLOSING",
                "valuation_method": "always",
                "adjustment_account_id": acc_fx_adj,
                "user_id": "cfo",
                "auto_post": True,
            },
        )
        self.assertEqual(r_fx.status_code, 200, r_fx.text)
        fx_res = r_fx.json()
        self.assertEqual(len(fx_res["details"]), 3)
        self.assertEqual(Decimal(fx_res["total_unrealized_gain"]), Decimal("160.00"))
        self.assertEqual(Decimal(fx_res["total_unrealized_loss"]), Decimal("60.98"))
        self.assertEqual(Decimal(fx_res["net_fx_impact"]), Decimal("99.02"))
        self.assertEqual(fx_res["valuation_voucher"]["status"], "posted")
        self.assertEqual(fx_res["reversal_voucher"]["status"], "posted")

        # 9. 核对 LCY (USD) 与平行币 ACY (KHR) 双视角试算平衡表全部借贷严格平衡
        tb_usd = self.client.get("/api/v1/gl/reports/trial-balance?from_date=2026-03-01&to_date=2026-03-31&currency_view=lcy").json()
        tb_khr = self.client.get("/api/v1/gl/reports/trial-balance?from_date=2026-03-01&to_date=2026-03-31&currency_view=acy").json()
        self.assertTrue(tb_usd["is_balanced"])
        self.assertTrue(tb_khr["is_balanced"])

        usd_map = {r["account_code"]: Decimal(r["closing_balance"]) for r in tb_usd["rows"]}
        self.assertEqual(usd_map["1010"], Decimal("9475.00"))
        self.assertEqual(usd_map["1011"], Decimal("2500.00"))   # 银行控制科目保持历史成本，与子账一致
        self.assertEqual(usd_map["1012"], Decimal("4400.00"))   # EUR 银行控制科目 4,000 EUR @ 1.10
        self.assertEqual(usd_map["1019"], Decimal("99.02"))     # BS 估值调整净额 (+80 +80 -60.98)
        self.assertEqual(usd_map["1100"], Decimal("2160.00"))   # AR EUR 历史成本 2,000 EUR @ 1.08
        self.assertEqual(usd_map["4900"], Decimal("-160.00"))   # 未实现汇兑收益 (+80 EUR Bank + +80 EUR AR)
        self.assertEqual(usd_map["6900"], Decimal("60.98"))     # 未实现汇兑损失 (-60.98 KHR Bank)

        # 核对次月 1 日（2026-04-01）估值调整已自动冲回归零
        tb_apr = self.client.get("/api/v1/gl/reports/trial-balance?from_date=2026-04-01&to_date=2026-04-01&currency_view=lcy").json()
        self.assertTrue(tb_apr["is_balanced"])
        apr_map = {r["account_code"]: Decimal(r["closing_balance"]) for r in tb_apr["rows"]}
        self.assertEqual(apr_map.get("1019", Decimal("0")), Decimal("0.00"))

        # 10. 通过 AI/MCP 统一网关进程内查询试算平衡表，确认数据完全一致
        r_gw = self.client.post(
            "/api/v1/gateway/execute",
            json={
                "tool": "call_api_read",
                "arguments": {
                    "method": "GET",
                    "path": "/api/v1/gl/reports/trial-balance",
                    "query": {"from_date": "2026-03-01", "to_date": "2026-03-31", "currency_view": "lcy"},
                },
            },
        )
        self.assertEqual(r_gw.status_code, 200, r_gw.text)
        self.assertTrue(r_gw.json()["data"]["is_balanced"])

        # 10b. 三币种银行子账余额 == 总账控制科目历史 LCY 余额（严格勾稽）
        for bank_id, exp_orig, exp_lcy, gl_code in [
            (bank_usd, Decimal("9475.00"), Decimal("9475.00"), "1010"),
            (bank_khr, Decimal("10000000"), Decimal("2500.00"), "1011"),
            (bank_eur, Decimal("4000.00"), Decimal("4400.00"), "1012"),
        ]:
            b_detail = self.client.get(f"/api/v1/bank/accounts/{bank_id}").json()
            self.assertEqual(Decimal(b_detail["balance"]), exp_orig)
            self.assertEqual(Decimal(b_detail["balance_lcy"]), exp_lcy)
            self.assertEqual(usd_map[gl_code], exp_lcy)

        # 10c. 关键护栏回归：禁止重复月末重估（409）& 禁止绕过银行子账直接从 GL 冲销 BANK 交易（409）
        r_dup_fx = self.client.post(
            "/api/v1/gl/fx/revalue",
            json={
                "valuation_date": "2026-03-31",
                "voucher_no": "FX-DUP-03",
                "rate_type": "CLOSING",
                "valuation_method": "always",
                "adjustment_account_id": acc_fx_adj,
                "user_id": "cfo",
                "auto_post": True,
            },
        )
        self.assertEqual(r_dup_fx.status_code, 409, r_dup_fx.text)

        r_raw_rev = self.client.post(
            f"/api/v1/gl/transactions/{eur_in_tx_no}/reverse",
            json={"reversal_date": "2026-03-31", "user_id": "cfo"},
        )
        self.assertEqual(r_raw_rev.status_code, 409, r_raw_rev.text)

        # 11. 真实 PDF 导出与内容逐项断言（可选通过 LEDGERLINE_EXPORT_PDF_DIR 落盘）
        export_dir_env = os.environ.get("LEDGERLINE_EXPORT_PDF_DIR")
        export_dir = Path(export_dir_env) if export_dir_env else None
        if export_dir is not None:
            export_dir.mkdir(parents=True, exist_ok=True)

        pdf_checks = [
            (
                "trial_balance_lcy_usd.pdf",
                "/api/v1/gl/reports/trial-balance/export?from_date=2026-03-01&to_date=2026-03-31&currency_view=lcy&format=pdf",
                ["USD", "9475.00", "2500.00", "99.02", "-160.00", "60.98", "21505.98"],
                [],
            ),
            (
                "trial_balance_acy_khr.pdf",
                "/api/v1/gl/reports/trial-balance/export?from_date=2026-03-01&to_date=2026-03-31&currency_view=acy&format=pdf",
                ["KHR", "37900000", "10000000", "86023920"],
                [],
            ),
            (
                "account_ledger_eur_bank.pdf",
                f"/api/v1/gl/reports/account-ledger/{acc_bank_eur}/export?from_date=2026-03-01&to_date=2026-03-31&currency_view=lcy&format=pdf",
                ["1012", "BNK-EUR-01", "EUR 5000.00", "BNK-EUR-02", "EUR -1000.00", "4400"],
                [],
            ),
            (
                "voucher_eur_posted.pdf",
                f"/api/v1/gl/vouchers/{voucher_id}/export?format=pdf",
                ["USD", "EUR 2000.00", "2160.00", "Approved by Finance Director"],
                ["SECRET INTERNAL NOTE"],
            ),
        ]
        for fname, url, must_contain, must_not_contain in pdf_checks:
            resp = self.client.get(url)
            self.assertEqual(resp.status_code, 200, f"{fname} failed: {resp.text}")
            self.assertEqual(resp.headers["content-type"], "application/pdf")
            self.assertTrue(resp.content.startswith(b"%PDF-"))
            pdf_text = _extract_pdf_text(resp.content)
            for token in must_contain:
                self.assertIn(token, pdf_text, f"{fname} missing expected token: {token!r}")
            for forbidden in must_not_contain:
                self.assertNotIn(forbidden, pdf_text, f"{fname} leaked forbidden text: {forbidden!r}")
            if export_dir is not None:
                (export_dir / fname).write_bytes(resp.content)

        # 12. Excel (.xlsx) 导出冒烟核对（试算表 + 外币明细账）
        for xlsx_url in [
            "/api/v1/gl/reports/trial-balance/export?from_date=2026-03-01&to_date=2026-03-31&currency_view=lcy&format=xlsx",
            f"/api/v1/gl/reports/account-ledger/{acc_bank_eur}/export?from_date=2026-03-01&to_date=2026-03-31&currency_view=lcy&format=xlsx",
        ]:
            rx = self.client.get(xlsx_url)
            self.assertEqual(rx.status_code, 200, rx.text)
            self.assertTrue(rx.content.startswith(b"PK"))


if __name__ == "__main__":
    unittest.main()
