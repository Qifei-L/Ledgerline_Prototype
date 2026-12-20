"""应收子账（AR）Pydantic v2 请求与响应模型。"""

from __future__ import annotations

from datetime import date, datetime
from decimal import Decimal

from pydantic import BaseModel, ConfigDict, Field

from app.modules.receivables.models import CustomerDocType


class CustomerPostingGroupUpsert(BaseModel):
    code: str = Field(..., min_length=1, max_length=20)
    name: str = Field(..., min_length=1, max_length=100)
    receivables_account_id: int
    sales_revenue_account_id: int | None = None
    payment_disc_account_id: int | None = None
    prepayment_account_id: int | None = None


class CustomerPostingGroupOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)
    code: str
    name: str
    receivables_account_id: int
    sales_revenue_account_id: int | None
    payment_disc_account_id: int | None
    prepayment_account_id: int | None
    created_at: datetime


class CustomerCreate(BaseModel):
    code: str = Field(..., min_length=1, max_length=40)
    name: str = Field(..., min_length=1, max_length=140)
    customer_posting_group_code: str = Field(..., min_length=1, max_length=20)
    vat_bus_group_code: str | None = Field(default=None, max_length=20)
    currency_code: str = Field(default="USD", max_length=10)
    payment_terms_days: int = Field(default=30, ge=0, le=365)
    credit_limit_lcy: Decimal = Field(default=Decimal("0"), ge=0)
    tax_id: str = Field(default="", max_length=60)
    email: str = Field(default="", max_length=120)
    phone: str = Field(default="", max_length=40)
    address: str = Field(default="", max_length=240)
    blocked: bool = False


class CustomerUpdate(BaseModel):
    name: str | None = Field(default=None, min_length=1, max_length=140)
    customer_posting_group_code: str | None = Field(default=None, max_length=20)
    vat_bus_group_code: str | None = Field(default=None, max_length=20)
    payment_terms_days: int | None = Field(default=None, ge=0, le=365)
    credit_limit_lcy: Decimal | None = Field(default=None, ge=0)
    tax_id: str | None = Field(default=None, max_length=60)
    email: str | None = Field(default=None, max_length=120)
    phone: str | None = Field(default=None, max_length=40)
    address: str | None = Field(default=None, max_length=240)
    blocked: bool | None = None


class CustomerOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)
    code: str
    name: str
    customer_posting_group_code: str
    vat_bus_group_code: str | None
    currency_code: str
    payment_terms_days: int
    credit_limit_lcy: Decimal
    tax_id: str
    email: str
    phone: str
    address: str
    blocked: bool
    balance_lcy: Decimal = Decimal("0")
    created_at: datetime
    updated_at: datetime


class CustomerLedgerEntryOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)
    entry_no: int
    customer_code: str
    posting_date: date
    due_date: date
    document_type: CustomerDocType
    document_no: str
    external_document_no: str
    currency_code: str
    original_amount_lcy: Decimal
    remaining_amount_lcy: Decimal
    open: bool
    gl_transaction_no: int | None
    description: str


class CustomerReceiptPostIn(BaseModel):
    posting_date: date
    customer_code: str = Field(..., min_length=1, max_length=40)
    amount: Decimal = Field(..., gt=0)
    bank_gl_account_id: int
    document_no: str | None = None
    apply_to_entry_nos: list[int] = Field(default_factory=list)
    auto_apply_oldest: bool = True
    description: str = Field(default="", max_length=240)
    dimensions: dict[str, str] = Field(default_factory=dict)


class CustomerApplyIn(BaseModel):
    posting_date: date
    source_entry_no: int
    target_entry_no: int
    amount: Decimal | None = Field(default=None, gt=0)


class CustomerReceiptPostOut(BaseModel):
    gl_transaction_no: int
    receipt_entry: CustomerLedgerEntryOut
    applied_entry_nos: list[int]
    applied_amount_lcy: Decimal


class ArAgingRowOut(BaseModel):
    customer_code: str
    customer_name: str
    current: Decimal
    days_1_30: Decimal
    days_31_60: Decimal
    days_61_90: Decimal
    days_over_90: Decimal
    total_receivable_lcy: Decimal


class ArGlTieRowOut(BaseModel):
    receivables_account_id: int
    subledger_balance_lcy: Decimal
    gl_balance_lcy: Decimal
    difference_lcy: Decimal
    tied: bool


class ArAgingReportOut(BaseModel):
    as_of_date: date
    total_receivable_lcy: Decimal
    rows: list[ArAgingRowOut]
    gl_tie: list[ArGlTieRowOut]


