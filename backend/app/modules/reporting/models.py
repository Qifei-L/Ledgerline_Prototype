from __future__ import annotations

from datetime import datetime, timezone

from sqlalchemy import Boolean, DateTime, Integer, String, Text
from sqlalchemy.orm import Mapped, mapped_column

from app.infra.db import Base


class ReportDefinition(Base):
    """
    预定义与用户自定义财务报表定义（对齐 BC Financial Reporting / Account Schedules）：
    - 系统预置（is_system=True）：STD-BS（资产负债表）、STD-IS（利润表）、STD-CF（现金流量表）
    - 用户自定义（is_system=False）：可直接新建或从系统预置一键 Clone 修改行列、公式与维度对比列
    """

    __tablename__ = "report_definitions"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    code: Mapped[str] = mapped_column(String(64), nullable=False, unique=True, index=True)
    name: Mapped[str] = mapped_column(String(128), nullable=False)
    description: Mapped[str] = mapped_column(String(500), nullable=False, default="")
    category: Mapped[str] = mapped_column(String(32), nullable=False, default="custom", index=True)
    is_system: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    rows_json: Mapped[str] = mapped_column(Text, nullable=False, default="[]")
    columns_json: Mapped[str] = mapped_column(Text, nullable=False, default="[]")
    created_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, default=lambda: datetime.now(timezone.utc)
    )
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True),
        nullable=False,
        default=lambda: datetime.now(timezone.utc),
        onupdate=lambda: datetime.now(timezone.utc),
    )
