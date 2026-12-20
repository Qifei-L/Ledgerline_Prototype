"""固定资产子账公开契约（零 ORM 泄漏，供 purchases / sales 调用）。"""

from __future__ import annotations

from app.modules.assets.posting import (
    assert_fa_tx_reversible,
    bind_fa_gl_transaction,
    get_book_value_report,
    post_acquisition,
    post_disposal,
    post_maintenance,
    post_write_down,
    record_fa_subledger_entry,
    resolve_fa_gl_account_id,
    run_depreciation,
)
from app.modules.assets.schemas import (
    FaAcquisitionPostIn,
    FaBookValueReportOut,
    FaDepreciationRunIn,
    FaDepreciationRunOut,
    FaDisposalPostIn,
    FaPostOut,
    FixedAssetOut,
)
from app.modules.assets.service import (
    get_asset_dto,
    register_assets_guards,
)

from app.modules.assets.read_store import FA_LEDGER_COLUMNS, query_fa_ledger_dataset

__all__ = [
    "FA_LEDGER_COLUMNS",
    "query_fa_ledger_dataset",

    "FaAcquisitionPostIn",
    "FaBookValueReportOut",
    "FaDepreciationRunIn",
    "FaDepreciationRunOut",
    "FaDisposalPostIn",
    "FaPostOut",
    "FixedAssetOut",
    "get_asset_dto",
    "assert_fa_tx_reversible",
    "bind_fa_gl_transaction",
    "get_book_value_report",
    "post_acquisition",
    "post_disposal",
    "post_maintenance",
    "post_write_down",
    "record_fa_subledger_entry",
    "resolve_fa_gl_account_id",
    "register_assets_guards",
    "run_depreciation",
]
