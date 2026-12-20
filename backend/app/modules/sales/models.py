"""销售单据与已过账归档表 ORM 模型（对标 BC Table 36/37 + 110/111 + 112/113 + 114/115）。"""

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
    Integer,
    String,
)
from sqlalchemy.orm import Mapped, mapped_column, relationship

from app.infra.db import Base, ExactDecimal


def _utcnow() -> datetime:
    return datetime.now(timezone.utc)


class SalesDocType(StrEnum):
    QUOTE = "quote"
    ORDER = "order"
    INVOICE = "invoice"
    CREDIT_MEMO = "credit_memo"
    RETURN_ORDER = "return_order"
    BLANKET_ORDER = "blanket_order"


class SalesDocStatus(StrEnum):
    DRAFT = "draft"
    RELEASED = "released"
    PARTIALLY_POSTED = "partially_posted"
    POSTED = "posted"
    VOIDED = "voided"


class SalesLineType(StrEnum):
    ITEM = "item"
    FIXED_ASSET = "fixed_asset"
    GL_ACCOUNT = "gl_account"


class SalesHeader(Base):
    __tablename__ = "sal_header"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    document_type: Mapped[str] = mapped_column(String(20), nullable=False, default=SalesDocType.ORDER.value)
    document_no: Mapped[str] = mapped_column(String(40), unique=True, nullable=False)
    customer_code: Mapped[str] = mapped_column(String(40), nullable=False)
    external_document_no: Mapped[str] = mapped_column(String(60), nullable=False, default="")
    order_date: Mapped[date] = mapped_column(Date, nullable=False)
    posting_date: Mapped[date] = mapped_column(Date, nullable=False)
    due_date: Mapped[date | None] = mapped_column(Date, nullable=True)
    currency_code: Mapped[str] = mapped_column(String(10), nullable=False, default="USD")
    vat_bus_group_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    prices_include_vat: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    invoice_discount_pct: Mapped[Decimal] = mapped_column(ExactDecimal(9, 4), nullable=False, default=Decimal("0"))
    invoice_discount_amount_lcy: Mapped[Decimal] = mapped_column(
        ExactDecimal(18, 6), nullable=False, default=Decimal("0")
    )
    applies_to_doc_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    prepayment_pct: Mapped[Decimal] = mapped_column(ExactDecimal(9, 4), nullable=False, default=Decimal("0"))
    prepayment_invoiced_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    prepayment_deducted_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    last_prepmt_invoice_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    status: Mapped[str] = mapped_column(String(24), nullable=False, default=SalesDocStatus.DRAFT.value)
    source_quote_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    blanket_order_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    last_shipment_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    last_invoice_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    description: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    subtotal_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    tax_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    total_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    created_by: Mapped[str] = mapped_column(String(64), nullable=False, default="system")
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, default=_utcnow, onupdate=_utcnow
    )

    lines: Mapped[list[SalesLine]] = relationship(
        "SalesLine",
        back_populates="header",
        cascade="all, delete-orphan",
        order_by="SalesLine.line_no",
    )


class SalesLine(Base):
    __tablename__ = "sal_line"
    __table_args__ = (
        CheckConstraint("quantity != 0", name="chk_sal_line_qty_nonzero"),
        CheckConstraint("unit_price >= 0", name="chk_sal_line_up_nonneg"),
    )

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    header_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("sal_header.id", ondelete="CASCADE"), nullable=False
    )
    line_no: Mapped[int] = mapped_column(Integer, nullable=False)
    line_type: Mapped[str] = mapped_column(String(20), nullable=False, default=SalesLineType.ITEM.value)
    item_code: Mapped[str | None] = mapped_column(String(40), nullable=True)
    fa_code: Mapped[str | None] = mapped_column(String(40), nullable=True)
    gl_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    location_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    uom_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    description: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    quantity: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    unit_price: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    line_discount_pct: Mapped[Decimal] = mapped_column(ExactDecimal(9, 4), nullable=False, default=Decimal("0"))
    line_discount_amount_lcy: Mapped[Decimal] = mapped_column(
        ExactDecimal(18, 6), nullable=False, default=Decimal("0")
    )
    line_amount: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    vat_prod_group_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    lot_no: Mapped[str | None] = mapped_column(String(60), nullable=True)
    serial_no: Mapped[str | None] = mapped_column(String(60), nullable=True)
    quantity_shipped: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    quantity_invoiced: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    qty_to_ship: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    qty_to_invoice: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    shipment_item_entry_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    shipment_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    shipment_line_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    applies_to_item_entry_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    quantity_ordered: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    blanket_order_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    blanket_order_line_no: Mapped[int | None] = mapped_column(Integer, nullable=True)

    header: Mapped[SalesHeader] = relationship("SalesHeader", back_populates="lines")


# ---------------------------------------------------------------------------
# Immutable Posted Sales Archives (BC Table 110/111, 112/113, 114/115)
# ---------------------------------------------------------------------------


