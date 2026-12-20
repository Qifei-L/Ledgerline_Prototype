from __future__ import annotations

import unittest
from collections.abc import Generator
from datetime import date
from decimal import Decimal

from fastapi.testclient import TestClient
from sqlalchemy import create_engine
from sqlalchemy.orm import Session, sessionmaker
from sqlalchemy.pool import StaticPool

from app.core.primitives import ValidationError
from app.infra.db import Base, attach_sqlite_pragmas, get_db
from app.main import app
from app.modules.foundation import allocate_next_no


class FoundationNoSeriesTest(unittest.TestCase):
    """验收统一编号系列：过账时发正式号、草稿作废零断号、单据级多系列切换、红冲重用开关、安全删除与接口收敛。"""

    def setUp(self) -> None:
        self.engine = create_engine(
            "sqlite://",
            connect_args={"check_same_thread": False},
            poolclass=StaticPool,
        )
        attach_sqlite_pragmas(self.engine)
        Base.metadata.create_all(self.engine)
        self.SessionTesting = sessionmaker(
            bind=self.engine, autoflush=False, autocommit=False, expire_on_commit=False
        )

        def override_get_db() -> Generator[Session, None, None]:
            db = self.SessionTesting()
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

    def test_no_series_crud_filter_delete_and_internal_allocation(self) -> None:
        r = self.client.post(
            "/api/v1/no-series",
            json={
                "code": "JV-M",
                "description": "月度记账凭证",
                "doc_type": "journal_voucher",
                "prefix": "JV-{YYYY}{MM}-",
                "padding": 4,
                "reset_policy": "monthly",
                "allow_manual_nos": False,
                "date_order": True,
                "allow_reuse_on_reversal": False,
            },
        )
        self.assertEqual(r.status_code, 201)
        self.assertEqual(r.json()["doc_type"], "journal_voucher")
        self.assertEqual(r.json()["states"], [])

        # 新增一个未用过的发票系列，验证 doc_type 过滤和未用可删
        self.client.post(
            "/api/v1/no-series",
            json={"code": "INV-TMP", "doc_type": "sales_invoice", "prefix": "INV-"},
        )
        jv_list = self.client.get("/api/v1/no-series", params={"doc_type": "journal_voucher"}).json()
        self.assertEqual([x["code"] for x in jv_list], ["JV-M"])

        # 未发过号的规则可以直接删除
        self.assertEqual(self.client.delete("/api/v1/no-series/INV-TMP").status_code, 204)

        # 外部 HTTP 不得直接消耗序号（POST /next 已被移除）
        self.assertEqual(self.client.post("/api/v1/no-series/JV-M/next").status_code, 404)

        # 预览不消耗序号
        p1 = self.client.get("/api/v1/no-series/JV-M/preview", params={"doc_date": "2026-03-10"})
        self.assertEqual(p1.json()["number"], "JV-202603-0001")

        # 仅后端内部契约 allocate_next_no 可分配序号
        with self.SessionTesting() as db:
            self.assertEqual(allocate_next_no(db, "JV-M", doc_date=date(2026, 3, 10)), "JV-202603-0001")
            self.assertEqual(allocate_next_no(db, "JV-M", doc_date=date(2026, 3, 15)), "JV-202603-0002")
            with self.assertRaises(ValidationError):
                allocate_next_no(db, "JV-M", doc_date=date(2026, 3, 12))
            self.assertEqual(allocate_next_no(db, "JV-M", doc_date=date(2026, 4, 1)), "JV-202604-0001")
            db.commit()

        # 详情接口返回每个分桶的当前已用进度
        detail = self.client.get("/api/v1/no-series/jv-m").json()
        self.assertEqual(
            [(s["bucket_key"], s["last_no_used"]) for s in detail["states"]],
            [("2026-03", 2), ("2026-04", 1)],
        )

        # 已发过号的系列禁止删除（409），只能停用
        self.assertEqual(self.client.delete("/api/v1/no-series/JV-M").status_code, 409)

        upd = self.client.patch(
            "/api/v1/no-series/JV-M",
            json={"date_order": False, "allow_reuse_on_reversal": True, "blocked": True},
        )
        self.assertEqual(upd.status_code, 200)
        self.assertTrue(upd.json()["allow_reuse_on_reversal"])
        self.assertEqual(
            self.client.get("/api/v1/no-series", params={"include_blocked": False}).json(), []
        )

    def test_post_time_numbering_zero_gap_void_multi_series_and_reversal_reuse(self) -> None:
        self.client.put("/api/v1/gl/setup", json={"lcy_code": "USD"})
        cash_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "10100", "name": "Cash", "income_balance": "balance_sheet"},
        ).json()["id"]
        rev_id = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "40100", "name": "Revenue", "income_balance": "income_statement"},
        ).json()["id"]

        # 1. 未配任何 No. Series：草稿 voucher_no=None，过账时自动走系统 ID 兜底号 JV-000001
        v_fb = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "posting_date": "2026-01-05",
                "lines": [
                    {"account_id": cash_id, "amount": "100.00"},
                    {"account_id": rev_id, "amount": "-100.00"},
                ],
            },
        ).json()
        self.assertIsNone(v_fb["voucher_no"])
        posted_fb = self.client.post(
            f"/api/v1/gl/vouchers/{v_fb['id']}/post", json={"user_id": "acc"}
        ).json()
        self.assertEqual(posted_fb["voucher"]["voucher_no"], f"JV-{v_fb['id']:06d}")

        # 2. 配置默认年度系列 JV（允许手工填号，默认禁止红冲重用）+ 备选税务系列 JV-TAX
        self.client.post(
            "/api/v1/no-series",
            json={
                "code": "JV",
                "doc_type": "journal_voucher",
                "prefix": "JV-{YYYY}-",
                "padding": 4,
                "reset_policy": "yearly",
                "allow_manual_nos": True,
                "allow_reuse_on_reversal": False,
            },
        )
        self.client.post(
            "/api/v1/no-series",
            json={
                "code": "JV-TAX",
                "doc_type": "journal_voucher",
                "prefix": "TAX-{YYYY}-",
                "padding": 3,
                "reset_policy": "yearly",
                "allow_manual_nos": False,
            },
        )
        self.client.put(
            "/api/v1/gl/setup",
            json={"lcy_code": "USD", "default_voucher_no_series": "JV"},
        )

        # 3. 建草稿并作废 -> 不消耗正式号（零断号！）
        v_void = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "posting_date": "2026-01-08",
                "lines": [
                    {"account_id": cash_id, "amount": "50.00"},
                    {"account_id": rev_id, "amount": "-50.00"},
                ],
            },
        ).json()
        self.assertIsNone(v_void["voucher_no"])
        self.assertEqual(self.client.post(f"/api/v1/gl/vouchers/{v_void['id']}/void").status_code, 200)

        # 4. 下一张正式凭证预览应为 JV-2026-0001，过账后正式拿到 JV-2026-0001
        v1 = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "posting_date": "2026-01-10",
                "lines": [
                    {"account_id": cash_id, "amount": "200.00"},
                    {"account_id": rev_id, "amount": "-200.00"},
                ],
            },
        ).json()
        self.assertIsNone(v1["voucher_no"])
        prev = self.client.post(f"/api/v1/gl/vouchers/{v1['id']}/preview").json()
        self.assertEqual(prev["voucher_no"], "JV-2026-0001")
        p1 = self.client.post(f"/api/v1/gl/vouchers/{v1['id']}/post", json={"user_id": "acc"}).json()
        self.assertEqual(p1["voucher"]["voucher_no"], "JV-2026-0001")

        # 5. 红冲 v1；在 allow_reuse_on_reversal=False 时尝试重用 JV-2026-0001 被 409 拦截
        self.assertEqual(
            self.client.post(
                f"/api/v1/gl/vouchers/{v1['id']}/reverse",
                json={"reversal_date": "2026-01-11", "use_correction": True, "user_id": "acc"},
            ).status_code,
            200,
        )
        blocked_reuse = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "voucher_no": "JV-2026-0001",
                "posting_date": "2026-01-11",
                "lines": [
                    {"account_id": cash_id, "amount": "250.00"},
                    {"account_id": rev_id, "amount": "-250.00"},
                ],
            },
        )
        self.assertEqual(blocked_reuse.status_code, 409)

        # 6. 打开 allow_reuse_on_reversal=True -> 重用 JV-2026-0001 创建并过账成功，且账面余额准确为 350（100+250）
        self.client.patch("/api/v1/no-series/JV", json={"allow_reuse_on_reversal": True})
        reused = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "voucher_no": "JV-2026-0001",
                "posting_date": "2026-01-11",
                "lines": [
                    {"account_id": cash_id, "amount": "250.00"},
                    {"account_id": rev_id, "amount": "-250.00"},
                ],
            },
        )
        self.assertEqual(reused.status_code, 201)
        self.assertEqual(
            self.client.post(
                f"/api/v1/gl/vouchers/{reused.json()['id']}/post", json={"user_id": "acc"}
            ).status_code,
            200,
        )
        tb = self.client.get(
            "/api/v1/gl/reports/trial-balance",
            params={"from_date": "2026-01-01", "to_date": "2026-01-31"},
        ).json()
        self.assertTrue(tb["is_balanced"])
        rows = {r["account_code"]: r for r in tb["rows"]}
        self.assertEqual(Decimal(rows["10100"]["closing_balance"]), Decimal("350.00"))

        # 7. 单据级切换备选编号系列 JV-TAX（且禁止手工填号）
        v_tax = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "no_series_code": "JV-TAX",
                "posting_date": "2026-01-15",
                "lines": [
                    {"account_id": cash_id, "amount": "80.00"},
                    {"account_id": rev_id, "amount": "-80.00"},
                ],
            },
        ).json()
        p_tax = self.client.post(
            f"/api/v1/gl/vouchers/{v_tax['id']}/post", json={"user_id": "acc"}
        ).json()
        self.assertEqual(p_tax["voucher"]["voucher_no"], "TAX-2026-001")
