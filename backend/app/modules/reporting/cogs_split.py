from __future__ import annotations

from collections import defaultdict
from datetime import date
from decimal import Decimal
from typing import Any, Literal

from pydantic import BaseModel, Field
from sqlalchemy.orm import Session

from app.core.primitives import ValidationError
from app.modules.gl import get_gl_setup, query_account_balances_sql
from app.modules.inventory import CogsSplitRawEntry, query_cogs_split_raw
from app.modules.reporting.pagination import DEFAULT_PAGE_SIZE, PageInfo, paginate_in_memory

_ZERO = Decimal("0.00")
_TWO = Decimal("0.01")


def _q2(val: Decimal) -> Decimal:
    return val.quantize(_TWO)


class CogsSplitRowOut(BaseModel):
    group_key: str
    posting_date: date | None = None
    document_no: str | None = None
    entry_type: str | None = None
    value_entry_no: int | None = None
    item_ledger_entry_no: int | None = None
    item_code: str | None = None
    item_name: str | None = None
    location_code: str | None = None
    lot_no: str | None = None
    serial_no: str | None = None
    month: str | None = None
    quantity: Decimal = _ZERO
    unit_cost: Decimal | None = None
    actual_direct_cogs: Decimal = _ZERO
    expected_cogs: Decimal = _ZERO
    landed_cost_cogs: Decimal = _ZERO
    adjustment_cogs: Decimal = _ZERO
    total_cogs: Decimal = _ZERO
    posted_to_gl_cogs: Decimal = _ZERO
    pending_gl_cogs: Decimal = _ZERO
    entry_count: int = 0


class CogsGlAccountReconOut(BaseModel):
    account_id: int
    account_code: str
    account_name: str
    gl_amount: Decimal


class CogsGlReconciliationOut(BaseModel):
    is_filtered: bool
    accounts: list[CogsGlAccountReconOut] = Field(default_factory=list)
    gl_total_cogs: Decimal = _ZERO
    subledger_posted_cogs: Decimal = _ZERO
    subledger_pending_cogs: Decimal = _ZERO
    subledger_total_cogs: Decimal = _ZERO
    difference: Decimal = _ZERO
    is_reconciled: bool = True


class CogsSplitReportOut(BaseModel):
    from_date: date
    to_date: date
    group_by: Literal["detail", "item", "location", "month"]
    include_expected: bool
    currency_code: str
    items: list[CogsSplitRowOut]
    summary: dict[str, Any]
    gl_reconciliation: CogsGlReconciliationOut
    page_info: PageInfo


def _classify_entry_cogs(e: CogsSplitRawEntry) -> tuple[Decimal, Decimal, Decimal, Decimal, Decimal, Decimal]:
    """
    将一条销售出库/退货的价值分录拆分为：
    (direct_cogs, expected_cogs, landed_cost_cogs, adjustment_cogs, posted_gl_cogs, pending_gl_cogs)
    注：销售出库在价值分录中为负成本，COGS 报表中按正费用口径呈现（取反：-cost）。
    """
    direct = _ZERO
    expected = _ZERO
    landed = _ZERO
    adjustment = _ZERO

    if e.expected_cost:
        expected = _q2(-e.cost_amount_expected)
    elif e.item_charge_code or e.value_entry_type in ("item_charge", "landed_cost"):
        landed = _q2(-e.cost_amount_actual)
    elif e.value_entry_type == "direct_cost":
        direct = _q2(-e.cost_amount_actual)
    else:
        adjustment = _q2(-e.cost_amount_actual)

    total = _q2(direct + expected + landed + adjustment)
    posted = _q2(-e.cost_posted_to_gl)
    pending = _q2(total - posted)
    return direct, expected, landed, adjustment, posted, pending


