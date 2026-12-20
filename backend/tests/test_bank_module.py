from __future__ import annotations

from decimal import Decimal
import unittest

from fastapi.testclient import TestClient
from sqlalchemy import create_engine
from sqlalchemy.orm import sessionmaker
from sqlalchemy.pool import StaticPool

from app.infra.db import Base, get_db
from app.main import app


class BankModuleTest(unittest.TestCase):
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

        # 初始化 GL Setup 与基础科目（银行控制科目设 direct_posting=False，费用/收入科目设 direct_posting=True）
        self.assertEqual(
            self.client.put(
                "/api/v1/gl/setup",
                json={"lcy_code": "USD", "allow_posting_from": "2026-01-01", "allow_posting_to": "2026-12-31"},
            ).status_code,
            200,
        )
        self.gl_bank_usd = self.client.post(
            "/api/v1/gl/accounts",
            json={
                "code": "1010",
                "name": "Bank USD Control",
                "income_balance": "balance_sheet", "account_category": "assets",
                "account_type": "posting",
                "direct_posting": False,
            },
        ).json()["id"]
        self.gl_bank_khr = self.client.post(
            "/api/v1/gl/accounts",
            json={
                "code": "1011",
                "name": "Bank KHR Control",
                "income_balance": "balance_sheet", "account_category": "assets",
                "account_type": "posting",
                "direct_posting": False,
            },
        ).json()["id"]
        self.gl_revenue = self.client.post(
            "/api/v1/gl/accounts",
            json={
                "code": "4000",
                "name": "Service Revenue",
                "income_balance": "income_statement", "account_category": "income",
                "account_type": "posting",
                "direct_posting": True,
            },
        ).json()["id"]
        self.gl_fee = self.client.post(
            "/api/v1/gl/accounts",
            json={
                "code": "6100",
                "name": "Bank Charges",
                "income_balance": "income_statement", "account_category": "expense",
                "account_type": "posting",
                "direct_posting": True,
            },
        ).json()["id"]

        # 本位币 USD + 外币 KHR 与汇率（1 USD = 4000 KHR -> 1 KHR = 0.00025 USD）
        self.assertEqual(
            self.client.put("/api/v1/gl/currencies", json={"code": "USD", "name": "US Dollar", "rounding_precision": "0.01"}).status_code,
            200,
        )
        self.assertEqual(
            self.client.put("/api/v1/gl/currencies", json={"code": "KHR", "name": "Cambodian Riel", "rounding_precision": "1"}).status_code,
            200,
        )
        self.assertEqual(
            self.client.put(
                "/api/v1/gl/exchange-rates",
                json={
                    "from_currency": "USD",
                    "to_currency": "KHR",
                    "rate_type": "M",
                    "effective_date": "2026-01-01",
                    "rate": "4000",
                },
            ).status_code,
            200,
        )

    def tearDown(self) -> None:
        app.dependency_overrides.clear()
        Base.metadata.drop_all(bind=self.engine)
        self.engine.dispose()

    def test_posting_group_payment_method_guard_and_bank_lifecycle(self) -> None:
        # 1. 创建银行过账组（映射到禁止手工直记的控制科目 1010 / 1011）
        r_pg1 = self.client.put(
            "/api/v1/bank/posting-groups/USD_BANK",
            json={"code": "USD_BANK", "name": "USD Operating Banks", "gl_account_id": self.gl_bank_usd},
        )
        self.assertEqual(r_pg1.status_code, 200, r_pg1.text)
        r_pg2 = self.client.put(
            "/api/v1/bank/posting-groups/KHR_BANK",
            json={"code": "KHR_BANK", "name": "KHR Operating Banks", "gl_account_id": self.gl_bank_khr},
        )
        self.assertEqual(r_pg2.status_code, 200, r_pg2.text)

        # 2. 创建银行账户（USD 本位币 + KHR 外币）
        bank_usd = self.client.post(
            "/api/v1/bank/accounts",
            json={
                "code": "ABA-USD",
                "name": "ABA USD Operating",
                "bank_name": "ABA Bank",
                "posting_group_code": "USD_BANK",
            },
        )
        self.assertEqual(bank_usd.status_code, 201, bank_usd.text)
        bank_usd_id = bank_usd.json()["id"]

        bank_khr = self.client.post(
            "/api/v1/bank/accounts",
            json={
                "code": "ABA-KHR",
                "name": "ABA KHR Local",
                "bank_name": "ABA Bank",
                "currency_code": "KHR",
                "posting_group_code": "KHR_BANK",
            },
        )
        self.assertEqual(bank_khr.status_code, 201, bank_khr.text)
        bank_khr_id = bank_khr.json()["id"]

        # 引用中的过账组禁止删除 -> 409
        self.assertEqual(self.client.delete("/api/v1/bank/posting-groups/USD_BANK").status_code, 409)

        # 3. 付款方式校验：禁止 gl_account 指向银行控制科目 1010，允许 bank_account
        r_pm_bad = self.client.put(
            "/api/v1/bank/payment-methods/WIRE",
            json={
                "code": "WIRE",
                "description": "Bank Wire",
                "bal_account_type": "gl_account",
                "bal_account_id": self.gl_bank_usd,
            },
        )
        self.assertEqual(r_pm_bad.status_code, 422, r_pm_bad.text)

        r_pm_ok = self.client.put(
            "/api/v1/bank/payment-methods/WIRE",
            json={
                "code": "WIRE",
                "description": "Bank Wire",
                "bal_account_type": "bank_account",
                "bal_account_id": bank_usd_id,
            },
        )
        self.assertEqual(r_pm_ok.status_code, 200, r_pm_ok.text)

        # 4. 原子过账：收款 +1000 USD、扣手续费 -15 USD
        r_rec = self.client.post(
            "/api/v1/bank/transactions/post",
            json={
                "bank_account_id": bank_usd_id,
                "posting_date": "2026-03-05",
                "document_type": "receipt",
                "document_no": "BNK-0001",
                "amount": "1000.00",
                "counterpart_gl_account_id": self.gl_revenue,
                "description": "Customer deposit",
            },
        )
        self.assertEqual(r_rec.status_code, 201, r_rec.text)
        tx1 = r_rec.json()["gl_transaction_no"]
        entry1_no = r_rec.json()["entries"][0]["entry_no"]

        r_fee = self.client.post(
            "/api/v1/bank/transactions/post",
            json={
                "bank_account_id": bank_usd_id,
                "posting_date": "2026-03-06",
                "document_type": "payment",
                "document_no": "BNK-0002",
                "amount": "-15.00",
                "counterpart_gl_account_id": self.gl_fee,
                "description": "Wire fee",
            },
        )
        self.assertEqual(r_fee.status_code, 201, r_fee.text)
        entry2_no = r_fee.json()["entries"][0]["entry_no"]

        # 5. 跨币种银行划拨：USD 账户转出 100 USD -> KHR 账户转入 400,000 KHR
        r_tr = self.client.post(
            "/api/v1/bank/transfers/post",
            json={
                "from_bank_account_id": bank_usd_id,
                "to_bank_account_id": bank_khr_id,
                "posting_date": "2026-03-08",
                "document_no": "TRF-0001",
                "amount": "100.00",
                "to_amount": "400000",
                "description": "Fund KHR payroll",
            },
        )
        self.assertEqual(r_tr.status_code, 201, r_tr.text)
        self.assertEqual(len(r_tr.json()["entries"]), 2)

        # 验证实时余额：USD = 1000 - 15 - 100 = 885；KHR = 400000 (LCY = 100)
        usd_now = self.client.get(f"/api/v1/bank/accounts/{bank_usd_id}").json()
        khr_now = self.client.get(f"/api/v1/bank/accounts/{bank_khr_id}").json()
        self.assertEqual(Decimal(usd_now["balance"]), Decimal("885.00"))
        self.assertEqual(Decimal(khr_now["balance"]), Decimal("400000"))
        self.assertEqual(Decimal(khr_now["balance_lcy"]), Decimal("100.00"))

        # 验证总账试算平衡表与银行余额 100% 一致
        tb = self.client.get("/api/v1/gl/reports/trial-balance?from_date=2026-01-01&to_date=2026-12-31").json()
        tb_by_code = {row["account_code"]: Decimal(row["closing_balance"]) for row in tb["rows"]}
        self.assertEqual(tb_by_code["1010"], Decimal("885.00"))
        self.assertEqual(tb_by_code["1011"], Decimal("100.00"))

        # 6. 来源冲销保护：禁止从 GL 侧裸冲 BANK 来源交易 -> 409
        r_gl_rev = self.client.post(
            f"/api/v1/gl/transactions/{tx1}/reverse",
            json={"reversal_date": "2026-03-10", "use_correction": True},
        )
        self.assertEqual(r_gl_rev.status_code, 409, r_gl_rev.text)

        # 7. 银行对账单：自动匹配 + 平衡校验 + 过账关闭
        r_recon = self.client.post(
            "/api/v1/bank/reconciliations",
            json={
                "bank_account_id": bank_usd_id,
                "statement_no": "STMT-2026-03",
                "statement_date": "2026-03-31",
                "statement_ending_balance": "985.00",
                "lines": [
                    {"transaction_date": "2026-03-05", "description": "Deposit", "statement_amount": "1000.00"},
                    {"transaction_date": "2026-03-06", "description": "Fee", "statement_amount": "-15.00"},
                ],
            },
        )
        self.assertEqual(r_recon.status_code, 201, r_recon.text)
        recon_id = r_recon.json()["id"]

        # 未匹配时禁止过账 -> 422
        self.assertEqual(self.client.post(f"/api/v1/bank/reconciliations/{recon_id}/post").status_code, 422)

        # 自动匹配
        r_auto = self.client.post(f"/api/v1/bank/reconciliations/{recon_id}/auto-match")
        self.assertEqual(r_auto.status_code, 200, r_auto.text)
        matched = {ln["matched_entry_no"] for ln in r_auto.json()["lines"]}
        self.assertEqual(matched, {entry1_no, entry2_no})

        # 过账对账单
        r_post_rec = self.client.post(f"/api/v1/bank/reconciliations/{recon_id}/post")
        self.assertEqual(r_post_rec.status_code, 200, r_post_rec.text)
        self.assertEqual(r_post_rec.json()["status"], "posted")

        # 已对账的银行流水禁止冲销 -> 409
        r_rev_closed = self.client.post(
            f"/api/v1/bank/entries/{entry1_no}/reverse",
            json={"reversal_date": "2026-03-31", "use_correction": True},
        )
        self.assertEqual(r_rev_closed.status_code, 409, r_rev_closed.text)

        # 银行账户末次对账信息已更新
        usd_after = self.client.get(f"/api/v1/bank/accounts/{bank_usd_id}").json()
        self.assertEqual(usd_after["last_statement_no"], "STMT-2026-03")
        self.assertEqual(Decimal(usd_after["last_statement_balance"]), Decimal("985.00"))

        # 8. 未对账流水从银行入口冲销 -> 原子冲掉 GL + BankLedgerEntry
        open_entries = self.client.get(
            f"/api/v1/bank/entries?bank_account_id={bank_usd_id}&open_only=true"
        ).json()
        self.assertEqual(len(open_entries), 1)  # 仅剩划拨那条 -100
        open_entry_no = open_entries[0]["entry_no"]
        r_rev_ok = self.client.post(
            f"/api/v1/bank/entries/{open_entry_no}/reverse",
            json={"reversal_date": "2026-03-20", "use_correction": True},
        )
        self.assertEqual(r_rev_ok.status_code, 200, r_rev_ok.text)


    def test_bc_and_rust_hardened_bank_invariants(self) -> None:
        # 1. 过账组必须绑定资产类且关闭 direct_posting 的控制科目
        r_bad_exp = self.client.put(
            "/api/v1/bank/posting-groups/BAD-EXP",
            json={"code": "BAD-EXP", "name": "Bad Expense Group", "gl_account_id": self.gl_fee},
        )
        self.assertEqual(r_bad_exp.status_code, 422, r_bad_exp.text)

        # 合法绑定 USD & KHR 过账组
        self.assertEqual(
            self.client.put(
                "/api/v1/bank/posting-groups/USD-PG",
                json={"code": "USD-PG", "name": "USD Group", "gl_account_id": self.gl_bank_usd},
            ).status_code,
            200,
        )
        self.assertEqual(
            self.client.put(
                "/api/v1/bank/posting-groups/KHR-PG",
                json={"code": "KHR-PG", "name": "KHR Group", "gl_account_id": self.gl_bank_khr},
            ).status_code,
            200,
        )

        # 2. IoC 反向守卫：禁止通过 PATCH /gl/accounts/{id} 对银行控制科目重新开启 direct_posting
        r_reopen_dp = self.client.patch(
            f"/api/v1/gl/accounts/{self.gl_bank_usd}",
            json={"direct_posting": True},
        )
        self.assertEqual(r_reopen_dp.status_code, 409, r_reopen_dp.text)

        # 创建银行账户
        b_usd = self.client.post(
            "/api/v1/bank/accounts",
            json={"code": "ABA-USD", "name": "ABA USD", "posting_group_code": "USD-PG"},
        ).json()["id"]
        b_khr = self.client.post(
            "/api/v1/bank/accounts",
            json={"code": "ABA-KHR", "name": "ABA KHR", "currency_code": "KHR", "posting_group_code": "KHR-PG"},
        ).json()["id"]

        # 3. 跨币种互转 + 双边联动冲销（验证转出/转入双边同时归零）
        r_trf = self.client.post(
            "/api/v1/bank/transfers/post",
            json={
                "from_bank_account_id": b_usd,
                "to_bank_account_id": b_khr,
                "posting_date": "2026-03-05",
                "document_no": "TRF-REV-01",
                "amount": "200.00",
                "to_amount": "800000",
                "description": "Transfer to reverse",
            },
        )
        self.assertEqual(r_trf.status_code, 201, r_trf.text)
        trf_entry_no = r_trf.json()["entries"][0]["entry_no"]

        # 有流水后禁止修改过账组
        r_chg_pg = self.client.patch(
            f"/api/v1/bank/accounts/{b_usd}",
            json={"posting_group_code": "KHR-PG"},
        )
        self.assertEqual(r_chg_pg.status_code, 409, r_chg_pg.text)

        # 冲销单边应自动联动冲销双边（返回 2 条反向流水）
        r_rev = self.client.post(
            f"/api/v1/bank/entries/{trf_entry_no}/reverse",
            json={"reversal_date": "2026-03-06"},
        )
        self.assertEqual(r_rev.status_code, 200, r_rev.text)
        self.assertEqual(len(r_rev.json()["entries"]), 2)
        self.assertEqual(Decimal(self.client.get(f"/api/v1/bank/accounts/{b_usd}").json()["balance"]), Decimal("0"))
        self.assertEqual(Decimal(self.client.get(f"/api/v1/bank/accounts/{b_khr}").json()["balance"]), Decimal("0"))

        # 4. 对账单只读体检报告 + 银行侧手续费调整项原子过账 + 期初连续性校验
        self.assertEqual(
            self.client.post(
                "/api/v1/bank/transactions/post",
                json={
                    "bank_account_id": b_usd,
                    "posting_date": "2026-03-10",
                    "document_type": "receipt",
                    "document_no": "RCP-01",
                    "amount": "1000.00",
                    "counterpart_gl_account_id": self.gl_revenue,
                    "description": "Client receipt",
                },
            ).status_code,
            201,
        )
        # 对账单含 1 条已入账收款 (+1000) + 1 条银行侧未入账月费 (-15，配置调整科目)
        r_rec = self.client.post(
            "/api/v1/bank/reconciliations",
            json={
                "bank_account_id": b_usd,
                "statement_no": "STMT-2026-03",
                "statement_date": "2026-03-31",
                "statement_ending_balance": "985.00",
                "lines": [
                    {"transaction_date": "2026-03-10", "description": "Client receipt", "statement_amount": "1000.00"},
                    {
                        "transaction_date": "2026-03-31",
                        "description": "Monthly bank maintenance fee",
                        "statement_amount": "-15.00",
                        "adjustment_gl_account_id": self.gl_fee,
                    },
                ],
            },
        )
        self.assertEqual(r_rec.status_code, 201, r_rec.text)
        rec_id = r_rec.json()["id"]

        # 匹配前体检报告应提示未就绪（1 行未匹配、1 行调整项）
        rep_before = self.client.get(f"/api/v1/bank/reconciliations/{rec_id}/test-report").json()
        self.assertFalse(rep_before["is_ready_to_post"])
        self.assertEqual(rep_before["unmatched_count"], 1)
        self.assertEqual(rep_before["adjustment_count"], 1)

        # 自动匹配后体检报告就绪 -> 过账时自动把 -15 手续费入账到银行子账+GL并关闭整张对账单
        self.assertEqual(self.client.post(f"/api/v1/bank/reconciliations/{rec_id}/auto-match").status_code, 200)
        rep_ready = self.client.get(f"/api/v1/bank/reconciliations/{rec_id}/test-report").json()
        self.assertTrue(rep_ready["is_ready_to_post"], rep_ready["errors"])

        r_posted = self.client.post(f"/api/v1/bank/reconciliations/{rec_id}/post")
        self.assertEqual(r_posted.status_code, 200, r_posted.text)
        self.assertEqual(r_posted.json()["status"], "posted")
        self.assertEqual(Decimal(self.client.get(f"/api/v1/bank/accounts/{b_usd}").json()["balance"]), Decimal("985.00"))
        self.assertEqual(Decimal(self.client.get(f"/api/v1/bank/accounts/{b_usd}").json()["last_statement_balance"]), Decimal("985.00"))

        # 5. 下一张对账单如果期初余额断期（填 900 而非 985），体检和过账都必须拦截
        r_bad_chain = self.client.post(
            "/api/v1/bank/reconciliations",
            json={
                "bank_account_id": b_usd,
                "statement_no": "STMT-2026-04",
                "statement_date": "2026-04-30",
                "balance_last_statement": "900.00",
                "statement_ending_balance": "900.00",
                "lines": [],
            },
        )
        self.assertEqual(r_bad_chain.status_code, 201)
        bad_id = r_bad_chain.json()["id"]
        self.assertFalse(self.client.get(f"/api/v1/bank/reconciliations/{bad_id}/test-report").json()["is_ready_to_post"])
        self.assertEqual(self.client.post(f"/api/v1/bank/reconciliations/{bad_id}/post").status_code, 422)

if __name__ == "__main__":
    unittest.main()
