"""存货主数据管理、BC 过账设置解析（Table 5813）、多单位换算与跨模块守卫注册。"""

from __future__ import annotations

from dataclasses import dataclass
from decimal import Decimal

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, NotFoundError, ValidationError, normalize_code
from app.modules.foundation import (
    convert_uom_qty,
    register_uom_delete_guard,
    validate_uom_code,
)
from app.modules.gl import (
    get_account,
    register_account_delete_guard,
    register_direct_posting_guard,
)
from app.modules.inventory.models import (
    CostingMethod,
    InventoryPostingGroup,
    InventoryPostingSetup,
    Item,
    ItemLedgerEntry,
    ItemType,
    ItemUnitOfMeasure,
    Location,
    TrackingPolicy,
)
from app.modules.inventory.schemas import (
    InventoryPostingGroupUpsert,
    InventoryPostingSetupUpsert,
    ItemCreate,
    ItemUomUpsert,
    ItemUpdate,
    LocationCreate,
    LocationUpdate,
)


@dataclass(frozen=True)
class ResolvedInventoryAccounts:
    inventory_account_id: int
    cogs_account_id: int
    adjustment_account_id: int
    variance_account_id: int | None
    interim_account_id: int | None


# ---------------------------------------------------------------------------
# 1. 跨模块守卫注册（GL 科目禁删 & 禁手工直记存货科目；Foundation UOM 禁删）
# ---------------------------------------------------------------------------

_GUARDS_REGISTERED = False


def _inventory_account_delete_guard(db: Session, account_id: int, account_code: str) -> str | None:
    grp = db.execute(
        select(InventoryPostingGroup.code).where(
            (InventoryPostingGroup.inventory_account_id == account_id)
            | (InventoryPostingGroup.cogs_account_id == account_id)
            | (InventoryPostingGroup.adjustment_account_id == account_id)
            | (InventoryPostingGroup.variance_account_id == account_id)
            | (InventoryPostingGroup.interim_account_id == account_id)
        ).limit(1)
    ).first()
    if grp is not None:
        return f"总账科目 {account_code} 已被存货过账组 {grp[0]} 引用，禁止删除"

    setup = db.execute(
        select(InventoryPostingSetup.id).where(
            (InventoryPostingSetup.inventory_account_id == account_id)
            | (InventoryPostingSetup.cogs_account_id == account_id)
            | (InventoryPostingSetup.adjustment_account_id == account_id)
            | (InventoryPostingSetup.variance_account_id == account_id)
            | (InventoryPostingSetup.interim_account_id == account_id)
        ).limit(1)
    ).first()
    if setup is not None:
        return f"总账科目 {account_code} 已被存货过账设置引用，禁止删除"
    return None


def _inventory_direct_posting_guard(db: Session, account_id: int, account_code: str) -> str | None:
    """禁止对已绑定存货控制科目的总账科目开启 direct_posting，防止手工凭证绕过存货子账。"""
    grp = db.execute(
        select(InventoryPostingGroup.code)
        .where(InventoryPostingGroup.inventory_account_id == account_id)
        .limit(1)
    ).first()
    if grp is not None:
        return (
            f"总账科目 {account_code} 已绑定存货过账组 {grp[0]}，属于存货控制科目，"
            "必须通过存货子账过账，禁止开启 direct_posting"
        )
    setup = db.execute(
        select(InventoryPostingSetup.location_code)
        .where(InventoryPostingSetup.inventory_account_id == account_id)
        .limit(1)
    ).first()
    if setup is not None:
        return (
            f"总账科目 {account_code} 已绑定仓库 {setup[0]} 的存货过账设置，属于存货控制科目，"
            "必须通过存货子账过账，禁止开启 direct_posting"
        )
    return None


def _inventory_uom_delete_guard(db: Session, uom_code: str) -> None:
    item = db.execute(
        select(Item.code).where(Item.base_uom_code == uom_code).limit(1)
    ).first()
    if item is not None:
        raise ConflictError(f"计量单位 {uom_code} 已被物料 {item[0]} 用作基准单位，禁止删除")
    iu = db.execute(
        select(ItemUnitOfMeasure.item_code).where(ItemUnitOfMeasure.uom_code == uom_code).limit(1)
    ).first()
    if iu is not None:
        raise ConflictError(f"计量单位 {uom_code} 已被物料 {iu[0]} 的辅助单位引用，禁止删除")


def register_inventory_guards() -> None:
    global _GUARDS_REGISTERED
    if _GUARDS_REGISTERED:
        return
    register_account_delete_guard(_inventory_account_delete_guard)
    register_direct_posting_guard(_inventory_direct_posting_guard)
    register_uom_delete_guard(_inventory_uom_delete_guard)
    _GUARDS_REGISTERED = True


