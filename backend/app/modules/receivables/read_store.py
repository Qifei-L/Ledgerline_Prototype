from __future__ import annotations

from sqlalchemy import join
from sqlalchemy.orm import Session

from app.core.dataset_query import (
    DatasetColumn,
    DatasetPageResult,
    DatasetQuery,
    execute_sql_dataset,
)
from app.modules.receivables.models import Customer, CustomerLedgerEntry

AR_LEDGER_COLUMNS: list[DatasetColumn] = [
    DatasetColumn(field="entry_no", label="分录号", data_type="int", align="right"),
    DatasetColumn(field="posting_date", label="过账日期", data_type="date", groupable=True),
    DatasetColumn(field="due_date", label="到期日", data_type="date"),
    DatasetColumn(field="customer_code", label="客户代码", data_type="string", groupable=True),
    DatasetColumn(field="customer_name", label="客户名称", data_type="string", groupable=True),
    DatasetColumn(field="document_type", label="单据类型", data_type="string", groupable=True),
    DatasetColumn(field="document_no", label="单据号", data_type="string"),
    DatasetColumn(field="currency_code", label="币种", data_type="string", groupable=True),
    DatasetColumn(field="open", label="未结清", data_type="bool", groupable=True),
    DatasetColumn(
        field="original_amount_lcy",
        label="原金额(本位币)",
        data_type="decimal",
        summable=True,
        align="right",
    ),
    DatasetColumn(
        field="remaining_amount_lcy",
        label="未核销余额(本位币)",
        data_type="decimal",
        summable=True,
        align="right",
    ),
    DatasetColumn(field="description", label="摘要", data_type="string"),
]


def query_ar_ledger_dataset(db: Session, query: DatasetQuery) -> DatasetPageResult:
    """应收子账只读数据集适配（零 ORM 泄漏，供 L5 reporting 统一分页、分组与四格式导出）。"""
    base_from = join(
        CustomerLedgerEntry,
        Customer,
        CustomerLedgerEntry.customer_code == Customer.code,
    )
    col_exprs = {
        "entry_no": CustomerLedgerEntry.entry_no,
        "posting_date": CustomerLedgerEntry.posting_date,
        "due_date": CustomerLedgerEntry.due_date,
        "customer_code": CustomerLedgerEntry.customer_code,
        "customer_name": Customer.name,
        "document_type": CustomerLedgerEntry.document_type,
        "document_no": CustomerLedgerEntry.document_no,
        "currency_code": CustomerLedgerEntry.currency_code,
        "open": CustomerLedgerEntry.open,
        "original_amount_lcy": CustomerLedgerEntry.original_amount_lcy,
        "remaining_amount_lcy": CustomerLedgerEntry.remaining_amount_lcy,
        "description": CustomerLedgerEntry.description,
    }
    return execute_sql_dataset(
        db,
        base_from=base_from,
        columns=AR_LEDGER_COLUMNS,
        col_exprs=col_exprs,
        query=query,
        date_field="posting_date",
        default_sort_field="entry_no",
    )
