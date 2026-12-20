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
    Numeric,
    String,
    UniqueConstraint,
)
from sqlalchemy.orm import Mapped, mapped_column, relationship

from app.infra.db import Base


def _utcnow() -> datetime:
    return datetime.now(timezone.utc)


class TaxTypeKind(StrEnum):
    VAT = "vat"
    WHT = "wht"
    OTHER = "other"


class TaxAmountType(StrEnum):
    """对标 Odoo account.tax.amount_type，覆盖全球 6 大地区（中/港/新/东南亚/英/美）。"""

    PERCENT = "percent"  # 价外百分比税（VAT / GST / US Sales Tax）
    FIXED = "fixed"  # 从量定额税（美国每件/每加仑消费税、中国从量消费税）
    DIVISION = "division"  # 价内百分比税（中国从价消费税：base * rate / (100 - rate)）


class TaxCalcType(StrEnum):
    NORMAL = "normal"
    REVERSE_CHARGE = "reverse_charge"
    FULL_VAT = "full_vat"
    GROSS_UP = "gross_up"


class AllocationDirection(StrEnum):
    SALES = "sales"
    PURCHASE = "purchase"


class AccountSource(StrEnum):
    FIXED = "fixed"
    LINE_ACCOUNT = "line_account"


class VatDirection(StrEnum):
    INPUT = "input"
    OUTPUT = "output"


class WhtDirection(StrEnum):
    PAYABLE = "payable"
    RECEIVABLE = "receivable"


class WhtPayeeType(StrEnum):
    RESIDENT = "resident"
    NON_RESIDENT = "non_resident"


class WhtNature(StrEnum):
    RESIDENT_SERVICES_15 = "resident_services_15"
    RESIDENT_ROYALTIES_15 = "resident_royalties_15"
    RESIDENT_INTEREST_15 = "resident_interest_15"
    RESIDENT_RENT_10 = "resident_rent_10"
    NON_RESIDENT_14 = "non_resident_14"
    CUSTOM = "custom"


class SettlementKind(StrEnum):
    VAT = "vat"
    WHT = "wht"


# ---------------------------------------------------------------------------
# 一、三级税率配置（Odoo 全球原语 + 生效日期税率历史）
# ---------------------------------------------------------------------------


class VatBusGroup(Base):
    """税务业务过账组（客户/供应商维度，如 DOMESTIC、EXPORT、IMPORT）。"""

    __tablename__ = "tax_vat_bus_groups"

    code: Mapped[str] = mapped_column(String(20), primary_key=True)
    description: Mapped[str] = mapped_column(String(200), nullable=False, default="")
    blocked: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), default=_utcnow)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), default=_utcnow, onupdate=_utcnow
    )


class VatProdGroup(Base):
    """税务产品过账组（商品/服务维度，如 STD10、ZERO、EXEMPT、SPECIFIC10）。"""

    __tablename__ = "tax_vat_prod_groups"

    code: Mapped[str] = mapped_column(String(20), primary_key=True)
    description: Mapped[str] = mapped_column(String(200), nullable=False, default="")
    blocked: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), default=_utcnow)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), default=_utcnow, onupdate=_utcnow
    )


