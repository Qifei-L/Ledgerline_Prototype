from __future__ import annotations

from datetime import date, datetime
from decimal import Decimal
from typing import Any

from pydantic import BaseModel, ConfigDict, Field

from app.modules.foundation.models import NoteKind, PageOrientation, ResetPolicy, TemplateFormat


# --- No. Series ---


class NoSeriesStateOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    bucket_key: str
    last_no_used: int
    last_date_used: date | None


class NoSeriesCreate(BaseModel):
    code: str = Field(..., min_length=1, max_length=20, examples=["JV"])
    description: str = Field(default="", max_length=100, examples=["记账凭证编号"])
    doc_type: str | None = Field(default=None, max_length=40, examples=["journal_voucher"])
    prefix: str = Field(default="", max_length=30, examples=["JV-{YYYY}-"])
    padding: int = Field(default=4, ge=1, le=12)
    starting_no: int = Field(default=1, ge=1)
    increment_by: int = Field(default=1, ge=1)
    reset_policy: ResetPolicy = ResetPolicy.YEARLY
    allow_manual_nos: bool = True
    date_order: bool = False
    allow_reuse_on_reversal: bool = False
    blocked: bool = False


class NoSeriesUpdate(BaseModel):
    description: str | None = Field(default=None, max_length=100)
    doc_type: str | None = Field(default=None, max_length=40)
    prefix: str | None = Field(default=None, max_length=30)
    padding: int | None = Field(default=None, ge=1, le=12)
    increment_by: int | None = Field(default=None, ge=1)
    allow_manual_nos: bool | None = None
    date_order: bool | None = None
    allow_reuse_on_reversal: bool | None = None
    blocked: bool | None = None


class NoSeriesOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    code: str
    description: str
    doc_type: str | None
    prefix: str
    padding: int
    starting_no: int
    increment_by: int
    reset_policy: ResetPolicy
    allow_manual_nos: bool
    date_order: bool
    allow_reuse_on_reversal: bool
    blocked: bool
    states: list[NoSeriesStateOut] = Field(default_factory=list)
    created_at: datetime
    updated_at: datetime


class NoSeriesPreviewOut(BaseModel):
    series_code: str
    doc_date: date
    number: str


# --- Company Information ---


class CompanyInfoUpsert(BaseModel):
    legal_name: str = Field(default="", max_length=200)
    display_name: str = Field(default="", max_length=120)
    tax_id: str = Field(default="", max_length=64)
    registration_no: str = Field(default="", max_length=64)
    address: str = Field(default="", max_length=300)
    city: str = Field(default="", max_length=100)
    country_code: str = Field(default="", max_length=10)
    phone: str = Field(default="", max_length=40)
    email: str = Field(default="", max_length=120)
    website: str = Field(default="", max_length=200)
    bank_name: str = Field(default="", max_length=120)
    bank_account_no: str = Field(default="", max_length=80)
    iban_or_swift: str = Field(default="", max_length=64)
    fiscal_year_start_month: int = Field(default=1, ge=1, le=12)
    logo_attachment_id: int | None = None
    actor: str = Field(default="system", max_length=64)


class CompanyInfoOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    legal_name: str
    display_name: str
    tax_id: str
    registration_no: str
    address: str
    city: str
    country_code: str
    phone: str
    email: str
    website: str
    bank_name: str
    bank_account_no: str
    iban_or_swift: str
    fiscal_year_start_month: int
    logo_attachment_id: int | None
    updated_at: datetime


# --- Notes & Comments ---


class DocumentNoteCreate(BaseModel):
    entity_type: str = Field(..., min_length=1, max_length=40, examples=["journal_voucher"])
    entity_id: str = Field(..., min_length=1, max_length=64, examples=["1"])
    kind: NoteKind = NoteKind.NOTE
    content: str = Field(..., min_length=1, max_length=4000)
    is_pinned: bool = False
    author: str = Field(default="system", max_length=64)


class DocumentNoteUpdate(BaseModel):
    content: str | None = Field(default=None, min_length=1, max_length=4000)
    kind: NoteKind | None = None
    is_pinned: bool | None = None


class DocumentNoteOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    entity_type: str
    entity_id: str
    kind: NoteKind
    content: str
    is_pinned: bool
    author: str
    created_at: datetime
    updated_at: datetime


# --- Attachments ---


class DocumentAttachmentOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    entity_type: str
    entity_id: str
    file_name: str
    content_type: str
    size_bytes: int
    sha256: str
    description: str
    uploaded_by: str
    created_at: datetime


# --- Audit Codes ---


class SourceCodeCreate(BaseModel):
    code: str = Field(..., min_length=1, max_length=20, examples=["GENJNL"])
    description: str = Field(default="", max_length=100)


class SourceCodeUpdate(BaseModel):
    description: str = Field(..., max_length=100)


class SourceCodeOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    code: str
    description: str
    is_system: bool
    created_at: datetime


class ReasonCodeCreate(BaseModel):
    code: str = Field(..., min_length=1, max_length=20, examples=["CORRECTION"])
    description: str = Field(default="", max_length=100)
    blocked: bool = False


