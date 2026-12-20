from __future__ import annotations

from datetime import date, datetime
from decimal import Decimal
from enum import StrEnum

from sqlalchemy import (
    text,
    Boolean,
    CheckConstraint,
    Date,
    DateTime,
    ForeignKey,
    Index,
    Integer,
    String,
    UniqueConstraint,
    func,
)
from sqlalchemy.orm import Mapped, mapped_column, relationship

from app.core.state_machine import DocumentStatus
from app.infra.db import Base, ExactDecimal


class AccountType(StrEnum):
    POSTING = "posting"
    HEADING = "heading"
    TOTAL = "total"
    BEGIN_TOTAL = "begin_total"
    END_TOTAL = "end_total"


class IncomeBalance(StrEnum):
    INCOME_STATEMENT = "income_statement"
    BALANCE_SHEET = "balance_sheet"


class AccountCategory(StrEnum):
    ASSETS = "assets"
    LIABILITIES = "liabilities"
    EQUITY = "equity"
    INCOME = "income"
    COST_OF_GOODS_SOLD = "cost_of_goods_sold"
    EXPENSE = "expense"


class DebitCreditRestriction(StrEnum):
    BOTH = "both"
    DEBIT = "debit"
    CREDIT = "credit"


class SourceCurrencyPosting(StrEnum):
    ANY = "any"
    SAME_CURRENCY = "same_currency"
    MULTIPLE_CURRENCIES = "multiple_currencies"


class GlSetup(Base):
    """对应 BC Table 98 General Ledger Setup（单行全局配置，id 固定为 1）。"""

    __tablename__ = "gl_setup"
    __table_args__ = (CheckConstraint("id = 1", name="chk_gl_setup_singleton"),)

    id: Mapped[int] = mapped_column(Integer, primary_key=True, default=1)
    lcy_code: Mapped[str] = mapped_column(String(10), nullable=False, default="USD")
    amount_rounding_precision: Mapped[Decimal] = mapped_column(
        ExactDecimal(18, 6), nullable=False, default=Decimal("0.01")
    )
    additional_reporting_ccy: Mapped[str | None] = mapped_column(String(10), nullable=True)
    acy_rounding_precision: Mapped[Decimal | None] = mapped_column(
        ExactDecimal(18, 6), nullable=True
    )
    allow_posting_from: Mapped[date | None] = mapped_column(Date, nullable=True)
    allow_posting_to: Mapped[date | None] = mapped_column(Date, nullable=True)
    lock_date: Mapped[date | None] = mapped_column(Date, nullable=True)
    default_voucher_no_series: Mapped[str | None] = mapped_column(String(20), nullable=True)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, server_default=func.now(), onupdate=func.now()
    )


class GlAccount(Base):
    """对应 BC Table 15 G/L Account（科目表），使用代理主键 id + 大写唯一业务编号 code。"""

    __tablename__ = "gl_account"
    __table_args__ = (
        CheckConstraint(
            "account_type IN ('posting', 'heading', 'total', 'begin_total', 'end_total')",
            name="chk_gl_account_type",
        ),
        CheckConstraint(
            "income_balance IN ('income_statement', 'balance_sheet')",
            name="chk_gl_account_income_balance",
        ),
        CheckConstraint(
            "debit_credit IN ('both', 'debit', 'credit')",
            name="chk_gl_account_debit_credit",
        ),
    )

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    code: Mapped[str] = mapped_column(String(20), nullable=False, unique=True, index=True)
    name: Mapped[str] = mapped_column(String(100), nullable=False)
    search_name: Mapped[str] = mapped_column(String(100), nullable=False, index=True)
    account_type: Mapped[str] = mapped_column(
        String(20), nullable=False, default=AccountType.POSTING.value
    )
    income_balance: Mapped[str] = mapped_column(String(20), nullable=False)
    account_category: Mapped[str | None] = mapped_column(String(30), nullable=True)
    debit_credit: Mapped[str] = mapped_column(
        String(10), nullable=False, default=DebitCreditRestriction.BOTH.value
    )
    direct_posting: Mapped[bool] = mapped_column(Boolean, nullable=False, default=True)
    blocked: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    reconciliation_account: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    indentation: Mapped[int] = mapped_column(Integer, nullable=False, default=0)
    source_currency_code: Mapped[str | None] = mapped_column(String(10), nullable=True)
    source_currency_posting: Mapped[str] = mapped_column(
        String(20), nullable=False, default=SourceCurrencyPosting.ANY.value
    )
    source_currency_revaluation: Mapped[bool] = mapped_column(
        Boolean, nullable=False, default=False
    )
    global_dim_1_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    global_dim_2_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    created_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, server_default=func.now()
    )
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, server_default=func.now(), onupdate=func.now()
    )


