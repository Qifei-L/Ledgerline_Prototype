"""Ledgerline V1 前端独立可插拔适配层 (`app/compat_v1/`)。

设计目标：
- 完全独立于核心五层 DAG 业务模块 (`app/modules/*`) 与数据库表结构；
- 在 `app/main.py` 中仅通过一行 `mount_v1_compat(app)` 挂载；
- 日后不再需要 V1 前端兼容时，只需删除 `app/compat_v1/` 目录并移除 `app/main.py` 中的挂载行即可彻底拆掉，零残留。
"""

from __future__ import annotations

from fastapi import FastAPI

from app.compat_v1.auth_books import router as auth_books_router
from app.compat_v1.gl_adapter import router as gl_adapter_router
from app.compat_v1.middleware import V1CompatMiddleware, install_v1_error_handlers
from app.compat_v1.reports_adapter import router as reports_adapter_router
from app.compat_v1.subledgers_adapter import router as subledgers_adapter_router


def mount_v1_compat(app: FastAPI) -> None:
    """一键挂载 V1 前端适配层（中间件 + 统一错误结构 + V1 路由）。"""
    app.add_middleware(V1CompatMiddleware)
    install_v1_error_handlers(app)
    app.include_router(auth_books_router)
    app.include_router(gl_adapter_router)
    app.include_router(reports_adapter_router)
    app.include_router(subledgers_adapter_router)


__all__ = ["mount_v1_compat"]
