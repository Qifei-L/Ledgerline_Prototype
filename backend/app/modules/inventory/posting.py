"""存货过账、5 种成本计价引擎、仓库调拨、Item Charge 落地成本分摊、重估与税总对账（对标 BC）。"""

from __future__ import annotations

from collections import defaultdict
from datetime import date
from decimal import Decimal, ROUND_HALF_UP

from sqlalchemy import func, select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, NotFoundError, ValidationError
from app.modules.gl import (
    PostingLineInput,
    get_account,
    get_currency_rounding_precision,
    get_gl_setup,
    get_trial_balance,
    post_entries,
    resolve_dimension_set,
)
from app.modules.inventory.models import (
    AllocationBasis,
    CostingMethod,
    Item,
    ItemApplicationEntry,
    ItemLedgerEntry,
    ItemLedgerEntryType,
    ItemType,
    ItemValueEntry,
    Location,
    TrackingPolicy,
    ValueEntryType,
)
from app.modules.inventory.schemas import (
    AdjustCostIn,
    AdjustCostReportOut,
    ExpectedCostFinalizeIn,
    InventoryGlTieRowOut,
    InventoryPostOut,
    InventoryValuationReportOut,
    ItemApplicationOut,
    ItemChargePostIn,
    ItemJournalPostIn,
    ItemLedgerEntryOut,
    ItemValueEntryOut,
    RevaluationPostIn,
    StockBalanceRowOut,
    TransferPostIn,
)
from app.modules.inventory.service import (
    get_item,
    get_location,
    resolve_inventory_accounts,
    resolve_to_base_qty,
)

_INBOUND_TYPES = {
    ItemLedgerEntryType.PURCHASE,
    ItemLedgerEntryType.POSITIVE_ADJMT,
    ItemLedgerEntryType.OUTPUT,
}
_OUTBOUND_TYPES = {
    ItemLedgerEntryType.SALE,
    ItemLedgerEntryType.NEGATIVE_ADJMT,
    ItemLedgerEntryType.CONSUMPTION,
}


def _round_lcy(value: Decimal, step: Decimal) -> Decimal:
    sign = Decimal("-1") if value < 0 else Decimal("1")
    units = (abs(value) / step).quantize(Decimal("1"), rounding=ROUND_HALF_UP)
    res = (units * step) * sign
    return Decimal("0") if res == 0 else res


def _get_lcy_step(db: Session) -> Decimal:
    setup = get_gl_setup(db)
    return get_currency_rounding_precision(db, setup.lcy_code)


def _applied_cost_for_inbound(db: Session, inbound_entry_no: int) -> Decimal:
    val = db.execute(
        select(func.coalesce(func.sum(ItemApplicationEntry.applied_cost_lcy), 0)).where(
            ItemApplicationEntry.inbound_item_entry_no == inbound_entry_no
        )
    ).scalar_one()
    return Decimal(val)


def _layer_total_cost(layer: ItemLedgerEntry) -> Decimal:
    return Decimal(layer.cost_amount_actual) + Decimal(layer.cost_amount_expected)


def _remaining_cost_for_inbound(db: Session, layer: ItemLedgerEntry) -> Decimal:
    return _layer_total_cost(layer) - _applied_cost_for_inbound(db, layer.entry_no)


def _validate_tracking(
    db: Session,
    *,
    item: Item,
    location: Location,
    base_qty: Decimal,
    is_inbound: bool,
    lot_no: str | None,
    serial_no: str | None,
) -> tuple[str | None, str | None]:
    lot = lot_no.strip() if lot_no and lot_no.strip() else None
    serial = serial_no.strip() if serial_no and serial_no.strip() else None
    policy = TrackingPolicy(item.tracking_policy)

    if policy == TrackingPolicy.LOT and not lot:
        raise ValidationError(f"物料 {item.code} 已启用批次追踪，必须提供 lot_no")
    if policy == TrackingPolicy.SERIAL:
        if not serial:
            raise ValidationError(f"物料 {item.code} 已启用序列号追踪，必须提供 serial_no")
        if abs(base_qty) != Decimal("1"):
            raise ValidationError(f"物料 {item.code} 为序列号追踪，单行基准数量必须为 1，收到: {base_qty}")
        if is_inbound:
            dup = db.execute(
                select(ItemLedgerEntry.entry_no).where(
                    ItemLedgerEntry.item_code == item.code,
                    ItemLedgerEntry.serial_no == serial,
                    ItemLedgerEntry.positive.is_(True),
                    ItemLedgerEntry.open.is_(True),
                    ItemLedgerEntry.remaining_quantity > 0,
                )
            ).first()
            if dup is not None:
                raise ConflictError(f"物料 {item.code} 序列号 {serial} 已在库，禁止重复入库")
    return lot, serial


def _fetch_open_inbound_layers(
    db: Session,
    *,
    item: Item,
    location_code: str,
    lot_no: str | None,
    serial_no: str | None,
    lifo: bool = False,
) -> list[ItemLedgerEntry]:
    stmt = select(ItemLedgerEntry).where(
        ItemLedgerEntry.item_code == item.code,
        ItemLedgerEntry.location_code == location_code,
        ItemLedgerEntry.positive.is_(True),
        ItemLedgerEntry.open.is_(True),
        ItemLedgerEntry.remaining_quantity > 0,
    )
    if lot_no is not None:
        stmt = stmt.where(ItemLedgerEntry.lot_no == lot_no)
    if serial_no is not None:
        stmt = stmt.where(ItemLedgerEntry.serial_no == serial_no)

    if lifo:
        stmt = stmt.order_by(ItemLedgerEntry.posting_date.desc(), ItemLedgerEntry.entry_no.desc())
    else:
        stmt = stmt.order_by(ItemLedgerEntry.posting_date.asc(), ItemLedgerEntry.entry_no.asc())
    return list(db.execute(stmt).scalars().all())


def _refresh_item_unit_cost(db: Session, item: Item, lcy_step: Decimal) -> None:
    if item.costing_method == CostingMethod.STANDARD.value:
        item.unit_cost = Decimal(item.standard_cost)
        return
    tot_qty = Decimal(
        db.execute(
            select(func.coalesce(func.sum(ItemLedgerEntry.base_quantity), 0)).where(
                ItemLedgerEntry.item_code == item.code
            )
        ).scalar_one()
    )
    val_rows = db.execute(
        select(ItemLedgerEntry.cost_amount_actual, ItemLedgerEntry.cost_amount_expected).where(
            ItemLedgerEntry.item_code == item.code
        )
    ).all()
    tot_val = sum((Decimal(a) + Decimal(e) for a, e in val_rows), Decimal("0"))
    if tot_qty > 0:
        item.unit_cost = (tot_val / tot_qty).quantize(Decimal("0.000001"), rounding=ROUND_HALF_UP)


def _consume_outbound_layers(
    db: Session,
    *,
    item: Item,
    location: Location,
    abs_base_qty: Decimal,
    lot_no: str | None,
    serial_no: str | None,
    lcy_step: Decimal,
) -> tuple[Decimal, list[tuple[ItemLedgerEntry, Decimal, Decimal]]]:
    """
    按物料成本计价法（FIFO / LIFO / Average / Standard / Specific）核销在库成本层。
    返回: (total_outbound_cost_lcy, [(inbound_layer, applied_qty, applied_cost_lcy), ...])
    """
    method = CostingMethod(item.costing_method)
    layers = _fetch_open_inbound_layers(
        db,
        item=item,
        location_code=location.code,
        lot_no=lot_no,
        serial_no=serial_no,
        lifo=(method == CostingMethod.LIFO),
    )
    avail_qty = sum((Decimal(l.remaining_quantity) for l in layers), Decimal("0"))

    if avail_qty < abs_base_qty and not location.allow_negative_stock:
        scope = f"{item.code}@{location.code}"
        if lot_no:
            scope += f"[LOT:{lot_no}]"
        if serial_no:
            scope += f"[SN:{serial_no}]"
        raise ConflictError(
            f"库存不足（禁止负库存）：{scope} 可用 {avail_qty} {item.base_uom_code}，请求出库 {abs_base_qty}"
        )

    applied_plan: list[tuple[ItemLedgerEntry, Decimal, Decimal]] = []

    if method == CostingMethod.STANDARD:
        total_cost = _round_lcy(abs_base_qty * Decimal(item.standard_cost), lcy_step)
        need = abs_base_qty
        cost_acc = Decimal("0")
        for idx, layer in enumerate(layers):
            if need <= 0:
                break
            take = min(need, Decimal(layer.remaining_quantity))
            if take == need:
                take_cost = total_cost - cost_acc
            else:
                take_cost = _round_lcy(take * Decimal(item.standard_cost), lcy_step)
                cost_acc += take_cost
            applied_plan.append((layer, take, take_cost))
            need -= take
        return total_cost, applied_plan

    if method == CostingMethod.AVERAGE:
        val_stmt = select(
            ItemLedgerEntry.cost_amount_actual,
            ItemLedgerEntry.cost_amount_expected,
        ).where(
            ItemLedgerEntry.item_code == item.code,
            ItemLedgerEntry.location_code == location.code,
        )
        if lot_no is not None:
            val_stmt = val_stmt.where(ItemLedgerEntry.lot_no == lot_no)
        tot_val = sum((Decimal(a) + Decimal(e) for a, e in db.execute(val_stmt).all()), Decimal("0"))
        if avail_qty == 0:
            fallback_uc = Decimal(item.unit_cost) or Decimal(item.standard_cost)
            return _round_lcy(abs_base_qty * fallback_uc, lcy_step), []
        if abs_base_qty == avail_qty:
            total_cost = tot_val
        elif abs_base_qty < avail_qty:
            total_cost = _round_lcy((tot_val * abs_base_qty) / avail_qty, lcy_step)
        else:
            avg_uc = tot_val / avail_qty
            total_cost = _round_lcy(abs_base_qty * avg_uc, lcy_step)

        need = min(abs_base_qty, avail_qty)
        cost_to_allocate = tot_val if abs_base_qty >= avail_qty else total_cost
        cost_acc = Decimal("0")
        for layer in layers:
            if need <= 0:
                break
            take = min(need, Decimal(layer.remaining_quantity))
            if take == need:
                take_cost = cost_to_allocate - cost_acc
            else:
                take_cost = _round_lcy((cost_to_allocate * take) / min(abs_base_qty, avail_qty), lcy_step)
                cost_acc += take_cost
            applied_plan.append((layer, take, take_cost))
            need -= take
        return total_cost, applied_plan

    # FIFO / LIFO / SPECIFIC
    need = abs_base_qty
    total_cost = Decimal("0")
    for layer in layers:
        if need <= 0:
            break
        rem_qty = Decimal(layer.remaining_quantity)
        rem_cost = _remaining_cost_for_inbound(db, layer)
        take = min(need, rem_qty)
        if take == rem_qty:
            take_cost = rem_cost
        else:
            take_cost = _round_lcy((rem_cost * take) / rem_qty, lcy_step)
        applied_plan.append((layer, take, take_cost))
        total_cost += take_cost
        need -= take

    if need > 0:
        fallback_uc = Decimal(item.unit_cost) or Decimal(item.standard_cost)
        total_cost += _round_lcy(need * fallback_uc, lcy_step)

    return total_cost, applied_plan


