from __future__ import annotations

from datetime import datetime, timezone
import hashlib
import json
import secrets

from sqlalchemy import func, select
from sqlalchemy.orm import Session

from app.core.primitives import (
    AuthenticationError,
    ConflictError,
    NotFoundError,
    PermissionDeniedError,
    ValidationError,
)
from app.infra.auth import (
    AuthMode,
    ClientType,
    CurrentUser,
    Permission,
    create_access_token,
    get_auth_mode,
    has_permission,
    hash_password,
    register_iam_resolvers,
    verify_password,
)
from app.modules.iam.models import IamApiKey, IamBook, IamBookMembership, IamRole, IamUser
from app.modules.iam.schemas import (
    ApiKeyCreateIn,
    ApiKeyCreatedOut,
    ApiKeyOut,
    BookCreateIn,
    BookMemberOut,
    BookMemberUpsertIn,
    BookOut,
    BookUpdateIn,
    BootstrapOwnerIn,
    LoginIn,
    RoleOut,
    RoleUpsertIn,
    TokenOut,
    UserCreateIn,
    UserOut,
    UserUpdateIn,
)

# 对齐 Rust control::rules::Role 的默认角色预设（允许用户随时编辑或删除）
DEFAULT_ROLES: list[tuple[str, str, str, list[str]]] = [
    ("owner", "Owner / 账套所有者", "拥有全部业务与系统权限", ["*"]),
    (
        "bookkeeper",
        "Bookkeeper / 会计记账",
        "可录入与过账凭证、查报表、写备注和附件，不可修改系统设置或成员权限",
        [
            Permission.GL_READ.value,
            Permission.GL_POST.value,
            Permission.BANK_READ.value,
            Permission.TAX_READ.value,
            Permission.INVENTORY_READ.value,
            Permission.FA_READ.value,
            Permission.AP_READ.value,
            Permission.AR_READ.value,
            Permission.PURCHASE_READ.value,
            Permission.SALES_READ.value,
            Permission.BANK_POST.value,
            Permission.TAX_POST.value,
            Permission.INVENTORY_POST.value,
            Permission.FA_POST.value,
            Permission.AP_POST.value,
            Permission.AR_POST.value,
            Permission.PURCHASE_POST.value,
            Permission.SALES_POST.value,
            Permission.REPORTS_READ.value,
            Permission.TEMPLATE_READ.value,
            Permission.NOTES_WRITE.value,
            Permission.ATTACHMENTS_WRITE.value,
        ],
    ),
    (
        "viewer",
        "Viewer / 只读审计",
        "仅可查看总账、报表、审计日志与模板，禁止任何写入操作",
        [
            Permission.GL_READ.value,
            Permission.BANK_READ.value,
            Permission.TAX_READ.value,
            Permission.INVENTORY_READ.value,
            Permission.FA_READ.value,
            Permission.AP_READ.value,
            Permission.AR_READ.value,
            Permission.PURCHASE_READ.value,
            Permission.SALES_READ.value,
            Permission.REPORTS_READ.value,
            Permission.AUDIT_READ.value,
            Permission.TEMPLATE_READ.value,
        ],
    ),
]


def _normalize_role_code(raw: str) -> str:
    code = raw.strip().lower()
    if not code or len(code) > 40:
        raise ValidationError("角色编码长度须在 1~40 之间")
    return code


def _normalize_username(raw: str) -> str:
    username = raw.strip().lower()
    if not username or len(username) > 64:
        raise ValidationError("用户名长度须在 1~64 之间")
    return username


def _hash_api_key(raw_key: str) -> str:
    return hashlib.sha256(raw_key.encode("utf-8")).hexdigest()


def _parse_json_list(raw: str) -> list[str]:
    try:
        parsed = json.loads(raw)
        if isinstance(parsed, list):
            return [str(item) for item in parsed]
    except Exception:
        pass
    return []


def _role_to_out(role: IamRole) -> RoleOut:
    return RoleOut(
        code=role.code,
        name=role.name,
        description=role.description,
        permissions=_parse_json_list(role.permissions_json),
        created_at=role.created_at,
        updated_at=role.updated_at,
    )


def _user_to_out(user: IamUser) -> UserOut:
    return UserOut(
        id=user.id,
        username=user.username,
        display_name=user.display_name,
        email=user.email,
        role_code=user.role_code,
        is_active=user.is_active,
        created_at=user.created_at,
        updated_at=user.updated_at,
    )


