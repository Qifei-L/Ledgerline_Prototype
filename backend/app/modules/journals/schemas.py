"""跨子账一般日记账（Composite General Journal）Pydantic v2 DTO。"""

from __future__ import annotations

from datetime import date, datetime
from decimal import Decimal
from typing import Literal

from pydantic import BaseModel, ConfigDict, Field, model_validator

from app.modules.journals.models import JournalAccountType, JournalStatus


class CompositeJournalLineCreate(BaseModel):
    account_type: JournalAccountType = JournalAccountType.GL_ACCOUNT
    gl_account_id: int | None = None
    subledger_code: str | None = Field(default=None, max_length=40)
    subledger_doc_type: str | None = Field(default=None, max_length=20)
    depreciation_book_code: str | None = Field(default=None, max_length=20)
    due_date: date | None = None
    applies_to_doc_no: str | None = Field(default=None, max_length=40)
    description: str = Field(default="", max_length=240)
    amount: Decimal | None = None
    source_currency_code: str | None = Field(default=None, max_length=10)
    source_amount: Decimal | None = None
    vat_bus_group_code: str | None = Field(default=None, max_length=20)
    vat_prod_group_code: str | None = Field(default=None, max_length=20)
    vat_direction: Literal["purchase", "sales"] | None = None
    prices_include_vat: bool = True
    dimensions: dict[str, str] = Field(default_factory=dict)

    @model_validator(mode="after")
    def _check_amount_or_fx(self) -> "CompositeJournalLineCreate":
        if self.amount is not None:
            if self.amount == 0:
                raise ValueError("凭证明细行金额不能为 0")
        else:
            if not self.source_currency_code or self.source_amount is None or self.source_amount == 0:
                raise ValueError("未填写本位币 amount 时，必须同时提供非零的 source_currency_code 与 source_amount")
        return self


class CompositeJournalCreate(BaseModel):
    voucher_no: str | None = Field(default=None, max_length=40)
    batch_code: str = Field(default="DEFAULT", min_length=1, max_length=30)
    posting_date: date
    document_date: date | None = None
    external_document_no: str = Field(default="", max_length=60)
    description: str = Field(default="", max_length=240)
    auto_reverse_date: date | None = None
    auto_post_reversal: bool = True
    lines: list[CompositeJournalLineCreate] = Field(min_length=2)


class CompositeJournalUpdate(BaseModel):
    batch_code: str | None = Field(default=None, min_length=1, max_length=30)
    posting_date: date | None = None
    document_date: date | None = None
    external_document_no: str | None = Field(default=None, max_length=60)
    description: str | None = Field(default=None, max_length=240)
    auto_reverse_date: date | None = None
    auto_post_reversal: bool | None = None
    lines: list[CompositeJournalLineCreate] | None = None


class CompositeJournalLineOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    line_no: int
    account_type: str
    gl_account_id: int | None
    subledger_code: str | None
    subledger_doc_type: str | None
    depreciation_book_code: str | None = None
    due_date: date | None
    applies_to_doc_no: str | None
    description: str
    amount: Decimal
    source_currency_code: str | None = None
    source_amount: Decimal | None = None
    vat_bus_group_code: str | None
    vat_prod_group_code: str | None
    vat_direction: str | None
    prices_include_vat: bool
    dimension_set_id: int | None


class CompositeJournalOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    voucher_no: str
    batch_code: str
    posting_date: date
    document_date: date
    external_document_no: str
    description: str
    auto_reverse_date: date | None
    auto_post_reversal: bool
    reversed_from_voucher_no: str | None
    reversal_voucher_no: str | None
    status: str
    gl_transaction_no: int | None
    created_by: str
    created_at: datetime
    lines: list[CompositeJournalLineOut]


class CompositeJournalPostIn(BaseModel):
    posting_date: date | None = None


class CompositeJournalPostOut(BaseModel):
    voucher: CompositeJournalOut
    voucher_no: str
    gl_transaction_no: int
    vendor_ledger_entry_nos: list[int] = Field(default_factory=list)
    customer_ledger_entry_nos: list[int] = Field(default_factory=list)
    bank_ledger_entry_nos: list[int] = Field(default_factory=list)
    fa_ledger_entry_nos: list[int] = Field(default_factory=list)
    vat_entry_nos: list[int] = Field(default_factory=list)
    applied_entries: list[dict[str, str | int]] = Field(default_factory=list)
    reversal_voucher_no: str | None = None
    reversal_gl_transaction_no: int | None = None


class CompositeJournalPreviewLineOut(BaseModel):
    account_id: int
    amount: Decimal
    description: str
    source_code: str
    system_created: bool


class CompositeJournalSubledgerPreviewOut(BaseModel):
    subledger: str
    code: str
    name: str
    doc_type: str
    applies_to_doc_no: str | None = None
    amount_lcy: Decimal
    currency_code: str | None = None
    source_amount: Decimal | None = None
    mapped_gl_account_id: int
    description: str


class CompositeJournalVatPreviewOut(BaseModel):
    tax_type_code: str
    direction: str
    rate_pct: Decimal
    bus_group_code: str | None = None
    prod_group_code: str | None = None
    base_amount: Decimal
    vat_amount: Decimal
    non_deductible_amount: Decimal = Decimal("0")
    mapped_gl_account_id: int | None = None
    description: str


class CompositeJournalPreviewOut(BaseModel):
    voucher_no: str
    gl_lines: list[CompositeJournalPreviewLineOut]
    total_debit_lcy: Decimal
    total_credit_lcy: Decimal
    balanced: bool
    vendor_entry_count: int
    customer_entry_count: int
    bank_entry_count: int
    fa_entry_count: int = 0
    vat_entry_count: int
    subledger_lines: list[CompositeJournalSubledgerPreviewOut] = Field(default_factory=list)
    vat_lines: list[CompositeJournalVatPreviewOut] = Field(default_factory=list)


class BatchPostOut(BaseModel):
    batch_code: str
    posted_count: int
    results: list[CompositeJournalPostOut]


class CompositeJournalCopyIn(BaseModel):
    voucher_no: str | None = Field(default=None, max_length=40)
    batch_code: str | None = Field(default=None, min_length=1, max_length=30)
    posting_date: date | None = None
    description: str | None = Field(default=None, max_length=240)


class CompositeJournalReverseIn(BaseModel):
    posting_date: date | None = None
    reason: str = Field(default="", max_length=200)


class PaymentBatchFromSuggestionIn(BaseModel):
    bank_account_code: str = Field(min_length=1, max_length=40)
    batch_code: str = Field(default="PAYMENTS", min_length=1, max_length=30)
    posting_date: date
    last_payment_date: date
    vendor_code: str | None = Field(default=None, max_length=40)
    max_total_lcy: Decimal | None = Field(default=None, gt=0)
    net_vendor_credits: bool = True
    auto_post: bool = False


class PaymentBatchFromSuggestionOut(BaseModel):
    batch_code: str
    bank_account_code: str
    voucher_count: int
    total_payment_lcy: Decimal
    voucher_nos: list[str]
    auto_posted: bool
    posted_count: int = 0
    post_results: list[CompositeJournalPostOut] = Field(default_factory=list)