class ReasonCodeUpdate(BaseModel):
    description: str | None = Field(default=None, max_length=100)
    blocked: bool | None = None


class ReasonCodeOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    code: str
    description: str
    blocked: bool
    created_at: datetime


# --- Change Log (Read-Only Output) ---


class ChangeLogEntryOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    occurred_at: datetime
    actor: str
    domain: str
    entity_type: str
    entity_id: str
    action: str
    field_name: str | None
    old_value: str | None
    new_value: str | None
    summary: str
    event_id: str | None


# --- Report & Export Templates ---


class ReportTemplateCreate(BaseModel):
    code: str = Field(..., min_length=1, max_length=40, examples=["JV-A4-STD"])
    name: str = Field(..., min_length=1, max_length=120, examples=["标准 A4 记账凭证"])
    doc_type: str = Field(..., min_length=1, max_length=40, examples=["journal_voucher"])
    output_format: TemplateFormat
    is_default: bool = False
    page_size: str = Field(default="A4", max_length=20)
    orientation: PageOrientation = PageOrientation.PORTRAIT
    template_body: str = Field(..., min_length=1)
    blocked: bool = False


class ReportTemplateUpdate(BaseModel):
    name: str | None = Field(default=None, min_length=1, max_length=120)
    is_default: bool | None = None
    page_size: str | None = Field(default=None, max_length=20)
    orientation: PageOrientation | None = None
    template_body: str | None = Field(default=None, min_length=1)
    blocked: bool | None = None


class ReportTemplateOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    code: str
    name: str
    doc_type: str
    output_format: TemplateFormat
    is_default: bool
    page_size: str
    orientation: PageOrientation
    template_body: str
    blocked: bool
    created_at: datetime
    updated_at: datetime


class ReportTemplateCloneRequest(BaseModel):
    new_code: str = Field(..., min_length=1, max_length=40)
    new_name: str | None = Field(default=None, max_length=120)


class TemplateDraftPreviewRequest(BaseModel):
    doc_type: str = Field(..., min_length=1, max_length=40)
    target: str = Field(default="html", examples=["html", "pdf", "xlsx"])
    template_body: str = Field(..., min_length=1)
    page_size: str = Field(default="A4", max_length=20)
    orientation: PageOrientation = PageOrientation.PORTRAIT
    sample_data: dict[str, Any] | None = None


class TemplateDataContractOut(BaseModel):
    doc_type: str
    label: str
    description: str
    variables_schema: dict[str, Any]
    sample_data: dict[str, Any]


# --- 6. Units of Measure (全局计量单位与换算) ---


class UomCategoryCreate(BaseModel):
    code: str = Field(..., min_length=1, max_length=20)
    name: str = Field(..., min_length=1, max_length=80)
    description: str = Field(default="", max_length=240)


class UomCategoryUpdate(BaseModel):
    name: str | None = Field(default=None, min_length=1, max_length=80)
    description: str | None = Field(default=None, max_length=240)


class UomCategoryOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    code: str
    name: str
    description: str
    created_at: datetime
    updated_at: datetime


class UomCreate(BaseModel):
    code: str = Field(..., min_length=1, max_length=20)
    name: str = Field(..., min_length=1, max_length=80)
    symbol: str = Field(default="", max_length=20)
    iso_code: str | None = Field(default=None, max_length=20)
    category_code: str = Field(..., min_length=1, max_length=20)
    is_reference: bool = False
    factor_num: int = Field(default=1, ge=1)
    factor_den: int = Field(default=1, ge=1)
    rounding_precision: Decimal = Field(default=Decimal("0.0001"), gt=0)
    active: bool = True


class UomUpdate(BaseModel):
    name: str | None = Field(default=None, min_length=1, max_length=80)
    symbol: str | None = Field(default=None, max_length=20)
    iso_code: str | None = Field(default=None, max_length=20)
    category_code: str | None = Field(default=None, min_length=1, max_length=20)
    is_reference: bool | None = None
    factor_num: int | None = Field(default=None, ge=1)
    factor_den: int | None = Field(default=None, ge=1)
    rounding_precision: Decimal | None = Field(default=None, gt=0)
    active: bool | None = None


class UomOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    code: str
    name: str
    symbol: str
    iso_code: str | None
    category_code: str
    is_reference: bool
    factor_num: int
    factor_den: int
    rounding_precision: Decimal
    active: bool
    created_at: datetime
    updated_at: datetime


class UomConvertRequest(BaseModel):
    qty: Decimal
    from_uom_code: str = Field(..., min_length=1, max_length=20)
    to_uom_code: str = Field(..., min_length=1, max_length=20)
    round_result: bool = True


class UomConvertOut(BaseModel):
    from_uom_code: str
    to_uom_code: str
    category_code: str
    input_qty: Decimal
    exact_qty: Decimal
    converted_qty: Decimal
    rounding_precision: Decimal


class UomSeedOut(BaseModel):
    categories_created: int
    uoms_created: int
    total_categories: int
    total_uoms: int