def _api_key_to_out(key: IamApiKey) -> ApiKeyOut:
    return ApiKeyOut(
        id=key.id,
        name=key.name,
        key_prefix=key.key_prefix,
        owner_user_id=key.owner_user_id,
        role_code=key.role_code,
        scopes=_parse_json_list(key.scopes_json),
        book_codes=_parse_json_list(key.book_codes_json) or ["*"],
        client_type=key.client_type,
        read_only=key.read_only,
        is_active=key.is_active,
        expires_at=key.expires_at,
        last_used_at=key.last_used_at,
        created_at=key.created_at,
    )


def seed_default_roles(db: Session) -> list[RoleOut]:
    """幂等写入默认角色（已存在的角色不覆盖，尊重用户自定义改动）。"""
    created_or_existing: list[RoleOut] = []
    for code, name, desc, perms in DEFAULT_ROLES:
        role = db.get(IamRole, code)
        if role is None:
            role = IamRole(
                code=code,
                name=name,
                description=desc,
                permissions_json=json.dumps(perms, ensure_ascii=False),
            )
            db.add(role)
            db.flush()
        created_or_existing.append(_role_to_out(role))
    return created_or_existing


def resolve_permissions_for_roles(db: Session, role_codes: list[str]) -> list[str]:
    if not role_codes:
        return []
    normalized = [c.strip().lower() for c in role_codes if c.strip()]
    rows = db.scalars(select(IamRole).where(IamRole.code.in_(normalized))).all()
    perms: list[str] = []
    seen: set[str] = set()
    for row in rows:
        for perm in _parse_json_list(row.permissions_json):
            if perm not in seen:
                seen.add(perm)
                perms.append(perm)
    return perms


# --- 角色 CRUD ---


def list_roles(db: Session) -> list[RoleOut]:
    rows = db.scalars(select(IamRole).order_by(IamRole.code)).all()
    return [_role_to_out(r) for r in rows]


def upsert_role(db: Session, payload: RoleUpsertIn) -> RoleOut:
    code = _normalize_role_code(payload.code)
    role = db.get(IamRole, code)
    perms_json = json.dumps(payload.permissions, ensure_ascii=False)
    if role is None:
        role = IamRole(
            code=code,
            name=payload.name.strip(),
            description=payload.description.strip(),
            permissions_json=perms_json,
        )
        db.add(role)
    else:
        role.name = payload.name.strip()
        role.description = payload.description.strip()
        role.permissions_json = perms_json
    db.flush()
    return _role_to_out(role)


def delete_role(db: Session, code: str) -> None:
    role = db.get(IamRole, _normalize_role_code(code))
    if role is None:
        raise NotFoundError(f"角色 {code} 不存在")
    db.delete(role)
    db.flush()


# --- 引导初始化 & 登录 ---


def bootstrap_owner(db: Session, payload: BootstrapOwnerIn) -> TokenOut:
    existing_count = db.scalar(select(func.count(IamUser.id))) or 0
    if existing_count > 0:
        raise ConflictError("系统已初始化管理员账号，请直接登录")

    seed_default_roles(db)
    username = _normalize_username(payload.username)
    user = IamUser(
        username=username,
        display_name=payload.display_name.strip() or username,
        email=payload.email.strip(),
        password_hash=hash_password(payload.password),
        role_code="owner",
        is_active=True,
    )
    db.add(user)
    db.flush()

    perms = resolve_permissions_for_roles(db, [user.role_code])
    token = create_access_token(
        subject=user.username,
        display_name=user.display_name,
        roles=[user.role_code],
        permissions=perms,
    )
    return TokenOut(access_token=token, user=_user_to_out(user))


def login_user(db: Session, payload: LoginIn) -> TokenOut:
    username = _normalize_username(payload.username)
    user = db.scalar(select(IamUser).where(IamUser.username == username))
    if user is None or not user.is_active or not verify_password(payload.password, user.password_hash):
        raise AuthenticationError("用户名或密码错误")

    perms = resolve_permissions_for_roles(db, [user.role_code])
    token = create_access_token(
        subject=user.username,
        display_name=user.display_name,
        roles=[user.role_code],
        permissions=perms,
    )
    return TokenOut(access_token=token, user=_user_to_out(user))


# --- 用户 CRUD ---


