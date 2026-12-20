"""应付子账（AP）ORM 模型（对标 Business Central Table 93 / 23 / 25）。"""

from __future__ import annotations

from datetime import date, datetime, timezone
from decimal import Decimal
from enum import StrEnum

from sqlalchemy import Boolean, Date, DateTime, ForeignKey, Index, Integer, String
from sqlalchemy.orm import Mapped, mapped_column

from app.infra.db import Base, ExactDecimal


def _utcnow() -> datetime:
    return datetime.now(timezone.utc)


class VendorDocType(StrEnum):
    INVOICE = "invoice"
    CREDIT_MEMO = "credit_memo"
    PAYMENT = "payment"
    REFUND = "refund"


class VendorPostingGroup(Base):
    __tablename__ = "ap_vendor_posting_group"

    code: Mapped[str] = mapped_column(String(20), primary_key=True)
    name: Mapped[str] = mapped_column(String(100), nullable=False)
    payables_account_id: Mapped[int] = mapped_column(Integer, nullable=False)
    payment_disc_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    prepayment_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)


class Vendor(Base):
    __tablename__ = "ap_vendor"

    code: Mapped[str] = mapped_column(String(40), primary_key=True)
    name: Mapped[str] = mapped_column(String(140), nullable=False)
    vendor_posting_group_code: Mapped[str] = mapped_column(
        String(20), ForeignKey("ap_vendor_posting_group.code", ondelete="RESTRICT"), nullable=False
    )
    vat_bus_group_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    currency_code: Mapped[str] = mapped_column(String(10), nullable=False, default="USD")
    payment_terms_days: Mapped[int] = mapped_column(Integer, nullable=False, default=30)
    tax_id: Mapped[str] = mapped_column(String(60), nullable=False, default="")
    email: Mapped[str] = mapped_column(String(120), nullable=False, default="")
    phone: Mapped[str] = mapped_column(String(40), nullable=False, default="")
    address: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    blocked: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, default=_utcnow, onupdate=_utcnow
    )


class VendorLedgerEntry(Base):
    """供应商应付台账分录（贷方应付发票为负值，借方付款/贷项通知单为正值，与总账借正贷负完全一致）。"""

    __tablename__ = "ap_vendor_ledger_entry"
    __table_args__ = (
        Index("idx_vle_vendor_open", "vendor_code", "open", "posting_date"),
        Index("idx_vle_doc", "document_no", "posting_date"),
    )

    entry_no: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    vendor_code: Mapped[str] = mapped_column(
        String(40), ForeignKey("ap_vendor.code", ondelete="RESTRICT"), nullable=False
    )
    posting_date: Mapped[date] = mapped_column(Date, nullable=False)
    due_date: Mapped[date] = mapped_column(Date, nullable=False)
    document_type: Mapped[str] = mapped_column(String(20), nullable=False)
    document_no: Mapped[str] = mapped_column(String(40), nullable=False)
    external_document_no: Mapped[str] = mapped_column(String(60), nullable=False, default="")
    currency_code: Mapped[str] = mapped_column(String(10), nullable=False, default="USD")
    original_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    remaining_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    open: Mapped[bool] = mapped_column(Boolean, nullable=False, default=True)
    gl_transaction_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    description: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    created_by: Mapped[str] = mapped_column(String(64), nullable=False, default="system")
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)


class VendorApplicationEntry(Base):
    __tablename__ = "ap_application_entry"

    entry_no: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    posting_date: Mapped[date] = mapped_column(Date, nullable=False)
    source_entry_no: Mapped[int] = mapped_column(
        Integer, ForeignKey("ap_vendor_ledger_entry.entry_no", ondelete="RESTRICT"), nullable=False
    )
    target_entry_no: Mapped[int] = mapped_column(
        Integer, ForeignKey("ap_vendor_ledger_entry.entry_no", ondelete="RESTRICT"), nullable=False
    )
    amount_applied_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    unapplied: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    unapplied_date: Mapped[date | None] = mapped_column(Date, nullable=True)
    unapplied_by: Mapped[str | None] = mapped_column(String(64), nullable=True)
    unapply_reason: Mapped[str] = mapped_column(String(200), nullable=False, default="")
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)
