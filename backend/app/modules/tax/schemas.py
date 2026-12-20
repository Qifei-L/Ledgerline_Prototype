from __future__ import annotations

from datetime import date, datetime
from decimal import Decimal

from pydantic import BaseModel, ConfigDict, Field

from app.modules.tax.models import (
    AccountSource,
    AllocationDirection,
    TaxAmountType,
    TaxCalcType,
    TaxTypeKind,
    WhtDirection,
    WhtNature,
    WhtPayeeType,
)


# ---------------------------------------------------------------------------
# 业务过账组 / 产品过账组
# ---------------------------------------------------------------------------


class TaxGroupUpsert(BaseModel):
    code: str = Field(min_length=1, max_length=20)
    description: str = ""
    blocked: bool = False


class TaxGroupOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    code: str
    description: str
    blocked: bool


# ---------------------------------------------------------------------------
# 税种、历史税率、科目分配
# ---------------------------------------------------------------------------


class TaxTypeAllocationIn(BaseModel):
    line_no: int = Field(ge=1)
    direction: AllocationDirection
    pct: Decimal
    account_source: AccountSource = AccountSource.FIXED
    gl_account_id: int | None = None
    unrealized_gl_account_id: int | None = None
    tax_tag_codes: str = ""


class TaxTypeAllocationOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    line_no: int
    direction: str
    pct: Decimal
    account_source: str
    gl_account_id: int | None
    unrealized_gl_account_id: int | None
    tax_tag_codes: str


class TaxTypeRateIn(BaseModel):
    effective_from: date
    effective_to: date | None = None
    rate_pct: Decimal = Field(ge=Decimal("0"), le=Decimal("100"))
    description: str = ""


class TaxTypeRateOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    tax_type_code: str
    effective_from: date
    effective_to: date | None
    rate_pct: Decimal
    description: str


class TaxTypeCreate(BaseModel):
    code: str = Field(min_length=1, max_length=20)
    description: str = ""
    kind: TaxTypeKind = TaxTypeKind.VAT
    amount_type: TaxAmountType = TaxAmountType.PERCENT
    rate_pct: Decimal = Field(default=Decimal("0"), ge=Decimal("0"), le=Decimal("100"))
    fixed_amount: Decimal = Decimal("0")
    base_factor_num: int = Field(default=1, ge=1)
    base_factor_den: int = Field(default=1, ge=1)
    calc_type: TaxCalcType = TaxCalcType.NORMAL
    jurisdiction_code: str | None = None
    unrealized: bool = False
    in_register: bool = True
    blocked: bool = False
    allocations: list[TaxTypeAllocationIn] = Field(default_factory=list)
    rates: list[TaxTypeRateIn] = Field(default_factory=list)


class TaxTypeUpdate(BaseModel):
    description: str | None = None
    kind: TaxTypeKind | None = None
    amount_type: TaxAmountType | None = None
    rate_pct: Decimal | None = Field(default=None, ge=Decimal("0"), le=Decimal("100"))
    fixed_amount: Decimal | None = None
    base_factor_num: int | None = Field(default=None, ge=1)
    base_factor_den: int | None = Field(default=None, ge=1)
    calc_type: TaxCalcType | None = None
    jurisdiction_code: str | None = None
    unrealized: bool | None = None
    in_register: bool | None = None
    blocked: bool | None = None
    allocations: list[TaxTypeAllocationIn] | None = None


class TaxTypeOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    code: str
    description: str
    kind: str
    amount_type: str
    rate_pct: Decimal
    fixed_amount: Decimal
    base_factor_num: int
    base_factor_den: int
    calc_type: str
    jurisdiction_code: str | None
    unrealized: bool
    in_register: bool
    blocked: bool
    allocations: list[TaxTypeAllocationOut] = Field(default_factory=list)
    rates: list[TaxTypeRateOut] = Field(default_factory=list)


# ---------------------------------------------------------------------------
# 过账设置矩阵（BusGroup × ProdGroup -> 税种链）
# ---------------------------------------------------------------------------


class VatPostingSetupTaxIn(BaseModel):
    seq: int = Field(ge=1)
    tax_type_code: str = Field(min_length=1, max_length=20)
    affects_subsequent_base: bool = False
    is_base_affected: bool = True


class VatPostingSetupTaxOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    seq: int
    tax_type_code: str
    affects_subsequent_base: bool
    is_base_affected: bool