class JournalVoucher(Base):
    """记账凭证头（现代单据状态机：draft -> posted -> reversed / draft -> voided），过账后锁定留存不删除。"""

    __tablename__ = "journal_voucher"
    __table_args__ = (
        CheckConstraint(
            "status IN ('draft', 'posted', 'reversed', 'voided')",
            name="chk_journal_voucher_status",
        ),
        Index("idx_journal_voucher_status_date", "status", "posting_date"),
        Index(
            "uq_journal_voucher_active_no",
            "voucher_no",
            unique=True,
            sqlite_where=text("voucher_no IS NOT NULL AND status IN ('draft', 'posted')"),
            postgresql_where=text("voucher_no IS NOT NULL AND status IN ('draft', 'posted')"),
        ),
    )

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    voucher_no: Mapped[str | None] = mapped_column(String(20), nullable=True, index=True)
    no_series_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    posting_date: Mapped[date] = mapped_column(Date, nullable=False, index=True)
    document_date: Mapped[date] = mapped_column(Date, nullable=False)
    document_type: Mapped[str | None] = mapped_column(String(20), nullable=True)
    external_document_no: Mapped[str | None] = mapped_column(String(35), nullable=True)
    description: Mapped[str] = mapped_column(String(100), nullable=False, default="")

    source_code: Mapped[str | None] = mapped_column(String(10), nullable=True, default="GENJNL")
    reason_code: Mapped[str | None] = mapped_column(String(10), nullable=True)
    system_created: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    is_closing_entry: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)

    status: Mapped[str] = mapped_column(
        String(20), nullable=False, default=DocumentStatus.DRAFT.value, index=True
    )
    posted_transaction_no: Mapped[int | None] = mapped_column(Integer, nullable=True, index=True)
    posted_register_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    posted_by: Mapped[str | None] = mapped_column(String(50), nullable=True)
    posted_at: Mapped[datetime | None] = mapped_column(DateTime(timezone=True), nullable=True)

    created_by: Mapped[str] = mapped_column(String(50), nullable=False, default="system")
    created_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, server_default=func.now()
    )
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, server_default=func.now(), onupdate=func.now()
    )

    lines: Mapped[list[JournalVoucherLine]] = relationship(
        "JournalVoucherLine",
        back_populates="voucher",
        cascade="all, delete-orphan",
        order_by="JournalVoucherLine.line_no",
    )


class JournalVoucherLine(Base):
    """记账凭证明细行（挂在凭证头下，复用凭证头的日期与凭证号）。"""

    __tablename__ = "journal_voucher_line"
    __table_args__ = (
        UniqueConstraint("voucher_id", "line_no", name="uq_voucher_line_no"),
    )

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    voucher_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("journal_voucher.id", ondelete="CASCADE"), nullable=False, index=True
    )
    line_no: Mapped[int] = mapped_column(Integer, nullable=False)
    account_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("gl_account.id"), nullable=False, index=True
    )
    description: Mapped[str] = mapped_column(String(100), nullable=False, default="")

    amount: Mapped[Decimal] = mapped_column(ExactDecimal(20, 6), nullable=False)
    correction: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    source_currency_code: Mapped[str | None] = mapped_column(String(10), nullable=True)
    source_amount: Mapped[Decimal | None] = mapped_column(ExactDecimal(20, 6), nullable=True)
    acy_amount: Mapped[Decimal | None] = mapped_column(ExactDecimal(20, 6), nullable=True)
    dimension_set_id: Mapped[int | None] = mapped_column(Integer, nullable=True)

    voucher: Mapped[JournalVoucher] = relationship("JournalVoucher", back_populates="lines")


