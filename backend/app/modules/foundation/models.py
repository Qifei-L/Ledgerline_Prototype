from __future__ import annotations

from datetime import date, datetime, timezone
from decimal import Decimal
from enum import Enum

from sqlalchemy import (
    Boolean,
    CheckConstraint,
    Date,
    DateTime,
    ForeignKey,
    Index,
    Integer,
    String,
    Text,
)
from sqlalchemy.orm import Mapped, mapped_column

from app.infra.db import Base, ExactDecimal


def _utcnow() -> datetime:
    return datetime.now(timezone.utc)


# --- 1. No. Series (统一单据自动发号) ---


class ResetPolicy(str, Enum):
    NONE = "none"
    YEARLY = "yearly"
    MONTHLY = "monthly"


class NoSeries(Base):
    """对应 BC No. Series：全模块统一单据自动发号规则主表。"""

    __tablename__ = "no_series"
    __table_args__ = (
        CheckConstraint("reset_policy IN ('none', 'yearly', 'monthly')", name="chk_no_series_reset"),
        CheckConstraint("padding >= 1 AND padding <= 12", name="chk_no_series_padding"),
        CheckConstraint("starting_no >= 1", name="chk_no_series_start"),
        CheckConstraint("increment_by >= 1", name="chk_no_series_inc"),
        Index("idx_no_series_doc_type", "doc_type"),
    )

    code: Mapped[str] = mapped_column(String(20), primary_key=True)
    description: Mapped[str] = mapped_column(String(100), nullable=False, default="")
    doc_type: Mapped[str | None] = mapped_column(String(40), nullable=True)
    prefix: Mapped[str] = mapped_column(String(30), nullable=False, default="")
    padding: Mapped[int] = mapped_column(Integer, nullable=False, default=4)
    starting_no: Mapped[int] = mapped_column(Integer, nullable=False, default=1)
    increment_by: Mapped[int] = mapped_column(Integer, nullable=False, default=1)
    reset_policy: Mapped[str] = mapped_column(String(10), nullable=False, default=ResetPolicy.NONE.value)
    allow_manual_nos: Mapped[bool] = mapped_column(Boolean, nullable=False, default=True)
    date_order: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    allow_reuse_on_reversal: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    blocked: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, default=_utcnow, onupdate=_utcnow
    )


class NoSeriesState(Base):
    """按分桶（GLOBAL / YYYY / YYYY-MM）记录已用最大序号与最后发号日期，支持 PG 行级锁。"""

    __tablename__ = "no_series_state"

    series_code: Mapped[str] = mapped_column(
        String(20), ForeignKey("no_series.code", ondelete="CASCADE"), primary_key=True
    )
    bucket_key: Mapped[str] = mapped_column(String(16), primary_key=True)
    last_no_used: Mapped[int] = mapped_column(Integer, nullable=False)
    last_date_used: Mapped[date | None] = mapped_column(Date, nullable=True)


# --- 2. Company Information (公司主体资料) ---


class CompanyInfo(Base):
    """对应 BC Company Information：当前账套所属公司主体信息（单行表 id=1）。"""

    __tablename__ = "company_info"
    __table_args__ = (
        CheckConstraint("id = 1", name="chk_company_info_singleton"),
        CheckConstraint(
            "fiscal_year_start_month >= 1 AND fiscal_year_start_month <= 12",
            name="chk_company_fy_month",
        ),
    )

    id: Mapped[int] = mapped_column(Integer, primary_key=True, default=1)
    legal_name: Mapped[str] = mapped_column(String(200), nullable=False, default="")
    display_name: Mapped[str] = mapped_column(String(120), nullable=False, default="")
    tax_id: Mapped[str] = mapped_column(String(64), nullable=False, default="")
    registration_no: Mapped[str] = mapped_column(String(64), nullable=False, default="")
    address: Mapped[str] = mapped_column(String(300), nullable=False, default="")
    city: Mapped[str] = mapped_column(String(100), nullable=False, default="")
    country_code: Mapped[str] = mapped_column(String(10), nullable=False, default="")
    phone: Mapped[str] = mapped_column(String(40), nullable=False, default="")
    email: Mapped[str] = mapped_column(String(120), nullable=False, default="")
    website: Mapped[str] = mapped_column(String(200), nullable=False, default="")
    bank_name: Mapped[str] = mapped_column(String(120), nullable=False, default="")
    bank_account_no: Mapped[str] = mapped_column(String(80), nullable=False, default="")
    iban_or_swift: Mapped[str] = mapped_column(String(64), nullable=False, default="")
    fiscal_year_start_month: Mapped[int] = mapped_column(Integer, nullable=False, default=1)
    logo_attachment_id: Mapped[int | None] = mapped_column(Integer, nullable=True)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, default=_utcnow, onupdate=_utcnow
    )


