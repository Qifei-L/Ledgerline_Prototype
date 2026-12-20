from __future__ import annotations

from io import BytesIO
import json
import unittest
from collections.abc import Generator

from fastapi.testclient import TestClient
from openpyxl import load_workbook
from sqlalchemy import create_engine
from sqlalchemy.orm import Session, sessionmaker
from sqlalchemy.pool import StaticPool

from app.infra.db import Base, attach_sqlite_pragmas, get_db
from app.main import app


class FoundationTemplatesTest(unittest.TestCase):
    """验收打印/PDF/Excel 模板管理：全自由可改可删、无模板禁止打印、AI 数据契约与草稿预览、真实 PDF 与 Excel 渲染。"""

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

    def test_ai_contracts_draft_preview_and_full_export_lifecycle(self) -> None:
        # 1. AI 数据契约查询（含 3 套总账单据/报表）
        contracts = self.client.get("/api/v1/templates/data-contracts").json()
        doc_types = {c["doc_type"] for c in contracts}
        self.assertEqual(doc_types, {"journal_voucher", "trial_balance", "account_ledger", "balance_sheet", "income_statement", "cash_flow"})

        # 2. 不落库草稿实时预览（模拟 AI 直接生成的 HTML 和 Excel JSON）
        draft_html = self.client.post(
            "/api/v1/templates/preview-draft",
            json={
                "doc_type": "journal_voucher",
                "target": "html",
                "template_body": "<h1>AI 定制凭证 {{ doc.voucher_no }}</h1>",
            },
        )
        self.assertEqual(draft_html.status_code, 200)
        self.assertIn("AI 定制凭证 JV-2026-0001", draft_html.text)

        draft_xlsx = self.client.post(
            "/api/v1/templates/preview-draft",
            json={
                "doc_type": "trial_balance",
                "target": "xlsx",
                "template_body": json.dumps(
                    {
                        "sheet_name": "AI_TB",
                        "title": "AI 试算表",
                        "rows_field": "rows",
                        "columns": [
                            {"field": "account_code", "label": "科目", "width": 14},
                            {"field": "closing_balance", "label": "期末", "width": 16, "number_format": "#,##0.00", "sum": True},
                        ],
                    }
                ),
            },
        )
        self.assertEqual(draft_xlsx.status_code, 200)
        wb_draft = load_workbook(BytesIO(draft_xlsx.content))
        self.assertEqual(wb_draft.active.title, "AI_TB")

        # 3. 准备公司资料与一张真实过账凭证（带 1 条可打印 comment + 1 条私有内部 note）
        self.client.put(
            "/api/v1/company",
            json={"legal_name": "Ledgerline Co., Ltd.", "tax_id": "TAX-888", "actor": "cfo"},
        )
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
                "posting_date": "2026-03-20",
                "description": "咨询服务收款",
                "lines": [
                    {"account_id": cash, "amount": "1200.00", "description": "收款"},
                    {"account_id": rev, "amount": "-1200.00", "description": "收入"},
                ],
            },
        ).json()
        self.client.post(f"/api/v1/gl/vouchers/{v['id']}/post", json={"user_id": "acc"})
        self.client.post(
            "/api/v1/notes",
            json={
                "entity_type": "journal_voucher",
                "entity_id": str(v["id"]),
                "kind": "comment",
                "content": "公开单据备注：客户已签收",
            },
        )
        self.client.post(
            "/api/v1/notes",
            json={
                "entity_type": "journal_voucher",
                "entity_id": str(v["id"]),
                "kind": "note",
                "content": "绝密内部便签：不要打印出来",
            },
        )

        # 4. 未配置任何模板时，打印和导出必须被 422 拦截！
        no_tpl = self.client.get(f"/api/v1/gl/vouchers/{v['id']}/export", params={"format": "html"})
        self.assertEqual(no_tpl.status_code, 422)

        # 5. 一键导入参考模板（6 套：3 个单据/报表 × print/xlsx）
        seeded = self.client.post("/api/v1/templates/seed-defaults")
        self.assertEqual(seeded.status_code, 200)
        self.assertEqual(len(seeded.json()), 6)

        # 6. 导出 HTML：包含公司抬头与可打印 comment，绝不泄露内部 note
        html_resp = self.client.get(f"/api/v1/gl/vouchers/{v['id']}/export", params={"format": "html"})
        self.assertEqual(html_resp.status_code, 200)
        self.assertIn("Ledgerline Co., Ltd.", html_resp.text)
        self.assertIn("公开单据备注：客户已签收", html_resp.text)
        self.assertNotIn("绝密内部便签：不要打印出来", html_resp.text)

        # 7. 导出真实 PDF（WeasyPrint 生成有效 %PDF- 字节流）
        pdf_resp = self.client.get(f"/api/v1/gl/vouchers/{v['id']}/export", params={"format": "pdf"})
        self.assertEqual(pdf_resp.status_code, 200)
        self.assertEqual(pdf_resp.headers["content-type"], "application/pdf")
        self.assertTrue(pdf_resp.content.startswith(b"%PDF-"))

        # 8. 导出真实 Excel（含真实 =SUM 公式）
        xlsx_resp = self.client.get(
            "/api/v1/gl/reports/trial-balance/export",
            params={"from_date": "2026-03-01", "to_date": "2026-03-31", "format": "xlsx"},
        )
        self.assertEqual(xlsx_resp.status_code, 200)
        wb = load_workbook(BytesIO(xlsx_resp.content))
        ws = wb.active
        formulas = [
            cell.value
            for row in ws.iter_rows()
            for cell in row
            if isinstance(cell.value, str) and cell.value.startswith("=SUM(")
        ]
        self.assertGreaterEqual(len(formulas), 2)

        # 科目明细账导出 Excel
        al_resp = self.client.get(
            f"/api/v1/gl/reports/account-ledger/{cash}/export",
            params={"from_date": "2026-03-01", "to_date": "2026-03-31", "format": "xlsx"},
        )
        self.assertEqual(al_resp.status_code, 200)
        self.assertEqual(load_workbook(BytesIO(al_resp.content)).active.title, "Account Ledger")

        # 9. 默认模板完全可改、可克隆、可删除；删掉默认模板后再次打印即被 422 拦截
        self.assertEqual(
            self.client.patch(
                "/api/v1/templates/JV-PRINT-DEFAULT",
                json={"name": "我改过的默认凭证模板"},
            ).json()["name"],
            "我改过的默认凭证模板",
        )
        cloned = self.client.post(
            "/api/v1/templates/JV-PRINT-DEFAULT/clone",
            json={"new_code": "JV-PRINT-240", "new_name": "240x140 针打凭证"},
        )
        self.assertEqual(cloned.status_code, 201)
        self.assertEqual(self.client.delete("/api/v1/templates/JV-PRINT-DEFAULT").status_code, 204)
        self.assertEqual(
            self.client.get(f"/api/v1/gl/vouchers/{v['id']}/export", params={"format": "html"}).status_code,
            422,
        )