# ---------------------------------------------------------------------------
# 1. 存货日记账过账（采购入库 / 销售出库 / 盘盈 / 盘亏 / 领料 / 完工入库）
# ---------------------------------------------------------------------------


def post_item_journal(
    db: Session,
    payload: ItemJournalPostIn,
    *,
    user_id: str,
    gl_buffer: list[PostingLineInput] | None = None,
) -> InventoryPostOut:
    if payload.entry_type == ItemLedgerEntryType.TRANSFER:
        raise ValidationError("仓库间调拨请使用专用调拨接口 POST /api/v1/inventory/transfers")

    item = get_item(db, payload.item_code)
    if item.blocked:
        raise ConflictError(f"物料 {item.code} 已停用/锁定，禁止过账")
    if item.item_type != ItemType.INVENTORY.value:
        raise ValidationError(f"物料 {item.code} 类型为 {item.item_type}，不计入存货台账")

    location = get_location(db, payload.location_code)
    if location.blocked:
        raise ConflictError(f"仓库 {location.code} 已停用/锁定，禁止过账")

    accounts = resolve_inventory_accounts(
        db,
        location_code=location.code,
        inv_posting_group_code=item.inv_posting_group_code,
    )
    lcy_step = _get_lcy_step(db)
    dim_set_id = resolve_dimension_set(db, payload.dimensions) if payload.dimensions else None
    doc_no = (payload.document_no or f"INV-{payload.posting_date.strftime('%Y%m%d')}").strip()

    used_uom, abs_base_qty = resolve_to_base_qty(
        db, item=item, qty=payload.quantity, uom_code=payload.uom_code
    )
    if abs_base_qty <= 0:
        raise ValidationError("换算后的基准数量必须大于 0")

    is_inbound = payload.entry_type in _INBOUND_TYPES
    lot_no, serial_no = _validate_tracking(
        db,
        item=item,
        location=location,
        base_qty=abs_base_qty,
        is_inbound=is_inbound,
        lot_no=payload.lot_no,
        serial_no=payload.serial_no,
    )

    gl_lines: list[PostingLineInput] = []
    value_entries: list[ItemValueEntry] = []
    applications: list[ItemApplicationEntry] = []

    if is_inbound:
        offset_acct_id = payload.offset_gl_account_id
        if offset_acct_id is None:
            if payload.entry_type == ItemLedgerEntryType.POSITIVE_ADJMT:
                offset_acct_id = accounts.adjustment_account_id
            elif accounts.interim_account_id is not None:
                offset_acct_id = accounts.interim_account_id
            else:
                raise ValidationError("入库过账必须提供对方科目 offset_gl_account_id（或在过账组配置 interim_account_id）")
        get_account(db, offset_acct_id)

        if item.costing_method == CostingMethod.STANDARD.value:
            std_cost = _round_lcy(abs_base_qty * Decimal(item.standard_cost), lcy_step)
            actual_uc = payload.unit_cost if payload.unit_cost is not None else Decimal(item.standard_cost)
            actual_cost = _round_lcy(abs_base_qty * actual_uc, lcy_step)
            variance = actual_cost - std_cost
            inv_cost = std_cost
            effective_uc = Decimal(item.standard_cost)

            if inv_cost != 0:
                gl_lines.append(
                    PostingLineInput(
                        line_no=1,
                        account_id=accounts.inventory_account_id,
                        posting_date=payload.posting_date,
                        document_date=payload.posting_date,
                        document_no=doc_no,
                        amount=inv_cost,
                        description=payload.description or f"Inv In {item.code}",
                        document_type=payload.document_type,
                        dimension_set_id=dim_set_id,
                        source_code="INVJNL",
                        system_created=True,
                    )
                )
            if variance != 0:
                if accounts.variance_account_id is None:
                    raise ValidationError(
                        f"标准成本物料 {item.code} 存在采购价格差异 {variance}，但过账组未配置 variance_account_id"
                    )
                gl_lines.append(
                    PostingLineInput(
                        line_no=len(gl_lines) + 1,
                        account_id=accounts.variance_account_id,
                        posting_date=payload.posting_date,
                        document_date=payload.posting_date,
                        document_no=doc_no,
                        amount=variance,
                        description=f"PPV {item.code} ({doc_no})",
                        document_type=payload.document_type,
                        dimension_set_id=dim_set_id,
                        source_code="INVJNL",
                        system_created=True,
                    )
                )
            if actual_cost != 0:
                gl_lines.append(
                    PostingLineInput(
                        line_no=len(gl_lines) + 1,
                        account_id=offset_acct_id,
                        posting_date=payload.posting_date,
                        document_date=payload.posting_date,
                        document_no=doc_no,
                        amount=-actual_cost,
                        description=payload.description or f"Inv Offset {item.code}",
                        document_type=payload.document_type,
                        dimension_set_id=dim_set_id,
                        source_code="INVJNL",
                        system_created=True,
                    )
                )
        else:
            if payload.unit_cost is not None:
                in_uc = Decimal(payload.unit_cost)
            elif payload.entry_type == ItemLedgerEntryType.POSITIVE_ADJMT and item.unit_cost > 0:
                in_uc = Decimal(item.unit_cost)
            else:
                raise ValidationError("非标准成本物料入库必须提供单位成本 unit_cost（按基准单位计）")
            inv_cost = _round_lcy(abs_base_qty * in_uc, lcy_step)
            variance = Decimal("0")
            effective_uc = (inv_cost / abs_base_qty).quantize(Decimal("0.000001"), rounding=ROUND_HALF_UP)

            if inv_cost != 0:
                gl_lines.append(
                    PostingLineInput(
                        line_no=1,
                        account_id=accounts.inventory_account_id,
                        posting_date=payload.posting_date,
                        document_date=payload.posting_date,
                        document_no=doc_no,
                        amount=inv_cost,
                        description=payload.description or f"Inv In {item.code}",
                        document_type=payload.document_type,
                        dimension_set_id=dim_set_id,
                        source_code="INVJNL",
                        system_created=True,
                    )
                )
                gl_lines.append(
                    PostingLineInput(
                        line_no=2,
                        account_id=offset_acct_id,
                        posting_date=payload.posting_date,
                        document_date=payload.posting_date,
                        document_no=doc_no,
                        amount=-inv_cost,
                        description=payload.description or f"Inv Offset {item.code}",
                        document_type=payload.document_type,
                        dimension_set_id=dim_set_id,
                        source_code="INVJNL",
                        system_created=True,
                    )
                )

        tx_no: int | None = None
        if gl_lines:
            if gl_buffer is not None:
                gl_buffer.extend(gl_lines)
            else:
                tx_no_raw, _reg, _gl_entries = post_entries(db, gl_lines, user_id=user_id)
                tx_no = int(tx_no_raw)

        is_exp = bool(payload.expected_cost)
        ile = ItemLedgerEntry(
            posting_date=payload.posting_date,
            entry_type=payload.entry_type.value,
            document_type=payload.document_type,
            document_no=doc_no,
            item_code=item.code,
            location_code=location.code,
            uom_code=used_uom,
            quantity=Decimal(payload.quantity),
            base_uom_code=item.base_uom_code,
            base_quantity=abs_base_qty,
            remaining_quantity=abs_base_qty,
            invoiced_quantity=Decimal("0") if is_exp else abs_base_qty,
            positive=True,
            open=True,
            completely_invoiced=not is_exp,
            lot_no=lot_no,
            serial_no=serial_no,
            expiration_date=payload.expiration_date,
            unit_cost=effective_uc,
            cost_amount_actual=Decimal("0") if is_exp else inv_cost,
            cost_amount_expected=inv_cost if is_exp else Decimal("0"),
            gl_transaction_no=tx_no,
            dimension_set_id=dim_set_id,
            description=payload.description.strip(),
            created_by=user_id,
        )
        db.add(ile)
        db.flush()

        ve_main = ItemValueEntry(
            item_ledger_entry_no=ile.entry_no,
            posting_date=payload.posting_date,
            entry_type=ValueEntryType.DIRECT_COST.value,
            document_no=doc_no,
            item_code=item.code,
            location_code=location.code,
            expected_cost=is_exp,
            valued_quantity=abs_base_qty,
            invoiced_quantity=Decimal("0") if is_exp else abs_base_qty,
            cost_amount_actual=Decimal("0") if is_exp else inv_cost,
            cost_amount_expected=inv_cost if is_exp else Decimal("0"),
            cost_posted_to_gl=inv_cost,
            gl_transaction_no=tx_no,
            description=payload.description.strip() or (f"Expected cost {doc_no}" if is_exp else f"Direct cost {doc_no}"),
            created_by=user_id,
        )
        db.add(ve_main)
        value_entries.append(ve_main)

        if variance != 0:
            ve_var = ItemValueEntry(
                item_ledger_entry_no=ile.entry_no,
                posting_date=payload.posting_date,
                entry_type=ValueEntryType.VARIANCE.value,
                document_no=doc_no,
                item_code=item.code,
                location_code=location.code,
                valued_quantity=Decimal("0"),
                cost_amount_actual=variance,
                cost_posted_to_gl=variance,
                gl_transaction_no=tx_no,
                description=f"Standard cost variance {doc_no}",
                created_by=user_id,
            )
            db.add(ve_var)
            value_entries.append(ve_var)

        _refresh_item_unit_cost(db, item, lcy_step)
        db.flush()
        db.refresh(ile)
        for v in value_entries:
            db.refresh(v)

        return InventoryPostOut(
            gl_transaction_no=tx_no,
            ledger_entries=[ItemLedgerEntryOut.model_validate(ile)],
            value_entries=[ItemValueEntryOut.model_validate(v) for v in value_entries],
            applications=[],
        )

    # Outbound (SALE / NEGATIVE_ADJMT / CONSUMPTION)
    offset_acct_id = payload.offset_gl_account_id
    if offset_acct_id is None:
        if payload.entry_type == ItemLedgerEntryType.SALE:
            offset_acct_id = accounts.cogs_account_id
        else:
            offset_acct_id = accounts.adjustment_account_id
    get_account(db, offset_acct_id)

    out_cost, plan = _consume_outbound_layers(
        db,
        item=item,
        location=location,
        abs_base_qty=abs_base_qty,
        lot_no=lot_no,
        serial_no=serial_no,
        lcy_step=lcy_step,
    )
    eff_uc = (out_cost / abs_base_qty).quantize(Decimal("0.000001"), rounding=ROUND_HALF_UP)

    if out_cost != 0:
        gl_lines.append(
            PostingLineInput(
                line_no=1,
                account_id=offset_acct_id,
                posting_date=payload.posting_date,
                document_date=payload.posting_date,
                document_no=doc_no,
                amount=out_cost,
                description=payload.description or f"COGS/Out {item.code}",
                document_type=payload.document_type,
                dimension_set_id=dim_set_id,
                source_code="INVJNL",
                system_created=True,
            )
        )
        gl_lines.append(
            PostingLineInput(
                line_no=2,
                account_id=accounts.inventory_account_id,
                posting_date=payload.posting_date,
                document_date=payload.posting_date,
                document_no=doc_no,
                amount=-out_cost,
                description=payload.description or f"Inv Out {item.code}",
                document_type=payload.document_type,
                dimension_set_id=dim_set_id,
                source_code="INVJNL",
                system_created=True,
            )
        )

    tx_no = None
    if gl_lines:
        if gl_buffer is not None:
            gl_buffer.extend(gl_lines)
        else:
            tx_no_raw, _reg, _gl_entries = post_entries(db, gl_lines, user_id=user_id)
            tx_no = int(tx_no_raw)

    is_exp_out = bool(payload.expected_cost)
    ile_out = ItemLedgerEntry(
        posting_date=payload.posting_date,
        entry_type=payload.entry_type.value,
        document_type=payload.document_type,
        document_no=doc_no,
        item_code=item.code,
        location_code=location.code,
        uom_code=used_uom,
        quantity=-Decimal(payload.quantity),
        base_uom_code=item.base_uom_code,
        base_quantity=-abs_base_qty,
        remaining_quantity=Decimal("0"),
        invoiced_quantity=Decimal("0") if is_exp_out else -abs_base_qty,
        positive=False,
        open=False,
        completely_invoiced=not is_exp_out,
        lot_no=lot_no,
        serial_no=serial_no,
        unit_cost=eff_uc,
        cost_amount_actual=Decimal("0") if is_exp_out else -out_cost,
        cost_amount_expected=-out_cost if is_exp_out else Decimal("0"),
        gl_transaction_no=tx_no,
        dimension_set_id=dim_set_id,
        description=payload.description.strip(),
        created_by=user_id,
    )
    db.add(ile_out)
    db.flush()

    for layer, take_qty, take_cost in plan:
        layer.remaining_quantity = Decimal(layer.remaining_quantity) - take_qty
        if layer.remaining_quantity <= 0:
            layer.remaining_quantity = Decimal("0")
            layer.open = False
        app_row = ItemApplicationEntry(
            inbound_item_entry_no=layer.entry_no,
            outbound_item_entry_no=ile_out.entry_no,
            posting_date=payload.posting_date,
            quantity=take_qty,
            applied_cost_lcy=take_cost,
        )
        db.add(app_row)
        applications.append(app_row)

    ve_out = ItemValueEntry(
        item_ledger_entry_no=ile_out.entry_no,
        posting_date=payload.posting_date,
        entry_type=ValueEntryType.DIRECT_COST.value,
        document_no=doc_no,
        item_code=item.code,
        location_code=location.code,
        expected_cost=is_exp_out,
        valued_quantity=-abs_base_qty,
        invoiced_quantity=Decimal("0") if is_exp_out else -abs_base_qty,
        cost_amount_actual=Decimal("0") if is_exp_out else -out_cost,
        cost_amount_expected=-out_cost if is_exp_out else Decimal("0"),
        cost_posted_to_gl=-out_cost,
        gl_transaction_no=tx_no,
        description=payload.description.strip() or (f"Expected outbound {doc_no}" if is_exp_out else f"Outbound cost {doc_no}"),
        created_by=user_id,
    )
    db.add(ve_out)
    value_entries.append(ve_out)

    _refresh_item_unit_cost(db, item, lcy_step)
    db.flush()
    db.refresh(ile_out)
    db.refresh(ve_out)
    for a in applications:
        db.refresh(a)

    return InventoryPostOut(
        gl_transaction_no=tx_no,
        ledger_entries=[ItemLedgerEntryOut.model_validate(ile_out)],
        value_entries=[ItemValueEntryOut.model_validate(ve_out)],
        applications=[ItemApplicationOut.model_validate(a) for a in applications],
    )


