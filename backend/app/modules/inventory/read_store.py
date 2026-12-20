from __future__ import annotations

from dataclasses import dataclass
from datetime import date
from decimal import Decimal

from sqlalchemy import join, select
from sqlalchemy.orm import Session

from app.core.dataset_query import (
    DatasetColumn,
    DatasetPageResult,
    DatasetQuery,
    execute_sql_dataset,
)
from app.modules.inventory.models import (
    InventoryPostingGroup,
    InventoryPostingSetup,
    Item,
    ItemLedgerEntry,
    ItemValueEntry,
)

ITEM_LEDGER_COLUMNS: list[DatasetColumn] = [
    DatasetColumn(field="entry_no", label="分录号", data_type="int", align="right"),
    DatasetColumn(field="posting_date", label="过账日期", data_type="date", groupable=True),
    DatasetColumn(field="entry_type", label="出入库类型", data_type="string", groupable=True),
    DatasetColumn(field="document_no", label="单据号", data_type="string"),
    DatasetColumn(field="item_code", label="物料代码", data_type="string", groupable=True),
    DatasetColumn(field="item_name", label="物料名称", data_type="string", groupable=True),
    DatasetColumn(field="location_code", label="仓库代码", data_type="string", groupable=True),
    DatasetColumn(field="lot_no", label="批次号", data_type="string", groupable=True),
    DatasetColumn(field="base_quantity", label="基本数量", data_type="decimal", summable=True, align="right"),
    DatasetColumn(field="remaining_quantity", label="剩余数量", data_type="decimal", summable=True, align="right"),
    DatasetColumn(field="cost_amount_actual", label="实际成本", data_type="decimal", summable=True, align="right"),
    DatasetColumn(field="cost_amount_expected", label="暂估成本", data_type="decimal", summable=True, align="right"),
    DatasetColumn(field="open", label="未耗尽", data_type="bool", groupable=True),
]

VALUE_ENTRIES_COLUMNS: list[DatasetColumn] = [
    DatasetColumn(field="entry_no", label="价值分录号", data_type="int", align="right"),
    DatasetColumn(field="item_ledger_entry_no", label="库存分录号", data_type="int", align="right"),
    DatasetColumn(field="posting_date", label="过账日期", data_type="date", groupable=True),
    DatasetColumn(field="entry_type", label="成本类型", data_type="string", groupable=True),
    DatasetColumn(field="document_no", label="单据号", data_type="string"),
    DatasetColumn(field="item_code", label="物料代码", data_type="string", groupable=True),
    DatasetColumn(field="item_name", label="物料名称", data_type="string", groupable=True),
    DatasetColumn(field="location_code", label="仓库代码", data_type="string", groupable=True),
    DatasetColumn(field="item_charge_code", label="费用项目", data_type="string", groupable=True),
    DatasetColumn(field="expected_cost", label="暂估标记", data_type="bool", groupable=True),
    DatasetColumn(field="valued_quantity", label="计价数量", data_type="decimal", summable=True, align="right"),
    DatasetColumn(field="cost_amount_actual", label="实际成本", data_type="decimal", summable=True, align="right"),
    DatasetColumn(field="cost_amount_expected", label="暂估成本", data_type="decimal", summable=True, align="right"),
    DatasetColumn(field="cost_posted_to_gl", label="已入总账成本", data_type="decimal", summable=True, align="right"),
]


def query_item_ledger_dataset(db: Session, query: DatasetQuery) -> DatasetPageResult:
    """库存台账只读数据集适配（按物料/仓库动态分组即库存结存与收发存表）。"""
    base_from = join(ItemLedgerEntry, Item, ItemLedgerEntry.item_code == Item.code)
    col_exprs = {
        "entry_no": ItemLedgerEntry.entry_no,
        "posting_date": ItemLedgerEntry.posting_date,
        "entry_type": ItemLedgerEntry.entry_type,
        "document_no": ItemLedgerEntry.document_no,
        "item_code": ItemLedgerEntry.item_code,
        "item_name": Item.name,
        "location_code": ItemLedgerEntry.location_code,
        "lot_no": ItemLedgerEntry.lot_no,
        "base_quantity": ItemLedgerEntry.base_quantity,
        "remaining_quantity": ItemLedgerEntry.remaining_quantity,
        "cost_amount_actual": ItemLedgerEntry.cost_amount_actual,
        "cost_amount_expected": ItemLedgerEntry.cost_amount_expected,
        "open": ItemLedgerEntry.open,
    }
    return execute_sql_dataset(
        db,
        base_from=base_from,
        columns=ITEM_LEDGER_COLUMNS,
        col_exprs=col_exprs,
        query=query,
        date_field="posting_date",
        default_sort_field="entry_no",
    )


