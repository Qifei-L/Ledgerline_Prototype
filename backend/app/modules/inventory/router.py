"""存货子账 REST API 路由（/api/v1/inventory/*）。"""

from __future__ import annotations

from datetime import date

from fastapi import APIRouter, Depends, Query, status
from sqlalchemy.orm import Session

from app.infra.auth import CurrentUser, Permission, require_permission
from app.infra.db import get_db
from app.modules.inventory import posting, service
from app.modules.inventory.models import ItemType
from app.modules.inventory.schemas import (
    AdjustCostIn,
    AdjustCostReportOut,
    ExpectedCostFinalizeIn,
    InventoryPostOut,
    InventoryPostingGroupOut,
    InventoryPostingGroupUpsert,
    InventoryPostingSetupOut,
    InventoryPostingSetupUpsert,
    InventoryValuationReportOut,
    ItemChargePostIn,
    ItemCreate,
    ItemJournalPostIn,
    ItemLedgerEntryOut,
    ItemOut,
    ItemUomOut,
    ItemUomUpsert,
    ItemUpdate,
    ItemValueEntryOut,
    LocationCreate,
    LocationOut,
    LocationUpdate,
    RevaluationPostIn,
    TransferPostIn,
)

router = APIRouter(prefix="/api/v1/inventory", tags=["Inventory"])


# --- 1. Locations (BC Table 14) ---


@router.get(
    "/locations",
    response_model=list[LocationOut],
    dependencies=[Depends(require_permission(Permission.INVENTORY_READ))],
)
def list_locations_endpoint(db: Session = Depends(get_db)) -> list[LocationOut]:
    return [LocationOut.model_validate(r) for r in service.list_locations(db)]


@router.post(
    "/locations",
    response_model=LocationOut,
    status_code=status.HTTP_201_CREATED,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def create_location_endpoint(
    payload: LocationCreate,
    db: Session = Depends(get_db),
) -> LocationOut:
    return LocationOut.model_validate(service.create_location(db, payload))


@router.patch(
    "/locations/{code}",
    response_model=LocationOut,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def update_location_endpoint(
    code: str,
    payload: LocationUpdate,
    db: Session = Depends(get_db),
) -> LocationOut:
    return LocationOut.model_validate(service.update_location(db, code, payload))


# --- 2. Inventory Posting Groups & Posting Setups (BC Table 94 & 5813) ---


@router.get(
    "/posting-groups",
    response_model=list[InventoryPostingGroupOut],
    dependencies=[Depends(require_permission(Permission.INVENTORY_READ))],
)
def list_posting_groups_endpoint(db: Session = Depends(get_db)) -> list[InventoryPostingGroupOut]:
    return [InventoryPostingGroupOut.model_validate(r) for r in service.list_posting_groups(db)]


@router.put(
    "/posting-groups/{code}",
    response_model=InventoryPostingGroupOut,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def upsert_posting_group_endpoint(
    code: str,
    payload: InventoryPostingGroupUpsert,
    db: Session = Depends(get_db),
) -> InventoryPostingGroupOut:
    payload.code = code
    return InventoryPostingGroupOut.model_validate(service.upsert_posting_group(db, payload))


@router.get(
    "/posting-setups",
    response_model=list[InventoryPostingSetupOut],
    dependencies=[Depends(require_permission(Permission.INVENTORY_READ))],
)
def list_posting_setups_endpoint(db: Session = Depends(get_db)) -> list[InventoryPostingSetupOut]:
    return [InventoryPostingSetupOut.model_validate(r) for r in service.list_posting_setups(db)]


@router.put(
    "/posting-setups",
    response_model=InventoryPostingSetupOut,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def upsert_posting_setup_endpoint(
    payload: InventoryPostingSetupUpsert,
    db: Session = Depends(get_db),
) -> InventoryPostingSetupOut:
    return InventoryPostingSetupOut.model_validate(service.upsert_posting_setup(db, payload))


# --- 3. Items & Item UOMs (BC Table 27 & 5404) ---


@router.get(
    "/items",
    response_model=list[ItemOut],
    dependencies=[Depends(require_permission(Permission.INVENTORY_READ))],
)
def list_items_endpoint(
    item_type: ItemType | None = Query(default=None),
    q: str | None = Query(default=None),
    db: Session = Depends(get_db),
) -> list[ItemOut]:
    return [ItemOut.model_validate(r) for r in service.list_items(db, item_type=item_type, q=q)]


@router.get(
    "/items/{code}",
    response_model=ItemOut,
    dependencies=[Depends(require_permission(Permission.INVENTORY_READ))],
)
def get_item_endpoint(code: str, db: Session = Depends(get_db)) -> ItemOut:
    return ItemOut.model_validate(service.get_item(db, code))


@router.post(
    "/items",
    response_model=ItemOut,
    status_code=status.HTTP_201_CREATED,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def create_item_endpoint(payload: ItemCreate, db: Session = Depends(get_db)) -> ItemOut:
    return ItemOut.model_validate(service.create_item(db, payload))


@router.patch(
    "/items/{code}",
    response_model=ItemOut,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def update_item_endpoint(
    code: str,
    payload: ItemUpdate,
    db: Session = Depends(get_db),
) -> ItemOut:
    return ItemOut.model_validate(service.update_item(db, code, payload))


@router.get(
    "/items/{code}/uoms",
    response_model=list[ItemUomOut],
    dependencies=[Depends(require_permission(Permission.INVENTORY_READ))],
)
def list_item_uoms_endpoint(code: str, db: Session = Depends(get_db)) -> list[ItemUomOut]:
    return [ItemUomOut.model_validate(r) for r in service.list_item_uoms(db, code)]


@router.put(
    "/items/{code}/uoms",
    response_model=ItemUomOut,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def upsert_item_uom_endpoint(
    code: str,
    payload: ItemUomUpsert,
    db: Session = Depends(get_db),
) -> ItemUomOut:
    return ItemUomOut.model_validate(service.upsert_item_uom(db, code, payload))


# --- 4. Posting: Item Journal / Transfers / Item Charges / Revaluations ---


@router.post(
    "/journals/post",
    response_model=InventoryPostOut,
    status_code=status.HTTP_201_CREATED,
)
def post_item_journal_endpoint(
    payload: ItemJournalPostIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.INVENTORY_POST)),
) -> InventoryPostOut:
    return posting.post_item_journal(db, payload, user_id=auth.effective_actor())


@router.post(
    "/transfers",
    response_model=InventoryPostOut,
    status_code=status.HTTP_201_CREATED,
)
def post_transfer_endpoint(
    payload: TransferPostIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.INVENTORY_POST)),
) -> InventoryPostOut:
    return posting.post_transfer(db, payload, user_id=auth.effective_actor())


@router.post(
    "/item-charges/post",
    response_model=InventoryPostOut,
    status_code=status.HTTP_201_CREATED,
)
def post_item_charge_endpoint(
    payload: ItemChargePostIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.INVENTORY_POST)),
) -> InventoryPostOut:
    return posting.post_item_charge(db, payload, user_id=auth.effective_actor())


@router.post(
    "/revaluations/post",
    response_model=InventoryPostOut,
    status_code=status.HTTP_201_CREATED,
)
def post_revaluation_endpoint(
    payload: RevaluationPostIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.INVENTORY_POST)),
) -> InventoryPostOut:
    return posting.post_revaluation(db, payload, user_id=auth.effective_actor())