# ---------------------------------------------------------------------------
# 2. 仓库间调拨（BC Direct Transfer：携带原成本层与批次/序列号）
# ---------------------------------------------------------------------------


def post_transfer(
    db: Session,
    payload: TransferPostIn,
    *,
    user_id: str,
) -> InventoryPostOut:
    item = get_item(db, payload.item_code)
    if item.blocked:
        raise ConflictError(f"物料 {item.code} 已停用/锁定")
    if item.item_type != ItemType.INVENTORY.value:
        raise ValidationError(f"物料 {item.code} 非存货类物料，不可调拨")

    from_loc = get_location(db, payload.from_location_code)
    to_loc = get_location(db, payload.to_location_code)
    if from_loc.code == to_loc.code:
        raise ValidationError("调出仓库与调入仓库不能相同")
    if from_loc.blocked or to_loc.blocked:
        raise ConflictError("调出或调入仓库已停用/锁定")

    from_accts = resolve_inventory_accounts(
        db, location_code=from_loc.code, inv_posting_group_code=item.inv_posting_group_code
    )
    to_accts = resolve_inventory_accounts(
        db, location_code=to_loc.code, inv_posting_group_code=item.inv_posting_group_code
    )

    lcy_step = _get_lcy_step(db)
    dim_set_id = resolve_dimension_set(db, payload.dimensions) if payload.dimensions else None
    doc_no = (payload.document_no or f"TRF-{payload.posting_date.strftime('%Y%m%d')}").strip()

    used_uom, abs_base_qty = resolve_to_base_qty(
        db, item=item, qty=payload.quantity, uom_code=payload.uom_code
    )
    lot_no, serial_no = _validate_tracking(
        db,
        item=item,
        location=from_loc,
        base_qty=abs_base_qty,
        is_inbound=False,
        lot_no=payload.lot_no,
        serial_no=payload.serial_no,
    )

    transfer_cost, plan = _consume_outbound_layers(
        db,
        item=item,
        location=from_loc,
        abs_base_qty=abs_base_qty,
        lot_no=lot_no,
        serial_no=serial_no,
        lcy_step=lcy_step,
    )
    eff_uc = (transfer_cost / abs_base_qty).quantize(Decimal("0.000001"), rounding=ROUND_HALF_UP)

    # 若两仓使用不同存货总账科目（例如普通仓 <-> 保税仓/在途仓），过账跨科目调拨总账分录
    tx_no: int | None = None
    if transfer_cost != 0 and from_accts.inventory_account_id != to_accts.inventory_account_id:
        tx_no_raw, _reg, _gl_entries = post_entries(
            db,
            [
                PostingLineInput(
                    line_no=1,
                    account_id=to_accts.inventory_account_id,
                    posting_date=payload.posting_date,
                    document_date=payload.posting_date,
                    document_no=doc_no,
                    amount=transfer_cost,
                    description=payload.description or f"Transfer In {item.code} {from_loc.code}->{to_loc.code}",
                    document_type="transfer",
                    dimension_set_id=dim_set_id,
                    source_code="INVJNL",
                    system_created=True,
                ),
                PostingLineInput(
                    line_no=2,
                    account_id=from_accts.inventory_account_id,
                    posting_date=payload.posting_date,
                    document_date=payload.posting_date,
                    document_no=doc_no,
                    amount=-transfer_cost,
                    description=payload.description or f"Transfer Out {item.code} {from_loc.code}->{to_loc.code}",
                    document_type="transfer",
                    dimension_set_id=dim_set_id,
                    source_code="INVJNL",
                    system_created=True,
                ),
            ],
            user_id=user_id,
        )
        tx_no = int(tx_no_raw)

    # 1) 调出分录
    ile_out = ItemLedgerEntry(
        posting_date=payload.posting_date,
        entry_type=ItemLedgerEntryType.TRANSFER.value,
        document_type="transfer",
        document_no=doc_no,
        item_code=item.code,
        location_code=from_loc.code,
        uom_code=used_uom,
        quantity=-Decimal(payload.quantity),
        base_uom_code=item.base_uom_code,
        base_quantity=-abs_base_qty,
        remaining_quantity=Decimal("0"),
        positive=False,
        open=False,
        lot_no=lot_no,
        serial_no=serial_no,
        unit_cost=eff_uc,
        cost_amount_actual=-transfer_cost,
        gl_transaction_no=tx_no,
        dimension_set_id=dim_set_id,
        description=payload.description.strip() or f"Transfer to {to_loc.code}",
        created_by=user_id,
    )
    db.add(ile_out)
    db.flush()

    applications: list[ItemApplicationEntry] = []
    exp_date = plan[0][0].expiration_date if plan else None
    for layer, take_qty, take_cost in plan:
        layer.remaining_quantity = Decimal(layer.remaining_quantity) - take_qty
        if layer.remaining_quantity <= 0:
            layer.remaining_quantity = Decimal("0")
            layer.open = False
        app_row = ItemApplicationEntry(
            inbound_item_entry_no=layer.entry_no,
            outbound_item_entry_no=ile_out.entry_no,
            posting_date=payload.posting_date,
            quantity=take_qty,
            applied_cost_lcy=take_cost,
        )
        db.add(app_row)
        applications.append(app_row)

    # 2) 调入分录（形成新仓成本层）
    ile_in = ItemLedgerEntry(
        posting_date=payload.posting_date,
        entry_type=ItemLedgerEntryType.TRANSFER.value,
        document_type="transfer",
        document_no=doc_no,
        item_code=item.code,
        location_code=to_loc.code,
        uom_code=used_uom,
        quantity=Decimal(payload.quantity),
        base_uom_code=item.base_uom_code,
        base_quantity=abs_base_qty,
        remaining_quantity=abs_base_qty,
        positive=True,
        open=True,
        lot_no=lot_no,
        serial_no=serial_no,
        expiration_date=exp_date,
        unit_cost=eff_uc,
        cost_amount_actual=transfer_cost,
        gl_transaction_no=tx_no,
        dimension_set_id=dim_set_id,
        description=payload.description.strip() or f"Transfer from {from_loc.code}",
        created_by=user_id,
    )
    db.add(ile_in)
    db.flush()

    ve_out = ItemValueEntry(
        item_ledger_entry_no=ile_out.entry_no,
        posting_date=payload.posting_date,
        entry_type=ValueEntryType.DIRECT_COST.value,
        document_no=doc_no,
        item_code=item.code,
        location_code=from_loc.code,
        valued_quantity=-abs_base_qty,
        cost_amount_actual=-transfer_cost,
        cost_posted_to_gl=-transfer_cost if tx_no is not None else Decimal("0"),
        gl_transaction_no=tx_no,
        description=f"Transfer out {doc_no}",
        created_by=user_id,
    )
    ve_in = ItemValueEntry(
        item_ledger_entry_no=ile_in.entry_no,
        posting_date=payload.posting_date,
        entry_type=ValueEntryType.DIRECT_COST.value,
        document_no=doc_no,
        item_code=item.code,
        location_code=to_loc.code,
        valued_quantity=abs_base_qty,
        cost_amount_actual=transfer_cost,
        cost_posted_to_gl=transfer_cost if tx_no is not None else Decimal("0"),
        gl_transaction_no=tx_no,
        description=f"Transfer in {doc_no}",
        created_by=user_id,
    )
    db.add(ve_out)
    db.add(ve_in)
    db.flush()

    for r in (ile_out, ile_in, ve_out, ve_in, *applications):
        db.refresh(r)

    return InventoryPostOut(
        gl_transaction_no=tx_no,
        ledger_entries=[ItemLedgerEntryOut.model_validate(ile_out), ItemLedgerEntryOut.model_validate(ile_in)],
        value_entries=[ItemValueEntryOut.model_validate(ve_out), ItemValueEntryOut.model_validate(ve_in)],
        applications=[ItemApplicationOut.model_validate(a) for a in applications],
    )


