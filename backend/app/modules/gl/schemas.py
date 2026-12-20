from __future__ import annotations

from datetime import date, datetime
from decimal import Decimal
from typing import Literal

from pydantic import BaseModel, ConfigDict, Field

from app.core.state_machine import DocumentStatus
from app.modules.gl.models import (
    AccountCategory,
    AccountType,
    DebitCreditRestriction,
    DimensionValuePosting,
    IncomeBalance,
    SourceCurrencyPosting,
    ValuationMethod,
)


# ---------------------------------------------------------------------------
# G/L Setup & Account
# ---------------------------------------------------------------------------


class GlSetupUpsert(BaseModel):
    lcy_code: str = Field(..., min_length=1, max_length=10, examples=["USD"])
    amount_rounding_precision: Decimal = Field(default=Decimal("0.01"), gt=Decimal(0))
    additional_reporting_ccy: str | None = Field(default=None, max_length=10, examples=["KHR"])
    acy_rounding_precision: Decimal | None = Field(default=None, gt=Decimal(0))
    allow_posting_from: date | None = None
    allow_posting_to: date | None = None
    lock_date: date | None = None
    default_voucher_no_series: str | None = Field(default=None, max_length=20, examples=["JV"])


class GlSetupOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    lcy_code: str
    amount_rounding_precision: Decimal
    additional_reporting_ccy: str | None
    acy_rounding_precision: Decimal | None
    allow_posting_from: date | None
    allow_posting_to: date | None
    lock_date: date | None
    default_voucher_no_series: str | None = None
    updated_at: datetime


class GlAccountCreate(BaseModel):
    code: str = Field(..., min_length=1, max_length=20, examples=["10100"])
    name: str = Field(..., min_length=1, max_length=100, examples=["Cash on Hand"])
    account_type: AccountType = AccountType.POSTING
    income_balance: IncomeBalance
    account_category: AccountCategory | None = None
    debit_credit: DebitCreditRestriction = DebitCreditRestriction.BOTH
    direct_posting: bool = True
    blocked: bool = False
    reconciliation_account: bool = False
    indentation: int = Field(default=0, ge=0, le=10)
    source_currency_code: str | None = Field(default=None, max_length=10)
    source_currency_posting: SourceCurrencyPosting = SourceCurrencyPosting.ANY
    source_currency_revaluation: bool = False
    global_dim_1_code: str | None = Field(default=None, max_length=20)
    global_dim_2_code: str | None = Field(default=None, max_length=20)


class GlAccountUpdate(BaseModel):
    code: str | None = Field(default=None, min_length=1, max_length=20)
    name: str | None = Field(default=None, min_length=1, max_length=100)
    account_type: AccountType | None = None
    income_balance: IncomeBalance | None = None
    account_category: AccountCategory | None = None
    debit_credit: DebitCreditRestriction | None = None
    direct_posting: bool | None = None
    blocked: bool | None = None
    reconciliation_account: bool | None = None
    indentation: int | None = Field(default=None, ge=0, le=10)
    source_currency_code: str | None = Field(default=None, max_length=10)
    source_currency_posting: SourceCurrencyPosting | None = None
    source_currency_revaluation: bool | None = None
    global_dim_1_code: str | None = Field(default=None, max_length=20)
    global_dim_2_code: str | None = Field(default=None, max_length=20)


class GlAccountOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    code: str
    name: str
    search_name: str
    account_type: AccountType
    income_balance: IncomeBalance
    account_category: AccountCategory | None
    debit_credit: DebitCreditRestriction
    direct_posting: bool
    blocked: bool
    reconciliation_account: bool
    indentation: int
    source_currency_code: str | None
    source_currency_posting: SourceCurrencyPosting
    source_currency_revaluation: bool
    global_dim_1_code: str | None
    global_dim_2_code: str | None
    created_at: datetime
    updated_at: datetime


# ---------------------------------------------------------------------------
# Journal Vouchers (凭证头 + 凭证明细 + 状态机), Preview, Posting & Reversal
# ---------------------------------------------------------------------------