class GlEntry(Base):
    """对应 BC Table 17 G/L Entry（只增不改总账分录，带符号 amount + correction 红字标记）。"""

    __tablename__ = "gl_entry"
    __table_args__ = (
        Index("idx_gl_entry_account_date", "account_id", "posting_date", "entry_no"),
        Index("idx_gl_entry_tx", "transaction_no"),
        Index("idx_gl_entry_doc_date", "document_no", "posting_date"),
    )

    entry_no: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    transaction_no: Mapped[int] = mapped_column(Integer, nullable=False)
    account_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("gl_account.id"), nullable=False
    )
    posting_date: Mapped[date] = mapped_column(Date, nullable=False)
    document_date: Mapped[date] = mapped_column(Date, nullable=False)
    document_type: Mapped[str | None] = mapped_column(String(20), nullable=True)
    document_no: Mapped[str] = mapped_column(String(20), nullable=False)
    external_document_no: Mapped[str | None] = mapped_column(String(35), nullable=True)
    description: Mapped[str] = mapped_column(String(100), nullable=False, default="")

    amount: Mapped[Decimal] = mapped_column(ExactDecimal(20, 6), nullable=False)
    debit_amount: Mapped[Decimal] = mapped_column(ExactDecimal(20, 6), nullable=False)
    credit_amount: Mapped[Decimal] = mapped_column(ExactDecimal(20, 6), nullable=False)
    correction: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)

    source_currency_code: Mapped[str | None] = mapped_column(String(10), nullable=True)
    source_amount: Mapped[Decimal | None] = mapped_column(ExactDecimal(20, 6), nullable=True)

    acy_amount: Mapped[Decimal] = mapped_column(
        ExactDecimal(20, 6), nullable=False, default=Decimal(0)
    )
    acy_debit_amount: Mapped[Decimal] = mapped_column(
        ExactDecimal(20, 6), nullable=False, default=Decimal(0)
    )
    acy_credit_amount: Mapped[Decimal] = mapped_column(
        ExactDecimal(20, 6), nullable=False, default=Decimal(0)
    )

    dimension_set_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    source_code: Mapped[str | None] = mapped_column(String(10), nullable=True)
    reason_code: Mapped[str | None] = mapped_column(String(10), nullable=True)
    journal_batch_name: Mapped[str | None] = mapped_column(String(20), nullable=True)
    system_created_entry: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    is_closing_entry: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    user_id: Mapped[str] = mapped_column(String(50), nullable=False, default="system")

    reversed: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    reversed_by_entry_no: Mapped[int | None] = mapped_column(
        Integer, ForeignKey("gl_entry.entry_no"), nullable=True
    )
    reversed_entry_no: Mapped[int | None] = mapped_column(
        Integer, ForeignKey("gl_entry.entry_no"), nullable=True
    )

    created_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, server_default=func.now()
    )


class GlRegister(Base):
    """对应 BC Table 45 G/L Register（审计过账批次登记，记录每次过账生成的连续分录号区间）。"""

    __tablename__ = "gl_register"

    register_no: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    from_entry_no: Mapped[int] = mapped_column(
        Integer, ForeignKey("gl_entry.entry_no"), nullable=False
    )
    to_entry_no: Mapped[int] = mapped_column(
        Integer, ForeignKey("gl_entry.entry_no"), nullable=False
    )
    creation_date: Mapped[date] = mapped_column(Date, nullable=False)
    source_code: Mapped[str | None] = mapped_column(String(10), nullable=True)
    journal_batch_name: Mapped[str | None] = mapped_column(String(20), nullable=True)
    user_id: Mapped[str] = mapped_column(String(50), nullable=False, default="system")
    reversed: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    created_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, server_default=func.now()
    )


class GlSequence(Base):
    """跨 SQLite/PostgreSQL 通用原子发号器表（用于分配连续 transaction_no 等）。"""

    __tablename__ = "gl_sequence"

    name: Mapped[str] = mapped_column(String(50), primary_key=True)
    last_value: Mapped[int] = mapped_column(Integer, nullable=False, default=0)


class AccountingPeriod(Base):
    """对应 BC Table 50 Accounting Period（会计期间与财年开关账）。"""

    __tablename__ = "accounting_period"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    starting_date: Mapped[date] = mapped_column(Date, nullable=False, unique=True, index=True)
    end_date: Mapped[date] = mapped_column(Date, nullable=False)
    name: Mapped[str] = mapped_column(String(50), nullable=False)
    fiscal_year: Mapped[int] = mapped_column(Integer, nullable=False, index=True)
    new_fiscal_year: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    closed: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    date_locked: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    created_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, server_default=func.now()
    )
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, server_default=func.now(), onupdate=func.now()
    )


class DimensionValuePosting(StrEnum):
    OPTIONAL = "optional"
    CODE_MANDATORY = "code_mandatory"
    SAME_CODE = "same_code"
    NO_CODE = "no_code"


class Dimension(Base):
    """对应 BC Table 348 Dimension（维度定义，如 DEPT、PROJ）。"""

    __tablename__ = "dimension"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    code: Mapped[str] = mapped_column(String(20), nullable=False, unique=True, index=True)
    name: Mapped[str] = mapped_column(String(100), nullable=False)
    blocked: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    created_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, server_default=func.now()
    )


class DimensionValue(Base):
    """对应 BC Table 349 Dimension Value（维度值，如 DEPT=SALES）。"""

    __tablename__ = "dimension_value"
    __table_args__ = (
        UniqueConstraint("dimension_id", "code", name="uq_dimension_value_code"),
    )

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    dimension_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("dimension.id", ondelete="CASCADE"), nullable=False, index=True
    )
    code: Mapped[str] = mapped_column(String(20), nullable=False)
    name: Mapped[str] = mapped_column(String(100), nullable=False)
    blocked: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    created_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, server_default=func.now()
    )


