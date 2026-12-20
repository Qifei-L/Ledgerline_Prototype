from __future__ import annotations

import base64
from collections.abc import Callable
from datetime import datetime, timedelta, timezone
from enum import StrEnum
import hashlib
import hmac
import json
import os
import secrets
from typing import Any

from fastapi import Depends, Request
from pydantic import BaseModel, Field
from sqlalchemy.orm import Session

from app.core.primitives import AuthenticationError, PermissionDeniedError
from app.infra.db import get_db

# 供进程内网关（AI 对话框 / MCP）注入已认证身份的 ASGI scope 键（外部 HTTP 请求不可伪造）
INPROCESS_USER_SCOPE_KEY = "ledgerline_inprocess_user"


class AuthMode(StrEnum):
    SOLO = "solo"          # 个人自用 / 本地开发：无凭证时默认 owner，零摩擦
    LOCAL = "local"        # 私有化部署：本地用户表 + JWT + API Key
    EXTERNAL = "external"  # SaaS 批发嵌入：验签宿主平台签发的 JWT 或 API Key


class ClientType(StrEnum):
    WEB = "web"
    API_KEY = "api_key"
    AI_CHAT = "ai_chat"
    MCP = "mcp"
    SYSTEM = "system"


class ActionCategory(StrEnum):
    """对齐 Rust control::rules::ActionCategory，用于只读 Token 约束与审计分类。"""

    READ = "read"
    POST = "post"
    CONFIGURE = "configure"
    MANAGE = "manage"


class Permission(StrEnum):
    """对齐 Rust control::permissions::Permission 的细粒度业务权限码。"""

    GL_READ = "gl_read"
    GL_POST = "gl_post"
    GL_SETUP = "gl_setup"
    BANK_READ = "bank_read"
    BANK_POST = "bank_post"
    TAX_READ = "tax_read"
    TAX_POST = "tax_post"
    INVENTORY_READ = "inventory_read"
    INVENTORY_POST = "inventory_post"
    FA_READ = "fa_read"
    FA_POST = "fa_post"
    AP_READ = "ap_read"
    AP_POST = "ap_post"
    AR_READ = "ar_read"
    AR_POST = "ar_post"
    PURCHASE_READ = "purchase_read"
    PURCHASE_POST = "purchase_post"
    SALES_READ = "sales_read"
    SALES_POST = "sales_post"
    REPORTS_READ = "reports_read"
    AUDIT_READ = "audit_read"
    BOOK_SETTINGS = "book_settings"
    BOOK_MEMBERS = "book_members"
    TEMPLATE_READ = "template_read"
    TEMPLATE_WRITE = "template_write"
    NOTES_WRITE = "notes_write"
    ATTACHMENTS_WRITE = "attachments_write"

    def category(self) -> ActionCategory:
        if self in (
            Permission.GL_READ,
            Permission.BANK_READ,
            Permission.TAX_READ,
            Permission.INVENTORY_READ,
            Permission.FA_READ,
            Permission.AP_READ,
            Permission.AR_READ,
            Permission.PURCHASE_READ,
            Permission.SALES_READ,
            Permission.REPORTS_READ,
            Permission.AUDIT_READ,
            Permission.TEMPLATE_READ,
        ):
            return ActionCategory.READ
        if self in (
            Permission.GL_POST,
            Permission.BANK_POST,
            Permission.TAX_POST,
            Permission.INVENTORY_POST,
            Permission.FA_POST,
            Permission.AP_POST,
            Permission.AR_POST,
            Permission.PURCHASE_POST,
            Permission.SALES_POST,
            Permission.NOTES_WRITE,
            Permission.ATTACHMENTS_WRITE,
        ):
            return ActionCategory.POST
        if self in (
            Permission.GL_SETUP,
            Permission.BOOK_SETTINGS,
            Permission.TEMPLATE_WRITE,
        ):
            return ActionCategory.CONFIGURE
        return ActionCategory.MANAGE

    def is_read_only(self) -> bool:
        return self.category() == ActionCategory.READ


