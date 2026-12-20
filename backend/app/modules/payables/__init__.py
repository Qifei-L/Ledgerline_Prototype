"""应付子账（AP）公开契约（零 ORM 泄漏，供 purchases / payment_recon 调用）。"""

from __future__ import annotations

from app.modules.payables.models import VendorDocType
from app.modules.payables.operations import suggest_vendor_payments
from app.modules.payables.schemas import (
    ApAgingReportOut,
    SuggestVendorPaymentsIn,
    SuggestVendorPaymentsOut,
    VendorLedgerEntryOut,
    VendorOut,
    VendorPaymentPostIn,
    VendorPaymentPostOut,
)
from app.modules.payables.service import (
    apply_vendor_entry_to_doc,
    assert_vendor_tx_reversible,
    get_ap_aging,
    get_vendor_dto,
    get_vendor_entry_dto,
    post_vendor_payment,
    record_vendor_ledger_entry,
    register_payables_guards,
    resolve_vendor_payables_account_id,
    resolve_vendor_prepayment_account_id,
)

from app.modules.payables.read_store import AP_LEDGER_COLUMNS, query_ap_ledger_dataset

__all__ = [
    "AP_LEDGER_COLUMNS",
    "query_ap_ledger_dataset",

    "ApAgingReportOut",
    "SuggestVendorPaymentsIn",
    "SuggestVendorPaymentsOut",
    "suggest_vendor_payments",
    "VendorDocType",
    "VendorLedgerEntryOut",
    "VendorOut",
    "VendorPaymentPostIn",
    "VendorPaymentPostOut",
    "apply_vendor_entry_to_doc",
    "assert_vendor_tx_reversible",
    "get_ap_aging",
    "get_vendor_dto",
    "get_vendor_entry_dto",
    "post_vendor_payment",
    "record_vendor_ledger_entry",
    "register_payables_guards",
    "resolve_vendor_payables_account_id",
    "resolve_vendor_prepayment_account_id",
]
