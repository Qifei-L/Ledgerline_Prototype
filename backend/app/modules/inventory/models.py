"""存货子账 ORM 模型（对标 Microsoft Dynamics 365 Business Central）。

表映射关系：
- Location (BC Table 14): 仓库/地点主数据（含在途仓与负库存开关）
- InventoryPostingGroup (BC Table 94): 存货过账组默认科目
- InventoryPostingSetup (BC Table 5813): (Location × InventoryPostingGroup) 存货过账矩阵覆盖
- Item (BC Table 27): 物料卡（5 种成本计价法 + 批次/序列号追踪策略 + 税组关联）
- ItemUnitOfMeasure (BC Table 5404): 物料专属辅助计量单位换算
- ItemLedgerEntry (BC Table 32): 不可篡改的存货数量台账分录（含 open/remaining_quantity）
- ItemValueEntry (BC Table 5802): 不可篡改的存货价值分录（Direct Cost / Item Charge / Revaluation / Variance）
- ItemApplicationEntry (BC Table 339): 出入库成本层核销追溯表（FIFO / LIFO / Specific）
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


class ItemType(StrEnum):
    INVENTORY = "inventory"
    SERVICE = "service"
    NON_INVENTORY = "non_inventory"


class CostingMethod(StrEnum):
    FIFO = "fifo"
    LIFO = "lifo"
    AVERAGE = "average"
    STANDARD = "standard"
    SPECIFIC = "specific"


class TrackingPolicy(StrEnum):
    NONE = "none"
    LOT = "lot"
    SERIAL = "serial"


class ItemLedgerEntryType(StrEnum):
    PURCHASE = "purchase"
    SALE = "sale"
    POSITIVE_ADJMT = "positive_adjmt"
    NEGATIVE_ADJMT = "negative_adjmt"
    TRANSFER = "transfer"
    CONSUMPTION = "consumption"
    OUTPUT = "output"


class ValueEntryType(StrEnum):
    DIRECT_COST = "direct_cost"
    ITEM_CHARGE = "item_charge"
    REVALUATION = "revaluation"
    VARIANCE = "variance"
    ROUNDING = "rounding"


class AllocationBasis(StrEnum):
    QUANTITY = "quantity"
    AMOUNT = "amount"


# ---------------------------------------------------------------------------
# 1. Location (BC Table 14) & Inventory Posting Group / Setup (Table 94 & 5813)
# ---------------------------------------------------------------------------


class Location(Base):
    """仓库/地点主数据（BC Table 14）。"""

    __tablename__ = "inv_location"

    code: Mapped[str] = mapped_column(String(20), primary_key=True)
    name: Mapped[str] = mapped_column(String(100), nullable=False)
    address: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    use_as_in_transit: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    allow_negative_stock: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    blocked: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, default=_utcnow, onupdate=_utcnow
    )


class InventoryPostingGroup(Base):
    """存货过账组（BC Table 94），提供默认存货/COGS/调整/差异科目。"""

    __tablename__ = "inv_posting_group"

    code: Mapped[str] = mapped_column(String(20), primary_key=True)
    name: Mapped[str] = mapped_column(String(100), nullable=False)
    inventory_account_id: Mapped[int] = mapped_column(Integer, nullable=False)
    cogs_account_id: Mapped[int] = mapped_column(Integer, nullable=False)
    adjustment_account_id: Mapped[int] = mapped_column(Integer, nullable=False)
    variance_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    interim_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, default=_utcnow, onupdate=_utcnow
    )


class InventoryPostingSetup(Base):
    """存货过账设置矩阵（BC Table 5813）：按 Location × InventoryPostingGroup 覆盖默认科目。"""

    __tablename__ = "inv_posting_setup"
    __table_args__ = (
        UniqueConstraint(
            "location_code",
            "inv_posting_group_code",
            name="uq_inv_posting_setup_loc_grp",
        ),
    )

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    location_code: Mapped[str] = mapped_column(
        String(20), ForeignKey("inv_location.code", ondelete="RESTRICT"), nullable=False
    )
    inv_posting_group_code: Mapped[str] = mapped_column(
        String(20), ForeignKey("inv_posting_group.code", ondelete="RESTRICT"), nullable=False
    )
    inventory_account_id: Mapped[int] = mapped_column(Integer, nullable=False)
    cogs_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    adjustment_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    variance_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    interim_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, default=_utcnow, onupdate=_utcnow
    )


# ---------------------------------------------------------------------------
# 2. Item Card (BC Table 27) & Item Unit of Measure (BC Table 5404)
# ---------------------------------------------------------------------------


class Item(Base):
    """物料主数据（BC Table 27）。"""

    __tablename__ = "inv_item"
    __table_args__ = (
        CheckConstraint("standard_cost >= 0", name="chk_inv_item_std_cost_nonneg"),
        CheckConstraint("unit_price >= 0", name="chk_inv_item_unit_price_nonneg"),
        CheckConstraint("reorder_point >= 0", name="chk_inv_item_reorder_nonneg"),
    )

    code: Mapped[str] = mapped_column(String(40), primary_key=True)
    name: Mapped[str] = mapped_column(String(140), nullable=False)
    description: Mapped[str] = mapped_column(String(300), nullable=False, default="")
    item_type: Mapped[str] = mapped_column(String(20), nullable=False, default=ItemType.INVENTORY.value)
    base_uom_code: Mapped[str] = mapped_column(String(20), nullable=False)
    costing_method: Mapped[str] = mapped_column(String(20), nullable=False, default=CostingMethod.FIFO.value)
    standard_cost: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    unit_cost: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    unit_price: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    inv_posting_group_code: Mapped[str | None] = mapped_column(
        String(20), ForeignKey("inv_posting_group.code", ondelete="RESTRICT"), nullable=True
    )
    vat_prod_group_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    tracking_policy: Mapped[str] = mapped_column(String(16), nullable=False, default=TrackingPolicy.NONE.value)
    reorder_point: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    blocked: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, default=_utcnow, onupdate=_utcnow
    )


class ItemUnitOfMeasure(Base):
    """物料专属辅助计量单位（BC Table 5404），优先于全局 UOM 分类换算。"""

    __tablename__ = "inv_item_uom"
    __table_args__ = (
        UniqueConstraint("item_code", "uom_code", name="uq_inv_item_uom"),
        CheckConstraint("qty_per_base_uom > 0", name="chk_inv_item_uom_qty_pos"),
    )

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    item_code: Mapped[str] = mapped_column(
        String(40), ForeignKey("inv_item.code", ondelete="CASCADE"), nullable=False
    )
    uom_code: Mapped[str] = mapped_column(String(20), nullable=False)
    qty_per_base_uom: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)


# ---------------------------------------------------------------------------
# 3. Item Ledger Entry (Table 32), Value Entry (Table 5802), Item Application (Table 339)
# ---------------------------------------------------------------------------


class ItemLedgerEntry(Base):
    """存货台账分录（BC Table 32）：记录物理数量变动与未核销成本层（remaining_quantity）。"""

    __tablename__ = "inv_item_ledger_entry"
    __table_args__ = (
        Index("idx_ile_item_loc_open", "item_code", "location_code", "open", "posting_date"),
        Index("idx_ile_doc", "document_no", "posting_date"),
        Index("idx_ile_lot_serial", "item_code", "location_code", "lot_no", "serial_no"),
    )

    entry_no: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    posting_date: Mapped[date] = mapped_column(Date, nullable=False)
    entry_type: Mapped[str] = mapped_column(String(20), nullable=False)
    document_type: Mapped[str] = mapped_column(String(32), nullable=False, default="item_journal")
    document_no: Mapped[str] = mapped_column(String(40), nullable=False)
    item_code: Mapped[str] = mapped_column(
        String(40), ForeignKey("inv_item.code", ondelete="RESTRICT"), nullable=False
    )
    location_code: Mapped[str] = mapped_column(
        String(20), ForeignKey("inv_location.code", ondelete="RESTRICT"), nullable=False
    )
    uom_code: Mapped[str] = mapped_column(String(20), nullable=False)
    quantity: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    base_uom_code: Mapped[str] = mapped_column(String(20), nullable=False)
    base_quantity: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    remaining_quantity: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    invoiced_quantity: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    positive: Mapped[bool] = mapped_column(Boolean, nullable=False)
    open: Mapped[bool] = mapped_column(Boolean, nullable=False, default=True)
    completely_invoiced: Mapped[bool] = mapped_column(Boolean, nullable=False, default=True)
    lot_no: Mapped[str | None] = mapped_column(String(60), nullable=True)
    serial_no: Mapped[str | None] = mapped_column(String(60), nullable=True)
    expiration_date: Mapped[date | None] = mapped_column(Date, nullable=True)
    unit_cost: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    cost_amount_actual: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    cost_amount_expected: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    gl_transaction_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    dimension_set_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    description: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    created_by: Mapped[str] = mapped_column(String(64), nullable=False, default="system")
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)


class ItemValueEntry(Base):
    """存货价值分录（BC Table 5802）：记录直接成本、落地费用分摊（Item Charge）、重估与标准成本差异。"""

    __tablename__ = "inv_value_entry"
    __table_args__ = (
        Index("idx_ive_ile", "item_ledger_entry_no"),
        Index("idx_ive_item_loc_date", "item_code", "location_code", "posting_date"),
    )

    entry_no: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    item_ledger_entry_no: Mapped[int] = mapped_column(
        Integer, ForeignKey("inv_item_ledger_entry.entry_no", ondelete="RESTRICT"), nullable=False
    )
    posting_date: Mapped[date] = mapped_column(Date, nullable=False)
    entry_type: Mapped[str] = mapped_column(String(20), nullable=False)
    document_no: Mapped[str] = mapped_column(String(40), nullable=False)
    item_code: Mapped[str] = mapped_column(String(40), nullable=False)
    location_code: Mapped[str] = mapped_column(String(20), nullable=False)
    item_charge_code: Mapped[str | None] = mapped_column(String(40), nullable=True)
    expected_cost: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    valued_quantity: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    invoiced_quantity: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    cost_amount_actual: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    cost_amount_expected: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    cost_posted_to_gl: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    gl_transaction_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    description: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    created_by: Mapped[str] = mapped_column(String(64), nullable=False, default="system")
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)


class ItemApplicationEntry(Base):
    """存货出入库核销关系（BC Table 339）：精确追踪每笔出库消耗了哪几笔入库成本层。"""

    __tablename__ = "inv_item_application_entry"
    __table_args__ = (
        Index("idx_iae_in", "inbound_item_entry_no"),
        Index("idx_iae_out", "outbound_item_entry_no"),
        CheckConstraint("quantity > 0", name="chk_iae_qty_pos"),
    )

    entry_no: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    inbound_item_entry_no: Mapped[int] = mapped_column(
        Integer, ForeignKey("inv_item_ledger_entry.entry_no", ondelete="RESTRICT"), nullable=False
    )
    outbound_item_entry_no: Mapped[int] = mapped_column(
        Integer, ForeignKey("inv_item_ledger_entry.entry_no", ondelete="RESTRICT"), nullable=False
    )
    posting_date: Mapped[date] = mapped_column(Date, nullable=False)
    quantity: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    applied_cost_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)