# ---------------------------------------------------------------------------
# 3. BC Item Charge（落地成本分摊：关税/运费自动拆分在库资本化与已售 COGS 调整）
# ---------------------------------------------------------------------------


def post_item_charge(
    db: Session,
    payload: ItemChargePostIn,
    *,
    user_id: str,
    gl_buffer: list[PostingLineInput] | None = None,
) -> InventoryPostOut:
    get_account(db, payload.offset_gl_account_id)
    lcy_step = _get_lcy_step(db)
    dim_set_id = resolve_dimension_set(db, payload.dimensions) if payload.dimensions else None
    doc_no = (payload.document_no or f"CHG-{payload.posting_date.strftime('%Y%m%d')}").strip()

    unique_nos = list(dict.fromkeys(payload.target_inbound_entry_nos))
    targets: list[ItemLedgerEntry] = []
    for eno in unique_nos:
        ile = db.get(ItemLedgerEntry, eno)
        if ile is None:
            raise NotFoundError(f"存货台账分录不存在: #{eno}")
        if not ile.positive:
            raise ValidationError(f"Item Charge 只能分摊到入库分录，#{eno} 为出库分录")
        targets.append(ile)

    # 计算分摊权重（按数量或按原始金额）
    if payload.allocation_basis == AllocationBasis.QUANTITY:
        weights = [Decimal(t.base_quantity) for t in targets]
    else:
        weights = [abs(Decimal(t.cost_amount_actual)) for t in targets]
    total_weight = sum(weights, Decimal("0"))
    if total_weight <= 0:
        raise ValidationError("目标入库分录的分摊基数合计为 0，无法按当前方式分摊")

    total_charge = _round_lcy(Decimal(payload.total_charge_amount), lcy_step)
    if total_charge == 0:
        raise ValidationError("到岸费用分摊金额不能为 0")
    allocations: list[tuple[ItemLedgerEntry, Decimal]] = []
    allocated_so_far = Decimal("0")
    for idx, (ile, w) in enumerate(zip(targets, weights)):
        if idx == len(targets) - 1:
            amt = total_charge - allocated_so_far
        else:
            amt = _round_lcy((total_charge * w) / total_weight, lcy_step)
            allocated_so_far += amt
        allocations.append((ile, amt))

    gl_by_acct: dict[int, Decimal] = defaultdict(lambda: Decimal("0"))
    pending_ves: list[ItemValueEntry] = []
    touched_items: set[str] = set()

    for ile, alloc_amt in allocations:
        if alloc_amt == 0:
            continue
        if Decimal(ile.cost_amount_actual) + alloc_amt < 0:
            raise ValidationError(
                f"入库分录 #{ile.entry_no} 当前实际成本为 {ile.cost_amount_actual}，不足以冲减 {alloc_amt}"
            )
        item = get_item(db, ile.item_code)
        touched_items.add(item.code)
        accounts = resolve_inventory_accounts(
            db, location_code=ile.location_code, inv_posting_group_code=item.inv_posting_group_code
        )
        base_qty = Decimal(ile.base_quantity)
        rem_qty = Decimal(ile.remaining_quantity)
        sold_qty = base_qty - rem_qty

        inv_portion = _round_lcy((alloc_amt * rem_qty) / base_qty, lcy_step)
        cogs_portion = alloc_amt - inv_portion

        # 在库部分：资本化计入存货科目并增加该入库成本层账面成本
        if inv_portion != 0:
            gl_by_acct[accounts.inventory_account_id] += inv_portion
            ile.cost_amount_actual = Decimal(ile.cost_amount_actual) + inv_portion
            pending_ves.append(
                ItemValueEntry(
                    item_ledger_entry_no=ile.entry_no,
                    posting_date=payload.posting_date,
                    entry_type=ValueEntryType.ITEM_CHARGE.value,
                    document_no=doc_no,
                    item_code=ile.item_code,
                    location_code=ile.location_code,
                    item_charge_code=payload.item_charge_code.strip().upper(),
                    valued_quantity=Decimal("0"),
                    cost_amount_actual=inv_portion,
                    cost_posted_to_gl=inv_portion,
                    description=payload.description.strip() or f"Landed cost (in-stock) {doc_no}",
                    created_by=user_id,
                )
            )

        # 已售/已出库部分：直接调整 COGS 科目，并记录在已核销出库分录上保持子账与总账 100% 勾稽
        if cogs_portion != 0 and sold_qty > 0:
            gl_by_acct[accounts.cogs_account_id] += cogs_portion
            apps = list(
                db.execute(
                    select(ItemApplicationEntry)
                    .where(ItemApplicationEntry.inbound_item_entry_no == ile.entry_no)
                    .order_by(ItemApplicationEntry.entry_no)
                )
                .scalars()
                .all()
            )
            if apps:
                cogs_acc = Decimal("0")
                for a_idx, app_row in enumerate(apps):
                    if a_idx == len(apps) - 1:
                        part = cogs_portion - cogs_acc
                    else:
                        part = _round_lcy((cogs_portion * Decimal(app_row.quantity)) / sold_qty, lcy_step)
                        cogs_acc += part
                    if part == 0:
                        continue
                    out_ile = db.get(ItemLedgerEntry, app_row.outbound_item_entry_no)
                    assert out_ile is not None
                    # 入库与出库同步增加成本（入库 +part、出库 -part），净库存价值不变，COGS 精准增加 part
                    ile.cost_amount_actual = Decimal(ile.cost_amount_actual) + part
                    app_row.applied_cost_lcy = Decimal(app_row.applied_cost_lcy) + part
                    out_ile.cost_amount_actual = Decimal(out_ile.cost_amount_actual) - part
                    pending_ves.append(
                        ItemValueEntry(
                            item_ledger_entry_no=out_ile.entry_no,
                            posting_date=payload.posting_date,
                            entry_type=ValueEntryType.ITEM_CHARGE.value,
                            document_no=doc_no,
                            item_code=out_ile.item_code,
                            location_code=out_ile.location_code,
                            item_charge_code=payload.item_charge_code.strip().upper(),
                            valued_quantity=Decimal("0"),
                            cost_amount_actual=-part,
                            cost_posted_to_gl=-part,
                            description=payload.description.strip() or f"Landed cost COGS adj {doc_no}",
                            created_by=user_id,
                        )
                    )

        if base_qty > 0:
            ile.unit_cost = (Decimal(ile.cost_amount_actual) / base_qty).quantize(
                Decimal("0.000001"), rounding=ROUND_HALF_UP
            )

    gl_lines: list[PostingLineInput] = []
    line_no = 1
    for acct_id, amt in gl_by_acct.items():
        if amt == 0:
            continue
        gl_lines.append(
            PostingLineInput(
                line_no=line_no,
                account_id=acct_id,
                posting_date=payload.posting_date,
                document_date=payload.posting_date,
                document_no=doc_no,
                amount=amt,
                description=payload.description or f"Item Charge {payload.item_charge_code}",
                document_type="item_charge",
                dimension_set_id=dim_set_id,
                source_code="INVJNL",
                system_created=True,
            )
        )
        line_no += 1

    gl_lines.append(
        PostingLineInput(
            line_no=line_no,
            account_id=payload.offset_gl_account_id,
            posting_date=payload.posting_date,
            document_date=payload.posting_date,
            document_no=doc_no,
            amount=-total_charge,
            description=payload.description or f"Item Charge Offset {payload.item_charge_code}",
            document_type="item_charge",
            dimension_set_id=dim_set_id,
            source_code="INVJNL",
            system_created=True,
        )
    )

    tx_no: int | None = None
    if gl_buffer is not None:
        gl_buffer.extend(gl_lines)
    else:
        tx_no_raw, _reg, _gl_entries = post_entries(db, gl_lines, user_id=user_id)
        tx_no = int(tx_no_raw)

    for ve in pending_ves:
        ve.gl_transaction_no = tx_no
        db.add(ve)
    for code in touched_items:
        _refresh_item_unit_cost(db, get_item(db, code), lcy_step)

    db.flush()
    for t in targets:
        db.refresh(t)
    for ve in pending_ves:
        db.refresh(ve)

    return InventoryPostOut(
        gl_transaction_no=tx_no,
        ledger_entries=[ItemLedgerEntryOut.model_validate(t) for t in targets],
        value_entries=[ItemValueEntryOut.model_validate(ve) for ve in pending_ves],
        applications=[],
    )