# ---------------------------------------------------------------------------
# 2. Location (BC Table 14)
# ---------------------------------------------------------------------------


def list_locations(db: Session) -> list[Location]:
    return list(db.execute(select(Location).order_by(Location.code)).scalars().all())


def get_location(db: Session, code: str) -> Location:
    c = normalize_code(code, "location_code")
    row = db.get(Location, c)
    if row is None:
        raise NotFoundError(f"仓库/地点不存在: {c}")
    return row


def create_location(db: Session, payload: LocationCreate) -> Location:
    c = normalize_code(payload.code, "code")
    if db.get(Location, c) is not None:
        raise ConflictError(f"仓库/地点已存在: {c}")
    row = Location(
        code=c,
        name=payload.name.strip(),
        address=payload.address.strip(),
        use_as_in_transit=payload.use_as_in_transit,
        allow_negative_stock=payload.allow_negative_stock,
        blocked=payload.blocked,
    )
    db.add(row)
    db.flush()
    db.refresh(row)
    return row


def update_location(db: Session, code: str, payload: LocationUpdate) -> Location:
    row = get_location(db, code)
    if payload.name is not None:
        row.name = payload.name.strip()
    if payload.address is not None:
        row.address = payload.address.strip()
    if payload.use_as_in_transit is not None:
        row.use_as_in_transit = payload.use_as_in_transit
    if payload.allow_negative_stock is not None:
        row.allow_negative_stock = payload.allow_negative_stock
    if payload.blocked is not None:
        row.blocked = payload.blocked
    db.flush()
    db.refresh(row)
    return row


# ---------------------------------------------------------------------------
# 3. Inventory Posting Group (BC Table 94) & Posting Setup (BC Table 5813)
# ---------------------------------------------------------------------------


def _ensure_accounts_exist(db: Session, acct_ids: list[int | None]) -> None:
    for aid in acct_ids:
        if aid is not None:
            get_account(db, aid)


def list_posting_groups(db: Session) -> list[InventoryPostingGroup]:
    return list(
        db.execute(select(InventoryPostingGroup).order_by(InventoryPostingGroup.code)).scalars().all()
    )


def get_posting_group(db: Session, code: str) -> InventoryPostingGroup:
    c = normalize_code(code, "inv_posting_group_code")
    row = db.get(InventoryPostingGroup, c)
    if row is None:
        raise NotFoundError(f"存货过账组不存在: {c}")
    return row


def upsert_posting_group(db: Session, payload: InventoryPostingGroupUpsert) -> InventoryPostingGroup:
    c = normalize_code(payload.code, "code")
    _ensure_accounts_exist(
        db,
        [
            payload.inventory_account_id,
            payload.cogs_account_id,
            payload.adjustment_account_id,
            payload.variance_account_id,
            payload.interim_account_id,
        ],
    )
    row = db.get(InventoryPostingGroup, c)
    if row is None:
        row = InventoryPostingGroup(
            code=c,
            name=payload.name.strip(),
            inventory_account_id=payload.inventory_account_id,
            cogs_account_id=payload.cogs_account_id,
            adjustment_account_id=payload.adjustment_account_id,
            variance_account_id=payload.variance_account_id,
            interim_account_id=payload.interim_account_id,
        )
        db.add(row)
    else:
        row.name = payload.name.strip()
        row.inventory_account_id = payload.inventory_account_id
        row.cogs_account_id = payload.cogs_account_id
        row.adjustment_account_id = payload.adjustment_account_id
        row.variance_account_id = payload.variance_account_id
        row.interim_account_id = payload.interim_account_id
    db.flush()
    db.refresh(row)
    return row


def list_posting_setups(db: Session) -> list[InventoryPostingSetup]:
    return list(
        db.execute(
            select(InventoryPostingSetup).order_by(
                InventoryPostingSetup.location_code, InventoryPostingSetup.inv_posting_group_code
            )
        )
        .scalars()
        .all()
    )


def upsert_posting_setup(db: Session, payload: InventoryPostingSetupUpsert) -> InventoryPostingSetup:
    loc = get_location(db, payload.location_code)
    grp = get_posting_group(db, payload.inv_posting_group_code)
    _ensure_accounts_exist(
        db,
        [
            payload.inventory_account_id,
            payload.cogs_account_id,
            payload.adjustment_account_id,
            payload.variance_account_id,
            payload.interim_account_id,
        ],
    )
    row = db.execute(
        select(InventoryPostingSetup).where(
            InventoryPostingSetup.location_code == loc.code,
            InventoryPostingSetup.inv_posting_group_code == grp.code,
        )
    ).scalar_one_or_none()
    if row is None:
        row = InventoryPostingSetup(
            location_code=loc.code,
            inv_posting_group_code=grp.code,
            inventory_account_id=payload.inventory_account_id,
            cogs_account_id=payload.cogs_account_id,
            adjustment_account_id=payload.adjustment_account_id,
            variance_account_id=payload.variance_account_id,
            interim_account_id=payload.interim_account_id,
        )
        db.add(row)
    else:
        row.inventory_account_id = payload.inventory_account_id
        row.cogs_account_id = payload.cogs_account_id
        row.adjustment_account_id = payload.adjustment_account_id
        row.variance_account_id = payload.variance_account_id
        row.interim_account_id = payload.interim_account_id
    db.flush()
    db.refresh(row)
    return row