def permission_is_read_only(perm: str) -> bool:
    try:
        return Permission(perm).is_read_only()
    except ValueError:
        return perm.endswith("_read") or perm.endswith(":read")


class CurrentUser(BaseModel):
    """全系统统一身份上下文：Web REST API、前端 AI 对话框、MCP 工具共用同一套身份与权限校验。"""

    user_id: str
    display_name: str = ""
    roles: list[str] = Field(default_factory=list)
    permissions: list[str] = Field(default_factory=list)
    auth_mode: str = AuthMode.SOLO.value
    client_type: ClientType = ClientType.WEB
    read_only: bool = False
    api_key_id: int | None = None
    book_code: str = "DEFAULT"

    def effective_actor(self) -> str:
        """用于 Change Log 与过账记录的操作人标识（对齐 Rust via_prefix，区分人工与 AI/MCP 通道）。"""
        if self.client_type in (ClientType.AI_CHAT, ClientType.MCP):
            return f"{self.user_id} [{self.client_type.value}]"
        return self.user_id

    def narrow_for_agent(
        self,
        allowed_scopes: list[str] | None = None,
        *,
        client_type: ClientType = ClientType.AI_CHAT,
        read_only: bool | None = None,
    ) -> CurrentUser:
        """
        供前端 AI 对话框或 MCP 派生受限上下文：
        - allowed_scopes 若提供，仅保留当前用户已拥有的权限交集，AI 永远无法越权提权；
        - read_only 只能从 False 收紧为 True，不能从 True 放开为 False。
        """
        if allowed_scopes is None:
            narrowed_perms = list(self.permissions)
        else:
            narrowed_perms = [p for p in allowed_scopes if has_permission(self, p)]
        effective_ro = self.read_only or bool(read_only)
        return self.model_copy(
            update={
                "permissions": narrowed_perms,
                "client_type": client_type,
                "read_only": effective_ro,
            }
        )


# --- 密码哈希（Python 标准库 scrypt，零外部依赖） ---


def hash_password(password: str) -> str:
    salt = secrets.token_bytes(16)
    dk = hashlib.scrypt(password.encode("utf-8"), salt=salt, n=16384, r=8, p=1, dklen=32)
    return f"scrypt${salt.hex()}${dk.hex()}"


def verify_password(password: str, stored: str) -> bool:
    try:
        algo, salt_hex, dk_hex = stored.split("$", 2)
        if algo != "scrypt":
            return False
        salt = bytes.fromhex(salt_hex)
        expected = bytes.fromhex(dk_hex)
        actual = hashlib.scrypt(password.encode("utf-8"), salt=salt, n=16384, r=8, p=1, dklen=32)
        return hmac.compare_digest(actual, expected)
    except Exception:
        return False


# --- 标准 HS256 JWT（RFC 7519，零外部依赖） ---


def _b64url_encode(raw: bytes) -> str:
    return base64.urlsafe_b64encode(raw).rstrip(b"=").decode("ascii")


def _b64url_decode(data: str) -> bytes:
    pad = "=" * (-len(data) % 4)
    return base64.urlsafe_b64decode((data + pad).encode("ascii"))


def _jwt_secret() -> bytes:
    return os.getenv("LEDGERLINE_JWT_SECRET", "ledgerline-dev-secret-change-in-prod").encode("utf-8")


def create_access_token(
    *,
    subject: str,
    display_name: str = "",
    roles: list[str] | None = None,
    permissions: list[str] | None = None,
    read_only: bool = False,
    expires_minutes: int = 60 * 24,
) -> str:
    now = datetime.now(timezone.utc)
    header = {"alg": "HS256", "typ": "JWT"}
    payload: dict[str, Any] = {
        "sub": subject,
        "name": display_name or subject,
        "roles": roles or [],
        "perms": permissions or [],
        "ro": read_only,
        "iat": int(now.timestamp()),
        "exp": int((now + timedelta(minutes=expires_minutes)).timestamp()),
    }
    h_b64 = _b64url_encode(json.dumps(header, separators=(",", ":")).encode("utf-8"))
    p_b64 = _b64url_encode(json.dumps(payload, separators=(",", ":")).encode("utf-8"))
    signing_input = f"{h_b64}.{p_b64}".encode("ascii")
    sig = hmac.new(_jwt_secret(), signing_input, hashlib.sha256).digest()
    return f"{h_b64}.{p_b64}.{_b64url_encode(sig)}"


