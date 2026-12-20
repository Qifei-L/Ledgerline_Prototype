from __future__ import annotations

import json
import os
from typing import Any
from urllib.parse import quote

from fastapi import FastAPI
import httpx

from app.core.primitives import DomainError, PermissionDeniedError, ValidationError
from app.infra.auth import INPROCESS_USER_SCOPE_KEY, CurrentUser
from app.modules.gateway.catalog import (
    ApiCatalog,
    check_exclusion,
    normalize_api_path,
)
from app.modules.gateway.confirm import ConfirmationStore, VerifyOutcome

LIST_BOOKS = "list_books"
GET_SKILL = "get_skill"
FIND_API_OPERATION = "find_api_operation"
CALL_API_READ = "call_api_read"
CALL_API_WRITE = "call_api_write"

MAX_RESULT_CHARS = 24_000

# 内置会计操作指南（对齐 Rust apps/mcp/src/skills.rs，可通过 register_skill 动态扩展）
_SKILLS: dict[str, dict[str, str]] = {
    "gl_voucher_posting": {
        "title": "总账凭证录入与过账流程",
        "summary": "先通过 find_api_operation 查 POST /api/v1/gl/vouchers 与 /post，录入草稿后向用户展示分录借贷平衡，再经两阶段确认过账。",
        "content": (
            "1. 使用 call_api_read 查询科目表 GET /api/v1/gl/accounts 核对科目编码；\n"
            "2. 使用 call_api_write(confirm=false) 预览创建草稿凭证 POST /api/v1/gl/vouchers；\n"
            "3. 用户确认后以 confirm=true 与 confirmation_token 提交；\n"
            "4. 过账 POST /api/v1/gl/vouchers/{id}/post 属于高危写操作，必须向用户展示借贷合计后再确认。"
        ),
    },
    "template_design": {
        "title": "打印与 Excel 模板 AI 生成流程",
        "summary": "先读取数据契约，再用 preview-draft 试渲染，满意后再写入模板表。",
        "content": (
            "1. 使用 call_api_read 调用 GET /api/v1/templates/data-contracts 获取字段契约与样例数据；\n"
            "2. 使用 call_api_read 调用 POST /api/v1/templates/preview-draft 在不落库的情况下验证 Jinja2/JSON 模板；\n"
            "3. 验证通过后，使用 call_api_write 两阶段确认保存到 POST /api/v1/templates。"
        ),
    },
}


def register_skill(topic: str, *, title: str, summary: str, content: str) -> None:
    _SKILLS[topic.strip().lower()] = {
        "title": title,
        "summary": summary,
        "content": content,
    }


def visible_tool_definitions(user: CurrentUser) -> list[dict[str, Any]]:
    """
    对齐 Rust apps/mcp/src/dispatch.rs::visible_tool_definitions：
    - 前端 AI 对话框与 MCP Server 共用这 5 个元工具定义；
    - 当调用者为 read_only 时自动隐藏 call_api_write。
    """
    tools: list[dict[str, Any]] = [
        {
            "name": LIST_BOOKS,
            "title": "List Books",
            "description": "List accounting books accessible to the current caller.",
            "writes": False,
            "inputSchema": {"type": "object", "properties": {}, "additionalProperties": False},
        },
        {
            "name": GET_SKILL,
            "title": "Read Accounting Skill",
            "description": "List or read accounting and workflow playbooks. Omit topic to list all.",
            "writes": False,
            "inputSchema": {
                "type": "object",
                "properties": {"topic": {"type": "string"}},
                "additionalProperties": False,
            },
        },
        {
            "name": FIND_API_OPERATION,
            "title": "Find API Operation",
            "description": (
                "Search the live OpenAPI catalog (same API as the web app). "
                "Pass an exact 'METHOD /api/v1/...' string to inspect its full parameter and body schema."
            ),
            "writes": False,
            "inputSchema": {
                "type": "object",
                "properties": {
                    "query": {"type": "string", "default": ""},
                    "access": {"type": "string", "enum": ["read", "write"]},
                    "limit": {"type": "integer", "default": 20},
                    "offset": {"type": "integer", "default": 0},
                },
                "additionalProperties": False,
            },
        },
        {
            "name": CALL_API_READ,
            "title": "Call API (Read)",
            "description": (
                "Execute a read-only API operation (GET or safe preview POST) in-process "
                "using the caller's exact identity and permissions."
            ),
            "writes": False,
            "inputSchema": {
                "type": "object",
                "required": ["method", "path"],
                "properties": {
                    "method": {"type": "string", "default": "GET"},
                    "path": {"type": "string"},
                    "path_params": {"type": "object"},
                    "query": {"type": "object"},
                    "body": {"type": "object"},
                },
                "additionalProperties": False,
            },
        },
    ]

    if not user.read_only:
        tools.append(
            {
                "name": CALL_API_WRITE,
                "title": "Call API (Write, Confirmed)",
                "description": (
                    "Execute a write API operation (POST/PUT/PATCH/DELETE) in two steps. "
                    "First call with confirm=false to validate and get a 15-minute confirmation_token; "
                    "only after user approval, call again with confirm=true and that confirmation_token."
                ),
                "writes": True,
                "inputSchema": {
                    "type": "object",
                    "required": ["method", "path"],
                    "properties": {
                        "method": {"type": "string"},
                        "path": {"type": "string"},
                        "path_params": {"type": "object"},
                        "query": {"type": "object"},
                        "body": {"type": "object"},
                        "confirm": {"type": "boolean", "default": False},
                        "confirmation_token": {"type": "string"},
                    },
                    "additionalProperties": False,
                },
            }
        )

    return tools


