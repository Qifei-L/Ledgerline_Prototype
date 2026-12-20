"""跨子账一般日记账（Composite General Journal）ORM 模型。
位于业务编排层（与 purchases / sales 同级），向下单向编排 gl / payables / receivables / bank / tax，零循环依赖。
"""

from __future__ import annotations

from datetime import date, datetime, timezone
from decimal import Decimal
from enum import StrEnum

from sqlalchemy import Boolean, CheckConstraint, Date, DateTime, ForeignKey, Index, Integer, String
from sqlalchemy.orm import Mapped, mapped_column, relationship

from app.infra.db import Base, ExactDecimal


def _utcnow() -> datetime:
    return datetime.now(timezone.utc)


class JournalStatus(StrEnum):
    DRAFT = "draft"
    POSTED = "posted"
    REVERSED = "reversed"
    VOIDED = "voided"


class JournalAccountType(StrEnum):
    GL_ACCOUNT = "gl_account"
    VENDOR = "vendor"
    CUSTOMER = "customer"
    BANK_ACCOUNT = "bank_account"
    FIXED_ASSET = "fixed_asset"


class CompositeJournalHeader(Base):
    __tablename__ = "jnl_composite_header"
    __table_args__ = (
        Index("idx_cjnl_batch_status", "batch_code", "status", "posting_date"),
    )

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    voucher_no: Mapped[str] = mapped_column(String(40), unique=True, nullable=False)
    # FIXME(arch-review): batch_code 源自传统 BC 无凭证头工作底稿（Gen. Journal Batch）概念，
    # 与当前以凭证单据（draft -> posted -> reversed/voided + 独立发号）为核心的单据流冲突，后续重构表头时应剥离。
    batch_code: Mapped[str] = mapped_column(String(30), nullable=False, default="DEFAULT")
    posting_date: Mapped[date] = mapped_column(Date, nullable=False)
    document_date: Mapped[date] = mapped_column(Date, nullable=False)
    external_document_no: Mapped[str] = mapped_column(String(60), nullable=False, default="")
    description: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    # FIXME(arch-review): auto_reverse_date / auto_post_reversal 在一般日记账过账事务中同步写未来期间冲回分录，
    # 与一般日记账职责及会计期间开关账边界冲突（预提/周期性冲回应归入独立的周期性凭证/期末模板机制），前端已移除，待后端清理。
    auto_reverse_date: Mapped[date | None] = mapped_column(Date, nullable=True)
    auto_post_reversal: Mapped[bool] = mapped_column(Boolean, nullable=False, default=True)
    reversed_from_voucher_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    reversal_voucher_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    status: Mapped[str] = mapped_column(String(20), nullable=False, default=JournalStatus.DRAFT.value)
    gl_transaction_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    created_by: Mapped[str] = mapped_column(String(64), nullable=False, default="system")
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, default=_utcnow, onupdate=_utcnow
    )

    lines: Mapped[list[CompositeJournalLine]] = relationship(
        "CompositeJournalLine",
        back_populates="header",
        cascade="all, delete-orphan",
        order_by="CompositeJournalLine.line_no",
    )


class CompositeJournalLine(Base):
    __tablename__ = "jnl_composite_line"
    __table_args__ = (
        CheckConstraint("amount != 0", name="chk_cjnl_line_amt_nonzero"),
    )

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    header_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("jnl_composite_header.id", ondelete="CASCADE"), nullable=False
    )
    line_no: Mapped[int] = mapped_column(Integer, nullable=False)
    account_type: Mapped[str] = mapped_column(String(20), nullable=False, default=JournalAccountType.GL_ACCOUNT.value)
    gl_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    subledger_code: Mapped[str | None] = mapped_column(String(40), nullable=True)
    subledger_doc_type: Mapped[str | None] = mapped_column(String(20), nullable=True)
    depreciation_book_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    due_date: Mapped[date | None] = mapped_column(Date, nullable=True)
    applies_to_doc_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    description: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    amount: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    source_currency_code: Mapped[str | None] = mapped_column(String(10), nullable=True)
    source_amount: Mapped[Decimal | None] = mapped_column(ExactDecimal(18, 6), nullable=True)
    # 行级自动拆税（适用于 gl_account 费用/收入行）
    # NOTE(arch-convergence): 税务写入统一收敛至 L5 采购/销售单据（窗口 ①）与本 L5 跨子账凭证行（窗口 ②）；
    # 后续纯税调整（tax_only）及手工 WHT 代扣行亦应在此处扩展编排，不再在 L3 tax 模块暴露独立纯税凭证窗口。
    vat_bus_group_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    vat_prod_group_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    vat_direction: Mapped[str | None] = mapped_column(String(20), nullable=True)  # "purchase" | "sales"
    prices_include_vat: Mapped[bool] = mapped_column(Boolean, nullable=False, default=True)
    dimension_set_id: Mapped[int | None] = mapped_column(Integer, nullable=True)

    header: Mapped[CompositeJournalHeader] = relationship("CompositeJournalHeader", back_populates="lines")