class PostedSalesShipmentHeader(Base):
    __tablename__ = "sal_ship_header"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    shipment_no: Mapped[str] = mapped_column(String(40), unique=True, nullable=False)
    order_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    customer_code: Mapped[str] = mapped_column(String(40), nullable=False)
    posting_date: Mapped[date] = mapped_column(Date, nullable=False)
    gl_transaction_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    description: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    created_by: Mapped[str] = mapped_column(String(64), nullable=False, default="system")
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)

    lines: Mapped[list[PostedSalesShipmentLine]] = relationship(
        "PostedSalesShipmentLine",
        back_populates="header",
        cascade="all, delete-orphan",
        order_by="PostedSalesShipmentLine.line_no",
    )


class PostedSalesShipmentLine(Base):
    __tablename__ = "sal_ship_line"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    header_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("sal_ship_header.id", ondelete="CASCADE"), nullable=False
    )
    line_no: Mapped[int] = mapped_column(Integer, nullable=False)
    order_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    order_line_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    item_code: Mapped[str] = mapped_column(String(40), nullable=False)
    location_code: Mapped[str] = mapped_column(String(20), nullable=False)
    uom_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    description: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    quantity: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    quantity_invoiced: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    unit_price: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    vat_prod_group_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    item_ledger_entry_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    is_correction: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    undone: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)

    header: Mapped[PostedSalesShipmentHeader] = relationship("PostedSalesShipmentHeader", back_populates="lines")


class PostedSalesInvoiceHeader(Base):
    __tablename__ = "sal_inv_header"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    invoice_no: Mapped[str] = mapped_column(String(40), unique=True, nullable=False)
    source_document_no: Mapped[str] = mapped_column(String(40), nullable=False)
    customer_code: Mapped[str] = mapped_column(String(40), nullable=False)
    external_document_no: Mapped[str] = mapped_column(String(60), nullable=False, default="")
    posting_date: Mapped[date] = mapped_column(Date, nullable=False)
    due_date: Mapped[date | None] = mapped_column(Date, nullable=True)
    currency_code: Mapped[str] = mapped_column(String(10), nullable=False, default="USD")
    subtotal_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    invoice_discount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    tax_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    total_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    gl_transaction_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    customer_ledger_entry_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    vat_bus_group_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    prices_include_vat: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    is_prepayment: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    prepayment_deducted_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    cancelled: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    cancelled_by_cm_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    description: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    created_by: Mapped[str] = mapped_column(String(64), nullable=False, default="system")
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)

    lines: Mapped[list[PostedSalesInvoiceLine]] = relationship(
        "PostedSalesInvoiceLine",
        back_populates="header",
        cascade="all, delete-orphan",
        order_by="PostedSalesInvoiceLine.line_no",
    )


class PostedSalesInvoiceLine(Base):
    __tablename__ = "sal_inv_line"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    header_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("sal_inv_header.id", ondelete="CASCADE"), nullable=False
    )
    line_no: Mapped[int] = mapped_column(Integer, nullable=False)
    line_type: Mapped[str] = mapped_column(String(20), nullable=False)
    item_code: Mapped[str | None] = mapped_column(String(40), nullable=True)
    fa_code: Mapped[str | None] = mapped_column(String(40), nullable=True)
    gl_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    location_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    description: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    quantity: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    unit_price: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    line_discount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    invoice_discount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    net_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    vat_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    shipment_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    shipment_line_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    vat_prod_group_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    line_discount_pct: Mapped[Decimal] = mapped_column(ExactDecimal(9, 4), nullable=False, default=Decimal("0"))

    header: Mapped[PostedSalesInvoiceHeader] = relationship("PostedSalesInvoiceHeader", back_populates="lines")


class PostedSalesCrMemoHeader(Base):
    __tablename__ = "sal_cm_header"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    credit_memo_no: Mapped[str] = mapped_column(String(40), unique=True, nullable=False)
    source_document_no: Mapped[str] = mapped_column(String(40), nullable=False)
    customer_code: Mapped[str] = mapped_column(String(40), nullable=False)
    external_document_no: Mapped[str] = mapped_column(String(60), nullable=False, default="")
    posting_date: Mapped[date] = mapped_column(Date, nullable=False)
    currency_code: Mapped[str] = mapped_column(String(10), nullable=False, default="USD")
    subtotal_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    tax_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    total_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    gl_transaction_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    customer_ledger_entry_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    description: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    created_by: Mapped[str] = mapped_column(String(64), nullable=False, default="system")
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)

    lines: Mapped[list[PostedSalesCrMemoLine]] = relationship(
        "PostedSalesCrMemoLine",
        back_populates="header",
        cascade="all, delete-orphan",
        order_by="PostedSalesCrMemoLine.line_no",
    )


class PostedSalesCrMemoLine(Base):
    __tablename__ = "sal_cm_line"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    header_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("sal_cm_header.id", ondelete="CASCADE"), nullable=False
    )
    line_no: Mapped[int] = mapped_column(Integer, nullable=False)
    line_type: Mapped[str] = mapped_column(String(20), nullable=False)
    item_code: Mapped[str | None] = mapped_column(String(40), nullable=True)
    fa_code: Mapped[str | None] = mapped_column(String(40), nullable=True)
    gl_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    location_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    description: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    quantity: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    unit_price: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    net_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    vat_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))

    header: Mapped[PostedSalesCrMemoHeader] = relationship("PostedSalesCrMemoHeader", back_populates="lines")