class JournalVoucherLineCreate(BaseModel):
    line_no: int | None = Field(default=None, ge=1)
    account_id: int
    description: str = Field(default="", max_length=100)
    amount: Decimal | None = Field(
        default=None,
        description="本位币金额；若留空且提供了 source_currency_code 与 source_amount，将按凭证过账日期自动折算",
    )
    correction: bool = False
    source_currency_code: str | None = Field(default=None, max_length=10)
    source_amount: Decimal | None = None
    acy_amount: Decimal | None = None
    dimension_set_id: int | None = None
    dimensions: dict[str, str] | None = None


class JournalVoucherLineUpdate(BaseModel):
    line_no: int | None = Field(default=None, ge=1)
    account_id: int | None = None
    description: str | None = Field(default=None, max_length=100)
    amount: Decimal | None = None
    correction: bool | None = None
    source_currency_code: str | None = Field(default=None, max_length=10)
    source_amount: Decimal | None = None
    acy_amount: Decimal | None = None
    dimension_set_id: int | None = None
    dimensions: dict[str, str] | None = None


class JournalVoucherLineOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    voucher_id: int
    line_no: int
    account_id: int
    description: str
    amount: Decimal
    correction: bool
    source_currency_code: str | None
    source_amount: Decimal | None
    acy_amount: Decimal | None
    dimension_set_id: int | None


class JournalVoucherCreate(BaseModel):
    voucher_no: str | None = Field(default=None, min_length=1, max_length=20, examples=["JV-2026-0001"])
    no_series_code: str | None = Field(default=None, max_length=20, examples=["JV"])
    posting_date: date
    document_date: date | None = None
    document_type: str | None = Field(default=None, max_length=20)
    external_document_no: str | None = Field(default=None, max_length=35)
    description: str = Field(default="", max_length=100)
    source_code: str | None = Field(default="GENJNL", max_length=10)
    reason_code: str | None = Field(default=None, max_length=10)
    system_created: bool = False
    is_closing_entry: bool = False
    created_by: str = Field(default="system", min_length=1, max_length=50)
    lines: list[JournalVoucherLineCreate] = Field(default_factory=list)


class JournalVoucherUpdate(BaseModel):
    voucher_no: str | None = Field(default=None, min_length=1, max_length=20)
    no_series_code: str | None = Field(default=None, max_length=20)
    posting_date: date | None = None
    document_date: date | None = None
    document_type: str | None = Field(default=None, max_length=20)
    external_document_no: str | None = Field(default=None, max_length=35)
    description: str | None = Field(default=None, max_length=100)
    reason_code: str | None = Field(default=None, max_length=10)
    lines: list[JournalVoucherLineCreate] | None = None


class JournalVoucherOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    voucher_no: str | None
    no_series_code: str | None = None
    posting_date: date
    document_date: date
    document_type: str | None
    external_document_no: str | None
    description: str
    source_code: str | None
    reason_code: str | None
    system_created: bool
    is_closing_entry: bool
    status: DocumentStatus
    posted_transaction_no: int | None
    posted_register_no: int | None
    posted_by: str | None
    posted_at: datetime | None
    created_by: str
    created_at: datetime
    updated_at: datetime
    lines: list[JournalVoucherLineOut] = Field(default_factory=list)


class PostVoucherRequest(BaseModel):
    user_id: str = Field(default="system", min_length=1, max_length=50)
    creation_date: date | None = None


class PreviewEntryOut(BaseModel):
    account_id: int
    account_code: str
    account_name: str
    posting_date: date
    document_no: str
    description: str
    amount: Decimal
    debit_amount: Decimal
    credit_amount: Decimal
    correction: bool
    acy_amount: Decimal
    acy_debit_amount: Decimal
    acy_credit_amount: Decimal


class PostingPreviewOut(BaseModel):
    voucher_id: int
    voucher_no: str
    total_debit: Decimal
    total_credit: Decimal
    entries: list[PreviewEntryOut]


class GlEntryOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    entry_no: int
    transaction_no: int
    account_id: int
    posting_date: date
    document_date: date
    document_type: str | None
    document_no: str
    external_document_no: str | None
    description: str
    amount: Decimal
    debit_amount: Decimal
    credit_amount: Decimal
    correction: bool
    source_currency_code: str | None
    source_amount: Decimal | None
    acy_amount: Decimal
    acy_debit_amount: Decimal
    acy_credit_amount: Decimal
    dimension_set_id: int | None
    source_code: str | None
    reason_code: str | None
    journal_batch_name: str | None
    system_created_entry: bool
    is_closing_entry: bool
    user_id: str
    reversed: bool
    reversed_by_entry_no: int | None
    reversed_entry_no: int | None
    created_at: datetime


class GlRegisterOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    register_no: int
    from_entry_no: int
    to_entry_no: int
    creation_date: date
    source_code: str | None
    journal_batch_name: str | None
    user_id: str
    reversed: bool
    created_at: datetime


class PostedVoucherOut(BaseModel):
    transaction_no: int
    voucher: JournalVoucherOut | None = None
    gl_register: GlRegisterOut
    entries: list[GlEntryOut]


class ReverseTransactionRequest(BaseModel):
    reversal_date: date
    use_correction: bool = Field(
        default=True,
        description="True=红字冲销(Storno，不虚增发生额)；False=普通反向冲销",
    )
    user_id: str = Field(default="system", min_length=1, max_length=50)
    reason_code: str | None = Field(default=None, max_length=10)


# ---------------------------------------------------------------------------
# Slice 4: Trial Balance, Account Ledger & Find Entries (BC Navigate)
# ---------------------------------------------------------------------------


class TrialBalanceRowOut(BaseModel):
    account_id: int
    account_code: str
    account_name: str
    income_balance: IncomeBalance
    opening_balance: Decimal
    period_debit: Decimal
    period_credit: Decimal
    net_change: Decimal
    closing_balance: Decimal


class TrialBalanceOut(BaseModel):
    from_date: date
    to_date: date
    currency_view: Literal["lcy", "acy"] = "lcy"
    total_opening: Decimal
    total_period_debit: Decimal
    total_period_credit: Decimal
    total_net_change: Decimal
    total_closing: Decimal
    is_balanced: bool
    rows: list[TrialBalanceRowOut]


class AccountLedgerLineOut(BaseModel):
    entry_no: int
    transaction_no: int
    posting_date: date
    document_no: str
    description: str
    amount: Decimal
    debit_amount: Decimal
    credit_amount: Decimal
    correction: bool
    reversed: bool
    source_currency_code: str | None = None
    source_amount: Decimal | None = None
    is_closing_entry: bool
    running_balance: Decimal


class AccountLedgerOut(BaseModel):
    account_id: int
    account_code: str
    account_name: str
    from_date: date
    to_date: date
    currency_view: Literal["lcy", "acy"] = "lcy"
    opening_balance: Decimal
    period_debit: Decimal
    period_credit: Decimal
    closing_balance: Decimal
    lines: list[AccountLedgerLineOut]


class FindEntriesOut(BaseModel):
    document_no: str
    posting_date: date | None
    entry_count: int
    entries: list[GlEntryOut]
    registers: list[GlRegisterOut]


# ---------------------------------------------------------------------------
# Slice 5: Accounting Periods & Year-End Closing (Close Income Statement)
# ---------------------------------------------------------------------------


class CreateFiscalYearRequest(BaseModel):
    fiscal_year: int = Field(..., ge=1900, le=2999, examples=[2026])
    start_month: int = Field(default=1, ge=1, le=12)
    num_periods: int = Field(default=12, ge=1, le=12)


class AccountingPeriodUpdate(BaseModel):
    closed: bool | None = None
    date_locked: bool | None = None


class AccountingPeriodOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    starting_date: date
    end_date: date
    name: str
    fiscal_year: int
    new_fiscal_year: bool
    closed: bool
    date_locked: bool
    created_at: datetime
    updated_at: datetime


class CloseIncomeStatementRequest(BaseModel):
    fiscal_year: int = Field(..., ge=1900, le=2999)
    retained_earnings_account_id: int
    voucher_no: str = Field(..., min_length=1, max_length=20, examples=["CLS-2026"])
    description: str | None = Field(default=None, max_length=100)
    user_id: str = Field(default="system", min_length=1, max_length=50)
    auto_post: bool = Field(
        default=False,
        description="False=仅生成草稿结转凭证供复核；True=生成并自动过账",
    )


