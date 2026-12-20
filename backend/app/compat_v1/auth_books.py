"""V1 前端适配层：认证、个人偏好、多账套、模块开关、公司资料、成员、备份与启动辅助端点。"""

from __future__ import annotations

from datetime import datetime, timezone
from typing import Any

from fastapi import APIRouter, Depends, Query, Request, Response, status
from pydantic import BaseModel, Field
from sqlalchemy import func, select
from sqlalchemy.orm import Session

from app.compat_v1 import prefs_store
from app.compat_v1.middleware import paged_json_response, stable_uuid
from app.core.primitives import AuthenticationError, NotFoundError, ValidationError
from app.infra.auth import (
    CurrentUser,
    Permission,
    create_access_token,
    get_current_user,
    hash_password,
    require_permission,
    verify_password,
)
from app.infra.db import get_db
from app.modules.foundation import audit as audit_svc
from app.modules.foundation import backup as backup_svc
from app.modules.foundation import company as company_svc
from app.modules.foundation import notes as notes_svc
from app.modules.foundation.schemas import CompanyInfoUpsert
from app.modules.iam import service as iam_service
from app.modules.iam.models import IamBook, IamUser
from app.modules.iam.schemas import (
    ApiKeyCreateIn,
    BookCreateIn,
    BookMemberUpsertIn,
    BookUpdateIn,
    BootstrapOwnerIn,
    UserCreateIn,
)

router = APIRouter(prefix="/api/v1", tags=["Compat V1 (Auth & Books)"])

_ALL_PERMS = [p.value for p in Permission]


def _default_org(db: Session) -> dict[str, Any]:
    try:
        info = company_svc.get_company_info(db)
        org_name = info.display_name or info.legal_name or "Ledgerline"
    except Exception:
        org_name = "Ledgerline"
    return {
        "id": stable_uuid("org", "default"),
        "name": org_name,
        "role": "owner",
        "slug": "default",
    }


def _iam_user_to_v1(u: IamUser) -> dict[str, Any]:
    return {
        "id": stable_uuid("user", u.id),
        "email": u.email or f"{u.username}@local",
        "name": u.display_name or u.username,
        "active": bool(u.is_active),
        "service_admin": u.role_code == "owner",
        "must_change_password": False,
    }


def _current_user_to_v1(db: Session, user: CurrentUser) -> dict[str, Any]:
    row = db.scalar(select(IamUser).where(IamUser.username == user.user_id))
    if row is not None:
        return _iam_user_to_v1(row)
    is_owner = "owner" in user.roles or "*" in user.permissions
    return {
        "id": stable_uuid("user", user.user_id),
        "email": f"{user.user_id}@local" if "@" not in user.user_id else user.user_id,
        "name": user.display_name or user.user_id,
        "active": True,
        "service_admin": is_owner,
        "must_change_password": False,
    }


def _ensure_default_book(db: Session) -> None:
    if db.get(IamBook, "DEFAULT") is None:
        db.add(IamBook(code="DEFAULT", name="Default Book", description="默认账套", is_active=True))
        db.commit()
    from app.modules.gl import service as gl_service
    from app.modules.gl.schemas import GlSetupUpsert
    try:
        gl_service.get_gl_setup(db)
    except NotFoundError:
        gl_service.upsert_gl_setup(db, GlSetupUpsert(lcy_code="USD"))


# --- 1. Auth ---


class V1SignInIn(BaseModel):
    email: str = Field(..., min_length=1)
    password: str = Field(..., min_length=1)


class V1RegisterIn(BaseModel):
    email: str = Field(..., min_length=1)
    name: str = Field(..., min_length=1)
    password: str = Field(..., min_length=6)
    organization_name: str | None = None


class V1ChangePasswordIn(BaseModel):
    current_password: str
    new_password: str = Field(..., min_length=6)


@router.get("/auth/status")
def v1_auth_status(db: Session = Depends(get_db)) -> dict[str, bool]:
    user_count = db.scalar(select(func.count()).select_from(IamUser)) or 0
    return {"initialized": user_count > 0}