# ---------------------------------------------------------------------------
# 4. BC Revaluation Journal（存货重估 / 跌价准备）
# ---------------------------------------------------------------------------


def post_revaluation(
    db: Session,
    payload: RevaluationPostIn,
    *,
    user_id: str,
) -> InventoryPostOut:
    ile = db.get(ItemLedgerEntry, payload.target_inbound_entry_no)
    if ile is None:
        raise NotFoundError(f"存货台账分录不存在: #{payload.target_inbound_entry_no}")
    if not ile.positive or not ile.open or Decimal(ile.remaining_quantity) <= 0:
        raise ConflictError(f"存货分录 #{ile.entry_no} 无在库剩余数量，不可重估")

    item = get_item(db, ile.item_code)
    accounts = resolve_inventory_accounts(
        db, location_code=ile.location_code, inv_posting_group_code=item.inv_posting_group_code
    )
    offset_acct_id = payload.offset_gl_account_id or accounts.adjustment_account_id
    get_account(db, offset_acct_id)

    lcy_step = _get_lcy_step(db)
    dim_set_id = resolve_dimension_set(db, payload.dimensions) if payload.dimensions else None
    doc_no = (payload.document_no or f"REVAL-{payload.posting_date.strftime('%Y%m%d')}").strip()

    rem_qty = Decimal(ile.remaining_quantity)
    current_rem_val = _remaining_cost_for_inbound(db, ile)
    new_rem_val = _round_lcy(rem_qty * Decimal(payload.new_unit_cost), lcy_step)
    delta = new_rem_val - current_rem_val
    if delta == 0:
        raise ValidationError("重估后存货价值无变化（差额为 0），无需过账")

    tx_no_raw, _reg, _gl_entries = post_entries(
        db,
        [
            PostingLineInput(
                line_no=1,
                account_id=accounts.inventory_account_id,
                posting_date=payload.posting_date,
                document_date=payload.posting_date,
                document_no=doc_no,
                amount=delta,
                description=payload.description or f"Revaluation {item.code}",
                document_type="revaluation",
                dimension_set_id=dim_set_id,
                source_code="INVJNL",
                system_created=True,
            ),
            PostingLineInput(
                line_no=2,
                account_id=offset_acct_id,
                posting_date=payload.posting_date,
                document_date=payload.posting_date,
                document_no=doc_no,
                amount=-delta,
                description=payload.description or f"Revaluation Offset {item.code}",
                document_type="revaluation",
                dimension_set_id=dim_set_id,
                source_code="INVJNL",
                system_created=True,
            ),
        ],
        user_id=user_id,
    )
    tx_no = int(tx_no_raw)

    ile.cost_amount_actual = Decimal(ile.cost_amount_actual) + delta
    ile.unit_cost = Decimal(payload.new_unit_cost)
    ve = ItemValueEntry(
        item_ledger_entry_no=ile.entry_no,
        posting_date=payload.posting_date,
        entry_type=ValueEntryType.REVALUATION.value,
        document_no=doc_no,
        item_code=ile.item_code,
        location_code=ile.location_code,
        valued_quantity=Decimal("0"),
        cost_amount_actual=delta,
        cost_posted_to_gl=delta,
        gl_transaction_no=tx_no,
        description=payload.description.strip() or f"Revaluation {doc_no}",
        created_by=user_id,
    )
    db.add(ve)
    _refresh_item_unit_cost(db, item, lcy_step)
    db.flush()
    db.refresh(ile)
    db.refresh(ve)

    return InventoryPostOut(
        gl_transaction_no=tx_no,
        ledger_entries=[ItemLedgerEntryOut.model_validate(ile)],
        value_entries=[ItemValueEntryOut.model_validate(ve)],
        applications=[],
    )


