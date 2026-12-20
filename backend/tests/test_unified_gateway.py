from __future__ import annotations

import os
import unittest

from fastapi.testclient import TestClient
from sqlalchemy import create_engine
from sqlalchemy.orm import sessionmaker
from sqlalchemy.pool import StaticPool

from app.infra.auth import Permission, create_access_token
from app.infra.db import Base, get_db
from app.main import app


class UnifiedGatewayTest(unittest.TestCase):
    """验证对齐 Rust 架构的 5 元工具统一网关：前端 AI 对话框与 MCP JSON-RPC 共用一套引擎与权限。"""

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

    def test_visible_tools_hide_write_for_readonly_caller(self) -> None:
        # solo owner 看到全部 5 个元工具
        r_rw = self.client.get("/api/v1/gateway/tools")
        self.assertEqual(r_rw.status_code, 200, r_rw.text)
        names_rw = [t["name"] for t in r_rw.json()["tools"]]
        self.assertEqual(
            names_rw,
            ["list_books", "get_skill", "find_api_operation", "call_api_read", "call_api_write"],
        )

        # read_only 外部 JWT 只看到 4 个只读元工具，隐藏 call_api_write
        os.environ["LEDGERLINE_AUTH_MODE"] = "external"
        jwt_ro = create_access_token(subject="auditor_1", permissions=["*"], read_only=True)
        r_ro = self.client.get("/api/v1/gateway/tools", headers={"Authorization": f"Bearer {jwt_ro}"})
        self.assertEqual(r_ro.status_code, 200, r_ro.text)
        names_ro = [t["name"] for t in r_ro.json()["tools"]]
        self.assertNotIn("call_api_write", names_ro)
        self.assertEqual(len(names_ro), 4)

    def test_find_api_operation_and_exclusion_guards(self) -> None:
        # 搜索凭证相关接口
        r_search = self.client.post(
            "/api/v1/gateway/execute",
            json={"tool": "find_api_operation", "arguments": {"query": "voucher"}},
        )
        self.assertEqual(r_search.status_code, 200, r_search.text)
        paths = [item["path"] for item in r_search.json()["items"]]
        self.assertTrue(any("/vouchers" in p for p in paths))

        # 精确查询某个接口返回完整 body_schema
        r_exact = self.client.post(
            "/api/v1/gateway/execute",
            json={"tool": "find_api_operation", "arguments": {"query": "POST /api/v1/notes"}},
        )
        self.assertEqual(r_exact.status_code, 200, r_exact.text)
        self.assertIn("exact", r_exact.json())
        self.assertIn("body_schema", r_exact.json()["exact"])

        # 高危控制面写路由被硬排除（即使 owner 调用也返回 403）
        r_blocked = self.client.post(
            "/api/v1/gateway/execute",
            json={
                "tool": "call_api_write",
                "arguments": {
                    "method": "PUT",
                    "path": "/api/v1/company",
                    "body": {"name": "Hacked"},
                    "confirm": False,
                },
            },
        )
        self.assertEqual(r_blocked.status_code, 403, r_blocked.text)

    def test_call_api_read_and_write_two_step_confirm_and_idempotency(self) -> None:
        # 1. call_api_read 进程内查询科目表
        r_read = self.client.post(
            "/api/v1/gateway/execute",
            json={"tool": "call_api_read", "arguments": {"method": "GET", "path": "/api/v1/gl/accounts"}},
        )
        self.assertEqual(r_read.status_code, 200, r_read.text)
        self.assertEqual(r_read.json()["actor"], "owner [ai_chat]")
        self.assertIsInstance(r_read.json()["data"], list)

        # 2. call_api_write 阶段一：confirm=false 返回预览与 cfm_... 令牌，不落库
        note_args = {
            "method": "POST",
            "path": "/api/v1/notes",
            "body": {
                "entity_type": "voucher",
                "entity_id": "101",
                "kind": "note",
                "content": "AI created note",
            },
            "confirm": False,
        }
        r_prev = self.client.post(
            "/api/v1/gateway/execute",
            json={"tool": "call_api_write", "arguments": note_args},
        )
        self.assertEqual(r_prev.status_code, 200, r_prev.text)
        prev = r_prev.json()
        self.assertEqual(prev["status"], "preview")
        self.assertTrue(prev["needs_confirmation"])
        token = prev["confirmation_token"]
        self.assertTrue(token.startswith("cfm_"))

        # 确认此时数据库里还没有备注
        self.assertEqual(self.client.get("/api/v1/notes?entity_type=voucher&entity_id=101").json(), [])

        # 3. 篡改参数提交确认 -> 被指纹校验拒绝 (422)
        tampered = {
            **note_args,
            "body": {**note_args["body"], "content": "Tampered!"},
            "confirm": True,
            "confirmation_token": token,
        }
        r_tamper = self.client.post(
            "/api/v1/gateway/execute",
            json={"tool": "call_api_write", "arguments": tampered},
        )
        self.assertEqual(r_tamper.status_code, 422)

        # 4. 原参数 + 令牌确认 -> 进程内执行落库
        confirmed = {**note_args, "confirm": True, "confirmation_token": token}
        r_exec = self.client.post(
            "/api/v1/gateway/execute",
            json={"tool": "call_api_write", "arguments": confirmed},
        )
        self.assertEqual(r_exec.status_code, 200, r_exec.text)
        self.assertEqual(r_exec.json()["status"], "executed")
        self.assertFalse(r_exec.json()["idempotent_replay"])
        created_id = r_exec.json()["result"]["data"]["id"]

        # 5. 重复提交同一确认令牌 -> 幂等回放，不重复写入
        r_replay = self.client.post(
            "/api/v1/gateway/execute",
            json={"tool": "call_api_write", "arguments": confirmed},
        )
        self.assertEqual(r_replay.status_code, 200, r_replay.text)
        self.assertEqual(r_replay.json()["status"], "already_posted")
        self.assertTrue(r_replay.json()["idempotent_replay"])
        self.assertEqual(r_replay.json()["result"]["data"]["id"], created_id)

        notes = self.client.get("/api/v1/notes?entity_type=voucher&entity_id=101").json()
        self.assertEqual(len(notes), 1)

    def test_gateway_enforces_caller_rbac_on_inprocess_call(self) -> None:
        os.environ["LEDGERLINE_AUTH_MODE"] = "external"
        # 仅拥有 gl_read 的用户，通过网关尝试写 notes 仍会被底层路由拦截 403
        jwt_viewer = create_access_token(
            subject="viewer_u",
            roles=["viewer"],
            permissions=[Permission.GL_READ.value],
        )
        headers = {"Authorization": f"Bearer {jwt_viewer}"}
        args = {
            "method": "POST",
            "path": "/api/v1/notes",
            "body": {"entity_type": "voucher", "entity_id": "9", "kind": "note", "content": "denied"},
            "confirm": False,
        }
        tok = self.client.post(
            "/api/v1/gateway/execute",
            headers=headers,
            json={"tool": "call_api_write", "arguments": args},
        ).json()["confirmation_token"]

        r_exec = self.client.post(
            "/api/v1/gateway/execute",
            headers=headers,
            json={"tool": "call_api_write", "arguments": {**args, "confirm": True, "confirmation_token": tok}},
        )
        self.assertEqual(r_exec.status_code, 403, r_exec.text)

    def test_mcp_jsonrpc_shares_same_engine(self) -> None:
        # initialize
        r_init = self.client.post(
            "/api/v1/gateway/mcp",
            json={"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {}},
        )
        self.assertEqual(r_init.status_code, 200, r_init.text)
        self.assertEqual(r_init.json()["result"]["serverInfo"]["name"], "ledgerline-mcp")

        # tools/list
        r_list = self.client.post(
            "/api/v1/gateway/mcp",
            json={"jsonrpc": "2.0", "id": 2, "method": "tools/list", "params": {}},
        )
        self.assertEqual(len(r_list.json()["result"]["tools"]), 5)

        # tools/call -> get_skill + call_api_read
        r_skill = self.client.post(
            "/api/v1/gateway/mcp",
            json={"jsonrpc": "2.0", "id": 3, "method": "tools/call", "params": {"name": "get_skill", "arguments": {}}},
        )
        self.assertFalse(r_skill.json()["result"]["isError"])
        self.assertTrue(len(r_skill.json()["result"]["structuredContent"]["skills"]) >= 2)

        r_read = self.client.post(
            "/api/v1/gateway/mcp",
            json={
                "jsonrpc": "2.0",
                "id": 4,
                "method": "tools/call",
                "params": {
                    "name": "call_api_read",
                    "arguments": {"method": "GET", "path": "/api/v1/gl/accounts"},
                },
            },
        )
        res = r_read.json()["result"]
        self.assertFalse(res["isError"])
        self.assertEqual(res["structuredContent"]["actor"], "owner [mcp]")


if __name__ == "__main__":
    unittest.main()