class CloseIncomeStatementOut(BaseModel):
    fiscal_year: int
    closing_date: date
    net_income: Decimal
    closed_account_count: int
    voucher: JournalVoucherOut
    posted: PostedVoucherOut | None = None


# ---------------------------------------------------------------------------
# Slice 6: Dimensions & BC Dimension Set ID
# ---------------------------------------------------------------------------


class DimensionCreate(BaseModel):
    code: str = Field(..., min_length=1, max_length=20, examples=["DEPT"])
    name: str = Field(..., min_length=1, max_length=100, examples=["Department"])
    blocked: bool = False


class DimensionUpdate(BaseModel):
    name: str | None = Field(default=None, min_length=1, max_length=100)
    blocked: bool | None = None


class DimensionOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    code: str
    name: str
    blocked: bool
    created_at: datetime


class DimensionValueCreate(BaseModel):
    code: str = Field(..., min_length=1, max_length=20, examples=["SALES"])
    name: str = Field(..., min_length=1, max_length=100, examples=["Sales Department"])
    blocked: bool = False


class DimensionValueUpdate(BaseModel):
    name: str | None = Field(default=None, min_length=1, max_length=100)
    blocked: bool | None = None


class DimensionValueOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    dimension_id: int
    code: str
    name: str
    blocked: bool
    created_at: datetime


class ResolveDimensionSetRequest(BaseModel):
    dimensions: dict[str, str]


class DimensionSetOut(BaseModel):
    dimension_set_id: int
    signature: str
    dimensions: dict[str, str]


class AccountDefaultDimensionUpsert(BaseModel):
    dimension_id: int
    dimension_value_id: int | None = None
    value_posting: DimensionValuePosting = DimensionValuePosting.CODE_MANDATORY


class AccountDefaultDimensionOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    account_id: int
    dimension_id: int
    dimension_value_id: int | None
    value_posting: DimensionValuePosting


# ---------------------------------------------------------------------------
# Slice 7: SAP-Style Currencies, Exchange Rates (TCURR) & FX Revaluation (FAGL_FCV)
# ---------------------------------------------------------------------------


class CurrencyUpsert(BaseModel):
    code: str = Field(..., min_length=1, max_length=10, examples=["EUR"])
    name: str = Field(..., min_length=1, max_length=60, examples=["Euro"])
    rounding_precision: Decimal = Field(default=Decimal("0.01"), gt=Decimal(0))
    unrealized_gain_account_id: int | None = None
    unrealized_loss_account_id: int | None = None
    realized_gain_account_id: int | None = None
    realized_loss_account_id: int | None = None


class CurrencyOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    code: str
    name: str
    rounding_precision: Decimal
    unrealized_gain_account_id: int | None
    unrealized_loss_account_id: int | None
    realized_gain_account_id: int | None
    realized_loss_account_id: int | None
    created_at: datetime
    updated_at: datetime


class ExchangeRateUpsert(BaseModel):
    from_currency: str = Field(..., min_length=1, max_length=10, examples=["EUR"])
    to_currency: str = Field(..., min_length=1, max_length=10, examples=["USD"])
    rate_type: str = Field(default="M", min_length=1, max_length=15, examples=["M", "CLOSING"])
    effective_date: date
    rate: Decimal = Field(..., gt=Decimal(0))
    ratio_from: int = Field(default=1, ge=1)
    ratio_to: int = Field(default=1, ge=1)


class ExchangeRateOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    from_currency: str
    to_currency: str
    rate_type: str
    effective_date: date
    rate: Decimal
    ratio_from: int
    ratio_to: int
    created_at: datetime


class ConvertAmountOut(BaseModel):
    from_currency: str
    to_currency: str
    rate_type: str
    as_of_date: date
    source_amount: Decimal
    converted_amount: Decimal


