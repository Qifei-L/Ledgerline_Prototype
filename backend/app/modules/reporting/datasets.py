from __future__ import annotations

from collections.abc import Callable, Iterator
from dataclasses import dataclass
from typing import Any

from pydantic import BaseModel
from sqlalchemy.orm import Session

from app.core.dataset_query import (
    DatasetColumn,
    DatasetPageResult,
    DatasetQuery,
    iter_sql_dataset_batches,
)
from app.core.primitives import NotFoundError
from app.modules.assets import FA_LEDGER_COLUMNS, query_fa_ledger_dataset
from app.modules.bank import BANK_LEDGER_COLUMNS, query_bank_ledger_dataset
from app.modules.gl import GL_ENTRIES_COLUMNS, query_gl_entries_dataset
from app.modules.inventory import (
    ITEM_LEDGER_COLUMNS,
    VALUE_ENTRIES_COLUMNS,
    query_item_ledger_dataset,
    query_value_entries_dataset,
)
from app.modules.payables import AP_LEDGER_COLUMNS, query_ap_ledger_dataset
from app.modules.receivables import AR_LEDGER_COLUMNS, query_ar_ledger_dataset
from app.modules.tax import VAT_ENTRIES_COLUMNS, query_vat_entries_dataset


@dataclass(frozen=True)
class RegisteredDataset:
    code: str
    name: str
    module: str
    description: str
    columns: list[DatasetColumn]
    query_fn: Callable[[Session, DatasetQuery], DatasetPageResult]


class DatasetSchemaOut(BaseModel):
    code: str
    name: str
    module: str
    description: str
    columns: list[DatasetColumn]


_REGISTRY: dict[str, RegisteredDataset] = {}


def register_dataset(spec: RegisteredDataset) -> None:
    _REGISTRY[spec.code.strip().lower()] = spec


def _ensure_builtin_datasets() -> None:
    if _REGISTRY:
        return
    for spec in [
        RegisteredDataset(
            code="gl_entries",
            name="总账分录序时账 (GL Entries)",
            module="gl",
            description="已过账总账明细流水，支持按科目、凭证号、日期筛选与动态分组汇总。",
            columns=GL_ENTRIES_COLUMNS,
            query_fn=query_gl_entries_dataset,
        ),
        RegisteredDataset(
            code="ar_ledger",
            name="客户应收台账 (AR Ledger)",
            module="receivables",
            description="客户应收发票/收款/未清项台账，支持按客户、单据类型、未结清状态筛选与按客户动态汇总。",
            columns=AR_LEDGER_COLUMNS,
            query_fn=query_ar_ledger_dataset,
        ),
        RegisteredDataset(
            code="ap_ledger",
            name="供应商应付台账 (AP Ledger)",
            module="payables",
            description="供应商应付发票/付款/未清项台账，支持按供应商、到期日、未结清状态筛选与动态分组汇总。",
            columns=AP_LEDGER_COLUMNS,
            query_fn=query_ap_ledger_dataset,
        ),
        RegisteredDataset(
            code="bank_ledger",
            name="银行资金流水 (Bank Ledger)",
            module="bank",
            description="各银行账户本外币收付流水与对账状态，支持按银行、币种、未对账状态筛选与汇总。",
            columns=BANK_LEDGER_COLUMNS,
            query_fn=query_bank_ledger_dataset,
        ),
        RegisteredDataset(
            code="item_ledger",
            name="存货收发存台账 (Item Ledger)",
            module="inventory",
            description="库存出入库数量与成本层台账，按物料/仓库动态分组即为库存结存与收发存汇总表。",
            columns=ITEM_LEDGER_COLUMNS,
            query_fn=query_item_ledger_dataset,
        ),
        RegisteredDataset(
            code="value_entries",
            name="存货价值与到岸成本分录 (Value Entries)",
            module="inventory",
            description="直接采购成本、到岸费用(Item Charge)、重估与暂估成本明细，用于库存估值与总账核对。",
            columns=VALUE_ENTRIES_COLUMNS,
            query_fn=query_value_entries_dataset,
        ),
        RegisteredDataset(
            code="fa_ledger",
            name="固定资产折旧与变动台账 (FA Ledger)",
            module="assets",
            description="固定资产购置、折旧、减值与处置分录，按资产/大类动态分组即为资产历史表。",
            columns=FA_LEDGER_COLUMNS,
            query_fn=query_fa_ledger_dataset,
        ),
        RegisteredDataset(
            code="vat_entries",
            name="税务 VAT 进销项登记簿 (VAT Entries)",
            module="tax",
            description="进项/销项增值税明细，按方向/税种/税区动态分组即为月度报税底表。",
            columns=VAT_ENTRIES_COLUMNS,
            query_fn=query_vat_entries_dataset,
        ),
    ]:
        register_dataset(spec)


def list_datasets() -> list[DatasetSchemaOut]:
    _ensure_builtin_datasets()
    return [
        DatasetSchemaOut(
            code=s.code,
            name=s.name,
            module=s.module,
            description=s.description,
            columns=s.columns,
        )
        for s in sorted(_REGISTRY.values(), key=lambda x: (x.module, x.code))
    ]


def get_registered_dataset(code: str) -> RegisteredDataset:
    _ensure_builtin_datasets()
    key = code.strip().lower()
    spec = _REGISTRY.get(key)
    if spec is None:
        raise NotFoundError(f"只读数据集 '{code}' 未注册")
    return spec


def run_dataset_query(db: Session, code: str, query: DatasetQuery) -> tuple[RegisteredDataset, DatasetPageResult]:
    spec = get_registered_dataset(code)
    return spec, spec.query_fn(db, query)


def iter_dataset_export_rows(
    db: Session, code: str, query: DatasetQuery
) -> tuple[RegisteredDataset, list[DatasetColumn], Iterator[dict[str, Any]]]:
    spec = get_registered_dataset(code)
    first = spec.query_fn(db, query.model_copy(update={"page": 1, "page_size": 1}))
    return spec, first.columns, iter_sql_dataset_batches(spec.query_fn, db, query)