def get_cogs_split_report(
    db: Session,
    *,
    from_date: date,
    to_date: date,
    group_by: Literal["detail", "item", "location", "month"] = "detail",
    item_code: str | None = None,
    location_code: str | None = None,
    include_expected: bool = True,
    page: int = 1,
    page_size: int = DEFAULT_PAGE_SIZE,
) -> CogsSplitReportOut:
    """
    对齐 Rust 版 COGS Split & Sales Cost Detail Ledger：
    - 将销售成本拆分为：直接销售成本 / 暂估成本 / 到岸费用(Item Charge) / 成本重估与调整；
    - 支持 detail / item / location / month 四种聚合粒度；
    - 自动核对存货子账 COGS 与总账 COGS 统驭科目余额（gl_reconciliation）。
    """
    if from_date > to_date:
        raise ValidationError(f"起始日期 {from_date} 不能晚于截止日期 {to_date}")

    raw_entries, cogs_acc_ids = query_cogs_split_raw(
        db,
        from_date=from_date,
        to_date=to_date,
        item_code=item_code,
        location_code=location_code,
        include_expected=include_expected,
    )

    tot_qty = _ZERO
    tot_direct = _ZERO
    tot_expected = _ZERO
    tot_landed = _ZERO
    tot_adj = _ZERO
    tot_cogs = _ZERO
    tot_posted = _ZERO
    tot_pending = _ZERO

    all_rows: list[CogsSplitRowOut] = []

    if group_by == "detail":
        for e in raw_entries:
            direct, expected, landed, adj, posted, pending = _classify_entry_cogs(e)
            total = _q2(direct + expected + landed + adj)
            qty = _q2(-e.valued_quantity)  # 销售出库 valued_quantity 为负 -> 销量取正
            u_cost = _q2(total / qty) if qty != _ZERO else None
            all_rows.append(
                CogsSplitRowOut(
                    group_key=f"VE-{e.value_entry_no}",
                    posting_date=e.posting_date,
                    document_no=e.document_no,
                    entry_type="expected_cost" if e.expected_cost else e.value_entry_type,
                    value_entry_no=e.value_entry_no,
                    item_ledger_entry_no=e.item_ledger_entry_no,
                    item_code=e.item_code,
                    item_name=e.item_name,
                    location_code=e.location_code,
                    lot_no=e.lot_no,
                    serial_no=e.serial_no,
                    month=e.posting_date.strftime("%Y-%m"),
                    quantity=qty,
                    unit_cost=u_cost,
                    actual_direct_cogs=direct,
                    expected_cogs=expected,
                    landed_cost_cogs=landed,
                    adjustment_cogs=adj,
                    total_cogs=total,
                    posted_to_gl_cogs=posted,
                    pending_gl_cogs=pending,
                    entry_count=1,
                )
            )
            tot_qty = _q2(tot_qty + qty)
            tot_direct = _q2(tot_direct + direct)
            tot_expected = _q2(tot_expected + expected)
            tot_landed = _q2(tot_landed + landed)
            tot_adj = _q2(tot_adj + adj)
            tot_cogs = _q2(tot_cogs + total)
            tot_posted = _q2(tot_posted + posted)
            tot_pending = _q2(tot_pending + pending)
    else:
        buckets: dict[str, dict[str, Any]] = defaultdict(
            lambda: {
                "item_code": None,
                "item_name": None,
                "location_code": None,
                "month": None,
                "quantity": _ZERO,
                "direct": _ZERO,
                "expected": _ZERO,
                "landed": _ZERO,
                "adj": _ZERO,
                "posted": _ZERO,
                "pending": _ZERO,
                "count": 0,
            }
        )
        for e in raw_entries:
            direct, expected, landed, adj, posted, pending = _classify_entry_cogs(e)
            qty = _q2(-e.valued_quantity)
            month_str = e.posting_date.strftime("%Y-%m")
            if group_by == "item":
                gkey = e.item_code
            elif group_by == "location":
                gkey = e.location_code or "(UNASSIGNED)"
            else:
                gkey = month_str

            b = buckets[gkey]
            if group_by == "item":
                b["item_code"] = e.item_code
                b["item_name"] = e.item_name
            elif group_by == "location":
                b["location_code"] = gkey
            else:
                b["month"] = month_str

            b["quantity"] = _q2(b["quantity"] + qty)
            b["direct"] = _q2(b["direct"] + direct)
            b["expected"] = _q2(b["expected"] + expected)
            b["landed"] = _q2(b["landed"] + landed)
            b["adj"] = _q2(b["adj"] + adj)
            b["posted"] = _q2(b["posted"] + posted)
            b["pending"] = _q2(b["pending"] + pending)
            b["count"] += 1

        for gkey in sorted(buckets.keys()):
            b = buckets[gkey]
            total = _q2(b["direct"] + b["expected"] + b["landed"] + b["adj"])
            u_cost = _q2(total / b["quantity"]) if b["quantity"] != _ZERO else None
            all_rows.append(
                CogsSplitRowOut(
                    group_key=gkey,
                    item_code=b["item_code"],
                    item_name=b["item_name"],
                    location_code=b["location_code"],
                    month=b["month"],
                    quantity=b["quantity"],
                    unit_cost=u_cost,
                    actual_direct_cogs=b["direct"],
                    expected_cogs=b["expected"],
                    landed_cost_cogs=b["landed"],
                    adjustment_cogs=b["adj"],
                    total_cogs=total,
                    posted_to_gl_cogs=b["posted"],
                    pending_gl_cogs=b["pending"],
                    entry_count=b["count"],
                )
            )
            tot_qty = _q2(tot_qty + b["quantity"])
            tot_direct = _q2(tot_direct + b["direct"])
            tot_expected = _q2(tot_expected + b["expected"])
            tot_landed = _q2(tot_landed + b["landed"])
            tot_adj = _q2(tot_adj + b["adj"])
            tot_cogs = _q2(tot_cogs + total)
            tot_posted = _q2(tot_posted + b["posted"])
            tot_pending = _q2(tot_pending + b["pending"])

    # 子账 COGS vs 总账 COGS 统驭科目自动核对
    gl_balances = query_account_balances_sql(
        db, from_date=from_date, to_date=to_date, exclude_closing_entries=True
    )
    recon_accounts: list[CogsGlAccountReconOut] = []
    gl_total_cogs = _ZERO
    for bal in gl_balances:
        if bal.account_id in cogs_acc_ids:
            amt = _q2(bal.net_change)  # COGS 为借方费用科目，借正贷负
            gl_total_cogs = _q2(gl_total_cogs + amt)
            recon_accounts.append(
                CogsGlAccountReconOut(
                    account_id=bal.account_id,
                    account_code=bal.account_code,
                    account_name=bal.account_name,
                    gl_amount=amt,
                )
            )

    diff = _q2(gl_total_cogs - tot_posted)
    is_filtered = bool(item_code or location_code)
    gl_recon = CogsGlReconciliationOut(
        is_filtered=is_filtered,
        accounts=recon_accounts,
        gl_total_cogs=gl_total_cogs,
        subledger_posted_cogs=tot_posted,
        subledger_pending_cogs=tot_pending,
        subledger_total_cogs=tot_cogs,
        difference=diff,
        is_reconciled=(diff == _ZERO),
    )

    items, page_info = paginate_in_memory(all_rows, page=page, page_size=page_size)
    setup = get_gl_setup(db)

    return CogsSplitReportOut(
        from_date=from_date,
        to_date=to_date,
        group_by=group_by,
        include_expected=include_expected,
        currency_code=setup.lcy_code,
        items=items,
        summary={
            "quantity": str(tot_qty),
            "actual_direct_cogs": str(tot_direct),
            "expected_cogs": str(tot_expected),
            "landed_cost_cogs": str(tot_landed),
            "adjustment_cogs": str(tot_adj),
            "total_cogs": str(tot_cogs),
            "posted_to_gl_cogs": str(tot_posted),
            "pending_gl_cogs": str(tot_pending),
            "entry_count": len(raw_entries),
            "is_reconciled": gl_recon.is_reconciled,
        },
        gl_reconciliation=gl_recon,
        page_info=page_info,
    )
