"""固定资产子账 Pydantic v2 请求与响应模型。"""

from __future__ import annotations

from datetime import date, datetime
from decimal import Decimal

from pydantic import BaseModel, ConfigDict, Field

from app.modules.assets.models import DepreciationMethod, FaPostingType, FaStatus


class FaClassUpsert(BaseModel):
    code: str = Field(..., min_length=1, max_length=20)
    name: str = Field(..., min_length=1, max_length=100)


class FaClassOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)
    code: str
    name: str
    created_at: datetime


class FaPostingGroupUpsert(BaseModel):
    code: str = Field(..., min_length=1, max_length=20)
    name: str = Field(..., min_length=1, max_length=100)
    acquisition_cost_account_id: int
    accumulated_depreciation_account_id: int
    depreciation_expense_account_id: int
    disposal_gain_account_id: int
    disposal_loss_account_id: int
    write_down_account_id: int | None = None
    write_down_expense_account_id: int | None = None
    appreciation_account_id: int | None = None
    maintenance_expense_account_id: int | None = None


class FaPostingGroupOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)
    code: str
    name: str
    acquisition_cost_account_id: int
    accumulated_depreciation_account_id: int
    depreciation_expense_account_id: int
    disposal_gain_account_id: int
    disposal_loss_account_id: int
    write_down_account_id: int | None
    write_down_expense_account_id: int | None
    appreciation_account_id: int | None
    maintenance_expense_account_id: int | None
    created_at: datetime
    updated_at: datetime


class FaSubclassUpsert(BaseModel):
    code: str = Field(..., min_length=1, max_length=20)
    name: str = Field(..., min_length=1, max_length=100)
    fa_class_code: str | None = Field(default=None, max_length=20)
    default_fa_posting_group_code: str | None = Field(default=None, max_length=20)


class FaSubclassOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)
    code: str
    name: str
    fa_class_code: str | None
    default_fa_posting_group_code: str | None
    created_at: datetime


class DepreciationBookUpsert(BaseModel):
    code: str = Field(..., min_length=1, max_length=20)
    name: str = Field(..., min_length=1, max_length=100)
    gl_integration: bool = True
    is_default: bool = False


class DepreciationBookOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)
    code: str
    name: str
    gl_integration: bool
    is_default: bool
    created_at: datetime


class FaDeprBookAssignIn(BaseModel):
    depreciation_book_code: str = Field(..., min_length=1, max_length=20)
    depreciation_method: DepreciationMethod = DepreciationMethod.STRAIGHT_LINE
    depreciation_starting_date: date | None = None
    no_of_depreciation_months: int = Field(default=60, ge=0)
    salvage_value: Decimal = Field(default=Decimal("0"), ge=0)
    declining_balance_pct: Decimal = Field(default=Decimal("0"), ge=0, le=100)


class FaDeprBookOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)
    id: int
    fa_code: str
    depreciation_book_code: str
    depreciation_method: DepreciationMethod
    depreciation_starting_date: date | None
    no_of_depreciation_months: int
    salvage_value: Decimal
    declining_balance_pct: Decimal
    acquisition_cost: Decimal
    accumulated_depreciation: Decimal
    write_down_amount: Decimal
    appreciation_amount: Decimal
    book_value: Decimal
    last_depreciation_date: date | None
    disposal_date: date | None


class FixedAssetCreate(BaseModel):
    code: str = Field(..., min_length=1, max_length=40)
    name: str = Field(..., min_length=1, max_length=140)
    description: str = Field(default="", max_length=300)
    fa_class_code: str | None = Field(default=None, max_length=20)
    fa_subclass_code: str | None = Field(default=None, max_length=20)
    fa_posting_group_code: str | None = Field(default=None, max_length=20)
    serial_no: str | None = Field(default=None, max_length=80)
    location_label: str = Field(default="", max_length=80)
    responsible_employee: str = Field(default="", max_length=80)
    books: list[FaDeprBookAssignIn] = Field(default_factory=list)


class FixedAssetUpdate(BaseModel):
    name: str | None = Field(default=None, min_length=1, max_length=140)
    description: str | None = Field(default=None, max_length=300)
    serial_no: str | None = Field(default=None, max_length=80)
    location_label: str | None = Field(default=None, max_length=80)
    responsible_employee: str | None = Field(default=None, max_length=80)
    status: FaStatus | None = None


class FixedAssetOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)
    code: str
    name: str
    description: str
    fa_class_code: str | None
    fa_subclass_code: str | None
    fa_posting_group_code: str
    serial_no: str | None
    location_label: str
    responsible_employee: str
    status: FaStatus
    created_at: datetime
    updated_at: datetime
    books: list[FaDeprBookOut] = Field(default_factory=list)


# ---------------------------------------------------------------------------
# Posting Requests & Reports
# ---------------------------------------------------------------------------


class FaAcquisitionPostIn(BaseModel):
    posting_date: date
    fa_code: str = Field(..., min_length=1, max_length=40)
    depreciation_book_code: str | None = Field(default=None, max_length=20)
    amount: Decimal = Field(..., gt=0)
    offset_gl_account_id: int | None = None
    document_no: str | None = None
    description: str = Field(default="", max_length=240)
    dimensions: dict[str, str] = Field(default_factory=dict)


class FaDepreciationRunIn(BaseModel):
    posting_date: date
    depreciation_book_code: str = Field(..., min_length=1, max_length=20)
    fa_codes: list[str] | None = None
    months: int = Field(default=1, ge=1, le=12)
    document_no: str | None = None
    description: str = Field(default="Monthly Depreciation", max_length=240)
    dimensions: dict[str, str] = Field(default_factory=dict)


class FaWriteDownPostIn(BaseModel):
    posting_date: date
    fa_code: str = Field(..., min_length=1, max_length=40)
    depreciation_book_code: str | None = Field(default=None, max_length=20)
    amount: Decimal = Field(..., gt=0)
    is_appreciation: bool = False
    document_no: str | None = None
    description: str = Field(default="", max_length=240)
    dimensions: dict[str, str] = Field(default_factory=dict)


class FaDisposalPostIn(BaseModel):
    posting_date: date
    fa_code: str = Field(..., min_length=1, max_length=40)
    depreciation_book_code: str | None = Field(default=None, max_length=20)
    proceeds_amount: Decimal = Field(default=Decimal("0"), ge=0)
    proceeds_gl_account_id: int | None = None
    document_no: str | None = None
    description: str = Field(default="", max_length=240)
    dimensions: dict[str, str] = Field(default_factory=dict)


class FaMaintenancePostIn(BaseModel):
    posting_date: date
    fa_code: str = Field(..., min_length=1, max_length=40)
    depreciation_book_code: str | None = Field(default=None, max_length=20)
    amount: Decimal = Field(..., gt=0)
    offset_gl_account_id: int
    document_no: str | None = None
    description: str = Field(default="", max_length=240)
    dimensions: dict[str, str] = Field(default_factory=dict)


class FaLedgerEntryOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)
    entry_no: int
    fa_code: str
    depreciation_book_code: str
    posting_date: date
    fa_posting_type: FaPostingType
    document_no: str
    amount: Decimal
    gl_transaction_no: int | None
    description: str


class FaPostOut(BaseModel):
    gl_transaction_no: int | None
    ledger_entries: list[FaLedgerEntryOut]
    book_value_after: Decimal | None = None
    disposal_gain_loss: Decimal | None = None


class FaDepreciationRunOut(BaseModel):
    posting_date: date
    depreciation_book_code: str
    assets_depreciated: int
    total_depreciation_lcy: Decimal
    gl_transaction_no: int | None
    ledger_entries: list[FaLedgerEntryOut]


class FaBookValueRowOut(BaseModel):
    fa_code: str
    fa_name: str
    fa_posting_group_code: str
    status: FaStatus
    acquisition_cost: Decimal
    accumulated_depreciation: Decimal
    write_down_amount: Decimal
    appreciation_amount: Decimal
    book_value: Decimal


class FaGlTieRowOut(BaseModel):
    account_role: str
    gl_account_id: int
    subledger_balance_lcy: Decimal
    gl_balance_lcy: Decimal
    difference_lcy: Decimal
    tied: bool


class FaBookValueReportOut(BaseModel):
    as_of_date: date
    depreciation_book_code: str
    total_acquisition_cost: Decimal
    total_accumulated_depreciation: Decimal
    total_book_value: Decimal
    rows: list[FaBookValueRowOut]
    gl_tie: list[FaGlTieRowOut]