class FxRevaluationRequest(BaseModel):
    valuation_date: date
    voucher_no: str = Field(..., min_length=1, max_length=20, examples=["FX-202601"])
    rate_type: str = Field(default="CLOSING", min_length=1, max_length=15)
    valuation_method: ValuationMethod = ValuationMethod.ALWAYS
    adjustment_account_id: int | None = Field(
        default=None,
        description="SAP 资产负债表估值调整科目；留空则直接调原外币科目",
    )
    reversal_date: date | None = Field(
        default=None,
        description="可选次月 1 日自动冲回日期（SAP FAGL_FCV 标准做法）",
    )
    use_correction_for_reversal: bool = True
    description: str | None = Field(default=None, max_length=100)
    user_id: str = Field(default="system", min_length=1, max_length=50)
    auto_post: bool = False


class FxRevaluationDetailOut(BaseModel):
    account_id: int
    account_code: str
    account_name: str
    source_currency_code: str
    foreign_balance: Decimal
    book_lcy_balance: Decimal
    revalued_lcy_balance: Decimal
    adjustment_amount: Decimal


class FxRevaluationOut(BaseModel):
    valuation_date: date
    reversal_date: date | None
    rate_type: str
    valuation_method: ValuationMethod
    total_unrealized_gain: Decimal
    total_unrealized_loss: Decimal
    net_fx_impact: Decimal
    details: list[FxRevaluationDetailOut]
    valuation_voucher: JournalVoucherOut
    reversal_voucher: JournalVoucherOut | None = None
    posted_valuation: PostedVoucherOut | None = None
    posted_reversal: PostedVoucherOut | None = None


class VoucherCheckOut(BaseModel):
    """BC Codeunit 11 Gen. Jnl.-Check Line（SetLogErrorMode）一次性全量体检结果。"""

    voucher_id: int
    voucher_no: str | None
    status: str
    is_valid: bool
    line_count: int
    total_debit: Decimal
    total_credit: Decimal
    lcy_difference: Decimal
    errors: list[str]


class VoucherCopyIn(BaseModel):
    """BC Copy G/L Register to Journal：复制凭证为新草稿。"""

    posting_date: date | None = None
    document_date: date | None = None
    description: str | None = Field(default=None, max_length=100)
    reverse_signs: bool = False
    no_series_code: str | None = Field(default=None, max_length=20)


# --- 三大财务报表（资产负债表 / 利润表 / 现金流量表） ---


class FinancialStatementRowOut(BaseModel):
    section: str
    account_id: int | None = None
    account_code: str = ""
    account_name: str
    amount: Decimal


class BalanceSheetOut(BaseModel):
    as_of_date: date
    currency_view: str = "lcy"
    assets: list[FinancialStatementRowOut]
    liabilities: list[FinancialStatementRowOut]
    equity: list[FinancialStatementRowOut]
    current_net_income: Decimal
    total_assets: Decimal
    total_liabilities: Decimal
    total_equity: Decimal
    total_liabilities_and_equity: Decimal
    difference: Decimal
    is_balanced: bool
    rows: list[FinancialStatementRowOut]


class IncomeStatementOut(BaseModel):
    from_date: date
    to_date: date
    currency_view: str = "lcy"
    income: list[FinancialStatementRowOut]
    cost_of_goods_sold: list[FinancialStatementRowOut]
    expenses: list[FinancialStatementRowOut]
    total_income: Decimal
    total_cogs: Decimal
    gross_profit: Decimal
    total_expenses: Decimal
    net_income: Decimal
    rows: list[FinancialStatementRowOut]


class CashFlowRowOut(BaseModel):
    section: str
    label: str
    account_code: str = ""
    amount: Decimal


class CashFlowStatementOut(BaseModel):
    from_date: date
    to_date: date
    currency_view: str = "lcy"
    cash_account_prefix: str = "10"
    operating_activities: list[CashFlowRowOut]
    investing_activities: list[CashFlowRowOut]
    financing_activities: list[CashFlowRowOut]
    operating_total: Decimal
    investing_total: Decimal
    financing_total: Decimal
    net_cash_change: Decimal
    opening_cash: Decimal
    closing_cash: Decimal
    difference: Decimal
    is_reconciled: bool
    rows: list[CashFlowRowOut]