class _InProcessUserASGIWrapper:
    """将已验证的 CurrentUser 注入 ASGI scope，实现进程内零网络开销复用 FastAPI 路由与权限守卫。"""

    def __init__(self, app: FastAPI, user: CurrentUser) -> None:
        self._app = app
        self._user = user

    async def __call__(self, scope: dict[str, Any], receive: Any, send: Any) -> None:
        injected_scope = dict(scope)
        injected_scope[INPROCESS_USER_SCOPE_KEY] = self._user
        await self._app(injected_scope, receive, send)


class GatewayDispatcher:
    """前端 AI 对话框与 MCP Server 共用的统一工具分发引擎。"""

    def __init__(self, confirmations: ConfirmationStore | None = None) -> None:
        self.confirmations = confirmations or ConfirmationStore()

    def _catalog(self, app: FastAPI) -> ApiCatalog:
        return ApiCatalog.from_openapi(app.openapi())

    @staticmethod
    def _build_url(
        template_path: str,
        path_params: dict[str, Any],
        query: dict[str, Any],
    ) -> str:
        url_path = template_path
        for key, value in path_params.items():
            url_path = url_path.replace("{" + key + "}", quote(str(value), safe=""))
        if "{" in url_path and "}" in url_path:
            raise ValidationError(f"路径 {template_path} 缺少必填路径参数，当前解析结果: {url_path}")
        if not query:
            return url_path
        pairs: list[str] = []
        for k, v in query.items():
            if v is None:
                continue
            if isinstance(v, list):
                for item in v:
                    pairs.append(f"{quote(str(k), safe='')}={quote(str(item), safe='')}")
            else:
                pairs.append(f"{quote(str(k), safe='')}={quote(str(v), safe='')}")
        return f"{url_path}?{'&'.join(pairs)}" if pairs else url_path

    async def _invoke_inprocess(
        self,
        app: FastAPI,
        user: CurrentUser,
        *,
        method: str,
        url: str,
        body: dict[str, Any] | None = None,
    ) -> dict[str, Any]:
        wrapped = _InProcessUserASGIWrapper(app, user)
        async with httpx.AsyncClient(app=wrapped, base_url="http://inprocess") as client:
            resp = await client.request(
                method=method,
                url=url,
                json=body if body is not None else None,
            )

        content_type = resp.headers.get("content-type", "")
        parsed: Any
        if resp.status_code == 204 or not resp.content:
            parsed = None
        elif "application/json" in content_type:
            parsed = resp.json()
        else:
            parsed = resp.text[:4000]

        if resp.status_code >= 400:
            detail = parsed.get("detail") if isinstance(parsed, dict) else str(parsed)
            raise DomainError(detail or f"API 调用失败 ({resp.status_code})", status_code=resp.status_code)

        serialized = json.dumps(parsed, ensure_ascii=False, default=str)
        truncated = False
        if len(serialized) > MAX_RESULT_CHARS:
            parsed = serialized[:MAX_RESULT_CHARS] + "... [truncated]"
            truncated = True

        return {
            "status_code": resp.status_code,
            "data": parsed,
            "truncated": truncated,
            "actor": user.effective_actor(),
        }

    async def execute(
        self,
        app: FastAPI,
        user: CurrentUser,
        tool_name: str,
        args: dict[str, Any] | None = None,
    ) -> dict[str, Any]:
        payload = args or {}

        if tool_name == LIST_BOOKS:
            book_code = os.getenv("LEDGERLINE_BOOK_CODE", "DEFAULT")
            return {
                "books": [
                    {
                        "code": book_code,
                        "name": os.getenv("LEDGERLINE_BOOK_NAME", "Primary Book"),
                        "roles": user.roles,
                        "read_only": user.read_only,
                    }
                ]
            }

        if tool_name == GET_SKILL:
            topic = str(payload.get("topic") or "").strip().lower()
            if not topic:
                return {
                    "skills": [
                        {"topic": k, "title": v["title"], "summary": v["summary"]}
                        for k, v in sorted(_SKILLS.items())
                    ]
                }
            skill = _SKILLS.get(topic)
            if skill is None:
                raise ValidationError(f"未找到指南 '{topic}'，可用主题: {', '.join(sorted(_SKILLS))}")
            return {"topic": topic, **skill}

        catalog = self._catalog(app)

        if tool_name == FIND_API_OPERATION:
            return catalog.search(
                query=str(payload.get("query") or ""),
                access=payload.get("access"),
                limit=min(max(int(payload.get("limit", 20)), 1), 100),
                offset=max(int(payload.get("offset", 0)), 0),
            )

        if tool_name == CALL_API_READ:
            method = str(payload.get("method") or "GET").strip().upper()
            raw_path = str(payload.get("path") or "").strip()
            if not raw_path:
                raise ValidationError("path 不能为空")
            excluded_reason = check_exclusion(method, raw_path)
            if excluded_reason is not None:
                raise PermissionDeniedError(
                    f"AI/MCP 网关禁止访问 {excluded_reason}，请在网页端操作"
                )
            matched = catalog.match_concrete(method, raw_path)
            if matched is None:
                raise ValidationError(f"未找到只读接口 {method} {normalize_api_path(raw_path)}")
            op, concrete_params = matched
            if op.access != "read":
                raise PermissionDeniedError(
                    f"{op.method} {op.path} 是写操作，请改用 {CALL_API_WRITE}"
                )
            merged_params = {**concrete_params, **(payload.get("path_params") or {})}
            url = self._build_url(op.path, merged_params, payload.get("query") or {})
            return await self._invoke_inprocess(
                app, user, method=op.method, url=url, body=payload.get("body")
            )

        if tool_name == CALL_API_WRITE:
            if user.read_only:
                raise PermissionDeniedError("当前只读令牌禁止执行任何写入操作")
            method = str(payload.get("method") or "").strip().upper()
            raw_path = str(payload.get("path") or "").strip()
            if not method or not raw_path:
                raise ValidationError("method 与 path 均为必填")
            excluded_reason = check_exclusion(method, raw_path)
            if excluded_reason is not None:
                raise PermissionDeniedError(
                    f"AI/MCP 网关禁止修改 {excluded_reason}，请在网页端操作"
                )
            matched = catalog.match_concrete(method, raw_path)
            if matched is None:
                raise ValidationError(f"未找到写接口 {method} {normalize_api_path(raw_path)}")
            op, concrete_params = matched
            if op.access != "write":
                raise ValidationError(f"{op.method} {op.path} 是只读接口，请使用 {CALL_API_READ}")

            merged_params = {**concrete_params, **(payload.get("path_params") or {})}
            url = self._build_url(op.path, merged_params, payload.get("query") or {})
            fp = self.confirmations.fingerprint(user.user_id, CALL_API_WRITE, payload)
            confirm = bool(payload.get("confirm", False))

            if not confirm:
                token = self.confirmations.issue(fp)
                return {
                    "status": "preview",
                    "needs_confirmation": True,
                    "confirmation_token": token,
                    "preview": {
                        "method": op.method,
                        "path": op.path,
                        "resolved_url": url,
                        "summary": op.summary,
                        "high_risk": op.high_risk,
                        "body": payload.get("body"),
                        "actor": user.effective_actor(),
                    },
                }

            token = str(payload.get("confirmation_token") or "").strip()
            if not token:
                raise ValidationError("confirm=true 时必须提供预览阶段返回的 confirmation_token")

            outcome, cached = self.confirmations.verify(token, fp)
            if outcome == VerifyOutcome.INVALID:
                raise ValidationError("confirmation_token 无效、已过期或与预览参数/调用者不匹配")
            if outcome == VerifyOutcome.ALREADY_POSTED:
                return {"status": "already_posted", "idempotent_replay": True, "result": cached}

            result = await self._invoke_inprocess(
                app, user, method=op.method, url=url, body=payload.get("body")
            )
            self.confirmations.record_posted(token, result)
            return {"status": "executed", "idempotent_replay": False, "result": result}

        raise ValidationError(f"未知网关工具: {tool_name}")


default_dispatcher = GatewayDispatcher()