@router.post("/auth/register", status_code=status.HTTP_201_CREATED)
def v1_register(payload: V1RegisterIn, db: Session = Depends(get_db)) -> dict[str, Any]:
    email_norm = payload.email.strip().lower()
    username = email_norm.split("@")[0] if "@" in email_norm else email_norm
    user_count = db.scalar(select(func.count()).select_from(IamUser)) or 0

    if payload.organization_name:
        org_n = payload.organization_name.strip()
        company_svc.upsert_company_info(
            db,
            CompanyInfoUpsert(legal_name=org_n, display_name=org_n),
        )

    if user_count == 0:
        tok = iam_service.bootstrap_owner(
            db,
            BootstrapOwnerIn(
                username=username,
                password=payload.password,
                display_name=payload.name.strip(),
                email=email_norm,
            ),
        )
        _ensure_default_book(db)
        user_row = db.scalar(select(IamUser).where(IamUser.username == username))
        assert user_row is not None
        org = _default_org(db)
        return {
            "token": tok.access_token,
            "user": _iam_user_to_v1(user_row),
            "organization_id": org["id"],
            "organization": org,
        }

    # 非首个用户：普通注册为 bookkeeper
    created = iam_service.create_user(
        db,
        UserCreateIn(
            username=username,
            display_name=payload.name.strip(),
            email=email_norm,
            password=payload.password,
            role_code="bookkeeper",
        ),
    )
    user_row = db.get(IamUser, created.id)
    assert user_row is not None
    token = create_access_token(
        subject=user_row.username,
        display_name=user_row.display_name,
        roles=[user_row.role_code],
        permissions=_ALL_PERMS if user_row.role_code == "owner" else [],
    )
    org = _default_org(db)
    return {
        "token": token,
        "user": _iam_user_to_v1(user_row),
        "organization_id": org["id"],
        "organization": org,
    }


@router.post("/auth/sign-in")
def v1_sign_in(payload: V1SignInIn, db: Session = Depends(get_db)) -> dict[str, Any]:
    ident = payload.email.strip().lower()
    user_row = db.scalar(
        select(IamUser).where((func.lower(IamUser.email) == ident) | (func.lower(IamUser.username) == ident))
    )
    if user_row is None or not user_row.is_active:
        raise AuthenticationError("邮箱/用户名或密码错误")
    if not verify_password(payload.password, user_row.password_hash):
        raise AuthenticationError("邮箱/用户名或密码错误")

    perms = ["*"] if user_row.role_code == "owner" else _ALL_PERMS
    token = create_access_token(
        subject=user_row.username,
        display_name=user_row.display_name,
        roles=[user_row.role_code],
        permissions=perms,
    )
    _ensure_default_book(db)
    return {
        "token": token,
        "user": _iam_user_to_v1(user_row),
    }


@router.post("/auth/sign-out", status_code=status.HTTP_204_NO_CONTENT)
def v1_sign_out() -> Response:
    return Response(status_code=status.HTTP_204_NO_CONTENT)