def list_users(db: Session) -> list[UserOut]:
    rows = db.scalars(select(IamUser).order_by(IamUser.id)).all()
    return [_user_to_out(u) for u in rows]


def create_user(db: Session, payload: UserCreateIn) -> UserOut:
    username = _normalize_username(payload.username)
    if db.scalar(select(IamUser).where(IamUser.username == username)) is not None:
        raise ConflictError(f"用户名 {username} 已存在")

    role_code = _normalize_role_code(payload.role_code)
    if db.get(IamRole, role_code) is None:
        raise ValidationError(f"角色 {role_code} 不存在")

    user = IamUser(
        username=username,
        display_name=payload.display_name.strip() or username,
        email=payload.email.strip(),
        password_hash=hash_password(payload.password),
        role_code=role_code,
        is_active=payload.is_active,
    )
    db.add(user)
    db.flush()
    return _user_to_out(user)


def update_user(db: Session, user_id: int, payload: UserUpdateIn) -> UserOut:
    user = db.get(IamUser, user_id)
    if user is None:
        raise NotFoundError(f"用户 {user_id} 不存在")
    if payload.display_name is not None:
        user.display_name = payload.display_name.strip()
    if payload.email is not None:
        user.email = payload.email.strip()
    if payload.password is not None:
        user.password_hash = hash_password(payload.password)
    if payload.role_code is not None:
        role_code = _normalize_role_code(payload.role_code)
        if db.get(IamRole, role_code) is None:
            raise ValidationError(f"角色 {role_code} 不存在")
        user.role_code = role_code
    if payload.is_active is not None:
        user.is_active = payload.is_active
    db.flush()
    return _user_to_out(user)


def delete_user(db: Session, user_id: int) -> None:
    user = db.get(IamUser, user_id)
    if user is None:
        raise NotFoundError(f"用户 {user_id} 不存在")
    db.delete(user)
    db.flush()


# --- API Key 管理（MCP / AI Agent / 自动化集成） ---


def list_api_keys(db: Session) -> list[ApiKeyOut]:
    rows = db.scalars(select(IamApiKey).order_by(IamApiKey.id)).all()
    return [_api_key_to_out(k) for k in rows]


def create_api_key(db: Session, actor: CurrentUser, payload: ApiKeyCreateIn) -> ApiKeyCreatedOut:
    role_code: str | None = None
    if payload.role_code is not None:
        role_code = _normalize_role_code(payload.role_code)
        if db.get(IamRole, role_code) is None:
            raise ValidationError(f"角色 {role_code} 不存在")

    raw_key = f"llk_{secrets.token_urlsafe(32)}"
    record = IamApiKey(
        name=payload.name.strip(),
        key_prefix=raw_key[:12],
        key_hash=_hash_api_key(raw_key),
        owner_user_id=actor.user_id,
        role_code=role_code,
        scopes_json=json.dumps(payload.scopes, ensure_ascii=False),
        book_codes_json=json.dumps(
            [c.strip().upper() for c in (payload.book_codes or ["*"]) if c.strip()] or ["*"],
            ensure_ascii=False,
        ),
        client_type=payload.client_type.value,
        read_only=payload.read_only,
        is_active=True,
        expires_at=payload.expires_at,
    )
    db.add(record)
    db.flush()
    out = _api_key_to_out(record)
    return ApiKeyCreatedOut(**out.model_dump(), raw_key=raw_key)


def revoke_api_key(db: Session, key_id: int) -> None:
    record = db.get(IamApiKey, key_id)
    if record is None:
        raise NotFoundError(f"API Key {key_id} 不存在")
    record.is_active = False
    db.flush()


def _normalize_book_code(raw: str) -> str:
    code = raw.strip().upper()
    if not code:
        raise ValidationError("账簿编码不能为空")
    return code


def _book_to_out(b: IamBook) -> BookOut:
    return BookOut(
        code=b.code,
        name=b.name,
        description=b.description,
        is_active=b.is_active,
        created_at=b.created_at,
        updated_at=b.updated_at,
    )