class TaxType(Base):
    """
    税种定义（VAT / WHT / OTHER）：
    - amount_type: percent / fixed / division
    - fixed_amount: amount_type=fixed 时的单位定额税（每件/每升）
    - base_factor_num / base_factor_den: 精确有理数计税基数系数（如印尼 PPN 11/12、柬埔寨 9/10 或 1/5）
    - jurisdiction_code: 税局/管辖区编码（支持美国州/县/市多税局独立结转）
    """

    __tablename__ = "tax_types"
    __table_args__ = (
        CheckConstraint("rate_pct >= 0 AND rate_pct <= 100", name="ck_tax_type_rate_range"),
        CheckConstraint("base_factor_num > 0 AND base_factor_den > 0", name="ck_tax_type_base_factor_pos"),
    )

    code: Mapped[str] = mapped_column(String(20), primary_key=True)
    description: Mapped[str] = mapped_column(String(200), nullable=False, default="")
    kind: Mapped[str] = mapped_column(String(16), nullable=False, default=TaxTypeKind.VAT.value)
    amount_type: Mapped[str] = mapped_column(
        String(16), nullable=False, default=TaxAmountType.PERCENT.value
    )
    rate_pct: Mapped[Decimal] = mapped_column(Numeric(9, 4), nullable=False, default=Decimal("0"))
    fixed_amount: Mapped[Decimal] = mapped_column(Numeric(20, 6), nullable=False, default=Decimal("0"))
    base_factor_num: Mapped[int] = mapped_column(Integer, nullable=False, default=1)
    base_factor_den: Mapped[int] = mapped_column(Integer, nullable=False, default=1)
    calc_type: Mapped[str] = mapped_column(
        String(24), nullable=False, default=TaxCalcType.NORMAL.value
    )
    jurisdiction_code: Mapped[str | None] = mapped_column(String(32), nullable=True)
    unrealized: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    in_register: Mapped[bool] = mapped_column(Boolean, nullable=False, default=True)
    blocked: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), default=_utcnow)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), default=_utcnow, onupdate=_utcnow
    )

    allocations: Mapped[list[TaxTypeAllocation]] = relationship(
        back_populates="tax_type",
        cascade="all, delete-orphan",
        order_by="TaxTypeAllocation.line_no",
    )
    rates: Mapped[list[TaxTypeRate]] = relationship(
        back_populates="tax_type",
        cascade="all, delete-orphan",
        order_by="TaxTypeRate.effective_from",
    )


class TaxTypeRate(Base):
    """税率生效日期历史表：按业务日期命中 [effective_from, effective_to] 区间税率。"""

    __tablename__ = "tax_type_rates"
    __table_args__ = (
        CheckConstraint("rate_pct >= 0 AND rate_pct <= 100", name="ck_tax_type_rate_hist_range"),
        Index("ix_tax_type_rates_lookup", "tax_type_code", "effective_from"),
    )

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    tax_type_code: Mapped[str] = mapped_column(
        String(20), ForeignKey("tax_types.code", ondelete="CASCADE"), nullable=False
    )
    effective_from: Mapped[date] = mapped_column(Date, nullable=False)
    effective_to: Mapped[date | None] = mapped_column(Date, nullable=True)
    rate_pct: Mapped[Decimal] = mapped_column(Numeric(9, 4), nullable=False)
    description: Mapped[str] = mapped_column(String(200), nullable=False, default="")

    tax_type: Mapped[TaxType] = relationship(back_populates="rates")


class TaxTypeAllocation(Base):
    """
    税额分录分配规则（对标 Odoo account.tax.repartition.line）：
    - direction: sales / purchase
    - pct: 分配比例（-100..100，非 0；非反向征收各方向之和必须等于 100，反向征收之和必须等于 0）
    - account_source: fixed（固定税科目）或 line_account（计入业务行原费用/资产科目）
    - tax_tag_codes: 申报表栏次标签（逗号分隔，如 "+UK_B1,+SG_B6,+CN_OUT13"）
    """

    __tablename__ = "tax_type_allocations"
    __table_args__ = (
        UniqueConstraint("tax_type_code", "line_no", name="uq_tax_type_alloc_line"),
        CheckConstraint("line_no > 0", name="ck_tax_alloc_line_no_pos"),
        CheckConstraint("pct <> 0 AND pct >= -100 AND pct <= 100", name="ck_tax_alloc_pct_range"),
    )

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    tax_type_code: Mapped[str] = mapped_column(
        String(20), ForeignKey("tax_types.code", ondelete="CASCADE"), nullable=False
    )
    line_no: Mapped[int] = mapped_column(Integer, nullable=False)
    direction: Mapped[str] = mapped_column(String(16), nullable=False)
    pct: Mapped[Decimal] = mapped_column(Numeric(9, 4), nullable=False)
    account_source: Mapped[str] = mapped_column(
        String(16), nullable=False, default=AccountSource.FIXED.value
    )
    gl_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    unrealized_gl_account_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    tax_tag_codes: Mapped[str] = mapped_column(String(200), nullable=False, default="")

    tax_type: Mapped[TaxType] = relationship(back_populates="allocations")


