from __future__ import annotations

import hashlib
import os
import tempfile
import unittest
from collections.abc import Generator

from fastapi.testclient import TestClient
from sqlalchemy import create_engine
from sqlalchemy.orm import Session, sessionmaker
from sqlalchemy.pool import StaticPool

from app.core.primitives import ValidationError
from app.infra.db import Base, attach_sqlite_pragmas, get_db
from app.main import app
from app.modules.foundation import (
    seed_default_audit_codes,
    validate_reason_code,
    validate_source_code,
)


class FoundationPackTest(unittest.TestCase):
    """验收四大基础模块打包落地：Company Info、Notes & Comments、Attachments、Audit Codes & Change Log。"""

    def setUp(self) -> None:
        self._tmpdir = tempfile.TemporaryDirectory()
        self._prev_storage = os.environ.get("LEDGERLINE_STORAGE_DIR")
        os.environ["LEDGERLINE_STORAGE_DIR"] = self._tmpdir.name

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
        if self._prev_storage is None:
            os.environ.pop("LEDGERLINE_STORAGE_DIR", None)
        else:
            os.environ["LEDGERLINE_STORAGE_DIR"] = self._prev_storage
        self._tmpdir.cleanup()

    def test_company_info_and_field_level_change_log(self) -> None:
        # 首次 GET 自动初始化单行记录
        init = self.client.get("/api/v1/company")
        self.assertEqual(init.status_code, 200)
        self.assertEqual(init.json()["fiscal_year_start_month"], 1)

        upd = self.client.put(
            "/api/v1/company",
            json={
                "legal_name": "Ledgerline Trading Co., Ltd.",
                "display_name": "Ledgerline",
                "tax_id": "K001-902600123",
                "country_code": "kh",
                "fiscal_year_start_month": 4,
                "actor": "cfo",
            },
        )
        self.assertEqual(upd.status_code, 200)
        self.assertEqual(upd.json()["country_code"], "KH")
        self.assertEqual(upd.json()["fiscal_year_start_month"], 4)

        # 字段级变更自动写入不可变 Change Log
        logs = self.client.get(
            "/api/v1/change-log",
            params={"entity_type": "company_info", "entity_id": "1"},
        ).json()
        changed_fields = {entry["field_name"]: entry["new_value"] for entry in logs}
        self.assertEqual(changed_fields["legal_name"], "Ledgerline Trading Co., Ltd.")
        self.assertEqual(changed_fields["tax_id"], "K001-902600123")
        self.assertEqual(changed_fields["fiscal_year_start_month"], "4")
        self.assertTrue(all(entry["actor"] == "cfo" for entry in logs))

        # 外部 HTTP 禁止伪造审计日志（只读接口）
        self.assertEqual(self.client.post("/api/v1/change-log", json={}).status_code, 405)

    def test_notes_comments_and_attachments_on_posted_voucher(self) -> None:
        # 先创建并过账一张凭证
        self.client.put("/api/v1/gl/setup", json={"lcy_code": "USD"})
        cash = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "10100", "name": "Cash", "income_balance": "balance_sheet"},
        ).json()["id"]
        rev = self.client.post(
            "/api/v1/gl/accounts",
            json={"code": "40100", "name": "Revenue", "income_balance": "income_statement"},
        ).json()["id"]
        v = self.client.post(
            "/api/v1/gl/vouchers",
            json={
                "posting_date": "2026-03-01",
                "lines": [
                    {"account_id": cash, "amount": "500.00"},
                    {"account_id": rev, "amount": "-500.00"},
                ],
            },
        ).json()
        self.assertEqual(
            self.client.post(f"/api/v1/gl/vouchers/{v['id']}/post", json={"user_id": "acc"}).status_code,
            200,
        )
        vid = str(v["id"])

        # 1. 已过账凭证依然可以自由打单据备注（comment）和内部便签（note）
        c1 = self.client.post(
            "/api/v1/notes",
            json={
                "entity_type": "journal_voucher",
                "entity_id": vid,
                "kind": "comment",
                "content": "随单据打印：3 月服务费收款",
                "author": "acc",
            },
        ).json()
        n1 = self.client.post(
            "/api/v1/notes",
            json={
                "entity_type": "journal_voucher",
                "entity_id": vid,
                "kind": "note",
                "content": "内部审计便签：已核对银行回单",
                "is_pinned": True,
                "author": "auditor",
            },
        ).json()
        all_notes = self.client.get(
            "/api/v1/notes", params={"entity_type": "journal_voucher", "entity_id": vid}
        ).json()
        self.assertEqual(len(all_notes), 2)
        # 置顶便签排在最前面
        self.assertEqual(all_notes[0]["id"], n1["id"])
        only_comments = self.client.get(
            "/api/v1/notes",
            params={"entity_type": "journal_voucher", "entity_id": vid, "kind": "comment"},
        ).json()
        self.assertEqual([x["id"] for x in only_comments], [c1["id"]])

        upd_note = self.client.patch(
            f"/api/v1/notes/{c1['id']}", json={"content": "已更新备注", "is_pinned": True}
        )
        self.assertEqual(upd_note.status_code, 200)
        self.assertEqual(upd_note.json()["content"], "已更新备注")
        self.assertEqual(self.client.delete(f"/api/v1/notes/{c1['id']}").status_code, 204)

        # 2. 上传原始发票附件、校验 SHA-256、下载并删除
        payload_bytes = b"%PDF-1.4 fake invoice receipt content"
        expected_sha = hashlib.sha256(payload_bytes).hexdigest()
        up = self.client.post(
            "/api/v1/attachments",
            data={
                "entity_type": "journal_voucher",
                "entity_id": vid,
                "description": "银行收款回单",
                "uploaded_by": "acc",
            },
            files={"file": ("receipt_0301.pdf", payload_bytes, "application/pdf")},
        )
        self.assertEqual(up.status_code, 201)
        att = up.json()
        self.assertEqual(att["sha256"], expected_sha)
        self.assertEqual(att["size_bytes"], len(payload_bytes))
        self.assertNotIn("storage_key", att)  # 不对外泄露内部存储路径

        dl = self.client.get(f"/api/v1/attachments/{att['id']}/download")
        self.assertEqual(dl.status_code, 200)
        self.assertEqual(dl.content, payload_bytes)
        self.assertEqual(dl.headers["x-content-sha256"], expected_sha)

        # 拒绝空文件
        empty_up = self.client.post(
            "/api/v1/attachments",
            data={"entity_type": "journal_voucher", "entity_id": vid},
            files={"file": ("empty.pdf", b"", "application/pdf")},
        )
        self.assertEqual(empty_up.status_code, 422)

        # 删除附件
        self.assertEqual(self.client.delete(f"/api/v1/attachments/{att['id']}").status_code, 204)
        self.assertEqual(
            self.client.get(
                "/api/v1/attachments", params={"entity_type": "journal_voucher", "entity_id": vid}
            ).json(),
            [],
        )

        # 3. 刚才过账的凭证已通过 EventBus 自动写入 Change Log
        post_logs = self.client.get(
            "/api/v1/change-log",
            params={"entity_type": "journal_voucher", "entity_id": vid, "action": "document_posted"},
        ).json()
        self.assertEqual(len(post_logs), 1)
        self.assertEqual(post_logs[0]["actor"], "acc")

    def test_audit_codes_seed_crud_and_validation(self) -> None:
        with self.SessionTesting() as db:
            seed_default_audit_codes(db)
            db.commit()

        sources = self.client.get("/api/v1/audit-codes/sources").json()
        self.assertIn("GENJNL", {s["code"] for s in sources})

        # 系统内置来源代码禁止删除（409）
        self.assertEqual(self.client.delete("/api/v1/audit-codes/sources/GENJNL").status_code, 409)

        # 自定义来源代码支持增改删
        self.assertEqual(
            self.client.post(
                "/api/v1/audit-codes/sources",
                json={"code": "payroll", "description": "工资计提模块"},
            ).status_code,
            201,
        )
        self.assertEqual(
            self.client.patch(
                "/api/v1/audit-codes/sources/PAYROLL", json={"description": "薪资发放模块"}
            ).json()["description"],
            "薪资发放模块",
        )
        self.assertEqual(self.client.delete("/api/v1/audit-codes/sources/PAYROLL").status_code, 204)

        # 原因代码停用与校验
        self.assertEqual(
            self.client.post(
                "/api/v1/audit-codes/reasons",
                json={"code": "tax_adj", "description": "汇算清缴调整"},
            ).status_code,
            201,
        )
        self.client.patch("/api/v1/audit-codes/reasons/TAX_ADJ", json={"blocked": True})

        with self.SessionTesting() as db:
            self.assertEqual(validate_source_code(db, "genjnl"), "GENJNL")
            self.assertEqual(validate_reason_code(db, "correction"), "CORRECTION")
            with self.assertRaises(ValidationError):
                validate_reason_code(db, "TAX_ADJ")
