from __future__ import annotations

from sqlalchemy import join
from sqlalchemy.orm import Session

from app.core.dataset_query import (
    DatasetColumn,
    DatasetPageResult,
    DatasetQuery,
    execute_sql_dataset,
)
from app.modules.assets.models import FaLedgerEntry, FixedAsset

FA_LEDGER_COLUMNS: list[DatasetColumn] = [
    DatasetColumn(field="entry_no", label="分录号", data_type="int", align="right"),
    DatasetColumn(field="posting_date", label="过账日期", data_type="date", groupable=True),
    DatasetColumn(field="fa_code", label="资产编号", data_type="string", groupable=True),
    DatasetColumn(field="fa_name", label="资产名称", data_type="string", groupable=True),
    DatasetColumn(field="fa_class_code", label="资产大类", data_type="string", groupable=True),
    DatasetColumn(field="depreciation_book_code", label="折旧账簿", data_type="string", groupable=True),
    DatasetColumn(field="fa_posting_type", label="业务类型", data_type="string", groupable=True),
    DatasetColumn(field="document_no", label="单据号", data_type="string"),
    DatasetColumn(field="amount", label="金额", data_type="decimal", summable=True, align="right"),
    DatasetColumn(field="description", label="摘要", data_type="string"),
]


def query_fa_ledger_dataset(db: Session, query: DatasetQuery) -> DatasetPageResult:
    """固定资产台账只读数据集适配（按资产/大类/业务类型动态分组即资产折旧历史表）。"""
    base_from = join(FaLedgerEntry, FixedAsset, FaLedgerEntry.fa_code == FixedAsset.code)
    col_exprs = {
        "entry_no": FaLedgerEntry.entry_no,
        "posting_date": FaLedgerEntry.posting_date,
        "fa_code": FaLedgerEntry.fa_code,
        "fa_name": FixedAsset.name,
        "fa_class_code": FixedAsset.fa_class_code,
        "depreciation_book_code": FaLedgerEntry.depreciation_book_code,
        "fa_posting_type": FaLedgerEntry.fa_posting_type,
        "document_no": FaLedgerEntry.document_no,
        "amount": FaLedgerEntry.amount,
        "description": FaLedgerEntry.description,
    }
    return execute_sql_dataset(
        db,
        base_from=base_from,
        columns=FA_LEDGER_COLUMNS,
        col_exprs=col_exprs,
        query=query,
        date_field="posting_date",
        default_sort_field="entry_no",
    )
