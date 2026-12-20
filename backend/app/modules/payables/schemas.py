"""应付子账（AP）Pydantic v2 请求与响应模型。"""

from __future__ import annotations

from datetime import date, datetime
from decimal import Decimal

from pydantic import BaseModel, ConfigDict, Field

from app.modules.payables.models import VendorDocType


class VendorPostingGroupUpsert(BaseModel):
    code: str = Field(..., min_length=1, max_length=20)
    name: str = Field(..., min_length=1, max_length=100)
    payables_account_id: int
    payment_disc_account_id: int | None = None
    prepayment_account_id: int | None = None


class VendorPostingGroupOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)
    code: str
    name: str
    payables_account_id: int
    payment_disc_account_id: int | None
    prepayment_account_id: int | None
    created_at: datetime


class VendorCreate(BaseModel):
    code: str = Field(..., min_length=1, max_length=40)
    name: str = Field(..., min_length=1, max_length=140)
    vendor_posting_group_code: str = Field(..., min_length=1, max_length=20)
    vat_bus_group_code: str | None = Field(default=None, max_length=20)
    currency_code: str = Field(default="USD", max_length=10)
    payment_terms_days: int = Field(default=30, ge=0, le=365)
    tax_id: str = Field(default="", max_length=60)
    email: str = Field(default="", max_length=120)
    phone: str = Field(default="", max_length=40)
    address: str = Field(default="", max_length=240)
    blocked: bool = False


class VendorUpdate(BaseModel):
    name: str | None = Field(default=None, min_length=1, max_length=140)
    vendor_posting_group_code: str | None = Field(default=None, max_length=20)
    vat_bus_group_code: str | None = Field(default=None, max_length=20)
    payment_terms_days: int | None = Field(default=None, ge=0, le=365)
    tax_id: str | None = Field(default=None, max_length=60)
    email: str | None = Field(default=None, max_length=120)
    phone: str | None = Field(default=None, max_length=40)
    address: str | None = Field(default=None, max_length=240)
    blocked: bool | None = None


class VendorOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)
    code: str
    name: str
    vendor_posting_group_code: str
    vat_bus_group_code: str | None
    currency_code: str
    payment_terms_days: int
    tax_id: str
    email: str
    phone: str
    address: str
    blocked: bool
    balance_lcy: Decimal = Decimal("0")
    created_at: datetime
    updated_at: datetime


class VendorLedgerEntryOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)
    entry_no: int
    vendor_code: str
    posting_date: date
    due_date: date
    document_type: VendorDocType
    document_no: str
    external_document_no: str
    currency_code: str
    original_amount_lcy: Decimal
    remaining_amount_lcy: Decimal
    open: bool
    gl_transaction_no: int | None
    description: str


class VendorPaymentPostIn(BaseModel):
    posting_date: date
    vendor_code: str = Field(..., min_length=1, max_length=40)
    amount: Decimal = Field(..., gt=0)
    bank_gl_account_id: int
    document_no: str | None = None
    apply_to_entry_nos: list[int] = Field(default_factory=list)
    auto_apply_oldest: bool = True
    description: str = Field(default="", max_length=240)
    dimensions: dict[str, str] = Field(default_factory=dict)


class VendorApplyIn(BaseModel):
    posting_date: date
    source_entry_no: int
    target_entry_no: int
    amount: Decimal | None = Field(default=None, gt=0)


class VendorPaymentPostOut(BaseModel):
    gl_transaction_no: int
    payment_entry: VendorLedgerEntryOut
    applied_entry_nos: list[int]
    applied_amount_lcy: Decimal


class ApAgingRowOut(BaseModel):
    vendor_code: str
    vendor_name: str
    current: Decimal
    days_1_30: Decimal
    days_31_60: Decimal
    days_61_90: Decimal
    days_over_90: Decimal
    total_payable_lcy: Decimal


class ApGlTieRowOut(BaseModel):
    payables_account_id: int
    subledger_balance_lcy: Decimal
    gl_balance_lcy: Decimal
    difference_lcy: Decimal
    tied: bool


