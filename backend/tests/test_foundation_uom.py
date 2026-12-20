from __future__ import annotations

import unittest
from collections.abc import Generator
from decimal import Decimal

from fastapi.testclient import TestClient
from sqlalchemy import create_engine
from sqlalchemy.orm import Session, sessionmaker
from sqlalchemy.pool import StaticPool

from app.core.primitives import ConflictError
from app.infra.db import Base, attach_sqlite_pragmas, get_db
from app.main import app
from app.modules.foundation import (
    UomOut,
    convert_uom_qty,
    register_uom_delete_guard,
    validate_uom_code,
)
from app.modules.foundation.uom import _UOM_DELETE_GUARDS


class FoundationUomTest(unittest.TestCase):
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
        self._orig_guards = list(_UOM_DELETE_GUARDS)

    def tearDown(self) -> None:
        _UOM_DELETE_GUARDS[:] = self._orig_guards
        app.dependency_overrides.clear()
        self.engine.dispose()

    def test_seed_crud_exact_rational_conversion_and_guards(self) -> None:
        # 1. 幂等初始化默认分类与国际标准计量单位
        r1 = self.client.post("/api/v1/uoms/seed")
        self.assertEqual(r1.status_code, 200, r1.text)
        body1 = r1.json()
        self.assertEqual(body1["categories_created"], 6)
        self.assertEqual(body1["uoms_created"], 21)

        r2 = self.client.post("/api/v1/uoms/seed")
        self.assertEqual(r2.status_code, 200, r2.text)
        self.assertEqual(r2.json()["categories_created"], 0)
        self.assertEqual(r2.json()["uoms_created"], 0)

        # 按分类与关键字筛选
        r_wt = self.client.get("/api/v1/uoms", params={"category_code": "WEIGHT"})
        self.assertEqual(r_wt.status_code, 200)
        wt_codes = {u["code"] for u in r_wt.json()}
        self.assertEqual(wt_codes, {"KG", "G", "TON", "LB"})

        r_q = self.client.get("/api/v1/uoms", params={"q": "KGM"})
        self.assertEqual(r_q.status_code, 200)
        self.assertEqual([u["code"] for u in r_q.json()], ["KG"])

        # 2. 精确有理数换算（1/60 分钟->小时、12 打->件、1/1000 克->千克、公吨->克、磅->千克）
        # 90 MIN -> 1.50 HR
        c1 = self.client.post(
            "/api/v1/uoms/convert",
            json={"qty": "90", "from_uom_code": "MIN", "to_uom_code": "HR"},
        )
        self.assertEqual(c1.status_code, 200, c1.text)
        self.assertEqual(Decimal(c1.json()["converted_qty"]), Decimal("1.50"))

        # 20 MIN -> HR (精确 1/3，四舍五入到 0.01 = 0.33)
        c2 = self.client.post(
            "/api/v1/uoms/convert",
            json={"qty": "20", "from_uom_code": "MIN", "to_uom_code": "HR"},
        )
        self.assertEqual(c2.status_code, 200, c2.text)
        self.assertEqual(Decimal(c2.json()["converted_qty"]), Decimal("0.33"))

        # 2.5 DOZEN -> 30 PCS
        c3 = self.client.post(
            "/api/v1/uoms/convert",
            json={"qty": "2.5", "from_uom_code": "DOZEN", "to_uom_code": "PCS"},
        )
        self.assertEqual(c3.status_code, 200, c3.text)
        self.assertEqual(Decimal(c3.json()["converted_qty"]), Decimal("30"))

        # 1.25 TON -> 1250000.00 G
        c4 = self.client.post(
            "/api/v1/uoms/convert",
            json={"qty": "1.25", "from_uom_code": "TON", "to_uom_code": "G"},
        )
        self.assertEqual(c4.status_code, 200, c4.text)
        self.assertEqual(Decimal(c4.json()["converted_qty"]), Decimal("1250000"))

        # 10 LB -> 4.536 KG
        c5 = self.client.post(
            "/api/v1/uoms/convert",
            json={"qty": "10", "from_uom_code": "LB", "to_uom_code": "KG"},
        )
        self.assertEqual(c5.status_code, 200, c5.text)
        self.assertEqual(Decimal(c5.json()["converted_qty"]), Decimal("4.536"))

        # 3. 跨分类换算拦截（422）
        c_bad = self.client.post(
            "/api/v1/uoms/convert",
            json={"qty": "5", "from_uom_code": "KG", "to_uom_code": "HR"},
        )
        self.assertEqual(c_bad.status_code, 422)

        # 4. 单基准单位不变式 & 非 1/1 基准单位拦截
        r_dup_ref = self.client.post(
            "/api/v1/uoms",
            json={
                "code": "KG2",
                "name": "Duplicate Ref",
                "category_code": "WEIGHT",
                "is_reference": True,
                "factor_num": 1,
                "factor_den": 1,
            },
        )
        self.assertEqual(r_dup_ref.status_code, 409)

        r_bad_ref = self.client.post(
            "/api/v1/uoms",
            json={
                "code": "BADREF",
                "name": "Bad Ref",
                "category_code": "WEIGHT",
                "is_reference": True,
                "factor_num": 2,
                "factor_den": 1,
            },
        )
        self.assertEqual(r_bad_ref.status_code, 422)

        # 5. 新增自定义分类与单位 + 停用后禁止换算 + 非空分类禁删（409）
        r_cat = self.client.post(
            "/api/v1/uom-categories",
            json={"code": "PACKING", "name": "包装", "description": "自定义包装单位"},
        )
        self.assertEqual(r_cat.status_code, 201, r_cat.text)

        r_u = self.client.post(
            "/api/v1/uoms",
            json={
                "code": "PALLET",
                "name": "托盘",
                "symbol": "plt",
                "iso_code": "PX",
                "category_code": "PACKING",
                "is_reference": True,
                "factor_num": 1,
                "factor_den": 1,
                "rounding_precision": "1",
            },
        )
        self.assertEqual(r_u.status_code, 201, r_u.text)

        # 分类下还有单位时禁删（409）
        self.assertEqual(self.client.delete("/api/v1/uom-categories/PACKING").status_code, 409)

        # 停用后禁止换算（422）
        r_dis = self.client.patch("/api/v1/uoms/PALLET", json={"active": False})
        self.assertEqual(r_dis.status_code, 200)
        self.assertFalse(r_dis.json()["active"])
        c_dis = self.client.post(
            "/api/v1/uoms/convert",
            json={"qty": "2", "from_uom_code": "PALLET", "to_uom_code": "PALLET"},
        )
        self.assertEqual(c_dis.status_code, 422)

        # 6. 公开契约无 ORM 泄漏 + 删除守卫钩子（模拟存货引用拦截删除）
        def _block_pallet(_db, code: str) -> None:
            if code == "PALLET":
                raise ConflictError("PALLET 已被存货主数据引用，禁止删除")

        register_uom_delete_guard(_block_pallet)
        self.assertEqual(self.client.delete("/api/v1/uoms/PALLET").status_code, 409)

        # 解除守卫后可正常删除单位，再删除空分类
        _UOM_DELETE_GUARDS.remove(_block_pallet)
        self.assertEqual(self.client.delete("/api/v1/uoms/PALLET").status_code, 204)
        self.assertEqual(self.client.delete("/api/v1/uom-categories/PACKING").status_code, 204)

        # 直接调用公开契约校验与换算
        db = self.SessionLocal()
        try:
            dto = validate_uom_code(db, "kg")
            self.assertIsInstance(dto, UomOut)
            self.assertEqual(dto.code, "KG")
            self.assertEqual(dto.iso_code, "KGM")
            conv = convert_uom_qty(db, qty=Decimal("250"), from_uom_code="G", to_uom_code="KG")
            self.assertEqual(conv.converted_qty, Decimal("0.250"))
        finally:
            db.close()


if __name__ == "__main__":
    unittest.main()
