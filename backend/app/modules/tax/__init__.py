from __future__ import annotations

from app.modules.tax.engine import (
    CalculatedLine,
    CalculatedTaxItem,
    ChainTaxItem,
    TaxPostingLine,
    calc_wht,
    calc_wht_gross_up,
    calculate_line_taxes,
    resolve_effective_rate,
)
from app.modules.tax.models import AllocationDirection, WhtDirection
from app.modules.tax.posting import (
    TradeVatBufferResult,
    TradeWhtBufferResult,
    commit_trade_vat_entries,
    commit_trade_wht_entry,
    post_standalone_vat,
    post_standalone_wht,
    prepare_trade_vat_to_buffer,
    prepare_trade_wht_to_buffer,
    reverse_tax_transaction,
    verify_tax_ties_to_gl,
)
from app.modules.tax.schemas import (
    TaxCalcLineIn,
    TaxCalcPreviewIn,
    TaxCalcPreviewOut,
)
from app.modules.tax.service import (
    load_chain_spec,
    preview_tax_calculation,
    register_tax_gl_guards,
)

from app.modules.tax.read_store import VAT_ENTRIES_COLUMNS, query_vat_entries_dataset

__all__ = [
    "VAT_ENTRIES_COLUMNS",
    "query_vat_entries_dataset",

    "AllocationDirection",
    "CalculatedLine",
    "CalculatedTaxItem",
    "ChainTaxItem",
    "TaxCalcLineIn",
    "TaxCalcPreviewIn",
    "TaxCalcPreviewOut",
    "TaxPostingLine",
    "TradeVatBufferResult",
    "TradeWhtBufferResult",
    "WhtDirection",
    "calc_wht",
    "calc_wht_gross_up",
    "calculate_line_taxes",
    "commit_trade_vat_entries",
    "commit_trade_wht_entry",
    "load_chain_spec",
    "post_standalone_vat",
    "post_standalone_wht",
    "prepare_trade_vat_to_buffer",
    "prepare_trade_wht_to_buffer",
    "preview_tax_calculation",
    "register_tax_gl_guards",
    "resolve_effective_rate",
    "reverse_tax_transaction",
    "verify_tax_ties_to_gl",
]
