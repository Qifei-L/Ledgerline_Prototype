"""应收子账（AR）公开契约（零 ORM 泄漏，供 sales / payment_recon / resources / projects 调用）。"""

from __future__ import annotations

from app.modules.receivables.models import CustomerDocType
from app.modules.receivables.read_store import AR_LEDGER_COLUMNS, query_ar_ledger_dataset
from app.modules.receivables.schemas import (
    ArAgingReportOut,
    CustomerLedgerEntryOut,
    CustomerOut,
    CustomerReceiptPostIn,
    CustomerReceiptPostOut,
)
from app.modules.receivables.service import (
    apply_customer_entry_to_doc,
    assert_customer_tx_reversible,
    get_ar_aging,
    get_customer_dto,
    get_customer_entry_dto,
    post_customer_receipt,
    record_customer_ledger_entry,
    register_receivables_guards,
    resolve_customer_accounts,
    resolve_customer_prepayment_account_id,
)

__all__ = [
    "AR_LEDGER_COLUMNS",
    "ArAgingReportOut",
    "query_ar_ledger_dataset",
    "CustomerDocType",
    "CustomerLedgerEntryOut",
    "CustomerOut",
    "CustomerReceiptPostIn",
    "CustomerReceiptPostOut",
    "apply_customer_entry_to_doc",
    "assert_customer_tx_reversible",
    "get_ar_aging",
    "get_customer_dto",
    "get_customer_entry_dto",
    "post_customer_receipt",
    "record_customer_ledger_entry",
    "register_receivables_guards",
    "resolve_customer_accounts",
    "resolve_customer_prepayment_account_id",
]
