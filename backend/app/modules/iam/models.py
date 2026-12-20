from __future__ import annotations

from datetime import datetime, timezone

from sqlalchemy import Boolean, DateTime, ForeignKey, Integer, String, Text, UniqueConstraint
from sqlalchemy.orm import Mapped, mapped_column

from app.infra.db import Base


def _utcnow() -> datetime:
    return datetime.now(timezone.utc)


class IamRole(Base):
    """角色表：系统预置角色同样允许自由修改与删除，不锁死。"""

    __tablename__ = "iam_role"

    code: Mapped[str] = mapped_column(String(40), primary_key=True)
    name: Mapped[str] = mapped_column(String(120), nullable=False)
    description: Mapped[str] = mapped_column(String(255), nullable=False, default="")
    permissions_json: Mapped[str] = mapped_column(Text, nullable=False, default="[]")
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), default=_utcnow, nullable=False)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), default=_utcnow, onupdate=_utcnow, nullable=False
    )


class IamUser(Base):
    """本地用户表（local 私有化模式使用；external 模式下可为空）。"""

    __tablename__ = "iam_user"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    username: Mapped[str] = mapped_column(String(64), unique=True, nullable=False, index=True)
    display_name: Mapped[str] = mapped_column(String(120), nullable=False, default="")
    email: Mapped[str] = mapped_column(String(254), nullable=False, default="")
    password_hash: Mapped[str] = mapped_column(String(255), nullable=False)
    role_code: Mapped[str] = mapped_column(String(40), nullable=False, default="viewer")
    is_active: Mapped[bool] = mapped_column(Boolean, nullable=False, default=True)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), default=_utcnow, nullable=False)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), default=_utcnow, onupdate=_utcnow, nullable=False
    )


class IamApiKey(Base):
    """API Key 表：供外部 MCP Server、AI Agent 与自动化集成使用，数据库仅存 SHA-256 哈希。"""

    __tablename__ = "iam_api_key"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    name: Mapped[str] = mapped_column(String(120), nullable=False)
    key_prefix: Mapped[str] = mapped_column(String(24), nullable=False)
    key_hash: Mapped[str] = mapped_column(String(64), unique=True, nullable=False, index=True)
    owner_user_id: Mapped[str] = mapped_column(String(64), nullable=False, default="owner")
    role_code: Mapped[str | None] = mapped_column(
        String(40), ForeignKey("iam_role.code", ondelete="SET NULL"), nullable=True
    )
    scopes_json: Mapped[str] = mapped_column(Text, nullable=False, default="[]")
    book_codes_json: Mapped[str] = mapped_column(Text, nullable=False, default='["*"]')
    client_type: Mapped[str] = mapped_column(String(20), nullable=False, default="mcp")
    read_only: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    is_active: Mapped[bool] = mapped_column(Boolean, nullable=False, default=True)
    expires_at: Mapped[datetime | None] = mapped_column(DateTime(timezone=True), nullable=True)
    last_used_at: Mapped[datetime | None] = mapped_column(DateTime(timezone=True), nullable=True)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), default=_utcnow, nullable=False)


class IamBook(Base):
    """多账簿目录表：记录多实体/多账簿代码与启停状态。"""

    __tablename__ = "iam_book"

    code: Mapped[str] = mapped_column(String(40), primary_key=True)
    name: Mapped[str] = mapped_column(String(160), nullable=False)
    description: Mapped[str] = mapped_column(String(255), nullable=False, default="")
    is_active: Mapped[bool] = mapped_column(Boolean, nullable=False, default=True)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), default=_utcnow, nullable=False)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), default=_utcnow, onupdate=_utcnow, nullable=False
    )


class IamBookMembership(Base):
    """账簿成员权限表：同一用户在不同账簿可拥有不同角色、只读覆盖或附加权限。"""

    __tablename__ = "iam_book_membership"
    __table_args__ = (UniqueConstraint("book_code", "user_id", name="uq_iam_book_membership_book_user"),)

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    book_code: Mapped[str] = mapped_column(
        String(40), ForeignKey("iam_book.code", ondelete="CASCADE"), nullable=False, index=True
    )
    user_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("iam_user.id", ondelete="CASCADE"), nullable=False, index=True
    )
    role_code: Mapped[str] = mapped_column(
        String(40), ForeignKey("iam_role.code", ondelete="RESTRICT"), nullable=False
    )
    read_only: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    extra_permissions_json: Mapped[str] = mapped_column(Text, nullable=False, default="[]")
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), default=_utcnow, nullable=False)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), default=_utcnow, onupdate=_utcnow, nullable=False
    )