class VatPostingSetupUpsert(BaseModel):
    bus_group_code: str = Field(min_length=1, max_length=20)
    prod_group_code: str = Field(min_length=1, max_length=20)
    description: str = ""
    vat_identifier: str = ""
    vat_clause_code: str | None = None
    blocked: bool = False
    taxes: list[VatPostingSetupTaxIn] = Field(default_factory=list)


class VatPostingSetupOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    bus_group_code: str
    prod_group_code: str
    description: str
    vat_identifier: str
    vat_clause_code: str | None
    blocked: bool
    taxes: list[VatPostingSetupTaxOut] = Field(default_factory=list)


# ---------------------------------------------------------------------------
# 纯税额计算预览
# ---------------------------------------------------------------------------


class TaxCalcLineIn(BaseModel):
    line_key: int = Field(ge=1)
    amount: Decimal
    quantity: Decimal = Decimal("1")
    prod_group_code: str
    line_gl_account_id: int | None = None


class TaxCalcPreviewIn(BaseModel):
    direction: AllocationDirection
    bus_group_code: str
    posting_date: date
    prices_include_vat: bool = False
    currency_code: str | None = None
    rounding_step: Decimal | None = None
    lines: list[TaxCalcLineIn] = Field(min_length=1)


class TaxPostingBreakdownOut(BaseModel):
    gl_account_id: int | None
    to_line_account: bool
    amount: Decimal
    unrealized: bool
    is_counter_leg: bool = False
    tax_tag_codes: str = ""


class LineTaxResultOut(BaseModel):
    tax_type_code: str
    kind: str
    amount_type: str
    calc_type: str
    jurisdiction_code: str | None
    rate_pct: Decimal
    base_amount: Decimal
    tax_amount: Decimal
    deductible_amount: Decimal
    non_deductible_base: Decimal
    non_deductible_amount: Decimal
    unrealized: bool
    in_register: bool
    postings: list[TaxPostingBreakdownOut]


class CalculatedLineOut(BaseModel):
    line_key: int
    net_amount: Decimal
    gross_amount: Decimal
    taxes: list[LineTaxResultOut]


class TaxCalcPreviewOut(BaseModel):
    total_net: Decimal
    total_tax: Decimal
    total_non_deductible: Decimal
    total_gross: Decimal
    lines: list[CalculatedLineOut]


# ---------------------------------------------------------------------------
# 独立过账（VAT / WHT）与子账查询
# ---------------------------------------------------------------------------


class StandaloneVatPostIn(BaseModel):
    posting_date: date
    vat_reporting_date: date | None = None
    document_type: str = "voucher"
    document_no: str | None = None
    direction: AllocationDirection
    bus_group_code: str
    prod_group_code: str
    line_gl_account_id: int | None = None
    counterparty_gl_account_id: int | None = None
    amount: Decimal
    quantity: Decimal = Decimal("1")
    prices_include_vat: bool = False
    tax_only: bool = False
    source_currency_code: str | None = None
    counterparty_type: str | None = None
    counterparty_no: str | None = None
    counterparty_name: str = ""
    counterparty_tin: str = ""
    description: str = ""
    source_code: str | None = None
    reason_code: str | None = None
    dimensions: dict[str, str] = Field(default_factory=dict)


class StandaloneWhtPostIn(BaseModel):
    posting_date: date
    document_type: str = "voucher"
    document_no: str | None = None
    direction: WhtDirection = WhtDirection.PAYABLE
    tax_type_code: str
    wht_nature: WhtNature = WhtNature.CUSTOM
    payee_type: WhtPayeeType = WhtPayeeType.RESIDENT
    gross_up: bool = False
    base_amount: Decimal
    expense_or_ap_gl_account_id: int
    cash_or_ap_gl_account_id: int
    wht_gl_account_id: int | None = None
    source_currency_code: str | None = None
    counterparty_no: str | None = None
    counterparty_name: str = ""
    counterparty_tin: str = ""
    certificate_no: str | None = None
    description: str = ""
    source_code: str | None = None
    reason_code: str | None = None
    dimensions: dict[str, str] = Field(default_factory=dict)


class VatEntryOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    entry_no: int
    posting_date: date
    vat_reporting_date: date
    document_type: str
    document_no: str
    direction: str
    tax_type_code: str
    tax_kind: str
    calc_type: str
    jurisdiction_code: str | None
    tax_tag_codes: str
    rate_pct: Decimal
    bus_group_code: str | None
    prod_group_code: str | None
    base_amount: Decimal
    vat_amount: Decimal
    non_deductible_base: Decimal
    non_deductible_amount: Decimal
    unrealized_base: Decimal
    unrealized_amount: Decimal
    source_currency_code: str | None
    source_base_amount: Decimal | None
    source_vat_amount: Decimal | None
    additional_currency_code: str | None
    additional_base_amount: Decimal | None
    additional_vat_amount: Decimal | None
    gl_account_id: int
    gl_transaction_no: int
    dimension_set_id: int | None
    counterparty_type: str | None
    counterparty_no: str | None
    counterparty_name: str
    counterparty_tin: str
    description: str
    closed: bool
    closed_by_settlement_id: int | None
    reversed: bool
    reversed_entry_no: int | None
    reversed_by_entry_no: int | None


class WhtEntryOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    entry_no: int
    posting_date: date
    document_type: str
    document_no: str
    direction: str
    tax_type_code: str
    jurisdiction_code: str | None
    wht_nature: str
    payee_type: str
    gross_up: bool
    rate_pct: Decimal
    taxable_base: Decimal
    wht_amount: Decimal
    source_currency_code: str | None
    source_taxable_base: Decimal | None
    source_wht_amount: Decimal | None
    additional_currency_code: str | None
    additional_taxable_base: Decimal | None
    additional_wht_amount: Decimal | None
    counterparty_no: str | None
    counterparty_name: str
    counterparty_tin: str
    certificate_no: str | None
    gl_account_id: int
    gl_transaction_no: int
    dimension_set_id: int | None
    description: str
    closed: bool
    closed_by_settlement_id: int | None
    reversed: bool
    reversed_entry_no: int | None
    reversed_by_entry_no: int | None


class TaxPostedOut(BaseModel):
    gl_transaction_no: int
    document_no: str
    vat_entries: list[VatEntryOut] = Field(default_factory=list)
    wht_entries: list[WhtEntryOut] = Field(default_factory=list)


class TaxReverseIn(BaseModel):
    reversal_date: date | None = None
    reason_code: str | None = None
    description: str | None = None


# ---------------------------------------------------------------------------
# 期末结转与申报汇总
# ---------------------------------------------------------------------------


class TaxSettlementCreateIn(BaseModel):
    from_date: date
    to_date: date
    settlement_date: date
    settlement_gl_account_id: int
    jurisdiction_code: str | None = None
    tax_kind: TaxTypeKind | None = None
    document_no: str | None = None
    description: str = ""
    reason_code: str | None = None
    dimensions: dict[str, str] = Field(default_factory=dict)


class TaxSettlementOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    settlement_kind: str
    jurisdiction_code: str | None
    document_no: str
    from_date: date
    to_date: date
    settlement_date: date
    settlement_gl_account_id: int
    gl_transaction_no: int
    output_amount: Decimal
    input_amount: Decimal
    net_payable_amount: Decimal
    entry_count: int
    description: str
    reversed: bool
    reversal_gl_transaction_no: int | None
    created_at: datetime


class VatSummaryBucketOut(BaseModel):
    tax_type_code: str
    direction: str
    entry_count: int
    base_amount: Decimal
    vat_amount: Decimal
    non_deductible_amount: Decimal
    additional_vat_amount: Decimal | None = None


class VatSummaryOut(BaseModel):
    from_date: date
    to_date: date
    total_output_base: Decimal
    total_output_vat: Decimal
    total_input_base: Decimal
    total_input_vat: Decimal
    total_non_deductible_vat: Decimal
    net_payable_vat: Decimal
    buckets: list[VatSummaryBucketOut]


class WhtSummaryBucketOut(BaseModel):
    wht_nature: str
    payee_type: str
    tax_type_code: str
    entry_count: int
    taxable_base: Decimal
    wht_amount: Decimal
    additional_wht_amount: Decimal | None = None


class WhtSummaryOut(BaseModel):
    from_date: date
    to_date: date
    total_taxable_base: Decimal
    total_wht_payable: Decimal
    total_wht_receivable: Decimal
    buckets: list[WhtSummaryBucketOut]
