from __future__ import annotations

from collections.abc import AsyncIterator
from contextlib import asynccontextmanager
import os

from fastapi import FastAPI, Request
from fastapi.middleware.cors import CORSMiddleware
from fastapi.responses import JSONResponse

from app.core.primitives import DomainError
from app.infra.db import Base, engine
import app.modules.bank.models  # noqa: F401  确保银行 ORM 模型注册到 Base.metadata
from app.modules.bank import register_bank_gl_guards
from app.modules.bank.router import router as bank_router
from app.modules.tax import register_tax_gl_guards
import app.modules.tax.models  # noqa: F401  确保税务 ORM 模型注册到 Base.metadata
from app.modules.tax.router import router as tax_router
from app.modules.inventory import register_inventory_guards
import app.modules.inventory.models  # noqa: F401  确保存货 ORM 模型注册到 Base.metadata
from app.modules.inventory.router import router as inventory_router
from app.modules.assets import register_assets_guards
import app.modules.assets.models  # noqa: F401  确保固定资产 ORM 模型注册到 Base.metadata
from app.modules.assets.router import router as assets_router
from app.modules.payables import register_payables_guards
import app.modules.payables.models  # noqa: F401  确保应付 ORM 模型注册到 Base.metadata
from app.modules.payables.router import router as payables_router
import app.modules.purchases.models  # noqa: F401  确保采购 ORM 模型注册到 Base.metadata
from app.modules.purchases.router import router as purchases_router
from app.modules.receivables import register_receivables_guards
import app.modules.receivables.models  # noqa: F401  确保应收 ORM 模型注册到 Base.metadata
from app.modules.receivables.router import router as receivables_router
import app.modules.sales.models  # noqa: F401  确保销售 ORM 模型注册到 Base.metadata
from app.modules.sales.router import router as sales_router
import app.modules.journals.models  # noqa: F401  确保跨子账日记账 ORM 模型注册到 Base.metadata
from app.modules.journals.router import router as journals_router
from app.modules.reporting import register_reporting_template_contracts
import app.modules.reporting.models  # noqa: F401  确保报表定义 ORM 模型注册到 Base.metadata
from app.modules.reporting.router import router as reporting_router
from app.modules.foundation import register_change_log_listeners
import app.modules.foundation.models  # noqa: F401  确保基础资料 ORM 模型注册到 Base.metadata
from app.modules.foundation.router import router as foundation_router
from app.modules.gateway.router import router as gateway_router
from app.modules.gl import register_gl_template_contracts
import app.modules.gl.models  # noqa: F401  确保总账 ORM 模型注册到 Base.metadata
from app.modules.gl.router import router as gl_router
from app.modules.iam import register_iam_auth_hooks
import app.modules.iam.models  # noqa: F401  确保 IAM ORM 模型注册到 Base.metadata
from app.modules.iam.router import router as iam_router
from app.modules.notifications import register_event_listeners
import app.modules.notifications.models  # noqa: F401  确保通知 ORM 模型注册到 Base.metadata
from app.modules.notifications.router import router as notifications_router

_DEFAULT_CORS_ORIGINS = "http://localhost:5173,http://localhost:3000,http://127.0.0.1:5173"

# 注册跨模块单向钩子与事件监听器（零循环依赖）
register_event_listeners()
register_change_log_listeners()
register_gl_template_contracts()
register_reporting_template_contracts()
register_iam_auth_hooks()
register_bank_gl_guards()
register_tax_gl_guards()
register_inventory_guards()
register_assets_guards()
register_payables_guards()
register_receivables_guards()


@asynccontextmanager
async def lifespan(_app: FastAPI) -> AsyncIterator[None]:
    Base.metadata.create_all(bind=engine)
    yield


app = FastAPI(title="Ledgerline API", version="0.1.0", lifespan=lifespan)

_cors_origins = [
    origin.strip()
    for origin in os.getenv("LEDGERLINE_CORS_ORIGINS", _DEFAULT_CORS_ORIGINS).split(",")
    if origin.strip()
]
app.add_middleware(
    CORSMiddleware,
    allow_origins=_cors_origins,
    allow_credentials=True,
    allow_methods=["*"],
    allow_headers=["*"],
)


@app.exception_handler(DomainError)
def handle_domain_error(_request: Request, exc: DomainError) -> JSONResponse:
    return JSONResponse(status_code=exc.status_code, content={"detail": exc.message})


@app.get("/health")
def health() -> dict[str, str]:
    return {"status": "ok"}


app.include_router(foundation_router)
app.include_router(gl_router)
app.include_router(bank_router)
app.include_router(tax_router)
app.include_router(inventory_router)
app.include_router(assets_router)
app.include_router(payables_router)
app.include_router(purchases_router)
app.include_router(receivables_router)
app.include_router(sales_router)
app.include_router(journals_router)
app.include_router(reporting_router)
app.include_router(notifications_router)
app.include_router(iam_router)
app.include_router(gateway_router)

# 独立可插拔 V1 前端适配层：日后拆除只需删掉 app/compat_v1/ 并移除以下两行
if os.getenv("LEDGERLINE_ENABLE_COMPAT_V1", "1") == "1":
    from app.compat_v1 import mount_v1_compat
    mount_v1_compat(app)
