from __future__ import annotations

from datetime import date, datetime
from decimal import Decimal
from typing import Any, Literal

from pydantic import BaseModel, Field

from app.modules.reporting.pagination import PageInfo


# --- 1. 两个极简底层查数底座的输出模型（试算平衡表 / 科目明细账） ---


class TrialBalanceRowOut(BaseModel):
    account_id: int
    account_code: str
    account_name: str
    account_category: str
    opening_balance: Decimal
    period_debit: Decimal
    period_credit: Decimal
    closing_balance: Decimal


class TrialBalancePagedOut(BaseModel):
    from_date: date
    to_date: date
    currency_view: Literal["lcy", "acy"]
    currency_code: str
    items: list[TrialBalanceRowOut]
    summary: dict[str, Any]
    page_info: PageInfo


class AccountLedgerLineOut(BaseModel):
    entry_no: int
    posting_date: date
    document_no: str | None
    description: str
    debit_amount: Decimal
    credit_amount: Decimal
    running_balance: Decimal
    source_currency_code: str | None = None
    source_amount: Decimal | None = None
    is_closing_entry: bool = False


class AccountLedgerPagedOut(BaseModel):
    account_id: int
    account_code: str
    account_name: str
    from_date: date
    to_date: date
    currency_view: Literal["lcy", "acy"]
    currency_code: str
    opening_balance: Decimal
    page_opening_balance: Decimal
    items: list[AccountLedgerLineOut]
    summary: dict[str, Any]
    page_info: PageInfo


# --- 2. 预定义 & 可自定义行列报表引擎模型 ---


class ReportRowSpec(BaseModel):
    """单行报表定义：支持标题行、科目汇总/展开行、当期净利润行、安全公式行。"""

    row_no: str = Field(min_length=1, max_length=32, description="行编号（公式可引用，如 R10 / A10）")
    label: str = Field(min_length=1, max_length=128)
    row_type: Literal["heading", "accounts", "net_income", "formula"] = "accounts"
    categories: list[str] = Field(default_factory=list, description="按科目大类筛选，如 ['assets']")
    code_from: str | None = Field(default=None, description="科目代码起（含）")
    code_to: str | None = Field(default=None, description="科目代码止（含）")
    code_prefixes: list[str] = Field(default_factory=list, description="包含的科目代码前缀")
    exclude_prefixes: list[str] = Field(default_factory=list, description="排除的科目代码前缀")
    calc_mode: Literal["balance", "net_change", "opening", "debit", "credit"] = "balance"
    sign: Literal[1, -1] = 1
    formula: str | None = Field(default=None, description="仅 row_type=formula 时有效，如 'R10 - R20'")
    expand_accounts: bool = Field(
        default=False, description="为 True 时自动展开匹配科目的明细子行"
    )
    bold: bool = False
    value_format: Literal["currency", "percent"] = "currency"


class ReportColumnSpec(BaseModel):
    """单列报表定义：支持本期、本年累计、上期对比、差异额/差异率、按维度拆列。"""

    col_no: str = Field(min_length=1, max_length=32, description="列编号（如 C1 / C2）")
    label: str = Field(min_length=1, max_length=64)
    period_type: Literal["current", "prior_period", "ytd", "variance", "variance_pct"] = "current"
    dimension_code: str | None = None
    dimension_value_code: str | None = None
    base_col: str | None = Field(default=None, description="variance/variance_pct 的基准列")
    compare_col: str | None = Field(default=None, description="variance/variance_pct 的对比列")


class ReportDefinitionCreate(BaseModel):
    code: str = Field(min_length=2, max_length=64)
    name: str = Field(min_length=1, max_length=128)
    description: str = ""
    category: Literal["balance_sheet", "income_statement", "cash_flow", "custom"] = "custom"
    rows: list[ReportRowSpec]
    columns: list[ReportColumnSpec] = Field(default_factory=list)


class ReportDefinitionUpdate(BaseModel):
    name: str | None = None
    description: str | None = None
    category: Literal["balance_sheet", "income_statement", "cash_flow", "custom"] | None = None
    rows: list[ReportRowSpec] | None = None
    columns: list[ReportColumnSpec] | None = None


class ReportDefinitionCloneRequest(BaseModel):
    new_code: str = Field(min_length=2, max_length=64)
    new_name: str = Field(min_length=1, max_length=128)
    description: str | None = None


class ReportDefinitionOut(BaseModel):
    id: int
    code: str
    name: str
    description: str
    category: str
    is_system: bool
    rows: list[ReportRowSpec]
    columns: list[ReportColumnSpec]
    created_at: datetime
    updated_at: datetime


class EvaluatedReportRowOut(BaseModel):
    row_no: str
    label: str
    row_type: str
    account_code: str = ""
    indent: int = 0
    bold: bool = False
    value_format: str = "currency"
    values: dict[str, Decimal] = Field(default_factory=dict)
    primary_amount: Decimal = Decimal("0.00")


class EvaluatedReportOut(BaseModel):
    code: str
    name: str
    category: str
    from_date: date
    to_date: date
    currency_view: Literal["lcy", "acy"]
    currency_code: str
    columns: list[ReportColumnSpec]
    items: list[EvaluatedReportRowOut]
    summary: dict[str, Any]
    page_info: PageInfo