def resolve_inventory_accounts(
    db: Session,
    *,
    location_code: str,
    inv_posting_group_code: str | None,
) -> ResolvedInventoryAccounts:
    """按 BC Table 5813 解析科目：先查 (Location, PostingGroup) 覆盖，缺失字段回退到 PostingGroup 默认科目。"""
    if not inv_posting_group_code:
        raise ValidationError("存货类物料必须配置存货过账组 inv_posting_group_code")
    grp = get_posting_group(db, inv_posting_group_code)
    loc = normalize_code(location_code, "location_code")
    setup = db.execute(
        select(InventoryPostingSetup).where(
            InventoryPostingSetup.location_code == loc,
            InventoryPostingSetup.inv_posting_group_code == grp.code,
        )
    ).scalar_one_or_none()
    if setup is None:
        return ResolvedInventoryAccounts(
            inventory_account_id=grp.inventory_account_id,
            cogs_account_id=grp.cogs_account_id,
            adjustment_account_id=grp.adjustment_account_id,
            variance_account_id=grp.variance_account_id,
            interim_account_id=grp.interim_account_id,
        )
    return ResolvedInventoryAccounts(
        inventory_account_id=setup.inventory_account_id,
        cogs_account_id=setup.cogs_account_id or grp.cogs_account_id,
        adjustment_account_id=setup.adjustment_account_id or grp.adjustment_account_id,
        variance_account_id=setup.variance_account_id or grp.variance_account_id,
        interim_account_id=setup.interim_account_id or grp.interim_account_id,
    )


# ---------------------------------------------------------------------------
# 4. Item Card (BC Table 27) & Item Unit of Measure (BC Table 5404)
# ---------------------------------------------------------------------------


def list_items(
    db: Session,
    *,
    item_type: ItemType | None = None,
    q: str | None = None,
) -> list[Item]:
    stmt = select(Item).order_by(Item.code)
    if item_type is not None:
        stmt = stmt.where(Item.item_type == item_type.value)
    rows = list(db.execute(stmt).scalars().all())
    if q and q.strip():
        needle = q.strip().lower()
        rows = [r for r in rows if needle in r.code.lower() or needle in r.name.lower()]
    return rows


def get_item(db: Session, code: str) -> Item:
    c = normalize_code(code, "item_code")
    row = db.get(Item, c)
    if row is None:
        raise NotFoundError(f"物料不存在: {c}")
    return row


def create_item(db: Session, payload: ItemCreate) -> Item:
    c = normalize_code(payload.code, "code")
    if db.get(Item, c) is not None:
        raise ConflictError(f"物料已存在: {c}")

    uom_dto = validate_uom_code(db, payload.base_uom_code, require_active=True)

    inv_grp_code: str | None = None
    if payload.inv_posting_group_code:
        inv_grp_code = get_posting_group(db, payload.inv_posting_group_code).code
    elif payload.item_type == ItemType.INVENTORY:
        raise ValidationError("存货类物料（item_type='inventory'）必须指定存货过账组 inv_posting_group_code")

    if payload.costing_method == CostingMethod.SPECIFIC and payload.tracking_policy == TrackingPolicy.NONE:
        raise ValidationError("个别计价法（specific）必须开启批次（lot）或序列号（serial）追踪")

    row = Item(
        code=c,
        name=payload.name.strip(),
        description=payload.description.strip(),
        item_type=payload.item_type.value,
        base_uom_code=uom_dto.code,
        costing_method=payload.costing_method.value,
        standard_cost=payload.standard_cost,
        unit_cost=payload.standard_cost if payload.costing_method == CostingMethod.STANDARD else Decimal("0"),
        unit_price=payload.unit_price,
        inv_posting_group_code=inv_grp_code,
        vat_prod_group_code=(
            normalize_code(payload.vat_prod_group_code, "vat_prod_group_code")
            if payload.vat_prod_group_code
            else None
        ),
        tracking_policy=payload.tracking_policy.value,
        reorder_point=payload.reorder_point,
        blocked=payload.blocked,
    )
    db.add(row)
    db.flush()
    db.refresh(row)
    return row