# ---------------------------------------------------------------------------
# 4B. BC Expected Cost 发票转正（finalize_expected_cost）
# ---------------------------------------------------------------------------


def finalize_expected_cost(
    db: Session,
    payload: ExpectedCostFinalizeIn,
    *,
    user_id: str,
    gl_buffer: list[PostingLineInput] | None = None,
) -> InventoryPostOut:
    """将暂估入库/出库分录按发票实际数量与单价转为正式成本，自动冲销暂估科目并入正式科目。"""
    ile = db.get(ItemLedgerEntry, payload.target_entry_no)
    if ile is None:
        raise NotFoundError(f"存货台账分录不存在: #{payload.target_entry_no}")
    if ile.completely_invoiced:
        raise ConflictError(f"存货分录 #{ile.entry_no} 已全部开票转正，禁止重复操作")

    abs_base_qty = abs(Decimal(ile.base_quantity))
    abs_invoiced = abs(Decimal(ile.invoiced_quantity))
    uninvoiced_qty = abs_base_qty - abs_invoiced
    req_qty = Decimal(payload.invoiced_quantity)
    if req_qty > uninvoiced_qty:
        raise ValidationError(
            f"本次开票数量 {req_qty} 超出分录 #{ile.entry_no} 剩余未开票数量 {uninvoiced_qty}"
        )

    item = get_item(db, ile.item_code)
    accounts = resolve_inventory_accounts(
        db, location_code=ile.location_code, inv_posting_group_code=item.inv_posting_group_code
    )
    interim_acct_id = payload.interim_gl_account_id or accounts.interim_account_id
    if interim_acct_id is None:
        raise ValidationError("必须提供暂估冲销科目 interim_gl_account_id（或在存货过账组配置 interim_account_id）")
    get_account(db, interim_acct_id)
    get_account(db, payload.offset_gl_account_id)

    lcy_step = _get_lcy_step(db)
    dim_set_id = resolve_dimension_set(db, payload.dimensions) if payload.dimensions else None
    doc_no = (payload.document_no or f"INVFIN-{payload.posting_date.strftime('%Y%m%d')}").strip()

    gl_lines: list[PostingLineInput] = []
    value_entries: list[ItemValueEntry] = []

    if ile.positive:
        # 按比例冲销暂估成本
        rem_expected = Decimal(ile.cost_amount_expected)
        if req_qty == uninvoiced_qty:
            rev_expected = rem_expected
        else:
            rev_expected = _round_lcy((rem_expected * req_qty) / uninvoiced_qty, lcy_step)

        actual_total = _round_lcy(req_qty * Decimal(payload.actual_unit_cost), lcy_step)
        if item.costing_method == CostingMethod.STANDARD.value:
            actual_inv_cost = _round_lcy(req_qty * Decimal(item.standard_cost), lcy_step)
            variance = actual_total - actual_inv_cost
        else:
            actual_inv_cost = actual_total
            variance = Decimal("0")

        # (1) 冲销暂估：借 暂估科目 / 贷 存货科目
        if rev_expected != 0:
            gl_lines.append(
                PostingLineInput(
                    line_no=len(gl_lines) + 1,
                    account_id=interim_acct_id,
                    posting_date=payload.posting_date,
                    document_date=payload.posting_date,
                    document_no=doc_no,
                    amount=rev_expected,
                    description=f"Reverse expected accrual #{ile.entry_no}",
                    document_type="expected_cost_reversal",
                    dimension_set_id=dim_set_id,
                    source_code="INVJNL",
                    system_created=True,
                )
            )
            gl_lines.append(
                PostingLineInput(
                    line_no=len(gl_lines) + 1,
                    account_id=accounts.inventory_account_id,
                    posting_date=payload.posting_date,
                    document_date=payload.posting_date,
                    document_no=doc_no,
                    amount=-rev_expected,
                    description=f"Reverse expected inv #{ile.entry_no}",
                    document_type="expected_cost_reversal",
                    dimension_set_id=dim_set_id,
                    source_code="INVJNL",
                    system_created=True,
                )
            )

        # (2) 确认实际成本：借 存货科目 (+差异科目) / 贷 正式对方科目（如 AP/银行）
        if actual_inv_cost != 0:
            gl_lines.append(
                PostingLineInput(
                    line_no=len(gl_lines) + 1,
                    account_id=accounts.inventory_account_id,
                    posting_date=payload.posting_date,
                    document_date=payload.posting_date,
                    document_no=doc_no,
                    amount=actual_inv_cost,
                    description=payload.description or f"Actual inv cost #{ile.entry_no}",
                    document_type="invoice_finalization",
                    dimension_set_id=dim_set_id,
                    source_code="INVJNL",
                    system_created=True,
                )
            )
        if variance != 0:
            if accounts.variance_account_id is None:
                raise ValidationError(f"标准成本差异 {variance} 需要配置 variance_account_id")
            gl_lines.append(
                PostingLineInput(
                    line_no=len(gl_lines) + 1,
                    account_id=accounts.variance_account_id,
                    posting_date=payload.posting_date,
                    document_date=payload.posting_date,
                    document_no=doc_no,
                    amount=variance,
                    description=f"PPV on invoice finalization #{ile.entry_no}",
                    document_type="invoice_finalization",
                    dimension_set_id=dim_set_id,
                    source_code="INVJNL",
                    system_created=True,
                )
            )
        if actual_total != 0:
            gl_lines.append(
                PostingLineInput(
                    line_no=len(gl_lines) + 1,
                    account_id=payload.offset_gl_account_id,
                    posting_date=payload.posting_date,
                    document_date=payload.posting_date,
                    document_no=doc_no,
                    amount=-actual_total,
                    description=payload.description or f"Actual invoice offset #{ile.entry_no}",
                    document_type="invoice_finalization",
                    dimension_set_id=dim_set_id,
                    source_code="INVJNL",
                    system_created=True,
                )
            )

        tx_no: int | None = None
        if gl_lines:
            if gl_buffer is not None:
                gl_buffer.extend(gl_lines)
            else:
                tx_no_raw, _reg, _gl_entries = post_entries(db, gl_lines, user_id=user_id)
                tx_no = int(tx_no_raw)

        ile.invoiced_quantity = Decimal(ile.invoiced_quantity) + req_qty
        ile.cost_amount_expected = rem_expected - rev_expected
        ile.cost_amount_actual = Decimal(ile.cost_amount_actual) + actual_inv_cost
        ile.completely_invoiced = Decimal(ile.invoiced_quantity) >= abs_base_qty
        ile.unit_cost = (_layer_total_cost(ile) / abs_base_qty).quantize(Decimal("0.000001"), rounding=ROUND_HALF_UP)

        ve_rev = ItemValueEntry(
            item_ledger_entry_no=ile.entry_no,
            posting_date=payload.posting_date,
            entry_type=ValueEntryType.DIRECT_COST.value,
            document_no=doc_no,
            item_code=ile.item_code,
            location_code=ile.location_code,
            expected_cost=True,
            valued_quantity=Decimal("0"),
            invoiced_quantity=Decimal("0"),
            cost_amount_actual=Decimal("0"),
            cost_amount_expected=-rev_expected,
            cost_posted_to_gl=-rev_expected,
            gl_transaction_no=tx_no,
            description=f"Expected cost reversal {doc_no}",
            created_by=user_id,
        )
        ve_act = ItemValueEntry(
            item_ledger_entry_no=ile.entry_no,
            posting_date=payload.posting_date,
            entry_type=ValueEntryType.DIRECT_COST.value,
            document_no=doc_no,
            item_code=ile.item_code,
            location_code=ile.location_code,
            expected_cost=False,
            valued_quantity=Decimal("0"),
            invoiced_quantity=req_qty,
            cost_amount_actual=actual_inv_cost,
            cost_amount_expected=Decimal("0"),
            cost_posted_to_gl=actual_inv_cost,
            gl_transaction_no=tx_no,
            description=payload.description.strip() or f"Invoiced actual cost {doc_no}",
            created_by=user_id,
        )
        db.add(ve_rev)
        db.add(ve_act)
        value_entries.extend([ve_rev, ve_act])
    else:
        # 出库暂估转正（销售发货未开票 -> 开票确认）
        rem_expected = Decimal(ile.cost_amount_expected)  # negative
        if req_qty == uninvoiced_qty:
            rev_expected = rem_expected
        else:
            rev_expected = _round_lcy((rem_expected * req_qty) / uninvoiced_qty, lcy_step)

        abs_rev = abs(rev_expected)
        # 冲销暂估 COGS，转入正式 COGS（库存科目净变动为 0）
        if abs_rev != 0 and interim_acct_id != payload.offset_gl_account_id:
            gl_lines.append(
                PostingLineInput(
                    line_no=1,
                    account_id=payload.offset_gl_account_id,
                    posting_date=payload.posting_date,
                    document_date=payload.posting_date,
                    document_no=doc_no,
                    amount=abs_rev,
                    description=payload.description or f"Actual COGS #{ile.entry_no}",
                    document_type="invoice_finalization",
                    dimension_set_id=dim_set_id,
                    source_code="INVJNL",
                    system_created=True,
                )
            )
            gl_lines.append(
                PostingLineInput(
                    line_no=2,
                    account_id=interim_acct_id,
                    posting_date=payload.posting_date,
                    document_date=payload.posting_date,
                    document_no=doc_no,
                    amount=-abs_rev,
                    description=f"Clear interim COGS #{ile.entry_no}",
                    document_type="expected_cost_reversal",
                    dimension_set_id=dim_set_id,
                    source_code="INVJNL",
                    system_created=True,
                )
            )
        tx_no = None
        if gl_lines:
            if gl_buffer is not None:
                gl_buffer.extend(gl_lines)
            else:
                tx_no_raw, _reg, _gl_entries = post_entries(db, gl_lines, user_id=user_id)
                tx_no = int(tx_no_raw)

        ile.invoiced_quantity = Decimal(ile.invoiced_quantity) - req_qty
        ile.cost_amount_expected = rem_expected - rev_expected
        ile.cost_amount_actual = Decimal(ile.cost_amount_actual) + rev_expected
        ile.completely_invoiced = abs(Decimal(ile.invoiced_quantity)) >= abs_base_qty

        ve_rev = ItemValueEntry(
            item_ledger_entry_no=ile.entry_no,
            posting_date=payload.posting_date,
            entry_type=ValueEntryType.DIRECT_COST.value,
            document_no=doc_no,
            item_code=ile.item_code,
            location_code=ile.location_code,
            expected_cost=True,
            valued_quantity=Decimal("0"),
            invoiced_quantity=Decimal("0"),
            cost_amount_actual=Decimal("0"),
            cost_amount_expected=-rev_expected,
            cost_posted_to_gl=Decimal("0"),
            gl_transaction_no=tx_no,
            description=f"Expected COGS reversal {doc_no}",
            created_by=user_id,
        )
        ve_act = ItemValueEntry(
            item_ledger_entry_no=ile.entry_no,
            posting_date=payload.posting_date,
            entry_type=ValueEntryType.DIRECT_COST.value,
            document_no=doc_no,
            item_code=ile.item_code,
            location_code=ile.location_code,
            expected_cost=False,
            valued_quantity=Decimal("0"),
            invoiced_quantity=-req_qty,
            cost_amount_actual=rev_expected,
            cost_amount_expected=Decimal("0"),
            cost_posted_to_gl=Decimal("0"),
            gl_transaction_no=tx_no,
            description=payload.description.strip() or f"Invoiced COGS {doc_no}",
            created_by=user_id,
        )
        db.add(ve_rev)
        db.add(ve_act)
        value_entries.extend([ve_rev, ve_act])

    _refresh_item_unit_cost(db, item, lcy_step)
    db.flush()

    if payload.auto_adjust_cost:
        adjust_cost_item_entries(
            db,
            AdjustCostIn(
                posting_date=payload.posting_date,
                item_code=item.code,
                document_no=f"ADJ-{doc_no}",
                system_created=True,
            ),
            user_id=user_id,
        )

    db.refresh(ile)
    for v in value_entries:
        db.refresh(v)

    return InventoryPostOut(
        gl_transaction_no=tx_no,
        ledger_entries=[ItemLedgerEntryOut.model_validate(ile)],
        value_entries=[ItemValueEntryOut.model_validate(v) for v in value_entries],
        applications=[],
    )


