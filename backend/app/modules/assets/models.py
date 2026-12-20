"""固定资产子账 ORM 模型（对标 Microsoft Dynamics 365 Business Central）。

表映射关系：
- FaClass (BC Table 5607): 资产大类（有形/无形/金融）
- FaSubclass (BC Table 5608): 资产子类（机器设备/电子设备/运输工具/房屋建筑）
- FaPostingGroup (BC Table 5606): 固定资产过账组（原值/累计折旧/折旧费用/减值/处置损益科目）
- DepreciationBook (BC Table 5611): 折旧账簿（支持财务账簿集成总账 + 税务账簿平行折旧）
- FixedAsset (BC Table 5600): 固定资产卡片
- FaDepreciationBookSetup (BC Table 5612): 资产-折旧账簿绑定与折旧参数/净值状态
- FaLedgerEntry (BC Table 5601): 不可篡改的固定资产台账分录
"""

from __future__ import annotations

from datetime import date, datetime, timezone
from decimal import Decimal
from enum import StrEnum

from sqlalchemy import (
    Boolean,
    CheckConstraint,
    Date,
    DateTime,
    ForeignKey,
    Index,
    Integer,
    String,
    UniqueConstraint,
)
from sqlalchemy.orm import Mapped, mapped_column

from app.infra.db import Base, ExactDecimal


def _utcnow() -> datetime:
    return datetime.now(timezone.utc)


class FaStatus(StrEnum):
    ACTIVE = "active"
    DISPOSED = "disposed"
    BLOCKED = "blocked"


class DepreciationMethod(StrEnum):
    STRAIGHT_LINE = "straight_line"
    DECLINING_BALANCE_1 = "declining_balance_1"
    DECLINING_BALANCE_2 = "declining_balance_2"
    MANUAL = "manual"


class FaPostingType(StrEnum):
    ACQUISITION = "acquisition"
    DEPRECIATION = "depreciation"
    WRITE_DOWN = "write_down"
    APPRECIATION = "appreciation"
    DISPOSAL = "disposal"
    MAINTENANCE = "maintenance"


class FaClass(Base):
    __tablename__ = "fa_class"

    code: Mapped[str] = mapped_column(String(20), primary_key=True)
    name: Mapped[str] = mapped_column(String(100), nullable=False)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)


class FaPostingGroup(Base):
    __tablename__ = "fa_posting_group"

    code: Mapped[str] = mapped_column(String(20), primary_key=True)
    name: Mapped[str] = mapped_column(String(100), nullable=False)
    acquisition_cost_account_id: Mapped[int] = mapped_column(Integer, nullable=False)
    accumulated_depreciation_account_id: Mapped[int] = mapped_column(Integer, nullable=False)
    depreciation_expense_account_id: Mapped[int] = mapped_column(Integer, nullable=False)
    disposal_gain_account_id: Mapped[int] = mapped_column(Integer, nullable=False)
    disposal_loss_account_id: Mapped[int] = mapped_column(Integer, nullable=False)
    write_down_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    write_down_expense_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    appreciation_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    maintenance_expense_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, default=_utcnow, onupdate=_utcnow
    )


class FaSubclass(Base):
    __tablename__ = "fa_subclass"

    code: Mapped[str] = mapped_column(String(20), primary_key=True)
    name: Mapped[str] = mapped_column(String(100), nullable=False)
    fa_class_code: Mapped[str | None] = mapped_column(
        String(20), ForeignKey("fa_class.code", ondelete="RESTRICT"), nullable=True
    )
    default_fa_posting_group_code: Mapped[str | None] = mapped_column(
        String(20), ForeignKey("fa_posting_group.code", ondelete="RESTRICT"), nullable=True
    )
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)


class DepreciationBook(Base):
    __tablename__ = "fa_depreciation_book"

    code: Mapped[str] = mapped_column(String(20), primary_key=True)
    name: Mapped[str] = mapped_column(String(100), nullable=False)
    gl_integration: Mapped[bool] = mapped_column(Boolean, nullable=False, default=True)
    is_default: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)


