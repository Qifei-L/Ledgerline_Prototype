"""应收子账（AR）ORM 模型（对标 Business Central Table 92 / 18 / 21）。"""

from __future__ import annotations

from datetime import date, datetime, timezone
from decimal import Decimal
from enum import StrEnum

from sqlalchemy import Boolean, CheckConstraint, Date, DateTime, ForeignKey, Index, Integer, String
from sqlalchemy.orm import Mapped, mapped_column

from app.infra.db import Base, ExactDecimal


def _utcnow() -> datetime:
    return datetime.now(timezone.utc)


class CustomerDocType(StrEnum):
    INVOICE = "invoice"
    CREDIT_MEMO = "credit_memo"
    RECEIPT = "receipt"
    REFUND = "refund"
    FINANCE_CHARGE = "finance_charge"


class CustomerPostingGroup(Base):
    __tablename__ = "ar_customer_posting_group"

    code: Mapped[str] = mapped_column(String(20), primary_key=True)
    name: Mapped[str] = mapped_column(String(100), nullable=False)
    receivables_account_id: Mapped[int] = mapped_column(Integer, nullable=False)
    sales_revenue_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    payment_disc_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    prepayment_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)


class Customer(Base):
    __tablename__ = "ar_customer"
    __table_args__ = (
        CheckConstraint("credit_limit_lcy >= 0", name="chk_ar_cust_credit_nonneg"),
    )

    code: Mapped[str] = mapped_column(String(40), primary_key=True)
    name: Mapped[str] = mapped_column(String(140), nullable=False)
    customer_posting_group_code: Mapped[str] = mapped_column(
        String(20), ForeignKey("ar_customer_posting_group.code", ondelete="RESTRICT"), nullable=False
    )
    vat_bus_group_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    currency_code: Mapped[str] = mapped_column(String(10), nullable=False, default="USD")
    payment_terms_days: Mapped[int] = mapped_column(Integer, nullable=False, default=30)
    credit_limit_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    tax_id: Mapped[str] = mapped_column(String(60), nullable=False, default="")
    email: Mapped[str] = mapped_column(String(120), nullable=False, default="")
    phone: Mapped[str] = mapped_column(String(40), nullable=False, default="")
    address: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    blocked: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, default=_utcnow, onupdate=_utcnow
    )


class CustomerLedgerEntry(Base):
    """客户应收台账分录（借方应收发票为正值，贷方收款/红字冲销为负值，与总账借正贷负完全一致）。"""

    __tablename__ = "ar_customer_ledger_entry"
    __table_args__ = (
        Index("idx_cle_cust_open", "customer_code", "open", "posting_date"),
        Index("idx_cle_doc", "document_no", "posting_date"),
    )

    entry_no: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    customer_code: Mapped[str] = mapped_column(
        String(40), ForeignKey("ar_customer.code", ondelete="RESTRICT"), nullable=False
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


class CustomerApplicationEntry(Base):
    __tablename__ = "ar_application_entry"

    entry_no: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    posting_date: Mapped[date] = mapped_column(Date, nullable=False)
    source_entry_no: Mapped[int] = mapped_column(
        Integer, ForeignKey("ar_customer_ledger_entry.entry_no", ondelete="RESTRICT"), nullable=False
    )
    target_entry_no: Mapped[int] = mapped_column(
        Integer, ForeignKey("ar_customer_ledger_entry.entry_no", ondelete="RESTRICT"), nullable=False
    )
    amount_applied_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    unapplied: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    unapplied_date: Mapped[date | None] = mapped_column(Date, nullable=True)
    unapplied_by: Mapped[str | None] = mapped_column(String(64), nullable=True)
    unapply_reason: Mapped[str] = mapped_column(String(200), nullable=False, default="")
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)