# ---------------------------------------------------------------------------
# 4C. BC Adjust Cost - Item Entries（事后成本调整引擎，支持多级调拨与出库链递归补差）
# ---------------------------------------------------------------------------


def adjust_cost_item_entries(
    db: Session,
    payload: AdjustCostIn,
    *,
    user_id: str,
) -> AdjustCostReportOut:
    """扫描所有入库->出库/调拨核销链，将入库层成本变动（如暂估转正、落地费）递归传递到下游并同步总账。"""
    lcy_step = _get_lcy_step(db)
    doc_no = (payload.document_no or f"ADJCOST-{payload.posting_date.strftime('%Y%m%d')}").strip()
    filter_item = payload.item_code.strip().upper() if payload.item_code else None

    adjusted_apps = 0
    adjusted_ves = 0
    total_delta = Decimal("0")
    gl_tx_nos: list[int] = []
    touched_items: set[str] = set()

    # 迭代收敛（处理 Purchase -> Transfer -> Transfer -> Sale 多级成本传播）
    for _pass in range(16):
        changed_in_pass = False
        stmt = select(ItemApplicationEntry).order_by(ItemApplicationEntry.entry_no)
        apps = list(db.execute(stmt).scalars().all())

        for app in apps:
            in_ile = db.get(ItemLedgerEntry, app.inbound_item_entry_no)
            out_ile = db.get(ItemLedgerEntry, app.outbound_item_entry_no)
            if in_ile is None or out_ile is None:
                continue
            if filter_item and in_ile.item_code != filter_item:
                continue

            item = get_item(db, in_ile.item_code)
            if item.costing_method == CostingMethod.STANDARD.value:
                continue

            in_qty = Decimal(in_ile.base_quantity)
            if in_qty <= 0:
                continue
            in_total_cost = _layer_total_cost(in_ile)
            expected_applied = _round_lcy((in_total_cost * Decimal(app.quantity)) / in_qty, lcy_step)
            delta = expected_applied - Decimal(app.applied_cost_lcy)
            if delta == 0:
                continue

            changed_in_pass = True
            adjusted_apps += 1
            total_delta += delta
            touched_items.add(item.code)

            src_accts = resolve_inventory_accounts(
                db, location_code=out_ile.location_code, inv_posting_group_code=item.inv_posting_group_code
            )

            app.applied_cost_lcy = Decimal(app.applied_cost_lcy) + delta
            out_ile.cost_amount_actual = Decimal(out_ile.cost_amount_actual) - delta
            if abs(Decimal(out_ile.base_quantity)) > 0:
                out_ile.unit_cost = (abs(_layer_total_cost(out_ile)) / abs(Decimal(out_ile.base_quantity))).quantize(
                    Decimal("0.000001"), rounding=ROUND_HALF_UP
                )

            if out_ile.entry_type == ItemLedgerEntryType.TRANSFER.value:
                # 找到同单号的调入端入库层，将成本变动沿调拨链传递下去
                dest_ile = db.execute(
                    select(ItemLedgerEntry).where(
                        ItemLedgerEntry.document_no == out_ile.document_no,
                        ItemLedgerEntry.entry_type == ItemLedgerEntryType.TRANSFER.value,
                        ItemLedgerEntry.item_code == out_ile.item_code,
                        ItemLedgerEntry.positive.is_(True),
                        ItemLedgerEntry.entry_no > out_ile.entry_no,
                    ).order_by(ItemLedgerEntry.entry_no)
                ).scalars().first()

                tx_no: int | None = None
                if dest_ile is not None:
                    dest_accts = resolve_inventory_accounts(
                        db, location_code=dest_ile.location_code, inv_posting_group_code=item.inv_posting_group_code
                    )
                    if src_accts.inventory_account_id != dest_accts.inventory_account_id:
                        tx_no_raw, _reg, _gl = post_entries(
                            db,
                            [
                                PostingLineInput(
                                    line_no=1,
                                    account_id=dest_accts.inventory_account_id,
                                    posting_date=payload.posting_date,
                                    document_date=payload.posting_date,
                                    document_no=doc_no,
                                    amount=delta,
                                    description=f"Adjust Cost Transfer In {item.code}",
                                    document_type="adjust_cost",
                                    source_code="INVJNL",
                                    system_created=True,
                                ),
                                PostingLineInput(
                                    line_no=2,
                                    account_id=src_accts.inventory_account_id,
                                    posting_date=payload.posting_date,
                                    document_date=payload.posting_date,
                                    document_no=doc_no,
                                    amount=-delta,
                                    description=f"Adjust Cost Transfer Out {item.code}",
                                    document_type="adjust_cost",
                                    source_code="INVJNL",
                                    system_created=True,
                                ),
                            ],
                            user_id=user_id,
                        )
                        tx_no = int(tx_no_raw)
                        gl_tx_nos.append(tx_no)

                    dest_ile.cost_amount_actual = Decimal(dest_ile.cost_amount_actual) + delta
                    if Decimal(dest_ile.base_quantity) > 0:
                        dest_ile.unit_cost = (
                            _layer_total_cost(dest_ile) / Decimal(dest_ile.base_quantity)
                        ).quantize(Decimal("0.000001"), rounding=ROUND_HALF_UP)

                    db.add(
                        ItemValueEntry(
                            item_ledger_entry_no=dest_ile.entry_no,
                            posting_date=payload.posting_date,
                            entry_type=ValueEntryType.DIRECT_COST.value,
                            document_no=doc_no,
                            item_code=dest_ile.item_code,
                            location_code=dest_ile.location_code,
                            valued_quantity=Decimal("0"),
                            invoiced_quantity=Decimal("0"),
                            cost_amount_actual=delta,
                            cost_posted_to_gl=delta if tx_no is not None else Decimal("0"),
                            gl_transaction_no=tx_no,
                            description=f"Adjust Cost transfer in from #{in_ile.entry_no}",
                            created_by=user_id,
                        )
                    )
                    adjusted_ves += 1

                db.add(
                    ItemValueEntry(
                        item_ledger_entry_no=out_ile.entry_no,
                        posting_date=payload.posting_date,
                        entry_type=ValueEntryType.DIRECT_COST.value,
                        document_no=doc_no,
                        item_code=out_ile.item_code,
                        location_code=out_ile.location_code,
                        valued_quantity=Decimal("0"),
                        invoiced_quantity=Decimal("0"),
                        cost_amount_actual=-delta,
                        cost_posted_to_gl=-delta if tx_no is not None else Decimal("0"),
                        gl_transaction_no=tx_no,
                        description=f"Adjust Cost transfer out from #{in_ile.entry_no}",
                        created_by=user_id,
                    )
                )
                adjusted_ves += 1
            else:
                # 普通出库（销售/盘亏/领料）：借 COGS/调整科目 / 贷 存货科目
                offset_acct_id = (
                    src_accts.cogs_account_id
                    if out_ile.entry_type == ItemLedgerEntryType.SALE.value
                    else src_accts.adjustment_account_id
                )
                tx_no_raw, _reg, _gl = post_entries(
                    db,
                    [
                        PostingLineInput(
                            line_no=1,
                            account_id=offset_acct_id,
                            posting_date=payload.posting_date,
                            document_date=payload.posting_date,
                            document_no=doc_no,
                            amount=delta,
                            description=f"Adjust Cost COGS {item.code} (#{out_ile.entry_no})",
                            document_type="adjust_cost",
                            source_code="INVJNL",
                            system_created=True,
                        ),
                        PostingLineInput(
                            line_no=2,
                            account_id=src_accts.inventory_account_id,
                            posting_date=payload.posting_date,
                            document_date=payload.posting_date,
                            document_no=doc_no,
                            amount=-delta,
                            description=f"Adjust Cost Inv {item.code} (#{out_ile.entry_no})",
                            document_type="adjust_cost",
                            source_code="INVJNL",
                            system_created=True,
                        ),
                    ],
                    user_id=user_id,
                )
                tx_no = int(tx_no_raw)
                gl_tx_nos.append(tx_no)
                db.add(
                    ItemValueEntry(
                        item_ledger_entry_no=out_ile.entry_no,
                        posting_date=payload.posting_date,
                        entry_type=ValueEntryType.DIRECT_COST.value,
                        document_no=doc_no,
                        item_code=out_ile.item_code,
                        location_code=out_ile.location_code,
                        valued_quantity=Decimal("0"),
                        invoiced_quantity=Decimal("0"),
                        cost_amount_actual=-delta,
                        cost_posted_to_gl=-delta,
                        gl_transaction_no=tx_no,
                        description=f"Adjust Cost from #{in_ile.entry_no}",
                        created_by=user_id,
                    )
                )
                adjusted_ves += 1

            db.flush()

        if not changed_in_pass:
            break

    for icode in touched_items:
        _refresh_item_unit_cost(db, get_item(db, icode), lcy_step)
    db.flush()

    return AdjustCostReportOut(
        posting_date=payload.posting_date,
        adjusted_applications=adjusted_apps,
        adjusted_value_entries=adjusted_ves,
        total_cost_delta_lcy=total_delta,
        gl_transaction_nos=gl_tx_nos,
    )