class FixedAsset(Base):
    __tablename__ = "fa_fixed_asset"

    code: Mapped[str] = mapped_column(String(40), primary_key=True)
    name: Mapped[str] = mapped_column(String(140), nullable=False)
    description: Mapped[str] = mapped_column(String(300), nullable=False, default="")
    fa_class_code: Mapped[str | None] = mapped_column(
        String(20), ForeignKey("fa_class.code", ondelete="RESTRICT"), nullable=True
    )
    fa_subclass_code: Mapped[str | None] = mapped_column(
        String(20), ForeignKey("fa_subclass.code", ondelete="RESTRICT"), nullable=True
    )
    fa_posting_group_code: Mapped[str] = mapped_column(
        String(20), ForeignKey("fa_posting_group.code", ondelete="RESTRICT"), nullable=False
    )
    serial_no: Mapped[str | None] = mapped_column(String(80), nullable=True)
    location_label: Mapped[str] = mapped_column(String(80), nullable=False, default="")
    responsible_employee: Mapped[str] = mapped_column(String(80), nullable=False, default="")
    status: Mapped[str] = mapped_column(String(20), nullable=False, default=FaStatus.ACTIVE.value)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, default=_utcnow, onupdate=_utcnow
    )


class FaDepreciationBookSetup(Base):
    __tablename__ = "fa_asset_depr_book"
    __table_args__ = (
        UniqueConstraint("fa_code", "depreciation_book_code", name="uq_fa_asset_depr_book"),
        CheckConstraint("no_of_depreciation_months >= 0", name="chk_fa_depr_months_nonneg"),
        CheckConstraint("salvage_value >= 0", name="chk_fa_salvage_nonneg"),
    )

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    fa_code: Mapped[str] = mapped_column(
        String(40), ForeignKey("fa_fixed_asset.code", ondelete="CASCADE"), nullable=False
    )
    depreciation_book_code: Mapped[str] = mapped_column(
        String(20), ForeignKey("fa_depreciation_book.code", ondelete="RESTRICT"), nullable=False
    )
    depreciation_method: Mapped[str] = mapped_column(
        String(30), nullable=False, default=DepreciationMethod.STRAIGHT_LINE.value
    )
    depreciation_starting_date: Mapped[date | None] = mapped_column(Date, nullable=True)
    no_of_depreciation_months: Mapped[int] = mapped_column(Integer, nullable=False, default=60)
    salvage_value: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    declining_balance_pct: Mapped[Decimal] = mapped_column(ExactDecimal(9, 4), nullable=False, default=Decimal("0"))

    # 汇总字段（随每次台账过账原子更新，便于高频查询）
    acquisition_cost: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    accumulated_depreciation: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    write_down_amount: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    appreciation_amount: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    book_value: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    last_depreciation_date: Mapped[date | None] = mapped_column(Date, nullable=True)
    disposal_date: Mapped[date | None] = mapped_column(Date, nullable=True)


class FaLedgerEntry(Base):
    __tablename__ = "fa_ledger_entry"
    __table_args__ = (
        Index("idx_fale_asset_book_date", "fa_code", "depreciation_book_code", "posting_date"),
        Index("idx_fale_doc", "document_no", "posting_date"),
    )

    entry_no: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    fa_code: Mapped[str] = mapped_column(
        String(40), ForeignKey("fa_fixed_asset.code", ondelete="RESTRICT"), nullable=False
    )
    depreciation_book_code: Mapped[str] = mapped_column(
        String(20), ForeignKey("fa_depreciation_book.code", ondelete="RESTRICT"), nullable=False
    )
    posting_date: Mapped[date] = mapped_column(Date, nullable=False)
    fa_posting_type: Mapped[str] = mapped_column(String(20), nullable=False)
    document_no: Mapped[str] = mapped_column(String(40), nullable=False)
    amount: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    gl_transaction_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    dimension_set_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    description: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    created_by: Mapped[str] = mapped_column(String(64), nullable=False, default="system")
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)