@router.post("/auth/change-password")
def v1_change_password(
    payload: V1ChangePasswordIn,
    user: CurrentUser = Depends(get_current_user),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    row = db.scalar(select(IamUser).where(IamUser.username == user.user_id))
    if row is None:
        raise NotFoundError("当前用户不存在于本地用户表（Solo 模式无需修改密码）")
    if not verify_password(payload.current_password, row.password_hash):
        raise AuthenticationError("当前密码不正确")
    row.password_hash = hash_password(payload.new_password)
    db.commit()
    db.refresh(row)
    return _iam_user_to_v1(row)


@router.get("/auth/sessions")
def v1_list_sessions(user: CurrentUser = Depends(get_current_user)) -> list[dict[str, Any]]:
    return [
        {
            "id": stable_uuid("session", user.user_id),
            "created_at": datetime.now(timezone.utc).isoformat(),
            "last_used_at": datetime.now(timezone.utc).isoformat(),
            "current": True,
            "user_agent": "web",
        }
    ]


# --- 2. Me & Preferences ---


@router.get("/me")
def v1_get_me(
    user: CurrentUser = Depends(get_current_user),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    return {
        "user": _current_user_to_v1(db, user),
        "organization": _default_org(db),
        "preferences": prefs_store.get_user_prefs(user.user_id),
    }


@router.patch("/me")
def v1_patch_me(
    body: dict[str, Any],
    user: CurrentUser = Depends(get_current_user),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    row = db.scalar(select(IamUser).where(IamUser.username == user.user_id))
    if row is not None and isinstance(body.get("name"), str) and body["name"].strip():
        row.display_name = body["name"].strip()
        db.commit()
        db.refresh(row)
    return _current_user_to_v1(db, user)


@router.get("/me/preferences")
def v1_get_prefs(user: CurrentUser = Depends(get_current_user)) -> dict[str, Any]:
    return prefs_store.get_user_prefs(user.user_id)


@router.patch("/me/preferences")
def v1_patch_prefs(body: dict[str, Any], user: CurrentUser = Depends(get_current_user)) -> dict[str, Any]:
    return prefs_store.patch_user_prefs(user.user_id, body)


@router.get("/me/books/{code}/preferences")
def v1_get_book_prefs(code: str, user: CurrentUser = Depends(get_current_user)) -> dict[str, Any]:
    return prefs_store.get_book_prefs(user.user_id, code)


@router.patch("/me/books/{code}/preferences")
def v1_patch_book_prefs(
    code: str,
    body: dict[str, Any],
    user: CurrentUser = Depends(get_current_user),
) -> dict[str, Any]:
    return prefs_store.patch_book_prefs(user.user_id, code, body)


@router.put("/me/books/{code}/favorite")
def v1_set_book_favorite(
    code: str,
    body: dict[str, Any],
    user: CurrentUser = Depends(get_current_user),
) -> dict[str, Any]:
    return prefs_store.set_book_favorite(user.user_id, code, bool(body.get("favorite", False)))


@router.post("/me/books/{code}/opened")
def v1_mark_book_opened(code: str, user: CurrentUser = Depends(get_current_user)) -> dict[str, Any]:
    return prefs_store.mark_book_opened(user.user_id, code)


# --- 3. API Tokens ---


@router.get("/tokens")
def v1_list_tokens(
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> list[dict[str, Any]]:
    rows = iam_service.list_api_keys(db)
    return [
        {
            "id": str(r.id),
            "user_id": stable_uuid("user", r.owner_user_id),
            "name": r.name,
            "read_only": r.read_only,
            "books": r.book_codes,
            "expires_at": (r.expires_at or r.created_at).isoformat(),
            "last_used_at": r.last_used_at.isoformat() if r.last_used_at else None,
            "revoked_at": None if r.is_active else r.created_at.isoformat(),
            "created_at": r.created_at.isoformat(),
        }
        for r in rows
    ]


@router.post("/tokens", status_code=status.HTTP_201_CREATED)
def v1_create_token(
    body: dict[str, Any],
    user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    created = iam_service.create_api_key(
        db,
        user,
        ApiKeyCreateIn(
            name=str(body.get("name") or "API Token"),
            read_only=bool(body.get("read_only", False)),
            book_codes=body.get("books") or ["*"],
            expires_days=int(body.get("expires_in_days") or 90),
        ),
    )
    return {
        "token": created.raw_key,
        "record": {
            "id": str(created.id),
            "user_id": stable_uuid("user", created.owner_user_id),
            "name": created.name,
            "read_only": created.read_only,
            "books": created.book_codes,
            "expires_at": (created.expires_at or created.created_at).isoformat(),
            "last_used_at": None,
            "revoked_at": None,
            "created_at": created.created_at.isoformat(),
        },
    }


@router.delete("/tokens/{token_id}", status_code=status.HTTP_204_NO_CONTENT)
def v1_revoke_token(
    token_id: int,
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> Response:
    iam_service.revoke_api_key(db, token_id)
    return Response(status_code=status.HTTP_204_NO_CONTENT)


# --- 4. Books, Modules & Company ---


def _book_to_v1(book: Any, user: CurrentUser) -> dict[str, Any]:
    usage = prefs_store.get_book_usage(user.user_id, book.code)
    perms = _ALL_PERMS if ("*" in user.permissions or "owner" in user.roles) else list(user.permissions)
    role = user.roles[0] if user.roles else "owner"
    return {
        "id": stable_uuid("book", book.code),
        "code": book.code,
        "user_code": book.code,
        "name": book.name,
        "archived": not bool(book.is_active),
        "role": role,
        "permissions": perms,
        "favorite": usage["favorite"],
        "last_opened_at": usage["last_opened_at"],
    }


@router.get("/books")
def v1_list_books(
    user: CurrentUser = Depends(get_current_user),
    db: Session = Depends(get_db),
) -> list[dict[str, Any]]:
    _ensure_default_book(db)
    books = iam_service.list_books(db, user)
    return [_book_to_v1(b, user) for b in books]


@router.post("/books", status_code=status.HTTP_201_CREATED)
def v1_create_book(
    body: dict[str, Any],
    user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    code = str(body.get("code") or "").strip().upper()
    name = str(body.get("company_name") or body.get("name") or code).strip()
    if not code:
        raise ValidationError("账套编码 code 不能为空")
    created = iam_service.create_book(
        db,
        BookCreateIn(code=code, name=name, description=str(body.get("description") or "")),
    )
    return {
        "id": stable_uuid("book", created.code),
        "code": created.code,
        "user_code": created.code,
        "name": created.name,
    }


@router.patch("/books/{code}")
def v1_rename_book(
    code: str,
    body: dict[str, Any],
    user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    updated = iam_service.update_book(
        db,
        code,
        BookUpdateIn(name=body.get("name")),
    )
    return _book_to_v1(updated, user)


@router.post("/books/{code}/archive")
def v1_archive_book(
    code: str,
    body: dict[str, Any],
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    archived = bool(body.get("archived", True))
    updated = iam_service.update_book(db, code, BookUpdateIn(is_active=not archived))
    return {"code": updated.code, "archived": not updated.is_active}


@router.get("/books/{code}/settings/modules")
def v1_get_book_modules(
    code: str,
    _user: CurrentUser = Depends(get_current_user),
) -> dict[str, Any]:
    return prefs_store.get_book_modules(code)


@router.put("/books/{code}/settings/modules")
def v1_put_book_modules(
    code: str,
    body: dict[str, Any],
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_SETTINGS)),
) -> dict[str, Any]:
    updates: dict[str, bool] = {}
    if isinstance(body.get("modules"), list):
        for item in body["modules"]:
            if isinstance(item, dict) and "key" in item:
                updates[str(item["key"])] = bool(item.get("enabled", True))
    elif isinstance(body.get("enabled"), dict):
        for k, v in body["enabled"].items():
            updates[str(k)] = bool(v)
    return prefs_store.set_book_modules(code, updates)


@router.get("/books/{code}/settings/company")
def v1_get_company(
    code: str,
    _user: CurrentUser = Depends(require_permission(Permission.GL_READ)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    info = company_svc.get_company_info(db)
    return {
        "name": info.display_name or info.legal_name,
        "legal_name": info.legal_name,
        "tax_id": info.tax_id or "",
        "address": info.address or "",
        "city": info.city or "",
        "country": info.country_code or "",
        "phone": info.phone or "",
        "email": info.email or "",
        "website": info.website or "",
        "version": 1,
    }


@router.put("/books/{code}/settings/company")
def v1_put_company(
    code: str,
    body: dict[str, Any],
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_SETTINGS)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    display_n = str(body.get("name") or "Ledgerline")
    info = company_svc.upsert_company_info(
        db,
        CompanyInfoUpsert(
            legal_name=str(body.get("legal_name") or display_n),
            display_name=display_n,
            tax_id=str(body.get("tax_id") or ""),
            address=str(body.get("address") or ""),
            city=str(body.get("city") or ""),
            country_code=str(body.get("country") or ""),
            phone=str(body.get("phone") or ""),
            email=str(body.get("email") or ""),
            website=str(body.get("website") or ""),
        ),
    )
    return {
        "name": info.display_name or info.legal_name,
        "legal_name": info.legal_name,
        "tax_id": info.tax_id or "",
        "address": info.address or "",
        "city": info.city or "",
        "country": info.country_code or "",
        "phone": info.phone or "",
        "email": info.email or "",
        "website": info.website or "",
        "version": 1,
    }


# --- 5. Org, Users & Book Members ---


@router.get("/org")
def v1_get_org(
    _user: CurrentUser = Depends(get_current_user),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    return _default_org(db)


@router.get("/users")
def v1_list_users(
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> list[dict[str, Any]]:
    rows = db.scalars(select(IamUser).order_by(IamUser.id)).all()
    return [_iam_user_to_v1(r) for r in rows]


@router.get("/books/{code}/members")
def v1_list_book_members(
    code: str,
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> list[dict[str, Any]]:
    members = iam_service.list_book_members(db, code)
    return [
        {
            "user_id": str(m.user_id),
            "username": m.username,
            "name": m.display_name or m.username,
            "role": m.role_code,
            "read_only": m.read_only,
            "permissions": m.extra_permissions,
            "version": 1,
        }
        for m in members
    ]


@router.put("/books/{code}/members")
def v1_put_book_member(
    code: str,
    body: dict[str, Any],
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    user_id = int(body["user_id"])
    role = str(body.get("role") or "bookkeeper").lower()
    m = iam_service.upsert_book_member(
        db,
        code,
        user_id,
        BookMemberUpsertIn(role_code=role, read_only=bool(body.get("read_only", False))),
    )
    return {
        "user_id": str(m.user_id),
        "role": m.role_code,
        "read_only": m.read_only,
        "version": 1,
    }


@router.delete("/books/{code}/members/{user_id}", status_code=status.HTTP_204_NO_CONTENT)
def v1_remove_book_member(
    code: str,
    user_id: int,
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> Response:
    iam_service.remove_book_member(db, code, user_id)
    return Response(status_code=status.HTTP_204_NO_CONTENT)


# --- 6. Backups & Restore ---


@router.get("/books/{code}/backup")
def v1_backup_now(
    code: str,
    user: CurrentUser = Depends(require_permission(Permission.BOOK_SETTINGS)),
    db: Session = Depends(get_db),
) -> Response:
    meta = backup_svc.create_backup(db, created_by=user.effective_actor(), note=f"v1_download:{code}")
    filename, raw = backup_svc.read_backup_bytes(meta.backup_id)
    return Response(
        content=raw,
        media_type="application/gzip",
        headers={"Content-Disposition": f'attachment; filename="{filename}"'},
    )


@router.get("/books/{code}/backups")
def v1_list_backups(
    code: str,
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_SETTINGS)),
) -> list[dict[str, Any]]:
    metas = backup_svc.list_backups()
    return [
        {
            "sha256": m.backup_id,
            "payload_sha256": m.payload_sha256,
            "backup_id": m.backup_id,
            "filename": f"{m.backup_id}.json.gz",
            "size_bytes": m.size_bytes,
            "bytes": m.size_bytes,
            "created_at": m.created_at,
            "taken_at": m.created_at.isoformat() if hasattr(m.created_at, "isoformat") else str(m.created_at),
            "created_by": m.created_by,
            "note": m.note,
            "total_rows": m.row_count,
        }
        for m in metas
    ]


@router.get("/books/{code}/backups/{backup_id}")
def v1_download_backup(
    code: str,
    backup_id: str,
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_SETTINGS)),
) -> Response:
    filename, raw = backup_svc.read_backup_bytes(backup_id)
    return Response(
        content=raw,
        media_type="application/gzip",
        headers={"Content-Disposition": f'attachment; filename="{filename}"'},
    )


@router.delete("/books/{code}/backups/{backup_id}", status_code=status.HTTP_204_NO_CONTENT)
def v1_delete_backup(
    code: str,
    backup_id: str,
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_SETTINGS)),
) -> Response:
    backup_svc.delete_backup(backup_id)
    return Response(status_code=status.HTTP_204_NO_CONTENT)


@router.post("/books/restore")
async def v1_restore_upload(
    request: Request,
    code: str = Query(default="DEFAULT"),
    company_name: str = Query(default="Restored Book"),
    user: CurrentUser = Depends(require_permission(Permission.BOOK_SETTINGS)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    raw = await request.body()
    out = backup_svc.restore_from_bytes(db, raw, actor=user.effective_actor(), create_safety_backup=True)
    return {
        "id": stable_uuid("book", code.upper()),
        "code": code.upper(),
        "user_code": code.upper(),
        "name": company_name,
        "restored_rows": out.total_rows_restored,
    }


# --- 7. V1 Shell Boot Helpers (防止首页轮询 404) ---


@router.get("/books/{code}/notifications")
def v1_notifications(
    code: str,
    _user: CurrentUser = Depends(get_current_user),
) -> list[dict[str, Any]]:
    return []


@router.get("/books/{code}/notes")
def v1_notes(
    code: str,
    entity_type: str | None = None,
    entity_id: str | None = None,
    _user: CurrentUser = Depends(require_permission(Permission.GL_READ)),
    db: Session = Depends(get_db),
) -> list[dict[str, Any]]:
    rows = notes_svc.list_notes(db, entity_type=entity_type, entity_id=entity_id)
    return [
        {
            "id": r.id,
            "entity_type": r.entity_type,
            "entity_id": r.entity_id,
            "content": r.content,
            "created_by": r.created_by,
            "created_at": r.created_at.isoformat() if r.created_at else None,
        }
        for r in rows
    ]


@router.get("/audit")
def v1_audit_list(
    offset: int = Query(default=0, ge=0),
    limit: int = Query(default=50, ge=1, le=200),
    _user: CurrentUser = Depends(require_permission(Permission.AUDIT_READ)),
    db: Session = Depends(get_db),
) -> Response:
    logs = audit_svc.list_change_logs(db, limit=offset + limit + 1)
    total = len(logs)
    sliced = logs[offset : offset + limit]
    items = [
        {
            "id": str(r.id),
            "occurred_at": r.occurred_at.isoformat() if getattr(r, "occurred_at", None) else None,
            "event": f"{r.entity_type}.{r.action}",
            "actor_id": r.actor,
            "actor_name": r.actor,
            "via": "web",
            "book_code": "DEFAULT",
            "target_id": r.entity_id,
            "target_name": r.entity_type,
            "email": None,
            "old_value": r.old_value,
            "new_value": r.new_value,
            "role": None,
            "outcome": "ok",
            "source_ip": None,
            "confirmed_by": None,
            "write_mode_since": None,
        }
        for r in sliced
    ]
    return paged_json_response(items, offset=offset, limit=limit, total=total)


@router.get("/books/{code}/search")
def v1_global_search(
    code: str,
    q: str = Query(default=""),
    _user: CurrentUser = Depends(get_current_user),
) -> list[dict[str, Any]]:
    return []


@router.get("/books/{code}/translations")
def v1_translations(
    code: str,
    _user: CurrentUser = Depends(get_current_user),
) -> list[dict[str, Any]]:
    return []

@router.get("/books/{code}/regions")
def v1_regions(
    code: str,
    _user: CurrentUser = Depends(get_current_user),
) -> list[dict[str, Any]]:
    return []

@router.get("/ai/conversations")
def v1_ai_conversations(
    _user: CurrentUser = Depends(get_current_user),
) -> list[dict[str, Any]]:
    return []


@router.get("/ai/status")
def v1_ai_status(_user: CurrentUser = Depends(get_current_user)) -> dict[str, Any]:
    return {"enabled": False, "configured": False, "provider": None}


@router.get("/books/{code}/jobs/log")
def v1_job_log(
    code: str,
    limit: int = Query(default=200, ge=1, le=500),
    _user: CurrentUser = Depends(get_current_user),
) -> list[dict[str, Any]]:
    return []


@router.get("/books/{code}/gl/voucher-templates")
def v1_voucher_templates(
    code: str,
    _user: CurrentUser = Depends(get_current_user),
) -> list[dict[str, Any]]:
    return []


@router.get("/books/{code}/templates")
def v1_templates_overview(
    code: str,
    _user: CurrentUser = Depends(get_current_user),
) -> dict[str, Any]:
    return {
        "builtin": [],
        "library_error": None,
        "versions": [],
        "choices": [],
    }


@router.get("/books/{code}/files/attachments")
def v1_files_attachments(
    code: str,
    record: str | None = None,
    _user: CurrentUser = Depends(get_current_user),
) -> list[dict[str, Any]]:
    return []


@router.get("/books/{code}/bank/posting-groups")
def v1_bank_posting_groups(
    code: str,
    _user: CurrentUser = Depends(get_current_user),
) -> list[dict[str, Any]]:
    return []


@router.get("/books/{code}/no-series/next")
def v1_no_series_next(
    code: str,
    usage: str | None = None,
    _user: CurrentUser = Depends(get_current_user),
) -> dict[str, Any]:
    return {"document_no": None, "series_code": None}