def verify_access_token(token: str) -> dict[str, Any]:
    parts = token.split(".")
    if len(parts) != 3:
        raise AuthenticationError("无效的访问令牌格式")
    h_b64, p_b64, s_b64 = parts
    signing_input = f"{h_b64}.{p_b64}".encode("ascii")
    expected_sig = hmac.new(_jwt_secret(), signing_input, hashlib.sha256).digest()
    try:
        actual_sig = _b64url_decode(s_b64)
        if not hmac.compare_digest(expected_sig, actual_sig):
            raise AuthenticationError("访问令牌签名无效")
        payload = json.loads(_b64url_decode(p_b64).decode("utf-8"))
    except AuthenticationError:
        raise
    except Exception as exc:
        raise AuthenticationError("无法解析访问令牌") from exc

    exp = payload.get("exp")
    if exp is not None and int(exp) < int(datetime.now(timezone.utc).timestamp()):
        raise AuthenticationError("访问令牌已过期，请重新登录")
    if not payload.get("sub"):
        raise AuthenticationError("访问令牌缺少用户标识 sub")
    return payload


# --- 权限匹配与统一校验（REST API / AI 对话框 / MCP 共用） ---


def has_permission(user: CurrentUser, required: str | Permission) -> bool:
    """
    统一权限判定（对齐 Rust control::rules::may_perform）：
    1. 若 user.read_only 为 True，任何非只读权限一律拒绝；
    2. 支持精确匹配（gl_post）、前缀通配（gl_* / gl:*）、后缀通配（*_read / *:read）与全局通配（*）。
    """
    req = required.value if isinstance(required, Permission) else str(required)
    if user.read_only and not permission_is_read_only(req):
        return False

    for perm in user.permissions:
        if perm == "*" or perm == req:
            return True
        if perm.endswith("*") and req.startswith(perm[:-1]):
            return True
        if perm.startswith("*") and req.endswith(perm[1:]):
            return True
    return False


def check_permission(user: CurrentUser, required: str | Permission) -> CurrentUser:
    """框架无关权限守卫：FastAPI 路由、前端 AI 对话框、MCP 网关统一调用此函数。"""
    req = required.value if isinstance(required, Permission) else str(required)
    if not has_permission(user, req):
        raise PermissionDeniedError(
            f"当前身份 {user.effective_actor()} 缺少权限 {req}"
        )
    return user


# --- 控制反转钩子：iam 模块在启动时单向注册，保证 infra 零反向依赖 ---


UserResolver = Callable[[Session, str, ClientType, str | None], CurrentUser | None]
ApiKeyResolver = Callable[[Session, str, ClientType | None, str | None], CurrentUser | None]
RolePermResolver = Callable[[Session, list[str]], list[str]]

_user_resolver: UserResolver | None = None
_api_key_resolver: ApiKeyResolver | None = None
_role_perm_resolver: RolePermResolver | None = None


def register_iam_resolvers(
    *,
    user_resolver: UserResolver,
    api_key_resolver: ApiKeyResolver,
    role_perm_resolver: RolePermResolver,
) -> None:
    global _user_resolver, _api_key_resolver, _role_perm_resolver
    _user_resolver = user_resolver
    _api_key_resolver = api_key_resolver
    _role_perm_resolver = role_perm_resolver


def get_auth_mode() -> AuthMode:
    raw = os.getenv("LEDGERLINE_AUTH_MODE", AuthMode.SOLO.value).strip().lower()
    try:
        return AuthMode(raw)
    except ValueError:
        return AuthMode.SOLO


def _parse_client_type(raw: str | None, default: ClientType) -> ClientType:
    if not raw:
        return default
    try:
        return ClientType(raw.strip().lower())
    except ValueError:
        return default


