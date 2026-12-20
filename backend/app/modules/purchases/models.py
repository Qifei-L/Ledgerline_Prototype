"""采购单据与已过账归档表 ORM 模型（对标 BC Table 38/39 + 120/121 + 122/123 + 124/125）。"""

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


class PurchaseDocType(StrEnum):
    QUOTE = "quote"
    ORDER = "order"
    INVOICE = "invoice"
    CREDIT_MEMO = "credit_memo"
    RETURN_ORDER = "return_order"
    BLANKET_ORDER = "blanket_order"


class PurchaseDocStatus(StrEnum):
    DRAFT = "draft"
    RELEASED = "released"
    PARTIALLY_POSTED = "partially_posted"
    POSTED = "posted"
    VOIDED = "voided"


class PurchaseLineType(StrEnum):
    ITEM = "item"
    FIXED_ASSET = "fixed_asset"
    GL_ACCOUNT = "gl_account"
    ITEM_CHARGE = "item_charge"


# ---------------------------------------------------------------------------
# Working Documents (BC Table 38 / 39)
# ---------------------------------------------------------------------------


class PurchaseHeader(Base):
    __tablename__ = "pur_header"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    document_type: Mapped[str] = mapped_column(String(20), nullable=False, default=PurchaseDocType.ORDER.value)
    document_no: Mapped[str] = mapped_column(String(40), unique=True, nullable=False)
    vendor_code: Mapped[str] = mapped_column(String(40), nullable=False)
    vendor_invoice_no: Mapped[str] = mapped_column(String(60), nullable=False, default="")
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
    wht_tax_type_code: Mapped[str | None] = mapped_column(String(30), nullable=True)
    wht_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    non_deductible_vat_lcy: Mapped[Decimal] = mapped_column(
        ExactDecimal(18, 6), nullable=False, default=Decimal("0")
    )
    applies_to_doc_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    prepayment_pct: Mapped[Decimal] = mapped_column(ExactDecimal(9, 4), nullable=False, default=Decimal("0"))
    prepayment_invoiced_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    prepayment_deducted_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    last_prepmt_invoice_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    over_receipt_tolerance_pct: Mapped[Decimal] = mapped_column(ExactDecimal(9, 4), nullable=False, default=Decimal("0"))
    blanket_order_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    status: Mapped[str] = mapped_column(String(24), nullable=False, default=PurchaseDocStatus.DRAFT.value)
    source_quote_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    last_receipt_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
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

    lines: Mapped[list[PurchaseLine]] = relationship(
        "PurchaseLine",
        back_populates="header",
        cascade="all, delete-orphan",
        order_by="PurchaseLine.line_no",
    )


class PurchaseLine(Base):
    __tablename__ = "pur_line"
    __table_args__ = (
        CheckConstraint("quantity != 0", name="chk_pur_line_qty_nonzero"),
        CheckConstraint("unit_cost >= 0", name="chk_pur_line_uc_nonneg"),
    )

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    header_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("pur_header.id", ondelete="CASCADE"), nullable=False
    )
    line_no: Mapped[int] = mapped_column(Integer, nullable=False)
    line_type: Mapped[str] = mapped_column(String(20), nullable=False, default=PurchaseLineType.ITEM.value)
    item_code: Mapped[str | None] = mapped_column(String(40), nullable=True)
    fa_code: Mapped[str | None] = mapped_column(String(40), nullable=True)
    gl_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    location_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    uom_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    description: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    quantity: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    unit_cost: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    line_discount_pct: Mapped[Decimal] = mapped_column(ExactDecimal(9, 4), nullable=False, default=Decimal("0"))
    line_discount_amount_lcy: Mapped[Decimal] = mapped_column(
        ExactDecimal(18, 6), nullable=False, default=Decimal("0")
    )
    line_amount: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    vat_prod_group_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    non_deductible_vat_amount_lcy: Mapped[Decimal] = mapped_column(
        ExactDecimal(18, 6), nullable=False, default=Decimal("0")
    )
    lot_no: Mapped[str | None] = mapped_column(String(60), nullable=True)
    serial_no: Mapped[str | None] = mapped_column(String(60), nullable=True)
    quantity_received: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    quantity_invoiced: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    qty_to_receive: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    qty_to_invoice: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    receipt_item_entry_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    receipt_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    receipt_line_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    applies_to_item_entry_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    quantity_ordered: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    blanket_order_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    blanket_order_line_no: Mapped[int | None] = mapped_column(Integer, nullable=True)

    header: Mapped[PurchaseHeader] = relationship("PurchaseHeader", back_populates="lines")


# ---------------------------------------------------------------------------
# Immutable Posted Document Archives (BC Table 120/121, 122/123, 124/125)
# ---------------------------------------------------------------------------


class PostedPurchaseReceiptHeader(Base):
    __tablename__ = "pur_rcpt_header"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    receipt_no: Mapped[str] = mapped_column(String(40), unique=True, nullable=False)
    order_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    vendor_code: Mapped[str] = mapped_column(String(40), nullable=False)
    posting_date: Mapped[date] = mapped_column(Date, nullable=False)
    gl_transaction_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    description: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    created_by: Mapped[str] = mapped_column(String(64), nullable=False, default="system")
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)

    lines: Mapped[list[PostedPurchaseReceiptLine]] = relationship(
        "PostedPurchaseReceiptLine",
        back_populates="header",
        cascade="all, delete-orphan",
        order_by="PostedPurchaseReceiptLine.line_no",
    )