def list_books(db: Session, actor: CurrentUser) -> list[BookOut]:
    """列出当前用户有权访问的账簿（拥有 book_members 或 * 权限者可看全部账簿）。"""
    if "*" in actor.permissions or has_permission(actor, Permission.BOOK_MEMBERS):
        rows = db.scalars(select(IamBook).order_by(IamBook.code)).all()
        return [_book_to_out(b) for b in rows]
    user = db.scalar(select(IamUser).where(IamUser.username == actor.user_id.strip().lower()))
    if user is None:
        return []
    rows = db.scalars(
        select(IamBook)
        .join(IamBookMembership, IamBookMembership.book_code == IamBook.code)
        .where(IamBookMembership.user_id == user.id, IamBook.is_active.is_(True))
        .order_by(IamBook.code)
    ).all()
    return [_book_to_out(b) for b in rows]


def create_book(db: Session, payload: BookCreateIn) -> BookOut:
    code = _normalize_book_code(payload.code)
    if db.get(IamBook, code) is not None:
        raise ConflictError(f"账簿编码 {code} 已存在")
    book = IamBook(
        code=code,
        name=payload.name.strip(),
        description=payload.description.strip(),
        is_active=payload.is_active,
    )
    db.add(book)
    db.flush()
    return _book_to_out(book)


def update_book(db: Session, book_code: str, payload: BookUpdateIn) -> BookOut:
    code = _normalize_book_code(book_code)
    book = db.get(IamBook, code)
    if book is None:
        raise NotFoundError(f"账簿 {code} 不存在")
    if payload.name is not None:
        book.name = payload.name.strip()
    if payload.description is not None:
        book.description = payload.description.strip()
    if payload.is_active is not None:
        book.is_active = payload.is_active
    db.flush()
    return _book_to_out(book)


def _member_to_out(m: IamBookMembership, u: IamUser) -> BookMemberOut:
    return BookMemberOut(
        id=m.id,
        book_code=m.book_code,
        user_id=m.user_id,
        username=u.username,
        display_name=u.display_name or u.username,
        role_code=m.role_code,
        read_only=m.read_only,
        extra_permissions=_parse_json_list(m.extra_permissions_json),
        created_at=m.created_at,
        updated_at=m.updated_at,
    )


def list_book_members(db: Session, book_code: str) -> list[BookMemberOut]:
    code = _normalize_book_code(book_code)
    if db.get(IamBook, code) is None:
        raise NotFoundError(f"账簿 {code} 不存在")
    rows = db.execute(
        select(IamBookMembership, IamUser)
        .join(IamUser, IamUser.id == IamBookMembership.user_id)
        .where(IamBookMembership.book_code == code)
        .order_by(IamUser.id)
    ).all()
    return [_member_to_out(m, u) for m, u in rows]


def upsert_book_member(
    db: Session, book_code: str, user_id: int, payload: BookMemberUpsertIn
) -> BookMemberOut:
    code = _normalize_book_code(book_code)
    if db.get(IamBook, code) is None:
        raise NotFoundError(f"账簿 {code} 不存在")
    user = db.get(IamUser, user_id)
    if user is None:
        raise NotFoundError(f"用户 {user_id} 不存在")
    role_code = _normalize_role_code(payload.role_code)
    if db.get(IamRole, role_code) is None:
        raise ValidationError(f"角色 {role_code} 不存在")

    existing = db.scalar(
        select(IamBookMembership).where(
            IamBookMembership.book_code == code,
            IamBookMembership.user_id == user_id,
        )
    )
    extra_json = json.dumps(payload.extra_permissions, ensure_ascii=False)
    if existing is None:
        existing = IamBookMembership(
            book_code=code,
            user_id=user_id,
            role_code=role_code,
            read_only=payload.read_only,
            extra_permissions_json=extra_json,
        )
        db.add(existing)
    else:
        existing.role_code = role_code
        existing.read_only = payload.read_only
        existing.extra_permissions_json = extra_json
    db.flush()
    return _member_to_out(existing, user)


def remove_book_member(db: Session, book_code: str, user_id: int) -> None:
    code = _normalize_book_code(book_code)
    existing = db.scalar(
        select(IamBookMembership).where(
            IamBookMembership.book_code == code,
            IamBookMembership.user_id == user_id,
        )
    )
    if existing is None:
        raise NotFoundError(f"用户 {user_id} 不是账簿 {code} 的成员")
    db.delete(existing)
    db.flush()