# --- 3. Notes & Comments (跨模块多态便签与单据备注) ---


class NoteKind(str, Enum):
    COMMENT = "comment"  # 单据备注（可随单据/报表展示）
    NOTE = "note"        # 内部便签（仅内部协作/审计留痕，过账后仍可随时增删改）


class DocumentNote(Base):
    """对应 BC Comment Line + Record Link Notes：跨模块多态备注/便签表。"""

    __tablename__ = "document_note"
    __table_args__ = (
        CheckConstraint("kind IN ('comment', 'note')", name="chk_document_note_kind"),
        Index("idx_document_note_entity", "entity_type", "entity_id", "created_at"),
    )

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    entity_type: Mapped[str] = mapped_column(String(40), nullable=False)
    entity_id: Mapped[str] = mapped_column(String(64), nullable=False)
    kind: Mapped[str] = mapped_column(String(16), nullable=False, default=NoteKind.NOTE.value)
    content: Mapped[str] = mapped_column(Text, nullable=False)
    is_pinned: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    author: Mapped[str] = mapped_column(String(64), nullable=False, default="system")
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, default=_utcnow, onupdate=_utcnow
    )


# --- 4. Attachments (跨模块原始单据附件) ---


class DocumentAttachment(Base):
    """对应 BC Document Attachment：跨模块多态原始票据/合同附件元数据表。"""

    __tablename__ = "document_attachment"
    __table_args__ = (Index("idx_document_attachment_entity", "entity_type", "entity_id"),)

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    entity_type: Mapped[str] = mapped_column(String(40), nullable=False)
    entity_id: Mapped[str] = mapped_column(String(64), nullable=False)
    file_name: Mapped[str] = mapped_column(String(255), nullable=False)
    content_type: Mapped[str] = mapped_column(String(120), nullable=False, default="application/octet-stream")
    size_bytes: Mapped[int] = mapped_column(Integer, nullable=False)
    sha256: Mapped[str] = mapped_column(String(64), nullable=False)
    storage_key: Mapped[str] = mapped_column(String(255), nullable=False, unique=True)
    description: Mapped[str] = mapped_column(String(200), nullable=False, default="")
    uploaded_by: Mapped[str] = mapped_column(String(64), nullable=False, default="system")
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)


# --- 5. Audit Codes (来源代码 + 原因代码字典) ---


class SourceCode(Base):
    """对应 BC Table 230 Source Code：标识分录/单据来源业务模块。"""

    __tablename__ = "source_code"

    code: Mapped[str] = mapped_column(String(20), primary_key=True)
    description: Mapped[str] = mapped_column(String(100), nullable=False, default="")
    is_system: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)


class ReasonCode(Base):
    """对应 BC Table 231 Reason Code：补充说明调账、红冲、核销的业务原因。"""

    __tablename__ = "reason_code"

    code: Mapped[str] = mapped_column(String(20), primary_key=True)
    description: Mapped[str] = mapped_column(String(100), nullable=False, default="")
    blocked: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)


# --- 6. Change Log (不可变审计变更日志) ---


class ChangeLogEntry(Base):
    """对应 BC Change Log Entry：只追加不可篡改的字段级/业务事件审计日志。"""

    __tablename__ = "change_log_entry"
    __table_args__ = (
        Index("idx_change_log_entity", "entity_type", "entity_id", "occurred_at"),
        Index("idx_change_log_occurred", "occurred_at"),
    )

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    occurred_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)
    actor: Mapped[str] = mapped_column(String(64), nullable=False, default="system")
    domain: Mapped[str] = mapped_column(String(32), nullable=False, default="foundation")
    entity_type: Mapped[str] = mapped_column(String(40), nullable=False)
    entity_id: Mapped[str] = mapped_column(String(64), nullable=False)
    action: Mapped[str] = mapped_column(String(40), nullable=False)
    field_name: Mapped[str | None] = mapped_column(String(64), nullable=True)
    old_value: Mapped[str | None] = mapped_column(Text, nullable=True)
    new_value: Mapped[str | None] = mapped_column(Text, nullable=True)
    summary: Mapped[str] = mapped_column(String(300), nullable=False, default="")
    event_id: Mapped[str | None] = mapped_column(String(64), nullable=True)