def query_value_entries_dataset(db: Session, query: DatasetQuery) -> DatasetPageResult:
    """存货价值分录只读数据集适配（含直接采购成本、到岸费用 Item Charge、重估与调整）。"""
    base_from = join(ItemValueEntry, Item, ItemValueEntry.item_code == Item.code)
    col_exprs = {
        "entry_no": ItemValueEntry.entry_no,
        "item_ledger_entry_no": ItemValueEntry.item_ledger_entry_no,
        "posting_date": ItemValueEntry.posting_date,
        "entry_type": ItemValueEntry.entry_type,
        "document_no": ItemValueEntry.document_no,
        "item_code": ItemValueEntry.item_code,
        "item_name": Item.name,
        "location_code": ItemValueEntry.location_code,
        "item_charge_code": ItemValueEntry.item_charge_code,
        "expected_cost": ItemValueEntry.expected_cost,
        "valued_quantity": ItemValueEntry.valued_quantity,
        "cost_amount_actual": ItemValueEntry.cost_amount_actual,
        "cost_amount_expected": ItemValueEntry.cost_amount_expected,
        "cost_posted_to_gl": ItemValueEntry.cost_posted_to_gl,
    }
    return execute_sql_dataset(
        db,
        base_from=base_from,
        columns=VALUE_ENTRIES_COLUMNS,
        col_exprs=col_exprs,
        query=query,
        date_field="posting_date",
        default_sort_field="entry_no",
    )


@dataclass(frozen=True)
class CogsSplitRawEntry:
    value_entry_no: int
    item_ledger_entry_no: int
    posting_date: date
    document_no: str
    item_entry_type: str
    value_entry_type: str
    item_charge_code: str | None
    expected_cost: bool
    item_code: str
    item_name: str
    location_code: str | None
    lot_no: str | None
    serial_no: str | None
    valued_quantity: Decimal
    cost_amount_actual: Decimal
    cost_amount_expected: Decimal
    cost_posted_to_gl: Decimal
    gl_transaction_no: int | None


def query_cogs_split_raw(
    db: Session,
    *,
    from_date: date,
    to_date: date,
    item_code: str | None = None,
    location_code: str | None = None,
    include_expected: bool = True,
) -> tuple[list[CogsSplitRawEntry], set[int]]:
    """
    为 L5 reporting 的 COGS Split（销售成本拆分与总账核对）报表提供只读原始数据：
    - 仅拉取销售出库/退货（sale / sale_return）关联的价值分录；
    - 同时返回已配置的所有 COGS 总账科目 ID 集合，用于子账 vs 总账自动核对。
    """
    stmt = (
        select(
            ItemValueEntry.entry_no,
            ItemValueEntry.item_ledger_entry_no,
            ItemValueEntry.posting_date,
            ItemValueEntry.document_no,
            ItemLedgerEntry.entry_type,
            ItemValueEntry.entry_type,
            ItemValueEntry.item_charge_code,
            ItemValueEntry.expected_cost,
            ItemValueEntry.item_code,
            Item.name,
            ItemValueEntry.location_code,
            ItemLedgerEntry.lot_no,
            ItemLedgerEntry.serial_no,
            ItemValueEntry.valued_quantity,
            ItemValueEntry.cost_amount_actual,
            ItemValueEntry.cost_amount_expected,
            ItemValueEntry.cost_posted_to_gl,
            ItemValueEntry.gl_transaction_no,
        )
        .select_from(
            join(
                join(
                    ItemValueEntry,
                    ItemLedgerEntry,
                    ItemValueEntry.item_ledger_entry_no == ItemLedgerEntry.entry_no,
                ),
                Item,
                ItemValueEntry.item_code == Item.code,
            )
        )
        .where(
            ItemLedgerEntry.entry_type.in_(["sale", "sale_return"]),
            ItemValueEntry.posting_date >= from_date,
            ItemValueEntry.posting_date <= to_date,
        )
        .order_by(ItemValueEntry.posting_date.asc(), ItemValueEntry.entry_no.asc())
    )
    if item_code:
        stmt = stmt.where(ItemValueEntry.item_code == item_code)
    if location_code:
        stmt = stmt.where(ItemValueEntry.location_code == location_code)
    if not include_expected:
        stmt = stmt.where(ItemValueEntry.expected_cost.is_(False))

    entries = [
        CogsSplitRawEntry(
            value_entry_no=int(r[0]),
            item_ledger_entry_no=int(r[1]),
            posting_date=r[2],
            document_no=r[3],
            item_entry_type=r[4],
            value_entry_type=r[5],
            item_charge_code=r[6],
            expected_cost=bool(r[7]),
            item_code=r[8],
            item_name=r[9],
            location_code=r[10],
            lot_no=r[11],
            serial_no=r[12],
            valued_quantity=Decimal(str(r[13])),
            cost_amount_actual=Decimal(str(r[14])),
            cost_amount_expected=Decimal(str(r[15])),
            cost_posted_to_gl=Decimal(str(r[16])),
            gl_transaction_no=int(r[17]) if r[17] is not None else None,
        )
        for r in db.execute(stmt).all()
    ]

    cogs_acc_ids: set[int] = set()
    for cid in db.execute(select(InventoryPostingGroup.cogs_account_id)).scalars().all():
        if cid is not None:
            cogs_acc_ids.add(int(cid))
    for cid in db.execute(select(InventoryPostingSetup.cogs_account_id)).scalars().all():
        if cid is not None:
            cogs_acc_ids.add(int(cid))

    return entries, cogs_acc_ids