def authenticate_api_key(
    db: Session,
    raw_key: str,
    client_type: ClientType | None = None,
    book_code: str | None = None,
) -> CurrentUser | None:
    key_hash = _hash_api_key(raw_key.strip())
    record = db.scalar(select(IamApiKey).where(IamApiKey.key_hash == key_hash))
    if record is None or not record.is_active:
        return None
    now = datetime.now(timezone.utc)
    if record.expires_at is not None:
        exp = record.expires_at
        if exp.tzinfo is None:
            exp = exp.replace(tzinfo=timezone.utc)
        if exp < now:
            return None

    allowed_books = [c.upper() for c in (_parse_json_list(record.book_codes_json) or ["*"])]
    resolved_book = "DEFAULT"
    if book_code is not None:
        norm_book = _normalize_book_code(book_code)
        book = db.get(IamBook, norm_book)
        if book is None:
            raise NotFoundError(f"账簿 {norm_book} 不存在")
        if not book.is_active:
            raise PermissionDeniedError(f"账簿 {norm_book} 已停用")
        if "*" not in allowed_books and norm_book not in allowed_books:
            raise PermissionDeniedError(f"API Key 无权访问账簿 {norm_book}")
        resolved_book = norm_book

    record.last_used_at = now
    db.flush()

    perms = _parse_json_list(record.scopes_json)
    roles: list[str] = []
    if record.role_code:
        roles.append(record.role_code)
        if not perms:
            perms = resolve_permissions_for_roles(db, [record.role_code])

    resolved_client = client_type
    if resolved_client is None:
        try:
            resolved_client = ClientType(record.client_type)
        except ValueError:
            resolved_client = ClientType.API_KEY

    return CurrentUser(
        user_id=record.owner_user_id,
        display_name=f"{record.name} ({record.key_prefix}...)",
        roles=roles,
        permissions=perms,
        auth_mode=get_auth_mode().value,
        client_type=resolved_client,
        read_only=record.read_only,
        api_key_id=record.id,
        book_code=resolved_book,
    )


def _resolve_local_user(
    db: Session,
    username: str,
    client_type: ClientType,
    book_code: str | None = None,
) -> CurrentUser | None:
    user = db.scalar(select(IamUser).where(IamUser.username == username.strip().lower()))
    if user is None or not user.is_active:
        return None
    global_perms = resolve_permissions_for_roles(db, [user.role_code])

    if book_code is None:
        return CurrentUser(
            user_id=user.username,
            display_name=user.display_name or user.username,
            roles=[user.role_code],
            permissions=global_perms,
            auth_mode=AuthMode.LOCAL.value,
            client_type=client_type,
            read_only=False,
            book_code="DEFAULT",
        )

    norm_book = _normalize_book_code(book_code)
    book = db.get(IamBook, norm_book)
    if book is None:
        raise NotFoundError(f"账簿 {norm_book} 不存在")
    if not book.is_active:
        raise PermissionDeniedError(f"账簿 {norm_book} 已停用")

    membership = db.scalar(
        select(IamBookMembership).where(
            IamBookMembership.book_code == norm_book,
            IamBookMembership.user_id == user.id,
        )
    )
    if membership is not None:
        role_perms = resolve_permissions_for_roles(db, [membership.role_code])
        extra = _parse_json_list(membership.extra_permissions_json)
        merged_perms = list(dict.fromkeys([*role_perms, *extra]))
        return CurrentUser(
            user_id=user.username,
            display_name=user.display_name or user.username,
            roles=[membership.role_code],
            permissions=merged_perms,
            auth_mode=AuthMode.LOCAL.value,
            client_type=client_type,
            read_only=membership.read_only,
            book_code=norm_book,
        )

    # 无显式成员记录时，仅超级所有者（global role 含 *）允许跨账簿管理，普通用户一律拒绝
    if "*" in global_perms:
        return CurrentUser(
            user_id=user.username,
            display_name=user.display_name or user.username,
            roles=[user.role_code],
            permissions=global_perms,
            auth_mode=AuthMode.LOCAL.value,
            client_type=client_type,
            read_only=False,
            book_code=norm_book,
        )

    raise PermissionDeniedError(f"用户 {user.username} 无权访问账簿 {norm_book}")


def register_iam_auth_hooks() -> None:
    """启动时向 app.infra.auth 单向注册解析器，保持零循环依赖。"""
    register_iam_resolvers(
        user_resolver=_resolve_local_user,
        api_key_resolver=authenticate_api_key,
        role_perm_resolver=resolve_permissions_for_roles,
    )