class DimensionSet(Base):
    """对应 BC Dimension Set ID 去重主表（相同维度组合全局复用同一个整数 ID）。"""

    __tablename__ = "dimension_set"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    signature: Mapped[str] = mapped_column(String(500), nullable=False, unique=True, index=True)
    created_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, server_default=func.now()
    )


class DimensionSetEntry(Base):
    """对应 BC Table 480 Dimension Set Entry（支持报表按任意单个维度高速筛选）。"""

    __tablename__ = "dimension_set_entry"
    __table_args__ = (
        UniqueConstraint("dimension_set_id", "dimension_id", name="uq_dim_set_entry_dim"),
        Index("idx_dim_set_entry_dim_val", "dimension_id", "dimension_value_id"),
    )

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    dimension_set_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("dimension_set.id", ondelete="CASCADE"), nullable=False, index=True
    )
    dimension_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("dimension.id"), nullable=False
    )
    dimension_value_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("dimension_value.id"), nullable=False
    )


class AccountDefaultDimension(Base):
    """对应 BC Table 352 Default Dimension（科目级维度必填/锁定/禁止规则）。"""

    __tablename__ = "account_default_dimension"
    __table_args__ = (
        UniqueConstraint("account_id", "dimension_id", name="uq_acct_default_dim"),
        CheckConstraint(
            "value_posting IN ('optional', 'code_mandatory', 'same_code', 'no_code')",
            name="chk_acct_default_dim_posting",
        ),
    )

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    account_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("gl_account.id", ondelete="CASCADE"), nullable=False, index=True
    )
    dimension_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("dimension.id"), nullable=False
    )
    dimension_value_id: Mapped[int | None] = mapped_column(
        Integer, ForeignKey("dimension_value.id"), nullable=True
    )
    value_posting: Mapped[str] = mapped_column(
        String(20), nullable=False, default=DimensionValuePosting.OPTIONAL.value
    )


class ValuationMethod(StrEnum):
    ALWAYS = "always"
    LOWEST_VALUE = "lowest_value"


class Currency(Base):
    """币种主数据（含默认汇兑损益科目，配合 SAP TCURR 汇率表与 FAGL_FCV 期末重估）。"""

    __tablename__ = "currency"

    code: Mapped[str] = mapped_column(String(10), primary_key=True)
    name: Mapped[str] = mapped_column(String(60), nullable=False)
    rounding_precision: Mapped[Decimal] = mapped_column(
        ExactDecimal(18, 6), nullable=False, default=Decimal("0.01")
    )
    unrealized_gain_account_id: Mapped[int | None] = mapped_column(
        Integer, ForeignKey("gl_account.id"), nullable=True
    )
    unrealized_loss_account_id: Mapped[int | None] = mapped_column(
        Integer, ForeignKey("gl_account.id"), nullable=True
    )
    realized_gain_account_id: Mapped[int | None] = mapped_column(
        Integer, ForeignKey("gl_account.id"), nullable=True
    )
    realized_loss_account_id: Mapped[int | None] = mapped_column(
        Integer, ForeignKey("gl_account.id"), nullable=True
    )
    created_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, server_default=func.now()
    )
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, server_default=func.now(), onupdate=func.now()
    )


class ExchangeRate(Base):
    """SAP TCURR 风格汇率表：支持汇率类型（M/CLOSING/AVG/B/G）及大面额换算比率（如 100 JPY）。"""

    __tablename__ = "exchange_rate"
    __table_args__ = (
        UniqueConstraint(
            "from_currency",
            "to_currency",
            "rate_type",
            "effective_date",
            name="uq_fx_rate_key",
        ),
        Index("idx_fx_rate_lookup", "from_currency", "to_currency", "rate_type", "effective_date"),
    )

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    from_currency: Mapped[str] = mapped_column(
        String(10), ForeignKey("currency.code"), nullable=False
    )
    to_currency: Mapped[str] = mapped_column(
        String(10), ForeignKey("currency.code"), nullable=False
    )
    rate_type: Mapped[str] = mapped_column(String(15), nullable=False, default="M")
    effective_date: Mapped[date] = mapped_column(Date, nullable=False)
    rate: Mapped[Decimal] = mapped_column(ExactDecimal(20, 10), nullable=False)
    ratio_from: Mapped[int] = mapped_column(Integer, nullable=False, default=1)
    ratio_to: Mapped[int] = mapped_column(Integer, nullable=False, default=1)
    created_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, server_default=func.now()
    )
