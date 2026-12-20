from __future__ import annotations

from datetime import date, datetime
from decimal import Decimal

from pydantic import BaseModel, ConfigDict, Field

from app.modules.bank.models import BalAccountType, BankDocumentType


# --- 银行过账组 ---


class BankPostingGroupUpsert(BaseModel):
    code: str = Field(..., min_length=1, max_length=20)
    name: str = Field(..., min_length=1, max_length=120)
    gl_account_id: int = Field(..., ge=1)


class BankPostingGroupOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    code: str
    name: str
    gl_account_id: int
    created_at: datetime
    updated_at: datetime


# --- 银行账户 ---


class BankAccountCreate(BaseModel):
    code: str = Field(..., min_length=1, max_length=20)
    name: str = Field(..., min_length=1, max_length=120)
    bank_name: str = Field(default="", max_length=120)
    account_no: str = Field(default="", max_length=64)
    swift_code: str = Field(default="", max_length=32)
    currency_code: str | None = Field(default=None, max_length=10)
    posting_group_code: str = Field(..., min_length=1, max_length=20)
    no_series_code: str | None = Field(default=None, max_length=20)
    blocked: bool = False


class BankAccountUpdate(BaseModel):
    name: str | None = Field(default=None, min_length=1, max_length=120)
    bank_name: str | None = Field(default=None, max_length=120)
    account_no: str | None = Field(default=None, max_length=64)
    swift_code: str | None = Field(default=None, max_length=32)
    posting_group_code: str | None = Field(default=None, min_length=1, max_length=20)
    no_series_code: str | None = Field(default=None, max_length=20)
    blocked: bool | None = None


class BankAccountOut(BaseModel):
    id: int
    code: str
    name: str
    bank_name: str
    account_no: str
    swift_code: str
    currency_code: str | None
    posting_group_code: str
    gl_account_id: int
    no_series_code: str | None
    blocked: bool
    last_statement_no: str
    last_statement_balance: Decimal
    balance: Decimal
    balance_lcy: Decimal
    created_at: datetime
    updated_at: datetime


# --- 付款方式 ---


class PaymentMethodUpsert(BaseModel):
    code: str = Field(..., min_length=1, max_length=20)
    description: str = Field(..., min_length=1, max_length=120)
    bal_account_type: BalAccountType = BalAccountType.NONE
    bal_account_id: int | None = None


class PaymentMethodOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    code: str
    description: str
    bal_account_type: str
    bal_account_id: int | None
    created_at: datetime
    updated_at: datetime


# --- 银行交易过账、划拨与冲销 ---


class BankTransactionPostIn(BaseModel):
    bank_account_id: int = Field(..., ge=1)
    posting_date: date
    document_date: date | None = None
    document_type: BankDocumentType = BankDocumentType.RECEIPT
    document_no: str | None = Field(default=None, max_length=40)
    amount: Decimal = Field(..., description="有符号金额：正数=收款/存入，负数=付款/支出")
    counterpart_gl_account_id: int = Field(..., ge=1)
    description: str = Field(default="", max_length=255)
    external_document_no: str | None = Field(default=None, max_length=60)
    dimension_set_id: int | None = None
    source_code: str | None = "BANK"


class BankTransferPostIn(BaseModel):
    from_bank_account_id: int = Field(..., ge=1)
    to_bank_account_id: int = Field(..., ge=1)
    posting_date: date
    document_date: date | None = None
    document_no: str | None = Field(default=None, max_length=40)
    amount: Decimal = Field(..., gt=0, description="转出银行原币金额（必须 > 0）")
    to_amount: Decimal | None = Field(
        default=None, gt=0, description="转入银行原币金额（跨币种划拨时可指定，同币种省略）"
    )
    description: str = Field(default="", max_length=255)


class BankReverseIn(BaseModel):
    reversal_date: date
    use_correction: bool = True
    reason_code: str | None = None


class BankLedgerEntryOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    entry_no: int
    bank_account_id: int
    posting_date: date
    document_type: str
    document_no: str
    description: str
    currency_code: str | None
    amount: Decimal
    amount_lcy: Decimal
    remaining_amount: Decimal
    open: bool
    statement_status: str
    statement_no: str | None
    statement_line_no: int | None = None
    gl_transaction_no: int
    gl_entry_no: int
    reversed: bool
    reversed_by_entry_no: int | None
    created_at: datetime


class BankPostedResultOut(BaseModel):
    gl_transaction_no: int
    entries: list[BankLedgerEntryOut]


# --- 银行对账 ---


class BankReconLineIn(BaseModel):
    transaction_date: date
    description: str = Field(default="", max_length=255)
    statement_amount: Decimal
    adjustment_gl_account_id: int | None = None
    adjustment_description: str = Field(default="", max_length=255)


class BankReconciliationCreate(BaseModel):
    bank_account_id: int = Field(..., ge=1)
    statement_no: str = Field(..., min_length=1, max_length=40)
    statement_date: date
    balance_last_statement: Decimal | None = None
    statement_ending_balance: Decimal
    lines: list[BankReconLineIn] = Field(default_factory=list)


class BankReconMatchIn(BaseModel):
    line_id: int = Field(..., ge=1)
    entry_no: int | None = Field(default=None, description="传 None 表示取消匹配")
    adjustment_gl_account_id: int | None = Field(
        default=None, description="银行侧未入账费用/利息等调整项的对方总账科目 ID（与 entry_no 互斥）"
    )
    adjustment_description: str | None = Field(default=None, max_length=255)


class BankReconLineOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    line_no: int
    transaction_date: date
    description: str
    statement_amount: Decimal
    matched_entry_no: int | None
    adjustment_gl_account_id: int | None = None
    adjustment_description: str = ""


class BankReconciliationOut(BaseModel):
    id: int
    bank_account_id: int
    statement_no: str
    statement_date: date
    balance_last_statement: Decimal
    statement_ending_balance: Decimal
    statement_lines_total: Decimal
    difference: Decimal
    status: str
    posted_at: datetime | None
    created_at: datetime
    lines: list[BankReconLineOut]


class BankReconTestReportOut(BaseModel):
    """BC Codeunit 373 / Rust test_reconciliation_draft 对账过账前只读体检报告。"""

    reconciliation_id: int
    statement_no: str
    statement_date: date
    is_ready_to_post: bool
    opening_balance: Decimal
    bank_last_statement_balance: Decimal
    statement_ending_balance: Decimal
    calculated_ending_balance: Decimal
    difference: Decimal
    total_lines: int
    matched_count: int
    adjustment_count: int
    unmatched_count: int
    errors: list[str]


class BankGlTieRowOut(BaseModel):
    gl_account_id: int
    posting_group_codes: list[str]
    bank_account_codes: list[str]
    subledger_balance_lcy: Decimal
    gl_balance_lcy: Decimal
    difference_lcy: Decimal
    tied: bool


class BankGlTieReportOut(BaseModel):
    as_of_date: date
    rows: list[BankGlTieRowOut]
    total_subledger_lcy: Decimal
    total_gl_lcy: Decimal
    total_difference_lcy: Decimal
    all_tied: bool