def update_item(db: Session, code: str, payload: ItemUpdate) -> Item:
    row = get_item(db, code)
    has_entries = (
        db.execute(
            select(ItemLedgerEntry.entry_no).where(ItemLedgerEntry.item_code == row.code).limit(1)
        ).first()
        is not None
    )

    if payload.costing_method is not None and payload.costing_method.value != row.costing_method:
        if has_entries:
            raise ConflictError(f"物料 {row.code} 已有存货台账分录，禁止修改成本计价法")
        row.costing_method = payload.costing_method.value

    if payload.tracking_policy is not None and payload.tracking_policy.value != row.tracking_policy:
        if has_entries:
            raise ConflictError(f"物料 {row.code} 已有存货台账分录，禁止修改批次/序列号追踪策略")
        row.tracking_policy = payload.tracking_policy.value

    if row.costing_method == CostingMethod.SPECIFIC.value and row.tracking_policy == TrackingPolicy.NONE.value:
        raise ValidationError("个别计价法（specific）必须开启批次（lot）或序列号（serial）追踪")

    if payload.name is not None:
        row.name = payload.name.strip()
    if payload.description is not None:
        row.description = payload.description.strip()
    if payload.standard_cost is not None:
        row.standard_cost = payload.standard_cost
        if row.costing_method == CostingMethod.STANDARD.value:
            row.unit_cost = payload.standard_cost
    if payload.unit_price is not None:
        row.unit_price = payload.unit_price
    if payload.inv_posting_group_code is not None:
        row.inv_posting_group_code = get_posting_group(db, payload.inv_posting_group_code).code
    if payload.vat_prod_group_code is not None:
        row.vat_prod_group_code = normalize_code(payload.vat_prod_group_code, "vat_prod_group_code")
    if payload.reorder_point is not None:
        row.reorder_point = payload.reorder_point
    if payload.blocked is not None:
        row.blocked = payload.blocked

    db.flush()
    db.refresh(row)
    return row


def upsert_item_uom(db: Session, item_code: str, payload: ItemUomUpsert) -> ItemUnitOfMeasure:
    item = get_item(db, item_code)
    uom_dto = validate_uom_code(db, payload.uom_code, require_active=True)
    if uom_dto.code == item.base_uom_code and payload.qty_per_base_uom != Decimal("1"):
        raise ValidationError("物料基准单位的换算系数 qty_per_base_uom 必须为 1")

    row = db.execute(
        select(ItemUnitOfMeasure).where(
            ItemUnitOfMeasure.item_code == item.code,
            ItemUnitOfMeasure.uom_code == uom_dto.code,
        )
    ).scalar_one_or_none()
    if row is None:
        row = ItemUnitOfMeasure(
            item_code=item.code,
            uom_code=uom_dto.code,
            qty_per_base_uom=payload.qty_per_base_uom,
        )
        db.add(row)
    else:
        row.qty_per_base_uom = payload.qty_per_base_uom
    db.flush()
    db.refresh(row)
    return row


def list_item_uoms(db: Session, item_code: str) -> list[ItemUnitOfMeasure]:
    item = get_item(db, item_code)
    return list(
        db.execute(
            select(ItemUnitOfMeasure)
            .where(ItemUnitOfMeasure.item_code == item.code)
            .order_by(ItemUnitOfMeasure.uom_code)
        )
        .scalars()
        .all()
    )


def resolve_to_base_qty(
    db: Session,
    *,
    item: Item,
    qty: Decimal,
    uom_code: str | None,
) -> tuple[str, Decimal]:
    """将业务数量换算为物料基准单位数量：优先查 ItemUnitOfMeasure（Table 5404），否则回退到 foundation 同分类换算。"""
    if not uom_code:
        return item.base_uom_code, Decimal(qty)
    norm_uom = normalize_code(uom_code, "uom_code")
    if norm_uom == item.base_uom_code:
        return item.base_uom_code, Decimal(qty)

    custom = db.execute(
        select(ItemUnitOfMeasure).where(
            ItemUnitOfMeasure.item_code == item.code,
            ItemUnitOfMeasure.uom_code == norm_uom,
        )
    ).scalar_one_or_none()
    if custom is not None:
        return norm_uom, Decimal(qty) * Decimal(custom.qty_per_base_uom)

    conv = convert_uom_qty(
        db,
        qty=Decimal(qty),
        from_uom_code=norm_uom,
        to_uom_code=item.base_uom_code,
        round_result=True,
    )
    return norm_uom, conv.converted_qty


def get_item_dto(db: Session, code: str) -> ItemOut:
    from app.modules.inventory.schemas import ItemOut

    return ItemOut.model_validate(get_item(db, code))
