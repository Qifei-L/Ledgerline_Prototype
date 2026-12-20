from __future__ import annotations

import unittest
from collections.abc import Generator

from fastapi.testclient import TestClient
from sqlalchemy import create_engine
from sqlalchemy.orm import Session, sessionmaker
from sqlalchemy.pool import StaticPool

from app.infra.db import Base, get_db
from app.main import app


class GlSetupAndAccountsTest(unittest.TestCase):
    def setUp(self) -> None:
        self.engine = create_engine(
            "sqlite://",
            connect_args={"check_same_thread": False},
            poolclass=StaticPool,
        )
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
        Base.metadata.drop_all(self.engine)
        self.engine.dispose()

    def test_gl_setup_lifecycle_and_validation(self) -> None:
        # 1. 未初始化时返回 404
        res = self.client.get("/api/v1/gl/setup")
        self.assertEqual(res.status_code, 404)

        # 2. 初始化成功（自动转大写）
        res = self.client.put(
            "/api/v1/gl/setup",
            json={
                "lcy_code": " usd ",
                "amount_rounding_precision": "0.01",
                "additional_reporting_ccy": "khr",
                "acy_rounding_precision": "1",
                "allow_posting_from": "2026-01-01",
                "allow_posting_to": "2026-12-31",
                "lock_date": "2025-12-31",
            },
        )
        self.assertEqual(res.status_code, 200, res.text)
        body = res.json()
        self.assertEqual(body["lcy_code"], "USD")
        self.assertEqual(body["additional_reporting_ccy"], "KHR")

        # 3. ACY 与 LCY 相同应拒绝
        bad = self.client.put(
            "/api/v1/gl/setup",
            json={
                "lcy_code": "USD",
                "amount_rounding_precision": "0.01",
                "additional_reporting_ccy": "USD",
                "acy_rounding_precision": "0.01",
            },
        )
        self.assertEqual(bad.status_code, 422)

    def test_gl_account_crud_and_bc_rules(self) -> None:
        # 1. 创建 Posting 科目
        r1 = self.client.post(
            "/api/v1/gl/accounts",
            json={
                "code": " 10100 ",
                "name": "Cash on Hand",
                "account_type": "posting",
                "income_balance": "balance_sheet",
                "account_category": "assets",
                "direct_posting": True,
            },
        )
        self.assertEqual(r1.status_code, 201, r1.text)
        acc = r1.json()
        self.assertEqual(acc["code"], "10100")
        self.assertEqual(acc["search_name"], "CASH ON HAND")
        acc_id = acc["id"]

        # 2. 重复 code 返回 409
        dup = self.client.post(
            "/api/v1/gl/accounts",
            json={
                "code": "10100",
                "name": "Duplicate",
                "income_balance": "balance_sheet",
            },
        )
        self.assertEqual(dup.status_code, 409)

        # 3. Heading 科目即使传 direct_posting=True 也强制归为 False
        r2 = self.client.post(
            "/api/v1/gl/accounts",
            json={
                "code": "10000",
                "name": "Current Assets",
                "account_type": "heading",
                "income_balance": "balance_sheet",
                "direct_posting": True,
            },
        )
        self.assertEqual(r2.status_code, 201)
        self.assertFalse(r2.json()["direct_posting"])

        # 4. 列表按 code 排序 + 关键字搜索
        listed = self.client.get("/api/v1/gl/accounts")
        self.assertEqual([a["code"] for a in listed.json()], ["10000", "10100"])

        searched = self.client.get("/api/v1/gl/accounts", params={"q": "cash"})
        self.assertEqual(len(searched.json()), 1)
        self.assertEqual(searched.json()[0]["id"], acc_id)

        # 5. 修改编号与名称（自增 ID 主键天然支持无痛改码）
        upd = self.client.patch(
            f"/api/v1/gl/accounts/{acc_id}",
            json={"code": "10101", "name": "Petty Cash", "blocked": True},
        )
        self.assertEqual(upd.status_code, 200)
        self.assertEqual(upd.json()["code"], "10101")
        self.assertEqual(upd.json()["search_name"], "PETTY CASH")
        self.assertTrue(upd.json()["blocked"])

        # 6. 删除后查不到
        deleted = self.client.delete(f"/api/v1/gl/accounts/{acc_id}")
        self.assertEqual(deleted.status_code, 204)
        self.assertEqual(self.client.get(f"/api/v1/gl/accounts/{acc_id}").status_code, 404)


if __name__ == "__main__":
    unittest.main()
