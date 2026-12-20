"""存货子账模块公开契约（无 ORM 泄漏，供 pricing / mfg / purchases / sales / projects 调用）。"""

from __future__ import annotations

from app.modules.inventory.posting import (
    adjust_cost_item_entries,
    bind_inventory_gl_transaction,
    finalize_expected_cost,
    get_inventory_valuation,
    post_item_charge,
    post_item_journal,
    post_revaluation,
    post_transfer,
)
from app.modules.inventory.schemas import (
    AdjustCostIn,
    AdjustCostReportOut,
    ExpectedCostFinalizeIn,
    InventoryPostOut,
    InventoryValuationReportOut,
    ItemChargePostIn,
    ItemJournalPostIn,
    ItemOut,
    RevaluationPostIn,
    TransferPostIn,
)
from app.modules.inventory.service import (
    get_item_dto,
    register_inventory_guards,
    resolve_inventory_accounts,
)

from app.modules.inventory.read_store import (
    CogsSplitRawEntry,
    ITEM_LEDGER_COLUMNS,
    VALUE_ENTRIES_COLUMNS,
    query_cogs_split_raw,
    query_item_ledger_dataset,
    query_value_entries_dataset,
)

__all__ = [
    "CogsSplitRawEntry",
    "ITEM_LEDGER_COLUMNS",
    "VALUE_ENTRIES_COLUMNS",
    "query_cogs_split_raw",
    "query_item_ledger_dataset",
    "query_value_entries_dataset",

    "AdjustCostIn",
    "AdjustCostReportOut",
    "ExpectedCostFinalizeIn",
    "InventoryPostOut",
    "InventoryValuationReportOut",
    "ItemChargePostIn",
    "ItemJournalPostIn",
    "ItemOut",
    "RevaluationPostIn",
    "TransferPostIn",
    "adjust_cost_item_entries",
    "bind_inventory_gl_transaction",
    "finalize_expected_cost",
    "get_inventory_valuation",
    "get_item_dto",
    "post_item_charge",
    "post_item_journal",
    "post_revaluation",
    "post_transfer",
    "register_inventory_guards",
    "resolve_inventory_accounts",
]