@router.post(
    "/expected-cost/finalize",
    response_model=InventoryPostOut,
    status_code=status.HTTP_201_CREATED,
)
def finalize_expected_cost_endpoint(
    payload: ExpectedCostFinalizeIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.INVENTORY_POST)),
) -> InventoryPostOut:
    return posting.finalize_expected_cost(db, payload, user_id=auth.effective_actor())


@router.post(
    "/adjust-cost",
    response_model=AdjustCostReportOut,
)
def adjust_cost_endpoint(
    payload: AdjustCostIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.INVENTORY_POST)),
) -> AdjustCostReportOut:
    return posting.adjust_cost_item_entries(db, payload, user_id=auth.effective_actor())


# --- 5. Ledger Queries & Valuation / GL-Tie Report ---


@router.get(
    "/ledger-entries",
    response_model=list[ItemLedgerEntryOut],
    dependencies=[Depends(require_permission(Permission.INVENTORY_READ))],
)
def list_ledger_entries_endpoint(
    item_code: str | None = Query(default=None),
    location_code: str | None = Query(default=None),
    open_only: bool = Query(default=False),
    db: Session = Depends(get_db),
) -> list[ItemLedgerEntryOut]:
    return [
        ItemLedgerEntryOut.model_validate(r)
        for r in posting.list_ledger_entries(
            db, item_code=item_code, location_code=location_code, open_only=open_only
        )
    ]


@router.get(
    "/value-entries",
    response_model=list[ItemValueEntryOut],
    dependencies=[Depends(require_permission(Permission.INVENTORY_READ))],
)
def list_value_entries_endpoint(
    item_ledger_entry_no: int | None = Query(default=None),
    item_code: str | None = Query(default=None),
    db: Session = Depends(get_db),
) -> list[ItemValueEntryOut]:
    return [
        ItemValueEntryOut.model_validate(r)
        for r in posting.list_value_entries(
            db, item_ledger_entry_no=item_ledger_entry_no, item_code=item_code
        )
    ]


@router.get(
    "/reports/valuation",
    response_model=InventoryValuationReportOut,
    dependencies=[Depends(require_permission(Permission.INVENTORY_READ))],
)
def get_valuation_report_endpoint(
    as_of_date: date = Query(...),
    location_code: str | None = Query(default=None),
    db: Session = Depends(get_db),
) -> InventoryValuationReportOut:
    return posting.get_inventory_valuation(db, as_of_date=as_of_date, location_code=location_code)
