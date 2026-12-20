from __future__ import annotations

from datetime import datetime

from pydantic import BaseModel, Field

from app.infra.auth import ClientType


class RoleUpsertIn(BaseModel):
    code: str = Field(..., min_length=1, max_length=40)
    name: str = Field(..., min_length=1, max_length=120)
    description: str = Field(default="", max_length=255)
    permissions: list[str] = Field(default_factory=list)


class RoleOut(BaseModel):
    code: str
    name: str
    description: str
    permissions: list[str]
    created_at: datetime
    updated_at: datetime


class BootstrapOwnerIn(BaseModel):
    username: str = Field(default="owner", min_length=2, max_length=64)
    password: str = Field(..., min_length=6, max_length=128)
    display_name: str = Field(default="Owner", max_length=120)
    email: str = Field(default="", max_length=254)


class LoginIn(BaseModel):
    username: str = Field(..., min_length=1, max_length=64)
    password: str = Field(..., min_length=1, max_length=128)


class UserCreateIn(BaseModel):
    username: str = Field(..., min_length=2, max_length=64)
    password: str = Field(..., min_length=6, max_length=128)
    display_name: str = Field(default="", max_length=120)
    email: str = Field(default="", max_length=254)
    role_code: str = Field(default="viewer", min_length=1, max_length=40)
    is_active: bool = True


class UserUpdateIn(BaseModel):
    display_name: str | None = Field(default=None, max_length=120)
    email: str | None = Field(default=None, max_length=254)
    password: str | None = Field(default=None, min_length=6, max_length=128)
    role_code: str | None = Field(default=None, min_length=1, max_length=40)
    is_active: bool | None = None


class UserOut(BaseModel):
    id: int
    username: str
    display_name: str
    email: str
    role_code: str
    is_active: bool
    created_at: datetime
    updated_at: datetime


class TokenOut(BaseModel):
    access_token: str
    token_type: str = "bearer"
    user: UserOut


class MeOut(BaseModel):
    user_id: str
    display_name: str
    roles: list[str]
    permissions: list[str]
    auth_mode: str
    client_type: str
    read_only: bool
    effective_actor: str
    book_code: str = "DEFAULT"


class ApiKeyCreateIn(BaseModel):
    name: str = Field(..., min_length=1, max_length=120)
    scopes: list[str] = Field(default_factory=list)
    book_codes: list[str] = Field(default_factory=lambda: ["*"])
    role_code: str | None = Field(default=None, max_length=40)
    client_type: ClientType = ClientType.MCP
    read_only: bool = False
    expires_at: datetime | None = None


class ApiKeyOut(BaseModel):
    id: int
    name: str
    key_prefix: str
    owner_user_id: str
    role_code: str | None
    scopes: list[str]
    book_codes: list[str] = Field(default_factory=lambda: ["*"])
    client_type: str
    read_only: bool
    is_active: bool
    expires_at: datetime | None
    last_used_at: datetime | None
    created_at: datetime


class ApiKeyCreatedOut(ApiKeyOut):
    raw_key: str


class BookCreateIn(BaseModel):
    code: str = Field(..., min_length=1, max_length=40)
    name: str = Field(..., min_length=1, max_length=160)
    description: str = Field(default="", max_length=255)
    is_active: bool = True


class BookUpdateIn(BaseModel):
    name: str | None = Field(default=None, min_length=1, max_length=160)
    description: str | None = Field(default=None, max_length=255)
    is_active: bool | None = None


class BookOut(BaseModel):
    code: str
    name: str
    description: str
    is_active: bool
    created_at: datetime
    updated_at: datetime


class BookMemberUpsertIn(BaseModel):
    role_code: str = Field(..., min_length=1, max_length=40)
    read_only: bool = False
    extra_permissions: list[str] = Field(default_factory=list)


class BookMemberOut(BaseModel):
    id: int
    book_code: str
    user_id: int
    username: str
    display_name: str
    role_code: str
    read_only: bool
    extra_permissions: list[str]
    created_at: datetime
    updated_at: datetime