class ApAgingReportOut(BaseModel):
    as_of_date: date
    total_payable_lcy: Decimal
    rows: list[ApAgingRowOut]
    gl_tie: list[ApGlTieRowOut]


# ---------------------------------------------------------------------------
# P2 AP Operations DTOs (Unapply / Vendor Statement / Suggest & Batch Payments)
# ---------------------------------------------------------------------------


class VendorApplicationOut(BaseModel):
    entry_no: int
    vendor_code: str
    posting_date: date
    source_entry_no: int
    source_document_no: str
    target_entry_no: int
    target_document_no: str
    amount_applied_lcy: Decimal
    unapplied: bool
    unapplied_date: date | None = None
    unapplied_by: str | None = None
    unapply_reason: str = ""


class VendorUnapplyIn(BaseModel):
    unapply_date: date | None = None
    reason: str = Field(default="", max_length=200)


class VendorUnapplyOut(BaseModel):
    application_entry_no: int
    vendor_code: str
    source_entry_no: int
    target_entry_no: int
    unapplied_amount_lcy: Decimal
    source_remaining_lcy: Decimal
    target_remaining_lcy: Decimal
    source_open: bool
    target_open: bool
    unapplied_date: date


class ApAgingBucketOut(BaseModel):
    current: Decimal
    days_1_30: Decimal
    days_31_60: Decimal
    days_61_90: Decimal
    days_over_90: Decimal
    total_lcy: Decimal


class VendorStatementLineOut(BaseModel):
    entry_no: int
    posting_date: date
    due_date: date
    document_type: str
    document_no: str
    external_document_no: str
    description: str
    debit_lcy: Decimal
    credit_lcy: Decimal
    remaining_payable_lcy: Decimal
    running_balance_lcy: Decimal
    open: bool


class VendorStatementOut(BaseModel):
    vendor_code: str
    vendor_name: str
    currency_code: str
    from_date: date
    to_date: date
    opening_balance_lcy: Decimal
    period_debits_lcy: Decimal
    period_credits_lcy: Decimal
    closing_balance_lcy: Decimal
    open_balance_lcy: Decimal
    aging: ApAgingBucketOut
    lines: list[VendorStatementLineOut]


class SuggestVendorPaymentsIn(BaseModel):
    last_payment_date: date
    vendor_code: str | None = Field(default=None, max_length=40)
    max_total_lcy: Decimal | None = Field(default=None, gt=0)
    net_vendor_credits: bool = True


class PaymentSuggestionInvoiceOut(BaseModel):
    entry_no: int
    document_no: str
    external_document_no: str
    posting_date: date
    due_date: date
    days_overdue: int
    remaining_payable_lcy: Decimal
    suggested_pay_lcy: Decimal


class PaymentSuggestionVendorOut(BaseModel):
    vendor_code: str
    vendor_name: str
    currency_code: str
    earliest_due_date: date
    invoice_count: int
    suggested_amount_lcy: Decimal
    lines: list[PaymentSuggestionInvoiceOut]


class SuggestVendorPaymentsOut(BaseModel):
    last_payment_date: date
    max_total_lcy: Decimal | None = None
    budget_capped: bool = False
    vendor_count: int
    total_suggested_lcy: Decimal
    vendors: list[PaymentSuggestionVendorOut]


class BatchVendorPaymentItemIn(BaseModel):
    vendor_code: str = Field(..., min_length=1, max_length=40)
    amount: Decimal = Field(..., gt=0)
    apply_to_entry_nos: list[int] = Field(default_factory=list)
    document_no: str | None = Field(default=None, max_length=40)
    description: str = Field(default="", max_length=240)


class BatchVendorPaymentIn(BaseModel):
    posting_date: date
    bank_gl_account_id: int
    items: list[BatchVendorPaymentItemIn] = Field(min_length=1)
    description: str = Field(default="", max_length=240)
    dimensions: dict[str, str] = Field(default_factory=dict)


class BatchVendorPaymentOut(BaseModel):
    posting_date: date
    payment_count: int
    total_paid_lcy: Decimal
    payments: list[VendorPaymentPostOut]