class VatPostingSetup(Base):
    """税务过账设置矩阵（BusGroup × ProdGroup -> 有序税种链）。"""

    __tablename__ = "tax_vat_posting_setup"
    __table_args__ = (
        UniqueConstraint("bus_group_code", "prod_group_code", name="uq_vat_posting_setup_pair"),
    )

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    bus_group_code: Mapped[str] = mapped_column(
        String(20), ForeignKey("tax_vat_bus_groups.code"), nullable=False
    )
    prod_group_code: Mapped[str] = mapped_column(
        String(20), ForeignKey("tax_vat_prod_groups.code"), nullable=False
    )
    description: Mapped[str] = mapped_column(String(200), nullable=False, default="")
    vat_identifier: Mapped[str] = mapped_column(String(40), nullable=False, default="")
    vat_clause_code: Mapped[str | None] = mapped_column(String(40), nullable=True)
    blocked: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), default=_utcnow)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), default=_utcnow, onupdate=_utcnow
    )

    taxes: Mapped[list[VatPostingSetupTax]] = relationship(
        back_populates="setup",
        cascade="all, delete-orphan",
        order_by="VatPostingSetupTax.seq",
    )


class VatPostingSetupTax(Base):
    """过账设置下的有序税种链（affects_subsequent_base + is_base_affected 对标 Odoo）。"""

    __tablename__ = "tax_vat_posting_setup_taxes"
    __table_args__ = (
        UniqueConstraint("setup_id", "seq", name="uq_setup_tax_seq"),
        UniqueConstraint("setup_id", "tax_type_code", name="uq_setup_tax_type"),
        CheckConstraint("seq > 0", name="ck_setup_tax_seq_pos"),
    )

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    setup_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("tax_vat_posting_setup.id", ondelete="CASCADE"), nullable=False
    )
    seq: Mapped[int] = mapped_column(Integer, nullable=False)
    tax_type_code: Mapped[str] = mapped_column(
        String(20), ForeignKey("tax_types.code"), nullable=False
    )
    affects_subsequent_base: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    is_base_affected: Mapped[bool] = mapped_column(Boolean, nullable=False, default=True)

    setup: Mapped[VatPostingSetup] = relationship(back_populates="taxes")


# ---------------------------------------------------------------------------
# 二、税务子账分录（全量三币种 Source / LCY / ACY + 管辖区 + 申报格标签）
# ---------------------------------------------------------------------------