# ---------------------------------------------------------------------------
# 5. 查询与存货估值报表 + 存货子账与总账 100% 勾稽检查
# ---------------------------------------------------------------------------


def list_ledger_entries(
    db: Session,
    *,
    item_code: str | None = None,
    location_code: str | None = None,
    open_only: bool = False,
) -> list[ItemLedgerEntry]:
    stmt = select(ItemLedgerEntry).order_by(ItemLedgerEntry.entry_no)
    if item_code:
        stmt = stmt.where(ItemLedgerEntry.item_code == item_code.strip().upper())
    if location_code:
        stmt = stmt.where(ItemLedgerEntry.location_code == location_code.strip().upper())
    if open_only:
        stmt = stmt.where(ItemLedgerEntry.open.is_(True), ItemLedgerEntry.remaining_quantity > 0)
    return list(db.execute(stmt).scalars().all())


def list_value_entries(
    db: Session,
    *,
    item_ledger_entry_no: int | None = None,
    item_code: str | None = None,
) -> list[ItemValueEntry]:
    stmt = select(ItemValueEntry).order_by(ItemValueEntry.entry_no)
    if item_ledger_entry_no is not None:
        stmt = stmt.where(ItemValueEntry.item_ledger_entry_no == item_ledger_entry_no)
    if item_code:
        stmt = stmt.where(ItemValueEntry.item_code == item_code.strip().upper())
    return list(db.execute(stmt).scalars().all())


def get_inventory_valuation(
    db: Session,
    *,
    as_of_date: date,
    location_code: str | None = None,
) -> InventoryValuationReportOut:
    """生成指定日期的存货估值报表，并实时与总账存货科目余额做 100% 勾稽比对。"""
    stmt = select(ItemLedgerEntry).where(ItemLedgerEntry.posting_date <= as_of_date)
    if location_code:
        stmt = stmt.where(ItemLedgerEntry.location_code == location_code.strip().upper())
    entries = list(db.execute(stmt).scalars().all())

    buckets: dict[tuple[str, str], list[Decimal]] = defaultdict(lambda: [Decimal("0"), Decimal("0")])
    for e in entries:
        buckets[(e.item_code, e.location_code)][0] += Decimal(e.base_quantity)
        buckets[(e.item_code, e.location_code)][1] += _layer_total_cost(e)

    rows: list[StockBalanceRowOut] = []
    subledger_by_acct: dict[int, Decimal] = defaultdict(lambda: Decimal("0"))
    total_qty = Decimal("0")
    total_val = Decimal("0")

    for (icode, lcode), (qty, val) in sorted(buckets.items()):
        item = get_item(db, icode)
        accts = resolve_inventory_accounts(
            db, location_code=lcode, inv_posting_group_code=item.inv_posting_group_code
        )
        subledger_by_acct[accts.inventory_account_id] += val
        avg_uc = (val / qty).quantize(Decimal("0.000001"), rounding=ROUND_HALF_UP) if qty != 0 else Decimal("0")
        rows.append(
            StockBalanceRowOut(
                item_code=item.code,
                item_name=item.name,
                location_code=lcode,
                base_uom_code=item.base_uom_code,
                costing_method=CostingMethod(item.costing_method),
                on_hand_qty=qty,
                inventory_value_lcy=val,
                average_unit_cost=avg_uc,
            )
        )
        total_qty += qty
        total_val += val

    # 对账：与 GL Trial Balance 存货科目期末余额逐科目比对
    gl_tie: list[InventoryGlTieRowOut] = []
    if subledger_by_acct and not location_code:
        tb = get_trial_balance(db, from_date=date(1900, 1, 1), to_date=as_of_date)
        gl_bal_by_id = {r.account_id: Decimal(r.closing_balance) for r in tb.rows}
        for acct_id, sub_val in sorted(subledger_by_acct.items()):
            gl_val = gl_bal_by_id.get(acct_id, Decimal("0"))
            diff = sub_val - gl_val
            gl_tie.append(
                InventoryGlTieRowOut(
                    inventory_account_id=acct_id,
                    subledger_value_lcy=sub_val,
                    gl_balance_lcy=gl_val,
                    difference_lcy=diff,
                    tied=(diff == 0),
                )
            )

    return InventoryValuationReportOut(
        as_of_date=as_of_date,
        total_qty=total_qty,
        total_value_lcy=total_val,
        rows=rows,
        gl_tie=gl_tie,
    )


def bind_inventory_gl_transaction(
    db: Session,
    *,
    ile_nos: list[int],
    ve_nos: list[int],
    gl_transaction_no: int,
) -> None:
    """当存货分录通过主单据 GL Buffer 统一过账时，将唯一总账事务号回写至 ILE 与 ValueEntry。"""
    if ile_nos:
        iles = db.execute(select(ItemLedgerEntry).where(ItemLedgerEntry.entry_no.in_(ile_nos))).scalars().all()
        for ile in iles:
            ile.gl_transaction_no = int(gl_transaction_no)
    if ve_nos:
        ves = db.execute(select(ItemValueEntry).where(ItemValueEntry.entry_no.in_(ve_nos))).scalars().all()
        for ve in ves:
            ve.gl_transaction_no = int(gl_transaction_no)
    db.flush()
