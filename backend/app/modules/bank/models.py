from __future__ import annotations

from datetime import date, datetime, timezone
from decimal import Decimal
from enum import StrEnum

from sqlalchemy import Boolean, Date, DateTime, ForeignKey, Integer, String, UniqueConstraint
from sqlalchemy.orm import Mapped, mapped_column, relationship

from app.infra.db import Base, ExactDecimal


def _utcnow() -> datetime:
    return datetime.now(timezone.utc)


class BalAccountType(StrEnum):
    NONE = "none"
    GL_ACCOUNT = "gl_account"
    BANK_ACCOUNT = "bank_account"


class BankDocumentType(StrEnum):
    RECEIPT = "receipt"
    PAYMENT = "payment"
    TRANSFER = "transfer"
    ADJUSTMENT = "adjustment"
    REVERSAL = "reversal"


class StatementStatus(StrEnum):
    OPEN = "open"
    APPLIED = "applied"
    CLOSED = "closed"


class ReconciliationStatus(StrEnum):
    OPEN = "open"
    POSTED = "posted"


class BankPostingGroup(Base):
    """BC 银行账户过账组：将银行账户映射到总账资产类控制科目，彻底解耦业务与科目表。"""

    __tablename__ = "bank_posting_group"

    code: Mapped[str] = mapped_column(String(20), primary_key=True)
    name: Mapped[str] = mapped_column(String(120), nullable=False)
    gl_account_id: Mapped[int] = mapped_column(Integer, nullable=False, index=True)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), default=_utcnow, nullable=False)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), default=_utcnow, onupdate=_utcnow, nullable=False
    )


class BankAccount(Base):
    """银行账户主数据（支持本位币与外币账户、独立编号序列与末次对账余额追踪）。"""

    __tablename__ = "bank_account"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    code: Mapped[str] = mapped_column(String(20), unique=True, nullable=False, index=True)
    name: Mapped[str] = mapped_column(String(120), nullable=False)
    bank_name: Mapped[str] = mapped_column(String(120), nullable=False, default="")
    account_no: Mapped[str] = mapped_column(String(64), nullable=False, default="")
    swift_code: Mapped[str] = mapped_column(String(32), nullable=False, default="")
    currency_code: Mapped[str | None] = mapped_column(String(10), nullable=True)
    posting_group_code: Mapped[str] = mapped_column(
        String(20), ForeignKey("bank_posting_group.code", ondelete="RESTRICT"), nullable=False
    )
    no_series_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    blocked: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    last_statement_no: Mapped[str] = mapped_column(String(40), nullable=False, default="")
    last_statement_balance: Mapped[Decimal] = mapped_column(
        ExactDecimal(), nullable=False, default=Decimal("0")
    )
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), default=_utcnow, nullable=False)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), default=_utcnow, onupdate=_utcnow, nullable=False
    )


class PaymentMethod(Base):
    """付款方式（如 CASH / WIRE / CARD），可绑定默认对方银行或总账科目。"""

    __tablename__ = "payment_method"

    code: Mapped[str] = mapped_column(String(20), primary_key=True)
    description: Mapped[str] = mapped_column(String(120), nullable=False)
    bal_account_type: Mapped[str] = mapped_column(
        String(20), nullable=False, default=BalAccountType.NONE.value
    )
    bal_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), default=_utcnow, nullable=False)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), default=_utcnow, onupdate=_utcnow, nullable=False
    )


class BankLedgerEntry(Base):
    """不可变银行子账明细（只追加、不物理删除，与 G/L Transaction 一一锚定）。"""

    __tablename__ = "bank_ledger_entry"

    entry_no: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    bank_account_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("bank_account.id", ondelete="RESTRICT"), nullable=False, index=True
    )
    posting_date: Mapped[date] = mapped_column(Date, nullable=False, index=True)
    document_type: Mapped[str] = mapped_column(String(20), nullable=False)
    document_no: Mapped[str] = mapped_column(String(40), nullable=False, index=True)
    description: Mapped[str] = mapped_column(String(255), nullable=False, default="")
    currency_code: Mapped[str | None] = mapped_column(String(10), nullable=True)
    amount: Mapped[Decimal] = mapped_column(ExactDecimal(), nullable=False)
    amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(), nullable=False)
    remaining_amount: Mapped[Decimal] = mapped_column(ExactDecimal(), nullable=False)
    open: Mapped[bool] = mapped_column(Boolean, nullable=False, default=True, index=True)
    statement_status: Mapped[str] = mapped_column(
        String(20), nullable=False, default=StatementStatus.OPEN.value
    )
    statement_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    statement_line_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    gl_transaction_no: Mapped[int] = mapped_column(Integer, nullable=False, index=True)
    gl_entry_no: Mapped[int] = mapped_column(Integer, nullable=False)
    reversed: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    reversed_by_entry_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), default=_utcnow, nullable=False)


class BankReconciliation(Base):
    """银行对账单头。"""

    __tablename__ = "bank_reconciliation"
    __table_args__ = (
        UniqueConstraint("bank_account_id", "statement_no", name="uq_bank_recon_stmt_no"),
    )

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    bank_account_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("bank_account.id", ondelete="RESTRICT"), nullable=False, index=True
    )
    statement_no: Mapped[str] = mapped_column(String(40), nullable=False)
    statement_date: Mapped[date] = mapped_column(Date, nullable=False)
    balance_last_statement: Mapped[Decimal] = mapped_column(
        ExactDecimal(), nullable=False, default=Decimal("0")
    )
    statement_ending_balance: Mapped[Decimal] = mapped_column(
        ExactDecimal(), nullable=False, default=Decimal("0")
    )
    status: Mapped[str] = mapped_column(
        String(20), nullable=False, default=ReconciliationStatus.OPEN.value
    )
    posted_at: Mapped[datetime | None] = mapped_column(DateTime(timezone=True), nullable=True)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), default=_utcnow, nullable=False)

    lines: Mapped[list[BankReconciliationLine]] = relationship(
        back_populates="reconciliation",
        cascade="all, delete-orphan",
        order_by="BankReconciliationLine.line_no",
    )


class BankReconciliationLine(Base):
    """银行对账单流水行（用于与未勾兑的 BankLedgerEntry 一一匹配）。"""

    __tablename__ = "bank_reconciliation_line"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    reconciliation_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("bank_reconciliation.id", ondelete="CASCADE"), nullable=False, index=True
    )
    line_no: Mapped[int] = mapped_column(Integer, nullable=False)
    transaction_date: Mapped[date] = mapped_column(Date, nullable=False)
    description: Mapped[str] = mapped_column(String(255), nullable=False, default="")
    statement_amount: Mapped[Decimal] = mapped_column(ExactDecimal(), nullable=False)
    matched_entry_no: Mapped[int | None] = mapped_column(
        Integer, ForeignKey("bank_ledger_entry.entry_no", ondelete="SET NULL"), nullable=True
    )
    adjustment_gl_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    adjustment_description: Mapped[str] = mapped_column(String(255), nullable=False, default="")

    reconciliation: Mapped[BankReconciliation] = relationship(back_populates="lines")
