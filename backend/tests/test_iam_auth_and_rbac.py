from __future__ import annotations

import os
import unittest

from fastapi.testclient import TestClient
from sqlalchemy import create_engine
from sqlalchemy.orm import sessionmaker
from sqlalchemy.pool import StaticPool

from app.infra.auth import (
    ClientType,
    CurrentUser,
    Permission,
    create_access_token,
    has_permission,
)
from app.infra.db import Base, get_db
from app.main import app


class IamAuthAndRbacTest(unittest.TestCase):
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

    def tearDown(self) -> None:
        if self._orig_mode is None:
            os.environ.pop("LEDGERLINE_AUTH_MODE", None)
        else:
            os.environ["LEDGERLINE_AUTH_MODE"] = self._orig_mode
        app.dependency_overrides.clear()
        Base.metadata.drop_all(bind=self.engine)
        self.engine.dispose()

    def test_solo_mode_zero_friction(self) -> None:
        os.environ["LEDGERLINE_AUTH_MODE"] = "solo"
        r = self.client.get("/api/v1/iam/me")
        self.assertEqual(r.status_code, 200, r.text)
        body = r.json()
        self.assertEqual(body["auth_mode"], "solo")
        self.assertEqual(body["roles"], ["owner"])
        self.assertIn("*", body["permissions"])
        self.assertFalse(body["read_only"])

        # solo 模式下业务路由零摩擦通过
        r2 = self.client.get("/api/v1/gl/accounts")
        self.assertEqual(r2.status_code, 200, r2.text)

    def test_local_mode_bootstrap_login_and_rbac(self) -> None:
        os.environ["LEDGERLINE_AUTH_MODE"] = "local"

        # 未登录访问受保护路由 -> 401
        self.assertEqual(self.client.get("/api/v1/gl/accounts").status_code, 401)
        self.assertEqual(self.client.get("/api/v1/iam/me").status_code, 401)

        # 首次引导创建 owner
        r_boot = self.client.post(
            "/api/v1/iam/bootstrap",
            json={"username": "boss", "password": "secret-password", "display_name": "Boss"},
        )
        self.assertEqual(r_boot.status_code, 201, r_boot.text)
        owner_token = r_boot.json()["access_token"]
        owner_headers = {"Authorization": f"Bearer {owner_token}"}

        # 重复引导被拒绝 -> 409
        r_boot2 = self.client.post(
            "/api/v1/iam/bootstrap",
            json={"username": "other", "password": "secret-password"},
        )
        self.assertEqual(r_boot2.status_code, 409)

        # 创建 bookkeeper 和 viewer 用户
        r_bk = self.client.post(
            "/api/v1/iam/users",
            headers=owner_headers,
            json={"username": "alice", "password": "password123", "role_code": "bookkeeper"},
        )
        self.assertEqual(r_bk.status_code, 201, r_bk.text)
        r_vw = self.client.post(
            "/api/v1/iam/users",
            headers=owner_headers,
            json={"username": "bob", "password": "password123", "role_code": "viewer"},
        )
        self.assertEqual(r_vw.status_code, 201, r_vw.text)

        # bookkeeper 登录
        bk_token = self.client.post(
            "/api/v1/iam/login", json={"username": "alice", "password": "password123"}
        ).json()["access_token"]
        bk_headers = {"Authorization": f"Bearer {bk_token}"}

        # bookkeeper 可读科目、写备注，但无权改总账全局设置或管理用户
        self.assertEqual(self.client.get("/api/v1/gl/accounts", headers=bk_headers).status_code, 200)
        self.assertEqual(
            self.client.post(
                "/api/v1/notes",
                headers=bk_headers,
                json={"entity_type": "voucher", "entity_id": "1", "kind": "note", "content": "ok"},
            ).status_code,
            201,
        )
        self.assertEqual(
            self.client.put(
                "/api/v1/company",
                headers=bk_headers,
                json={"name": "Should Fail"},
            ).status_code,
            403,
        )
        self.assertEqual(self.client.get("/api/v1/iam/users", headers=bk_headers).status_code, 403)

        # viewer 登录：可读报表与审计日志，禁止写备注
        vw_token = self.client.post(
            "/api/v1/iam/login", json={"username": "bob", "password": "password123"}
        ).json()["access_token"]
        vw_headers = {"Authorization": f"Bearer {vw_token}"}
        self.assertEqual(self.client.get("/api/v1/change-log", headers=vw_headers).status_code, 200)
        self.assertEqual(
            self.client.post(
                "/api/v1/notes",
                headers=vw_headers,
                json={"entity_type": "voucher", "entity_id": "1", "kind": "note", "content": "no"},
            ).status_code,
            403,
        )

        # 系统预置角色同样允许编辑与删除
        r_upd = self.client.put(
            "/api/v1/iam/roles/viewer",
            headers=owner_headers,
            json={"code": "viewer", "name": "Custom Auditor", "permissions": ["gl_read", "audit_read"]},
        )
        self.assertEqual(r_upd.status_code, 200, r_upd.text)

    def test_external_saas_jwt_and_readonly_claim(self) -> None:
        os.environ["LEDGERLINE_AUTH_MODE"] = "external"

        # 无需本地用户表记录，直接信任宿主签发的 HS256 JWT
        jwt_rw = create_access_token(
            subject="saas_u_42",
            display_name="SaaS Accountant",
            roles=["bookkeeper"],
            permissions=[Permission.GL_READ.value, Permission.NOTES_WRITE.value],
        )
        r_me = self.client.get(
            "/api/v1/iam/me",
            headers={"Authorization": f"Bearer {jwt_rw}", "X-Client-Type": "ai_chat"},
        )
        self.assertEqual(r_me.status_code, 200, r_me.text)
        self.assertEqual(r_me.json()["effective_actor"], "saas_u_42 [ai_chat]")

        # 只读 JWT 即使带通配符 * 也禁止任何写入
        jwt_ro = create_access_token(
            subject="saas_ro",
            permissions=["*"],
            read_only=True,
        )
        self.assertEqual(
            self.client.get("/api/v1/gl/accounts", headers={"Authorization": f"Bearer {jwt_ro}"}).status_code,
            200,
        )
        self.assertEqual(
            self.client.post(
                "/api/v1/notes",
                headers={"Authorization": f"Bearer {jwt_ro}"},
                json={"entity_type": "voucher", "entity_id": "1", "kind": "note", "content": "blocked"},
            ).status_code,
            403,
        )

    def test_api_key_scopes_readonly_and_revocation(self) -> None:
        os.environ["LEDGERLINE_AUTH_MODE"] = "solo"
        # 创建只读 MCP API Key
        r_key = self.client.post(
            "/api/v1/iam/api-keys",
            json={
                "name": "Claude Desktop MCP",
                "scopes": ["*"],
                "client_type": "mcp",
                "read_only": True,
            },
        )
        self.assertEqual(r_key.status_code, 201, r_key.text)
        key_id = r_key.json()["id"]
        raw_key = r_key.json()["raw_key"]
        self.assertTrue(raw_key.startswith("llk_"))

        # 切到 local 模式，验证 API Key 鉴权与只读限制
        os.environ["LEDGERLINE_AUTH_MODE"] = "local"
        r_me = self.client.get("/api/v1/iam/me", headers={"X-API-Key": raw_key})
        self.assertEqual(r_me.status_code, 200, r_me.text)
        self.assertEqual(r_me.json()["effective_actor"], "owner [mcp]")
        self.assertTrue(r_me.json()["read_only"])

        # 只读 Key 允许读，拒绝写
        self.assertEqual(self.client.get("/api/v1/gl/accounts", headers={"X-API-Key": raw_key}).status_code, 200)
        self.assertEqual(
            self.client.post(
                "/api/v1/notes",
                headers={"X-API-Key": raw_key},
                json={"entity_type": "voucher", "entity_id": "1", "kind": "note", "content": "denied"},
            ).status_code,
            403,
        )

        # 吊销后返回 401
        os.environ["LEDGERLINE_AUTH_MODE"] = "solo"
        self.assertEqual(self.client.delete(f"/api/v1/iam/api-keys/{key_id}").status_code, 204)
        os.environ["LEDGERLINE_AUTH_MODE"] = "local"
        self.assertEqual(self.client.get("/api/v1/iam/me", headers={"X-API-Key": raw_key}).status_code, 401)

    def test_narrow_for_agent_cannot_escalate(self) -> None:
        user = CurrentUser(
            user_id="alice",
            roles=["bookkeeper"],
            permissions=[Permission.GL_READ.value, Permission.NOTES_WRITE.value],
            read_only=False,
        )
        narrowed = user.narrow_for_agent(
            [Permission.GL_READ.value, Permission.BOOK_MEMBERS.value],
            client_type=ClientType.AI_CHAT,
        )
        self.assertTrue(has_permission(narrowed, Permission.GL_READ))
        self.assertFalse(has_permission(narrowed, Permission.BOOK_MEMBERS))
        self.assertEqual(narrowed.effective_actor(), "alice [ai_chat]")

        # read_only=True 不能被放开为 False
        ro_user = user.model_copy(update={"read_only": True})
        still_ro = ro_user.narrow_for_agent(read_only=False)
        self.assertTrue(still_ro.read_only)
        self.assertFalse(has_permission(still_ro, Permission.NOTES_WRITE))


if __name__ == "__main__":
    unittest.main()
