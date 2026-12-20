from __future__ import annotations

from sqlalchemy import join
from sqlalchemy.orm import Session

from app.core.dataset_query import (
    DatasetColumn,
    DatasetPageResult,
    DatasetQuery,
    execute_sql_dataset,
)
from app.modules.bank.models import BankAccount, BankLedgerEntry

BANK_LEDGER_COLUMNS: list[DatasetColumn] = [
    DatasetColumn(field="entry_no", label="分录号", data_type="int", align="right"),
    DatasetColumn(field="posting_date", label="过账日期", data_type="date", groupable=True),
    DatasetColumn(field="bank_code", label="银行代码", data_type="string", groupable=True),
    DatasetColumn(field="bank_name", label="银行名称", data_type="string", groupable=True),
    DatasetColumn(field="document_type", label="单据类型", data_type="string", groupable=True),
    DatasetColumn(field="document_no", label="单据号", data_type="string"),
    DatasetColumn(field="currency_code", label="账户币种", data_type="string", groupable=True),
    DatasetColumn(field="amount", label="原币金额", data_type="decimal", summable=True, align="right"),
    DatasetColumn(field="amount_lcy", label="本位币金额", data_type="decimal", summable=True, align="right"),
    DatasetColumn(field="open", label="未对账", data_type="bool", groupable=True),
    DatasetColumn(field="statement_status", label="对账状态", data_type="string", groupable=True),
    DatasetColumn(field="description", label="摘要", data_type="string"),
]


def query_bank_ledger_dataset(db: Session, query: DatasetQuery) -> DatasetPageResult:
    """银行流水只读数据集适配（零 ORM 泄漏）。"""
    base_from = join(
        BankLedgerEntry,
        BankAccount,
        BankLedgerEntry.bank_account_id == BankAccount.id,
    )
    col_exprs = {
        "entry_no": BankLedgerEntry.entry_no,
        "posting_date": BankLedgerEntry.posting_date,
        "bank_code": BankAccount.code,
        "bank_name": BankAccount.name,
        "document_type": BankLedgerEntry.document_type,
        "document_no": BankLedgerEntry.document_no,
        "currency_code": BankLedgerEntry.currency_code,
        "amount": BankLedgerEntry.amount,
        "amount_lcy": BankLedgerEntry.amount_lcy,
        "open": BankLedgerEntry.open,
        "statement_status": BankLedgerEntry.statement_status,
        "description": BankLedgerEntry.description,
    }
    return execute_sql_dataset(
        db,
        base_from=base_from,
        columns=BANK_LEDGER_COLUMNS,
        col_exprs=col_exprs,
        query=query,
        date_field="posting_date",
        default_sort_field="entry_no",
    )
