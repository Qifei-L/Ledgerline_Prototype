"""V1 前端适配层基础设施：路径账套提取中间件、统一错误格式与分页响应头。

独立隔离于 app/compat_v1/，不污染 app/modules/*。
"""

from __future__ import annotations

import re
from typing import Any
from urllib.parse import unquote
import uuid

from fastapi import FastAPI, HTTPException, Request
from fastapi.responses import JSONResponse
from starlette.types import ASGIApp, Message, Receive, Scope, Send

from app.core.primitives import (
    AuthenticationError,
    ConflictError,
    DomainError,
    NotFoundError,
    PermissionDeniedError,
    ValidationError,
)

_BOOK_PATH_RE = re.compile(r"^/api/v1/books/([^/]+)(?:/|$)")
_RESERVED_BOOK_SEGMENTS = {"restore"}
_UUID_NAMESPACE = uuid.UUID("7f3c8e2a-4c1b-4d9a-9f1e-1234567890ab")


def stable_uuid(kind: str, raw_id: str | int) -> str:
    """将后端自增 ID 或编码稳定映射为标准 UUID 字符串，满足 V1 前端 Schema 预期。"""
    return str(uuid.uuid5(_UUID_NAMESPACE, f"{kind}:{raw_id}"))


class V1CompatMiddleware:
    """
    轻量 ASGI 中间件：
    1. 将 `/api/v1/books/{code}/...` 路径中的账套码注入为 `X-Book-Code` 请求头，
       使核心 IAM Multi-Book RBAC 无感知生效；
    2. 暴露 `X-Total-Count` / `X-Next-Offset` / `Content-Disposition` 响应头给浏览器 CORS。
    """

    def __init__(self, app: ASGIApp) -> None:
        self.app = app

    async def __call__(self, scope: Scope, receive: Receive, send: Send) -> None:
        if scope["type"] != "http":
            await self.app(scope, receive, send)
            return

        path: str = scope.get("path", "")
        match = _BOOK_PATH_RE.match(path)
        if match:
            seg = unquote(match.group(1))
            if seg not in _RESERVED_BOOK_SEGMENTS:
                headers = list(scope.get("headers") or [])
                has_book_hdr = any(k.lower() == b"x-book-code" for k, _ in headers)
                if not has_book_hdr:
                    headers.append((b"x-book-code", seg.encode("utf-8")))
                    scope = dict(scope)
                    scope["headers"] = headers

        async def send_wrapper(message: Message) -> None:
            if message["type"] == "http.response.start":
                resp_headers = list(message.get("headers") or [])
                expose_val = b"X-Total-Count, X-Next-Offset, Content-Disposition, ETag"
                found = False
                for idx, (k, v) in enumerate(resp_headers):
                    if k.lower() == b"access-control-expose-headers":
                        resp_headers[idx] = (k, v + b", " + expose_val)
                        found = True
                        break
                if not found:
                    resp_headers.append((b"access-control-expose-headers", expose_val))
                message = dict(message)
                message["headers"] = resp_headers
            await send(message)

        await self.app(scope, receive, send_wrapper)


def _error_kind(exc: DomainError) -> tuple[str, str]:
    if isinstance(exc, AuthenticationError):
        return "auth", "unauthenticated"
    if isinstance(exc, PermissionDeniedError):
        return "forbidden", "permission_denied"
    if isinstance(exc, NotFoundError):
        return "not_found", "not_found"
    if isinstance(exc, ConflictError):
        return "conflict", "conflict"
    if isinstance(exc, ValidationError):
        return "validation", "validation_error"
    return "domain", "domain_error"


def install_v1_error_handlers(app: FastAPI) -> None:
    """
    同时输出 `detail`（兼容 Python 原生测试）与 `message/kind/code`（兼容 V1 前端 client.ts）。
    """

    @app.exception_handler(DomainError)
    def handle_domain_error_v1(_request: Request, exc: DomainError) -> JSONResponse:
        kind, code = _error_kind(exc)
        return JSONResponse(
            status_code=exc.status_code,
            content={
                "detail": exc.message,
                "message": exc.message,
                "kind": kind,
                "code": code,
            },
        )

    @app.exception_handler(HTTPException)
    def handle_http_error_v1(_request: Request, exc: HTTPException) -> JSONResponse:
        msg = exc.detail if isinstance(exc.detail, str) else str(exc.detail)
        return JSONResponse(
            status_code=exc.status_code,
            content={
                "detail": exc.detail,
                "message": msg,
                "kind": "http",
                "code": f"http_{exc.status_code}",
            },
        )


def paged_json_response(
    items: list[Any],
    *,
    offset: int,
    limit: int,
    total: int,
) -> JSONResponse:
    """按 V1 前端 `requestPage` 协议返回数组 JSON + `X-Total-Count` / `X-Next-Offset`。"""
    headers: dict[str, str] = {"X-Total-Count": str(total)}
    next_off = offset + len(items)
    if next_off < total:
        headers["X-Next-Offset"] = str(next_off)
    return JSONResponse(content=items, headers=headers)