# ---------------------------------------------------------------------------
# P2 AR Operations DTOs (Unapply / Customer Statement / Customer Reminders)
# ---------------------------------------------------------------------------


class CustomerApplicationOut(BaseModel):
    entry_no: int
    customer_code: str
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


class CustomerUnapplyIn(BaseModel):
    unapply_date: date | None = None
    reason: str = Field(default="", max_length=200)


class CustomerUnapplyOut(BaseModel):
    application_entry_no: int
    customer_code: str
    source_entry_no: int
    target_entry_no: int
    unapplied_amount_lcy: Decimal
    source_remaining_lcy: Decimal
    target_remaining_lcy: Decimal
    source_open: bool
    target_open: bool
    unapplied_date: date


class ArAgingBucketOut(BaseModel):
    current: Decimal
    days_1_30: Decimal
    days_31_60: Decimal
    days_61_90: Decimal
    days_over_90: Decimal
    total_lcy: Decimal


class CustomerStatementLineOut(BaseModel):
    entry_no: int
    posting_date: date
    due_date: date
    document_type: str
    document_no: str
    external_document_no: str
    description: str
    debit_lcy: Decimal
    credit_lcy: Decimal
    remaining_receivable_lcy: Decimal
    running_balance_lcy: Decimal
    open: bool


class CustomerStatementOut(BaseModel):
    customer_code: str
    customer_name: str
    currency_code: str
    from_date: date
    to_date: date
    opening_balance_lcy: Decimal
    period_debits_lcy: Decimal
    period_credits_lcy: Decimal
    closing_balance_lcy: Decimal
    open_balance_lcy: Decimal
    aging: ArAgingBucketOut
    lines: list[CustomerStatementLineOut]


class CustomerReminderSuggestIn(BaseModel):
    as_of_date: date
    customer_code: str | None = Field(default=None, max_length=40)
    grace_days: int = Field(default=0, ge=0, le=90)
    min_overdue_amount_lcy: Decimal = Field(default=Decimal("0"), ge=0)
    interest_rate_annual_pct: Decimal = Field(default=Decimal("0"), ge=0, le=100)
    reminder_fee_lcy: Decimal = Field(default=Decimal("0"), ge=0)


class CustomerReminderSuggestLineOut(BaseModel):
    entry_no: int
    document_no: str
    posting_date: date
    due_date: date
    days_overdue: int
    remaining_amount_lcy: Decimal
    interest_lcy: Decimal


class CustomerReminderSuggestCustomerOut(BaseModel):
    customer_code: str
    customer_name: str
    email: str
    reminder_level: int
    max_days_overdue: int
    overdue_principal_lcy: Decimal
    interest_lcy: Decimal
    fee_lcy: Decimal
    total_due_lcy: Decimal
    lines: list[CustomerReminderSuggestLineOut]


class CustomerReminderSuggestOut(BaseModel):
    as_of_date: date
    customer_count: int
    total_overdue_lcy: Decimal
    total_interest_lcy: Decimal
    total_fees_lcy: Decimal
    customers: list[CustomerReminderSuggestCustomerOut]


class CustomerReminderIssueIn(BaseModel):
    posting_date: date
    customer_code: str | None = Field(default=None, max_length=40)
    grace_days: int = Field(default=0, ge=0, le=90)
    payment_grace_days: int = Field(default=7, ge=0, le=90)
    min_overdue_amount_lcy: Decimal = Field(default=Decimal("0"), ge=0)
    interest_rate_annual_pct: Decimal = Field(default=Decimal("0"), ge=0, le=100)
    reminder_fee_lcy: Decimal = Field(default=Decimal("0"), ge=0)
    post_fee_and_interest: bool = False
    interest_income_account_id: int | None = None


class CustomerReminderLineOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    line_no: int
    customer_ledger_entry_no: int
    document_no: str
    due_date: date
    days_overdue: int
    remaining_amount_lcy: Decimal
    interest_lcy: Decimal


class CustomerReminderHeaderOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    reminder_no: str
    customer_code: str
    posting_date: date
    due_date: date
    reminder_level: int
    overdue_principal_lcy: Decimal
    interest_lcy: Decimal
    fee_lcy: Decimal
    total_due_lcy: Decimal
    gl_transaction_no: int | None
    charge_ledger_entry_no: int | None
    created_by: str
    created_at: datetime
    lines: list[CustomerReminderLineOut]


class CustomerReminderIssueOut(BaseModel):
    issued_count: int
    reminders: list[CustomerReminderHeaderOut]
