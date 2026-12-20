"""端到端回归测试：验证独立可插拔 V1 前端适配层 (app/compat_v1/)。"""

from __future__ import annotations

import os
import tempfile
import unittest

from fastapi.testclient import TestClient

from app.infra.db import Base, engine
from app.main import app


class CompatV1EndToEndTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls) -> None:
        cls._tmp_backup_dir = tempfile.TemporaryDirectory()
        os.environ["LEDGERLINE_BACKUP_DIR"] = cls._tmp_backup_dir.name
        Base.metadata.drop_all(bind=engine)
        Base.metadata.create_all(bind=engine)
        cls.client = TestClient(app)

    @classmethod
    def tearDownClass(cls) -> None:
        cls._tmp_backup_dir.cleanup()

    def test_v1_full_frontend_boot_gl_reports_and_backup_flow(self) -> None:
        c = self.client

        # 1. Auth status -> register -> sign-in -> me & preferences
        r = c.get("/api/v1/auth/status")
        self.assertEqual(r.status_code, 200)
        self.assertEqual(r.json(), {"initialized": False})

        r = c.post(
            "/api/v1/auth/register",
            json={
                "email": "boss@ledgerline.local",
                "name": "Alice Boss",
                "password": "secretpassword123",
                "organization_name": "Ledgerline Trading Co.",
            },
        )
        self.assertEqual(r.status_code, 201, r.text)
        reg = r.json()
        self.assertIn("token", reg)
        self.assertEqual(reg["user"]["email"], "boss@ledgerline.local")
        self.assertEqual(reg["organization"]["name"], "Ledgerline Trading Co.")

        r = c.post(
            "/api/v1/auth/sign-in",
            json={"email": "boss@ledgerline.local", "password": "secretpassword123"},
        )
        self.assertEqual(r.status_code, 200, r.text)
        token = r.json()["token"]
        headers = {"Authorization": f"Bearer {token}"}

        r = c.get("/api/v1/me", headers=headers)
        self.assertEqual(r.status_code, 200)
        self.assertEqual(r.json()["user"]["service_admin"], True)

        r = c.patch("/api/v1/me/preferences", headers=headers, json={"theme": "dark"})
        self.assertEqual(r.status_code, 200)
        self.assertEqual(r.json()["theme"], "dark")

        # 2. Books, modules & company
        r = c.get("/api/v1/books", headers=headers)
        self.assertEqual(r.status_code, 200)
        books = r.json()
        self.assertTrue(any(b["code"] == "DEFAULT" for b in books))

        r = c.get("/api/v1/books/DEFAULT/settings/modules", headers=headers)
        self.assertEqual(r.status_code, 200)
        self.assertTrue(any(m["key"] == "inventory" and m["enabled"] for m in r.json()["modules"]))

        r = c.get("/api/v1/books/DEFAULT/settings/company", headers=headers)
        self.assertEqual(r.status_code, 200)
        self.assertEqual(r.json()["name"], "Ledgerline Trading Co.")

        # 3. Chart of Accounts (create + list + live balance)
        r = c.post(
            "/api/v1/books/DEFAULT/gl/accounts",
            headers=headers,
            json={
                "code": "10100",
                "name": "Cash USD",
                "class": "asset",
                "kind": None,
                "direct_posting": True,
                "only_currency": None,
                "valuation": None,
                "category_id": None,
            },
        )
        self.assertEqual(r.status_code, 201, r.text)
        cash_id = r.json()["id"]

        r = c.post(
            "/api/v1/books/DEFAULT/gl/accounts",
            headers=headers,
            json={
                "code": "40100",
                "name": "Product Sales",
                "class": "revenue",
                "kind": None,
                "direct_posting": True,
                "only_currency": None,
                "valuation": None,
                "category_id": None,
            },
        )
        self.assertEqual(r.status_code, 201, r.text)
        rev_id = r.json()["id"]

        # 4. Voucher draft -> save -> post -> paginated entries with X-Total-Count & X-Next-Offset
        r = c.post(
            "/api/v1/books/DEFAULT/gl/vouchers/drafts",
            headers=headers,
            json={"posting_date": "2026-05-10", "document_no": "JV-V1-001", "description": "V1 Opening Sale"},
        )
        self.assertEqual(r.status_code, 201, r.text)
        draft_id = r.json()["id"]

        r = c.put(
            f"/api/v1/books/DEFAULT/gl/vouchers/drafts/{draft_id}",
            headers=headers,
            json={
                "document_no": "JV-V1-001",
                "posting_date": "2026-05-10",
                "description": "V1 Opening Sale",
                "expected_version": 1,
                "lines": [
                    {"line_no": 1, "account_type": "gl", "account_id": cash_id, "description": "Cash in", "debit": "500.00", "credit": "0.00"},
                    {"line_no": 2, "account_type": "gl", "account_id": rev_id, "description": "Sales", "debit": "0.00", "credit": "500.00"},
                ],
            },
        )
        self.assertEqual(r.status_code, 200, r.text)

        r = c.post(f"/api/v1/books/DEFAULT/gl/vouchers/drafts/{draft_id}/post", headers=headers)
        self.assertEqual(r.status_code, 200, r.text)
        self.assertEqual(r.json()["line_count"], 2)

        # 分页协议验证：limit=1 时必须带 X-Total-Count=2 和 X-Next-Offset=1
        r = c.get("/api/v1/books/DEFAULT/gl/entries?offset=0&limit=1", headers=headers)
        self.assertEqual(r.status_code, 200, r.text)
        self.assertEqual(len(r.json()), 1)
        self.assertEqual(r.headers.get("X-Total-Count"), "2")
        self.assertEqual(r.headers.get("X-Next-Offset"), "1")

        # 验证科目表实时余额
        r = c.get("/api/v1/books/DEFAULT/gl/accounts", headers=headers)
        self.assertEqual(r.status_code, 200)
        acc_map = {a["code"]: a for a in r.json()}
        self.assertEqual(acc_map["10100"]["balance"], "500.00")
        self.assertEqual(acc_map["10100"]["has_entries"], True)

        # 5. V1 Reports (Statements, Trial Balance, Detail TB, COGS Split, Aging, Tax Book + PDF/XLSX)
        r = c.get(
            "/api/v1/books/DEFAULT/reports/statements/balance-sheet?to=2026-05-31",
            headers=headers,
        )
        self.assertEqual(r.status_code, 200, r.text)
        self.assertEqual(r.json()["kind"], "balance-sheet")
        self.assertTrue(len(r.json()["rows"]) > 0)

        r = c.get(
            "/api/v1/books/DEFAULT/reports/statements/profit-and-loss/xlsx?from=2026-05-01&to=2026-05-31",
            headers=headers,
        )
        self.assertEqual(r.status_code, 200, r.text)
        self.assertIn("spreadsheetml", r.headers.get("content-type", ""))

        r = c.get(
            "/api/v1/books/DEFAULT/reports/trial-balance?from=2026-05-01&to=2026-05-31",
            headers=headers,
        )
        self.assertEqual(r.status_code, 200, r.text)
        self.assertTrue(any(ln["no"] == "10100" for ln in r.json()["lines"]))

        r = c.get(
            "/api/v1/books/DEFAULT/reports/detail-trial-balance?from=2026-05-01&to=2026-05-31",
            headers=headers,
        )
        self.assertEqual(r.status_code, 200, r.text)
        self.assertEqual(r.json()["total_debit"], "500.00")
        self.assertEqual(r.json()["total_credit"], "500.00")

        r = c.get(
            "/api/v1/books/DEFAULT/reports/sales/cogs-split?from=2026-05-01&to=2026-05-31",
            headers=headers,
        )
        self.assertEqual(r.status_code, 200, r.text)
        self.assertIn("gl_reconciliation", r.json())
        self.assertIn("totals", r.json())

        r = c.get("/api/v1/books/DEFAULT/customers/aging?as_of=2026-05-31", headers=headers)
        self.assertEqual(r.status_code, 200, r.text)
        self.assertEqual(r.json()["kind"], "customer")

        r = c.get("/api/v1/books/DEFAULT/reports/tax/sales-book?from=2026-05-01&to=2026-05-31", headers=headers)
        self.assertEqual(r.status_code, 200, r.text)

        # 6. Backup download + list
        r = c.get("/api/v1/books/DEFAULT/backup", headers=headers)
        self.assertEqual(r.status_code, 200, r.text)
        self.assertEqual(r.content[:2], b"\x1f\x8b")  # gzip magic header

        r = c.get("/api/v1/books/DEFAULT/backups", headers=headers)
        self.assertEqual(r.status_code, 200)
        self.assertGreaterEqual(len(r.json()), 1)

        # 7. Error format verification (must contain both detail & message/kind/code)
        r = c.get("/api/v1/books/DEFAULT/gl/accounts/999999", headers=headers)
        self.assertEqual(r.status_code, 404)
        err = r.json()
        self.assertIn("detail", err)
        self.assertIn("message", err)
        self.assertEqual(err["kind"], "not_found")


if __name__ == "__main__":
    unittest.main()