# --- 7. Report & Export Templates (打印 / PDF / Excel 模板管理，全自由可改可删) ---


class TemplateFormat(str, Enum):
    PRINT = "print"
    XLSX = "xlsx"


class PageOrientation(str, Enum):
    PORTRAIT = "portrait"
    LANDSCAPE = "landscape"


class ReportTemplate(Base):
    """跨模块统一打印（HTML/PDF）与 Excel（JSON 列配置）模板表：无系统锁，全部可改可删。"""

    __tablename__ = "report_template"
    __table_args__ = (
        CheckConstraint("output_format IN ('print', 'xlsx')", name="chk_report_tpl_format"),
        CheckConstraint("orientation IN ('portrait', 'landscape')", name="chk_report_tpl_orient"),
        Index("idx_report_tpl_doc_fmt", "doc_type", "output_format"),
    )

    code: Mapped[str] = mapped_column(String(40), primary_key=True)
    name: Mapped[str] = mapped_column(String(120), nullable=False)
    doc_type: Mapped[str] = mapped_column(String(40), nullable=False)
    output_format: Mapped[str] = mapped_column(String(16), nullable=False)
    is_default: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    page_size: Mapped[str] = mapped_column(String(20), nullable=False, default="A4")
    orientation: Mapped[str] = mapped_column(
        String(16), nullable=False, default=PageOrientation.PORTRAIT.value
    )
    template_body: Mapped[str] = mapped_column(Text, nullable=False)
    blocked: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, default=_utcnow, onupdate=_utcnow
    )


# --- 6. Units of Measure (全局计量单位与分类：供存货、固定资产、资源、生产与贸易共用) ---


class UomCategory(Base):
    """计量单位分类（仅同分类内支持自动换算，防止重量与时间跨类误换算）。"""

    __tablename__ = "uom_category"

    code: Mapped[str] = mapped_column(String(20), primary_key=True)
    name: Mapped[str] = mapped_column(String(80), nullable=False)
    description: Mapped[str] = mapped_column(String(240), nullable=False, default="")
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, default=_utcnow, onupdate=_utcnow
    )


class UnitOfMeasure(Base):
    """计量单位主数据：精确有理数比率 factor_num/factor_den + UN/CEFACT ISO 编码 + 舍入精度。"""

    __tablename__ = "unit_of_measure"
    __table_args__ = (
        CheckConstraint("factor_num > 0 AND factor_den > 0", name="chk_uom_factor_pos"),
        CheckConstraint(
            "(NOT is_reference) OR (factor_num = 1 AND factor_den = 1)",
            name="chk_uom_ref_unit_one",
        ),
        Index("idx_uom_category", "category_code"),
    )

    code: Mapped[str] = mapped_column(String(20), primary_key=True)
    name: Mapped[str] = mapped_column(String(80), nullable=False)
    symbol: Mapped[str] = mapped_column(String(20), nullable=False, default="")
    iso_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    category_code: Mapped[str] = mapped_column(
        String(20), ForeignKey("uom_category.code", ondelete="RESTRICT"), nullable=False
    )
    is_reference: Mapped[bool] = mapped_column(Boolean, nullable=False, default=False)
    factor_num: Mapped[int] = mapped_column(Integer, nullable=False, default=1)
    factor_den: Mapped[int] = mapped_column(Integer, nullable=False, default=1)
    rounding_precision: Mapped[Decimal] = mapped_column(
        ExactDecimal(18, 6), nullable=False, default=Decimal("0.0001")
    )
    active: Mapped[bool] = mapped_column(Boolean, nullable=False, default=True)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)
    updated_at: Mapped[datetime] = mapped_column(
        DateTime(timezone=True), nullable=False, default=_utcnow, onupdate=_utcnow
    )
