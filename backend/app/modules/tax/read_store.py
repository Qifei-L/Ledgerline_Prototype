from __future__ import annotations

from sqlalchemy.orm import Session

from app.core.dataset_query import (
    DatasetColumn,
    DatasetPageResult,
    DatasetQuery,
    execute_sql_dataset,
)
from app.modules.tax.models import VatEntry

VAT_ENTRIES_COLUMNS: list[DatasetColumn] = [
    DatasetColumn(field="entry_no", label="分录号", data_type="int", align="right"),
    DatasetColumn(field="posting_date", label="过账日期", data_type="date", groupable=True),
    DatasetColumn(field="vat_reporting_date", label="税务申报日", data_type="date", groupable=True),
    DatasetColumn(field="direction", label="进销方向", data_type="string", groupable=True),
    DatasetColumn(field="tax_type_code", label="税种代码", data_type="string", groupable=True),
    DatasetColumn(field="jurisdiction_code", label="税区", data_type="string", groupable=True),
    DatasetColumn(field="document_no", label="单据号", data_type="string"),
    DatasetColumn(field="counterparty_name", label="往来方名称", data_type="string", groupable=True),
    DatasetColumn(field="counterparty_tin", label="往来方税号", data_type="string"),
    DatasetColumn(field="rate_pct", label="税率(%)", data_type="decimal", align="right"),
    DatasetColumn(field="base_amount", label="计税基数", data_type="decimal", summable=True, align="right"),
    DatasetColumn(field="vat_amount", label="税额", data_type="decimal", summable=True, align="right"),
    DatasetColumn(field="closed", label="已结清申报", data_type="bool", groupable=True),
]


def query_vat_entries_dataset(db: Session, query: DatasetQuery) -> DatasetPageResult:
    """税务 VAT 台账只读数据集适配（按进销方向/税种/税区动态分组即月度 VAT 申报汇总底表）。"""
    col_exprs = {
        "entry_no": VatEntry.entry_no,
        "posting_date": VatEntry.posting_date,
        "vat_reporting_date": VatEntry.vat_reporting_date,
        "direction": VatEntry.direction,
        "tax_type_code": VatEntry.tax_type_code,
        "jurisdiction_code": VatEntry.jurisdiction_code,
        "document_no": VatEntry.document_no,
        "counterparty_name": VatEntry.counterparty_name,
        "counterparty_tin": VatEntry.counterparty_tin,
        "rate_pct": VatEntry.rate_pct,
        "base_amount": VatEntry.base_amount,
        "vat_amount": VatEntry.vat_amount,
        "closed": VatEntry.closed,
    }
    return execute_sql_dataset(
        db,
        base_from=VatEntry,
        columns=VAT_ENTRIES_COLUMNS,
        col_exprs=col_exprs,
        query=query,
        date_field="posting_date",
        default_sort_field="entry_no",
    )
