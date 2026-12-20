from __future__ import annotations

from decimal import Decimal
import gzip
import json
import os
from pathlib import Path
import tempfile
import unittest

from fastapi.testclient import TestClient

from app.infra.db import Base, SessionLocal, build_engine, get_db
from app.main import app


class P4ItemChargeBackupMultiBookTest(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory()
        self.db_path = Path(self._tmp.name) / "p4_test.db"
        self.backup_dir = Path(self._tmp.name) / "backups"
        self._old_backup_dir = os.environ.get("LEDGERLINE_BACKUP_DIR")
        self._old_auth_mode = os.environ.get("LEDGERLINE_AUTH_MODE")
        os.environ["LEDGERLINE_BACKUP_DIR"] = str(self.backup_dir)
        os.environ["LEDGERLINE_AUTH_MODE"] = "solo"

        self.engine = build_engine(f"sqlite:///{self.db_path}")
        Base.metadata.create_all(bind=self.engine)
        self._session_factory = SessionLocal
        self._session_factory.configure(bind=self.engine)

        def _override_db():
            db = self._session_factory()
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

    def tearDown(self) -> None:
        app.dependency_overrides.clear()
        self.engine.dispose()
        if self._old_backup_dir is None:
            os.environ.pop("LEDGERLINE_BACKUP_DIR", None)
        else:
            os.environ["LEDGERLINE_BACKUP_DIR"] = self._old_backup_dir
        if self._old_auth_mode is None:
            os.environ.pop("LEDGERLINE_AUTH_MODE", None)
        else:
            os.environ["LEDGERLINE_AUTH_MODE"] = self._old_auth_mode
        self._tmp.cleanup()

    def _must(self, resp, expected=(200, 201)):
        self.assertIn(resp.status_code, expected, f"{resp.request.method} {resp.request.url} -> {resp.status_code}: {resp.text}")
        return resp.json()

    def _setup_base_gl_and_inventory(self):
        self._must(self.client.put("/api/v1/gl/currencies", json={"code": "USD", "name": "US Dollar", "rounding_precision": "0.01"}))
        self._must(self.client.put("/api/v1/gl/setup", json={
            "lcy_code": "USD", "allow_posting_from": "2026-01-01", "allow_posting_to": "2026-12-31"
        }))
        def acct(code, name, ib, cat, dp=True):
            return self._must(self.client.post("/api/v1/gl/accounts", json={
                "code": code, "name": name, "account_type": "posting",
                "income_balance": ib, "category": cat, "direct_posting": dp
            }))["id"]

        self.acct_inv = acct("1400", "Inventory", "balance_sheet", "assets", dp=False)
        self.acct_inv_interim = acct("1410", "Inventory Interim", "balance_sheet", "assets", dp=False)
        self.acct_ap = acct("2100", "Accounts Payable", "balance_sheet", "liabilities", dp=False)
        self.acct_cogs = acct("5100", "COGS", "income_statement", "expense", dp=True)
        self.acct_adj = acct("5190", "Inventory Adj", "income_statement", "expense", dp=True)
        self.acct_exp = acct("6200", "General Expense", "income_statement", "expense", dp=True)
        self.acct_cash = acct("1000", "Cash", "balance_sheet", "assets", dp=True)

        self._must(self.client.post("/api/v1/uoms/seed"))
        self._must(self.client.post("/api/v1/inventory/locations", json={"code": "MAIN", "name": "Main Warehouse"}))
        self._must(self.client.put("/api/v1/inventory/posting-groups/GOODS", json={"code": "GOODS", "name": "Goods", "inventory_account_id": self.acct_inv, "cogs_account_id": self.acct_cogs, "adjustment_account_id": self.acct_adj}))
        self._must(self.client.put("/api/v1/inventory/posting-setups", json={
            "location_code": "MAIN",
            "inv_posting_group_code": "GOODS",
            "inventory_account_id": self.acct_inv,
            "inventory_interim_account_id": self.acct_inv_interim,
            "cogs_account_id": self.acct_cogs,
            "cogs_interim_account_id": self.acct_cogs,
            "inventory_adjmt_account_id": self.acct_adj,
        }))
        self._must(self.client.post("/api/v1/inventory/items", json={
            "code": "CAR-A", "name": "Sedan A", "item_type": "inventory",
            "base_uom_code": "PCS", "inv_posting_group_code": "GOODS",
            "costing_method": "fifo", "unit_cost": "100"
        }))
        self._must(self.client.put("/api/v1/payables/posting-groups/V-DOM", json={
            "code": "V-DOM", "name": "Domestic Vendors", "payables_account_id": self.acct_ap,
            "purchase_expense_account_id": self.acct_exp,
        }))
        self._must(self.client.post("/api/v1/payables/vendors", json={
            "code": "V-FWD", "name": "Cambodia Freight Forwarder", "vendor_posting_group_code": "V-DOM"
        }))

    def _gl_bal(self, acct_id: int) -> Decimal:
        tb = self._must(self.client.get("/api/v1/gl/reports/trial-balance?from_date=2026-01-01&to_date=2026-12-31"))
        for row in tb["rows"]:
            if row["account_id"] == acct_id:
                return Decimal(row["closing_balance"])
        return Decimal("0")

    def test_1_item_charge_credit_memo_and_one_click_correct(self) -> None:
        self._setup_base_gl_and_inventory()

        # 1. Purchase 10 units @ $100 = $1,000, then sell 4 units (6 on hand = $600, COGS = $400)
        in_res = self._must(self.client.post("/api/v1/inventory/journals/post", json={
            "posting_date": "2026-06-01", "entry_type": "purchase",
            "item_code": "CAR-A", "location_code": "MAIN",
            "quantity": "10", "unit_cost": "100", "offset_gl_account_id": self.acct_cash
        }))
        inbound_eno = in_res["ledger_entries"][0]["entry_no"]
        self._must(self.client.post("/api/v1/inventory/journals/post", json={
            "posting_date": "2026-06-02", "entry_type": "sale",
            "item_code": "CAR-A", "location_code": "MAIN",
            "quantity": "4", "offset_gl_account_id": self.acct_cogs
        }))
        self.assertEqual(self._gl_bal(self.acct_inv), Decimal("600.00"))
        self.assertEqual(self._gl_bal(self.acct_cogs), Decimal("400.00"))

        # 2. Purchase Invoice with item_charge +$500 -> Inv +$300 ($900), COGS +$200 ($600)
        pi1 = self._must(self.client.post("/api/v1/purchases/documents", json={
            "document_type": "invoice", "vendor_code": "V-FWD",
            "order_date": "2026-06-05", "posting_date": "2026-06-05", "due_date": "2026-07-05",
            "lines": [{
                "line_type": "item_charge", "item_code": "FREIGHT",
                "description": "Ocean Freight", "quantity": "1", "unit_cost": "500",
                "applies_to_item_entry_no": inbound_eno
            }]
        }))
        self._must(self.client.post(f"/api/v1/purchases/documents/{pi1['document_no']}/release"))
        self._must(self.client.post(f"/api/v1/purchases/documents/{pi1['document_no']}/post", json={"receive": False, "invoice": True}))
        self.assertEqual(self._gl_bal(self.acct_inv), Decimal("900.00"))
        self.assertEqual(self._gl_bal(self.acct_cogs), Decimal("600.00"))
        val1 = self._must(self.client.get("/api/v1/inventory/reports/valuation?as_of_date=2026-06-30"))
        self.assertTrue(all(r["tied"] for r in val1["gl_tie"]))

        # 3. Purchase Credit Memo partial reversal -$200 -> Inv -$120 ($780), COGS -$80 ($520)
        pcm = self._must(self.client.post("/api/v1/purchases/documents", json={
            "document_type": "credit_memo", "vendor_code": "V-FWD",
            "order_date": "2026-06-06", "posting_date": "2026-06-06", "due_date": "2026-06-06",
            "lines": [{
                "line_type": "item_charge", "item_code": "FREIGHT",
                "description": "Freight Overcharge Refund", "quantity": "1", "unit_cost": "200",
                "applies_to_item_entry_no": inbound_eno
            }]
        }))
        self._must(self.client.post(f"/api/v1/purchases/documents/{pcm['document_no']}/release"))
        self._must(self.client.post(f"/api/v1/purchases/documents/{pcm['document_no']}/post", json={"receive": False, "invoice": True}))
        self.assertEqual(self._gl_bal(self.acct_inv), Decimal("780.00"))
        self.assertEqual(self._gl_bal(self.acct_cogs), Decimal("520.00"))
        val2 = self._must(self.client.get("/api/v1/inventory/reports/valuation?as_of_date=2026-06-30"))
        self.assertTrue(all(r["tied"] for r in val2["gl_tie"]))

        # 4. Second Purchase Invoice (+$100 customs) -> One-click Correct restores exact $780 / $520
        pi2 = self._must(self.client.post("/api/v1/purchases/documents", json={
            "document_type": "invoice", "vendor_code": "V-FWD",
            "order_date": "2026-06-07", "posting_date": "2026-06-07", "due_date": "2026-07-07",
            "lines": [{
                "line_type": "item_charge", "item_code": "CUSTOMS",
                "description": "Customs Duty", "quantity": "1", "unit_cost": "100",
                "applies_to_item_entry_no": inbound_eno
            }]
        }))
        self._must(self.client.post(f"/api/v1/purchases/documents/{pi2['document_no']}/release"))
        pi2_post = self._must(self.client.post(f"/api/v1/purchases/documents/{pi2['document_no']}/post", json={"receive": False, "invoice": True}))
        inv2_no = pi2_post["posted_invoice_no"]
        self.assertEqual(self._gl_bal(self.acct_inv), Decimal("840.00"))
        self.assertEqual(self._gl_bal(self.acct_cogs), Decimal("560.00"))

        corr = self._must(self.client.post(f"/api/v1/purchases/invoices/{inv2_no}/correct", json={"reason": "Wrong customs amount"}))
        self.assertEqual(self._gl_bal(self.acct_inv), Decimal("780.00"))
        self.assertEqual(self._gl_bal(self.acct_cogs), Decimal("520.00"))
        self.assertEqual(corr["correction_draft"]["lines"][0]["applies_to_item_entry_no"], inbound_eno)
        val3 = self._must(self.client.get("/api/v1/inventory/reports/valuation?as_of_date=2026-06-30"))
        self.assertTrue(all(r["tied"] for r in val3["gl_tie"]))

        # 5. Over-reversal guard (cannot drive layer cost negative)
        bad = self.client.post("/api/v1/inventory/item-charges/post", json={
            "posting_date": "2026-06-08", "item_charge_code": "FREIGHT",
            "total_charge_amount": "-99999", "offset_gl_account_id": self.acct_ap,
            "target_inbound_entry_nos": [inbound_eno]
        })
        self.assertEqual(bad.status_code, 422, bad.text)

    def test_2_backup_and_restore_with_sha256_integrity(self) -> None:
        self._setup_base_gl_and_inventory()

        # Create & post a voucher before backup
        v1 = self._must(self.client.post("/api/v1/journals/vouchers", json={
            "batch_code": "GEN", "posting_date": "2026-06-10", "description": "Before Backup",
            "lines": [
                {"account_type": "gl_account", "gl_account_id": self.acct_exp, "amount": "250"},
                {"account_type": "gl_account", "gl_account_id": self.acct_cash, "amount": "-250"},
            ]
        }))
        self._must(self.client.post(f"/api/v1/journals/vouchers/{v1['voucher_no']}/post", json={}))
        self.assertEqual(self._gl_bal(self.acct_exp), Decimal("250.00"))

        # Take backup
        bkp = self._must(self.client.post("/api/v1/backups", json={"note": "Before risky batch"}))
        bid = bkp["backup_id"]
        self.assertGreater(bkp["row_count"], 5)
        self.assertEqual(len(bkp["payload_sha256"]), 64)

        # Download bytes
        dl = self.client.get(f"/api/v1/backups/{bid}/download")
        self.assertEqual(dl.status_code, 200)
        raw_archive = dl.content

        # Mutate database after backup
        v2 = self._must(self.client.post("/api/v1/journals/vouchers", json={
            "batch_code": "GEN", "posting_date": "2026-06-11", "description": "Accidental Mistake",
            "lines": [
                {"account_type": "gl_account", "gl_account_id": self.acct_exp, "amount": "999"},
                {"account_type": "gl_account", "gl_account_id": self.acct_cash, "amount": "-999"},
            ]
        }))
        self._must(self.client.post(f"/api/v1/journals/vouchers/{v2['voucher_no']}/post", json={}))
        self.assertEqual(self._gl_bal(self.acct_exp), Decimal("1249.00"))

        # Tampered archive must be rejected by SHA-256 check
        env = json.loads(gzip.decompress(raw_archive).decode("utf-8"))
        env["tables"]["gl_account"][0]["name"] = "TAMPERED"
        tampered = gzip.compress(json.dumps(env).encode("utf-8"))
        bad_up = self.client.post("/api/v1/backups/restore-upload", content=tampered)
        self.assertEqual(bad_up.status_code, 422, bad_up.text)
        self.assertEqual(self._gl_bal(self.acct_exp), Decimal("1249.00"))  # untouched!

        # Restore from saved backup (auto creates safety snapshot)
        res = self._must(self.client.post(f"/api/v1/backups/{bid}/restore", json={"create_safety_backup": True}))
        self.assertIsNotNone(res["safety_backup_id"])
        self.assertEqual(self._gl_bal(self.acct_exp), Decimal("250.00"))

        # Listing should now have both original + auto safety backup
        bkps = self._must(self.client.get("/api/v1/backups"))
        ids = {b["backup_id"] for b in bkps}
        self.assertIn(bid, ids)
        self.assertIn(res["safety_backup_id"], ids)

    def test_3_multi_book_rbac_users_and_api_keys(self) -> None:
        os.environ["LEDGERLINE_AUTH_MODE"] = "local"

        # Bootstrap owner & create alice (default global viewer)
        owner_tok = self._must(self.client.post("/api/v1/iam/bootstrap", json={
            "username": "owner", "password": "OwnerPassword123!"
        }))["access_token"]
        oh = {"Authorization": f"Bearer {owner_tok}"}

        alice = self._must(self.client.post("/api/v1/iam/users", headers=oh, json={
            "username": "alice", "password": "AlicePassword123!", "display_name": "Alice Accountant", "role_code": "viewer"
        }))
        alice_tok = self._must(self.client.post("/api/v1/iam/login", json={
            "username": "alice", "password": "AlicePassword123!"
        }))["access_token"]
        ah = {"Authorization": f"Bearer {alice_tok}"}

        # Create 3 books
        for code, name in [
            ("BOOK-AUTO", "Auto Dealer Co."),
            ("BOOK-HOLDING", "Holding Group"),
            ("BOOK-SECRET", "Confidential Entity"),
        ]:
            self._must(self.client.post("/api/v1/iam/books", headers=oh, json={"code": code, "name": name}))

        # Assign Alice: bookkeeper in BOOK-AUTO, read-only viewer in BOOK-HOLDING, no access to BOOK-SECRET
        self._must(self.client.put(
            f"/api/v1/iam/books/BOOK-AUTO/members/{alice['id']}",
            headers=oh,
            json={"role_code": "bookkeeper", "read_only": False},
        ))
        self._must(self.client.put(
            f"/api/v1/iam/books/BOOK-HOLDING/members/{alice['id']}",
            headers=oh,
            json={"role_code": "bookkeeper", "read_only": True},
        ))

        # Alice sees only her assigned books; owner sees all 3
        alice_books = [b["code"] for b in self._must(self.client.get("/api/v1/iam/books", headers=ah))]
        self.assertEqual(alice_books, ["BOOK-AUTO", "BOOK-HOLDING"])
        owner_books = [b["code"] for b in self._must(self.client.get("/api/v1/iam/books", headers=oh))]
        self.assertEqual(owner_books, ["BOOK-AUTO", "BOOK-HOLDING", "BOOK-SECRET"])

        # Alice in BOOK-AUTO: bookkeeper, read_only=False
        me_auto = self._must(self.client.get("/api/v1/iam/me", headers={**ah, "X-Book-Code": "BOOK-AUTO"}))
        self.assertEqual(me_auto["book_code"], "BOOK-AUTO")
        self.assertEqual(me_auto["roles"], ["bookkeeper"])
        self.assertFalse(me_auto["read_only"])

        # Alice in BOOK-HOLDING: read_only=True -> can read GL accounts, blocked from posting
        me_hold = self._must(self.client.get("/api/v1/iam/me", headers={**ah, "X-Book-Code": "BOOK-HOLDING"}))
        self.assertTrue(me_hold["read_only"])
        self.assertEqual(self.client.get("/api/v1/gl/accounts", headers={**ah, "X-Book-Code": "BOOK-HOLDING"}).status_code, 200)
        self.assertEqual(
            self.client.post("/api/v1/journals/vouchers", headers={**ah, "X-Book-Code": "BOOK-HOLDING"}, json={
                "batch_code": "GEN", "posting_date": "2026-06-15", "lines": []
            }).status_code,
            403,
        )

        # Alice in BOOK-SECRET: 403 Forbidden!
        self.assertEqual(
            self.client.get("/api/v1/iam/me", headers={**ah, "X-Book-Code": "BOOK-SECRET"}).status_code,
            403,
        )
        # Owner in BOOK-SECRET: 200 OK
        self.assertEqual(
            self.client.get("/api/v1/iam/me", headers={**oh, "X-Book-Code": "BOOK-SECRET"}).status_code,
            200,
        )

        # Book-scoped API Key: allowed on BOOK-AUTO, blocked on BOOK-HOLDING
        ak = self._must(self.client.post("/api/v1/iam/api-keys", headers=oh, json={
            "name": "Auto Book MCP Agent", "role_code": "bookkeeper", "book_codes": ["BOOK-AUTO"]
        }))
        raw_key = ak["raw_key"]
        self.assertEqual(
            self.client.get("/api/v1/iam/me", headers={"X-API-Key": raw_key, "X-Book-Code": "BOOK-AUTO"}).status_code,
            200,
        )
        self.assertEqual(
            self.client.get("/api/v1/iam/me", headers={"X-API-Key": raw_key, "X-Book-Code": "BOOK-HOLDING"}).status_code,
            403,
        )


if __name__ == "__main__":
    unittest.main()