class VatEntry(Base):
    """增值税/流转税明细子账（支持 0% 零税率留痕、负数红字、管辖区拆分与申报栏次标签）。"""

    __tablename__ = "tax_vat_entries"
    __table_args__ = (
        Index("ix_vat_entries_reporting_date", "vat_reporting_date"),
        Index("ix_vat_entries_gl_tx", "gl_transaction_no"),
        Index("ix_vat_entries_open", "closed", "reversed", "vat_reporting_date"),
    )

    entry_no: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    posting_date: Mapped[date] = mapped_column(Date, nullable=False)
    vat_reporting_date: Mapped[date] = mapped_column(Date, nullable=False)
    document_type: Mapped[str] = mapped_column(String(32), nullable=False, default="voucher")
    document_no: Mapped[str] = mapped_column(String(40), nullable=False)
    direction: Mapped[str] = mapped_column(String(16), nullable=False)  # input | output
    tax_type_code: Mapped[str] = mapped_column(String(20), nullable=False)
    tax_kind: Mapped[str] = mapped_column(String(16), nullable=False, default=TaxTypeKind.VAT.value)
    calc_type: Mapped[str] = mapped_column(
        String(24), nullable=False, default=TaxCalcType.NORMAL.value
    )
    jurisdiction_code: Mapped[str | None] = mapped_column(String(32), nullable=True)
    tax_tag_codes: Mapped[str] = mapped_column(String(200), nullable=False, default="")
    rate_pct: Mapped[Decimal] = mapped_column(Numeric(9, 4), nullable=False)
    bus_group_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    prod_group_code: Mapped[str | None] = mapped_column(String(20), nullable=True)

    # 本位币（LCY）金额（带符号：贷项通知单/红字记负）
    base_amount: Mapped[Decimal] = mapped_column(Numeric(20, 6), nullable=False, default=Decimal("0"))
    vat_amount: Mapped[Decimal] = mapped_column(Numeric(20, 6), nullable=False, default=Decimal("0"))
    non_deductible_base: Mapped[Decimal] = mapped_column(
        Numeric(20, 6), nullable=False, default=Decimal("0")
    )
    non_deductible_amount: Mapped[Decimal] = mapped_column(
        Numeric(20, 6), nullable=False, default=Decimal("0")
    )
    unrealized_base: Mapped[Decimal] = mapped_column(
        Numeric(20, 6), nullable=False, default=Decimal("0")
    )
    unrealized_amount: Mapped[Decimal] = mapped_column(
        Numeric(20, 6), nullable=False, default=Decimal("0")
    )

    # 原币种（Source Currency）
    source_currency_code: Mapped[str | None] = mapped_column(String(10), nullable=True)
    source_base_amount: Mapped[Decimal | None] = mapped_column(Numeric(20, 6), nullable=True)
    source_vat_amount: Mapped[Decimal | None] = mapped_column(Numeric(20, 6), nullable=True)

    # 附加报告币种（ACY）
    additional_currency_code: Mapped[str | None] = mapped_column(String(10), nullable=True)
    additional_base_amount: Mapped[Decimal | None] = mapped_column(Numeric(20, 6), nullable=True)
    additional_vat_amount: Mapped[Decimal | None] = mapped_column(Numeric(20, 6), nullable=True)

    # 总账与审计关联
    gl_account_id: Mapped[int] = mapped_column(Integer, nullable=False)
    gl_transaction_no: Mapped[int] = mapped_column(Integer, nullable=False)
    dimension_set_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    counterparty_type: Mapped[str | None] = mapped_column(String(24), nullable=True)
    counterparty_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    counterparty_name: Mapped[str] = mapped_column(String(200), nullable=False, default="")
    counterparty_tin: Mapped[str] = mapped_column(String(64), nullable=False, default="")
    description: Mapped[str] = mapped_column(String(255), nullable=False, default="")
    source_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    reason_code: Mapped[str | None] = mapped_column(String(20), nullable=True)

    # 结转与冲销状态
    closed: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    closed_by_settlement_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    reversed: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    reversed_entry_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    reversed_by_entry_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), default=_utcnow)