def resolve_user_from_api_key(
    db: Session,
    raw_key: str,
    *,
    client_type: ClientType | None = None,
    book_code: str | None = None,
) -> CurrentUser:
    """供 HTTP 中间件与独立 MCP Server 进程共用的 API Key 鉴权入口。"""
    if _api_key_resolver is None:
        raise AuthenticationError("IAM API Key 解析器未初始化")
    user = _api_key_resolver(db, raw_key, client_type, book_code)
    if user is None:
        raise AuthenticationError("无效或已吊销的 API Key")
    return user


def get_current_user(request: Request, db: Session = Depends(get_db)) -> CurrentUser:
    # 0. 进程内网关调用（AI 对话框 / MCP 通过 ASGI 注入的已验证身份）
    inproc = request.scope.get(INPROCESS_USER_SCOPE_KEY)
    if isinstance(inproc, CurrentUser):
        return inproc

    mode = get_auth_mode()
    header_client = request.headers.get("X-Client-Type")
    raw_book = (request.headers.get("X-Book-Code") or "").strip().upper()
    req_book: str | None = raw_book or None

    # 1. 优先识别 API Key（X-API-Key 或 Bearer llk_...）：在所有模式均生效，适配 MCP 与自动化脚本
    api_key = request.headers.get("X-API-Key")
    auth_header = request.headers.get("Authorization", "")
    bearer_token: str | None = None
    if auth_header.lower().startswith("bearer "):
        candidate = auth_header[7:].strip()
        if candidate.startswith("llk_"):
            api_key = candidate
        else:
            bearer_token = candidate

    if api_key:
        explicit_client = _parse_client_type(header_client, ClientType.API_KEY) if header_client else None
        return resolve_user_from_api_key(db, api_key, client_type=explicit_client, book_code=req_book)

    # 2. Bearer JWT（local / external 模式，或 solo 模式下显式传入 token）
    if bearer_token:
        claims = verify_access_token(bearer_token)
        sub = str(claims["sub"])
        client_type = _parse_client_type(header_client, ClientType.WEB)
        token_ro = bool(claims.get("ro", False))

        if mode == AuthMode.EXTERNAL:
            roles = [str(r) for r in claims.get("roles", [])]
            perms = [str(p) for p in claims.get("perms", [])]
            if not perms and roles and _role_perm_resolver is not None:
                perms = _role_perm_resolver(db, roles)
            allowed_books = [str(b).upper() for b in claims.get("books", ["*"])]
            if req_book and "*" not in allowed_books and req_book not in allowed_books:
                raise PermissionDeniedError(f"当前身份无权访问账簿 {req_book}")
            return CurrentUser(
                user_id=sub,
                display_name=str(claims.get("name", sub)),
                roles=roles,
                permissions=perms,
                auth_mode=mode.value,
                client_type=client_type,
                read_only=token_ro,
                book_code=req_book or "DEFAULT",
            )

        if _user_resolver is not None:
            resolved = _user_resolver(db, sub, client_type, req_book)
            if resolved is not None:
                if token_ro and not resolved.read_only:
                    return resolved.model_copy(update={"read_only": True})
                return resolved
        raise AuthenticationError("用户不存在或已被停用")

    # 3. solo 模式下无凭证自动以本地 owner 身份运行（个人自用零摩擦）
    if mode == AuthMode.SOLO:
        client_type = _parse_client_type(header_client, ClientType.WEB)
        return CurrentUser(
            user_id=os.getenv("LEDGERLINE_SOLO_USER", "owner"),
            display_name="Local Owner",
            roles=["owner"],
            permissions=["*"],
            auth_mode=AuthMode.SOLO.value,
            client_type=client_type,
            read_only=False,
            book_code=req_book or "DEFAULT",
        )

    raise AuthenticationError("需要登录或提供有效的 API Key")


def require_permission(permission: str | Permission) -> Callable[..., CurrentUser]:
    """FastAPI 路由权限依赖：底层调用统一的 check_permission。"""

    def _dependency(user: CurrentUser = Depends(get_current_user)) -> CurrentUser:
        return check_permission(user, permission)

    return _dependency
