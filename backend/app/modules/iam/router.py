from __future__ import annotations

from fastapi import APIRouter, Depends, Response, status
from sqlalchemy.orm import Session

from app.infra.auth import CurrentUser, Permission, get_current_user, require_permission
from app.infra.db import get_db
from app.modules.iam import service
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
    MeOut,
    RoleOut,
    RoleUpsertIn,
    TokenOut,
    UserCreateIn,
    UserOut,
    UserUpdateIn,
)

router = APIRouter(prefix="/api/v1/iam", tags=["IAM"])


@router.post("/bootstrap", response_model=TokenOut, status_code=status.HTTP_201_CREATED)
def bootstrap_owner(payload: BootstrapOwnerIn, db: Session = Depends(get_db)) -> TokenOut:
    """首次部署引导：仅当系统尚无任何用户时创建首个 owner 并写入默认角色。"""
    result = service.bootstrap_owner(db, payload)
    return result


@router.post("/login", response_model=TokenOut)
def login(payload: LoginIn, db: Session = Depends(get_db)) -> TokenOut:
    return service.login_user(db, payload)


@router.get("/me", response_model=MeOut)
def get_me(user: CurrentUser = Depends(get_current_user)) -> MeOut:
    return MeOut(
        user_id=user.user_id,
        display_name=user.display_name,
        roles=user.roles,
        permissions=user.permissions,
        auth_mode=user.auth_mode,
        client_type=user.client_type.value,
        read_only=user.read_only,
        effective_actor=user.effective_actor(),
        book_code=user.book_code,
    )


@router.post("/roles/seed-defaults", response_model=list[RoleOut])
def seed_default_roles(
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> list[RoleOut]:
    roles = service.seed_default_roles(db)
    return roles


@router.get("/roles", response_model=list[RoleOut])
def list_roles(
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> list[RoleOut]:
    return service.list_roles(db)


@router.put("/roles/{code}", response_model=RoleOut)
def upsert_role(
    code: str,
    payload: RoleUpsertIn,
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> RoleOut:
    merged = payload.model_copy(update={"code": code})
    result = service.upsert_role(db, merged)
    return result


@router.delete("/roles/{code}", status_code=status.HTTP_204_NO_CONTENT)
def delete_role(
    code: str,
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> Response:
    service.delete_role(db, code)
    return Response(status_code=status.HTTP_204_NO_CONTENT)


@router.get("/users", response_model=list[UserOut])
def list_users(
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> list[UserOut]:
    return service.list_users(db)


@router.post("/users", response_model=UserOut, status_code=status.HTTP_201_CREATED)
def create_user(
    payload: UserCreateIn,
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> UserOut:
    result = service.create_user(db, payload)
    return result


@router.patch("/users/{user_id}", response_model=UserOut)
def update_user(
    user_id: int,
    payload: UserUpdateIn,
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> UserOut:
    result = service.update_user(db, user_id, payload)
    return result


@router.delete("/users/{user_id}", status_code=status.HTTP_204_NO_CONTENT)
def delete_user(
    user_id: int,
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> Response:
    service.delete_user(db, user_id)
    return Response(status_code=status.HTTP_204_NO_CONTENT)


@router.get("/api-keys", response_model=list[ApiKeyOut])
def list_api_keys(
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> list[ApiKeyOut]:
    return service.list_api_keys(db)


@router.post("/api-keys", response_model=ApiKeyCreatedOut, status_code=status.HTTP_201_CREATED)
def create_api_key(
    payload: ApiKeyCreateIn,
    user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> ApiKeyCreatedOut:
    result = service.create_api_key(db, user, payload)
    return result


@router.delete("/api-keys/{key_id}", status_code=status.HTTP_204_NO_CONTENT)
def revoke_api_key(
    key_id: int,
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> Response:
    service.revoke_api_key(db, key_id)
    return Response(status_code=status.HTTP_204_NO_CONTENT)


# --- 多账簿权限管理（Multi-Book RBAC） ---


@router.get("/books", response_model=list[BookOut])
def list_books(
    user: CurrentUser = Depends(get_current_user),
    db: Session = Depends(get_db),
) -> list[BookOut]:
    return service.list_books(db, user)


@router.post("/books", response_model=BookOut, status_code=status.HTTP_201_CREATED)
def create_book(
    payload: BookCreateIn,
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> BookOut:
    return service.create_book(db, payload)


@router.patch("/books/{book_code}", response_model=BookOut)
def update_book(
    book_code: str,
    payload: BookUpdateIn,
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> BookOut:
    return service.update_book(db, book_code, payload)


@router.get("/books/{book_code}/members", response_model=list[BookMemberOut])
def list_book_members(
    book_code: str,
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> list[BookMemberOut]:
    return service.list_book_members(db, book_code)


@router.put("/books/{book_code}/members/{user_id}", response_model=BookMemberOut)
def upsert_book_member(
    book_code: str,
    user_id: int,
    payload: BookMemberUpsertIn,
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> BookMemberOut:
    return service.upsert_book_member(db, book_code, user_id, payload)


@router.delete("/books/{book_code}/members/{user_id}", status_code=status.HTTP_204_NO_CONTENT)
def remove_book_member(
    book_code: str,
    user_id: int,
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_MEMBERS)),
    db: Session = Depends(get_db),
) -> Response:
    service.remove_book_member(db, book_code, user_id)
    return Response(status_code=status.HTTP_204_NO_CONTENT)