class PostedPurchaseReceiptLine(Base):
    __tablename__ = "pur_rcpt_line"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    header_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("pur_rcpt_header.id", ondelete="CASCADE"), nullable=False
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
    unit_cost: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    vat_prod_group_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    item_ledger_entry_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    is_correction: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    undone: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)

    header: Mapped[PostedPurchaseReceiptHeader] = relationship("PostedPurchaseReceiptHeader", back_populates="lines")


class PostedPurchaseInvoiceHeader(Base):
    __tablename__ = "pur_inv_header"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    invoice_no: Mapped[str] = mapped_column(String(40), unique=True, nullable=False)
    source_document_no: Mapped[str] = mapped_column(String(40), nullable=False)
    vendor_code: Mapped[str] = mapped_column(String(40), nullable=False)
    vendor_invoice_no: Mapped[str] = mapped_column(String(60), nullable=False, default="")
    posting_date: Mapped[date] = mapped_column(Date, nullable=False)
    due_date: Mapped[date | None] = mapped_column(Date, nullable=True)
    currency_code: Mapped[str] = mapped_column(String(10), nullable=False, default="USD")
    subtotal_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    invoice_discount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    tax_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    non_deductible_vat_lcy: Mapped[Decimal] = mapped_column(
        ExactDecimal(18, 6), nullable=False, default=Decimal("0")
    )
    wht_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    total_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    net_payable_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    gl_transaction_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    vendor_ledger_entry_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    vat_bus_group_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    prices_include_vat: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    wht_tax_type_code: Mapped[str | None] = mapped_column(String(30), nullable=True)
    is_prepayment: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    prepayment_deducted_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    cancelled: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    cancelled_by_cm_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    description: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    created_by: Mapped[str] = mapped_column(String(64), nullable=False, default="system")
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)

    lines: Mapped[list[PostedPurchaseInvoiceLine]] = relationship(
        "PostedPurchaseInvoiceLine",
        back_populates="header",
        cascade="all, delete-orphan",
        order_by="PostedPurchaseInvoiceLine.line_no",
    )


class PostedPurchaseInvoiceLine(Base):
    __tablename__ = "pur_inv_line"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    header_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("pur_inv_header.id", ondelete="CASCADE"), nullable=False
    )
    line_no: Mapped[int] = mapped_column(Integer, nullable=False)
    line_type: Mapped[str] = mapped_column(String(20), nullable=False)
    item_code: Mapped[str | None] = mapped_column(String(40), nullable=True)
    fa_code: Mapped[str | None] = mapped_column(String(40), nullable=True)
    gl_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    location_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    description: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    quantity: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    unit_cost: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    line_discount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    invoice_discount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    net_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    vat_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    non_deductible_vat_lcy: Mapped[Decimal] = mapped_column(
        ExactDecimal(18, 6), nullable=False, default=Decimal("0")
    )
    receipt_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    receipt_line_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    applies_to_item_entry_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    vat_prod_group_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    line_discount_pct: Mapped[Decimal] = mapped_column(ExactDecimal(9, 4), nullable=False, default=Decimal("0"))

    header: Mapped[PostedPurchaseInvoiceHeader] = relationship("PostedPurchaseInvoiceHeader", back_populates="lines")


class PostedPurchaseCrMemoHeader(Base):
    __tablename__ = "pur_cm_header"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    credit_memo_no: Mapped[str] = mapped_column(String(40), unique=True, nullable=False)
    source_document_no: Mapped[str] = mapped_column(String(40), nullable=False)
    vendor_code: Mapped[str] = mapped_column(String(40), nullable=False)
    vendor_cr_memo_no: Mapped[str] = mapped_column(String(60), nullable=False, default="")
    posting_date: Mapped[date] = mapped_column(Date, nullable=False)
    currency_code: Mapped[str] = mapped_column(String(10), nullable=False, default="USD")
    subtotal_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    tax_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    total_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    gl_transaction_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    vendor_ledger_entry_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    description: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    created_by: Mapped[str] = mapped_column(String(64), nullable=False, default="system")
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)

    lines: Mapped[list[PostedPurchaseCrMemoLine]] = relationship(
        "PostedPurchaseCrMemoLine",
        back_populates="header",
        cascade="all, delete-orphan",
        order_by="PostedPurchaseCrMemoLine.line_no",
    )


class PostedPurchaseCrMemoLine(Base):
    __tablename__ = "pur_cm_line"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    header_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("pur_cm_header.id", ondelete="CASCADE"), nullable=False
    )
    line_no: Mapped[int] = mapped_column(Integer, nullable=False)
    line_type: Mapped[str] = mapped_column(String(20), nullable=False)
    item_code: Mapped[str | None] = mapped_column(String(40), nullable=True)
    fa_code: Mapped[str | None] = mapped_column(String(40), nullable=True)
    gl_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    location_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    description: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    quantity: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    unit_cost: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    net_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    vat_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))

    header: Mapped[PostedPurchaseCrMemoHeader] = relationship("PostedPurchaseCrMemoHeader", back_populates="lines")