class WhtEntry(Base):
    """预提税明细子账（支持三币种、TIN、管辖区及负数红字退税）。"""

    __tablename__ = "tax_wht_entries"
    __table_args__ = (
        Index("ix_wht_entries_posting_date", "posting_date"),
        Index("ix_wht_entries_gl_tx", "gl_transaction_no"),
        Index("ix_wht_entries_open", "closed", "reversed", "posting_date"),
    )

    entry_no: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    posting_date: Mapped[date] = mapped_column(Date, nullable=False)
    document_type: Mapped[str] = mapped_column(String(32), nullable=False, default="voucher")
    document_no: Mapped[str] = mapped_column(String(40), nullable=False)
    direction: Mapped[str] = mapped_column(
        String(16), nullable=False, default=WhtDirection.PAYABLE.value
    )
    tax_type_code: Mapped[str] = mapped_column(String(20), nullable=False)
    jurisdiction_code: Mapped[str | None] = mapped_column(String(32), nullable=True)
    wht_nature: Mapped[str] = mapped_column(
        String(40), nullable=False, default=WhtNature.CUSTOM.value
    )
    payee_type: Mapped[str] = mapped_column(
        String(20), nullable=False, default=WhtPayeeType.RESIDENT.value
    )
    gross_up: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    rate_pct: Mapped[Decimal] = mapped_column(Numeric(9, 4), nullable=False)

    # 本位币（LCY）金额
    taxable_base: Mapped[Decimal] = mapped_column(Numeric(20, 6), nullable=False, default=Decimal("0"))
    wht_amount: Mapped[Decimal] = mapped_column(Numeric(20, 6), nullable=False, default=Decimal("0"))

    # 原币种（Source Currency）
    source_currency_code: Mapped[str | None] = mapped_column(String(10), nullable=True)
    source_taxable_base: Mapped[Decimal | None] = mapped_column(Numeric(20, 6), nullable=True)
    source_wht_amount: Mapped[Decimal | None] = mapped_column(Numeric(20, 6), nullable=True)

    # 附加报告币种（ACY）
    additional_currency_code: Mapped[str | None] = mapped_column(String(10), nullable=True)
    additional_taxable_base: Mapped[Decimal | None] = mapped_column(Numeric(20, 6), nullable=True)
    additional_wht_amount: Mapped[Decimal | None] = mapped_column(Numeric(20, 6), nullable=True)

    # 往来与税务登记
    counterparty_no: Mapped[str | None] = mapped_column(String(40), nullable=True)
    counterparty_name: Mapped[str] = mapped_column(String(200), nullable=False, default="")
    counterparty_tin: Mapped[str] = mapped_column(String(64), nullable=False, default="")
    certificate_no: Mapped[str | None] = mapped_column(String(64), nullable=True)

    # 总账与审计关联
    gl_account_id: Mapped[int] = mapped_column(Integer, nullable=False)
    gl_transaction_no: Mapped[int] = mapped_column(Integer, nullable=False)
    dimension_set_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    description: Mapped[str] = mapped_column(String(255), nullable=False, default="")
    source_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    reason_code: Mapped[str | None] = mapped_column(String(20), nullable=True)

    # 结转与冲销状态
    closed: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    closed_by_settlement_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    reversed: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    reversed_entry_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    reversed_by_entry_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), default=_utcnow)


class TaxSettlement(Base):
    """VAT / WHT 期末结转主记录（支持按管辖区独立结转、LCY+ACY 同步清零与原子冲销）。"""

    __tablename__ = "tax_settlements"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    settlement_kind: Mapped[str] = mapped_column(String(16), nullable=False)  # vat | wht
    jurisdiction_code: Mapped[str | None] = mapped_column(String(32), nullable=True)
    document_no: Mapped[str] = mapped_column(String(40), nullable=False)
    from_date: Mapped[date] = mapped_column(Date, nullable=False)
    to_date: Mapped[date] = mapped_column(Date, nullable=False)
    settlement_date: Mapped[date] = mapped_column(Date, nullable=False)
    settlement_gl_account_id: Mapped[int] = mapped_column(Integer, nullable=False)
    gl_transaction_no: Mapped[int] = mapped_column(Integer, nullable=False)
    output_amount: Mapped[Decimal] = mapped_column(Numeric(20, 6), nullable=False, default=Decimal("0"))
    input_amount: Mapped[Decimal] = mapped_column(Numeric(20, 6), nullable=False, default=Decimal("0"))
    net_payable_amount: Mapped[Decimal] = mapped_column(
        Numeric(20, 6), nullable=False, default=Decimal("0")
    )
    entry_count: Mapped[int] = mapped_column(Integer, nullable=False, default=0)
    description: Mapped[str] = mapped_column(String(255), nullable=False, default="")
    reversed: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    reversal_gl_transaction_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), default=_utcnow)
