from __future__ import annotations

from sqlalchemy import join
from sqlalchemy.orm import Session

from app.core.dataset_query import (
    DatasetColumn,
    DatasetPageResult,
    DatasetQuery,
    execute_sql_dataset,
)
from app.modules.payables.models import Vendor, VendorLedgerEntry

AP_LEDGER_COLUMNS: list[DatasetColumn] = [
    DatasetColumn(field="entry_no", label="分录号", data_type="int", align="right"),
    DatasetColumn(field="posting_date", label="过账日期", data_type="date", groupable=True),
    DatasetColumn(field="due_date", label="到期日", data_type="date"),
    DatasetColumn(field="vendor_code", label="供应商代码", data_type="string", groupable=True),
    DatasetColumn(field="vendor_name", label="供应商名称", data_type="string", groupable=True),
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


def query_ap_ledger_dataset(db: Session, query: DatasetQuery) -> DatasetPageResult:
    """应付子账只读数据集适配（零 ORM 泄漏）。"""
    base_from = join(
        VendorLedgerEntry,
        Vendor,
        VendorLedgerEntry.vendor_code == Vendor.code,
    )
    col_exprs = {
        "entry_no": VendorLedgerEntry.entry_no,
        "posting_date": VendorLedgerEntry.posting_date,
        "due_date": VendorLedgerEntry.due_date,
        "vendor_code": VendorLedgerEntry.vendor_code,
        "vendor_name": Vendor.name,
        "document_type": VendorLedgerEntry.document_type,
        "document_no": VendorLedgerEntry.document_no,
        "currency_code": VendorLedgerEntry.currency_code,
        "open": VendorLedgerEntry.open,
        "original_amount_lcy": VendorLedgerEntry.original_amount_lcy,
        "remaining_amount_lcy": VendorLedgerEntry.remaining_amount_lcy,
        "description": VendorLedgerEntry.description,
    }
    return execute_sql_dataset(
        db,
        base_from=base_from,
        columns=AP_LEDGER_COLUMNS,
        col_exprs=col_exprs,
        query=query,
        date_field="posting_date",
        default_sort_field="entry_no",
    )
