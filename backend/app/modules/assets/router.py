"""固定资产子账 REST API 路由（/api/v1/assets/*）。"""

from __future__ import annotations

from datetime import date

from fastapi import APIRouter, Depends, Query, status
from sqlalchemy.orm import Session

from app.infra.auth import CurrentUser, Permission, require_permission
from app.infra.db import get_db
from app.modules.assets import posting, service
from app.modules.assets.schemas import (
    DepreciationBookOut,
    DepreciationBookUpsert,
    FaAcquisitionPostIn,
    FaBookValueReportOut,
    FaClassOut,
    FaClassUpsert,
    FaDeprBookAssignIn,
    FaDeprBookOut,
    FaDepreciationRunIn,
    FaDepreciationRunOut,
    FaDisposalPostIn,
    FaLedgerEntryOut,
    FaMaintenancePostIn,
    FaPostOut,
    FaPostingGroupOut,
    FaPostingGroupUpsert,
    FaSubclassOut,
    FaSubclassUpsert,
    FaWriteDownPostIn,
    FixedAssetCreate,
    FixedAssetOut,
    FixedAssetUpdate,
)

router = APIRouter(prefix="/api/v1/assets", tags=["Fixed Assets"])


@router.get("/classes", response_model=list[FaClassOut], dependencies=[Depends(require_permission(Permission.FA_READ))])
def list_classes_ep(db: Session = Depends(get_db)) -> list[FaClassOut]:
    return [FaClassOut.model_validate(r) for r in service.list_classes(db)]


@router.put("/classes/{code}", response_model=FaClassOut, dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))])
def upsert_class_ep(code: str, payload: FaClassUpsert, db: Session = Depends(get_db)) -> FaClassOut:
    payload.code = code
    return FaClassOut.model_validate(service.upsert_class(db, payload))


@router.get("/subclasses", response_model=list[FaSubclassOut], dependencies=[Depends(require_permission(Permission.FA_READ))])
def list_subclasses_ep(db: Session = Depends(get_db)) -> list[FaSubclassOut]:
    return [FaSubclassOut.model_validate(r) for r in service.list_subclasses(db)]


@router.put("/subclasses/{code}", response_model=FaSubclassOut, dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))])
def upsert_subclass_ep(code: str, payload: FaSubclassUpsert, db: Session = Depends(get_db)) -> FaSubclassOut:
    payload.code = code
    return FaSubclassOut.model_validate(service.upsert_subclass(db, payload))


@router.get("/posting-groups", response_model=list[FaPostingGroupOut], dependencies=[Depends(require_permission(Permission.FA_READ))])
def list_posting_groups_ep(db: Session = Depends(get_db)) -> list[FaPostingGroupOut]:
    return [FaPostingGroupOut.model_validate(r) for r in service.list_posting_groups(db)]


@router.put("/posting-groups/{code}", response_model=FaPostingGroupOut, dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))])
def upsert_posting_group_ep(code: str, payload: FaPostingGroupUpsert, db: Session = Depends(get_db)) -> FaPostingGroupOut:
    payload.code = code
    return FaPostingGroupOut.model_validate(service.upsert_posting_group(db, payload))


@router.get("/depreciation-books", response_model=list[DepreciationBookOut], dependencies=[Depends(require_permission(Permission.FA_READ))])
def list_depr_books_ep(db: Session = Depends(get_db)) -> list[DepreciationBookOut]:
    return [DepreciationBookOut.model_validate(r) for r in service.list_depreciation_books(db)]


@router.put("/depreciation-books/{code}", response_model=DepreciationBookOut, dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))])
def upsert_depr_book_ep(code: str, payload: DepreciationBookUpsert, db: Session = Depends(get_db)) -> DepreciationBookOut:
    payload.code = code
    return DepreciationBookOut.model_validate(service.upsert_depreciation_book(db, payload))


@router.get("/items", response_model=list[FixedAssetOut], dependencies=[Depends(require_permission(Permission.FA_READ))])
def list_assets_ep(status_filter: str | None = Query(default=None, alias="status"), db: Session = Depends(get_db)) -> list[FixedAssetOut]:
    return service.list_assets(db, status=status_filter)


@router.get("/items/{code}", response_model=FixedAssetOut, dependencies=[Depends(require_permission(Permission.FA_READ))])
def get_asset_ep(code: str, db: Session = Depends(get_db)) -> FixedAssetOut:
    return service.get_asset_dto(db, code)


@router.post("/items", response_model=FixedAssetOut, status_code=status.HTTP_201_CREATED, dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))])
def create_asset_ep(payload: FixedAssetCreate, db: Session = Depends(get_db)) -> FixedAssetOut:
    return service.create_asset(db, payload)


@router.patch("/items/{code}", response_model=FixedAssetOut, dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))])
def update_asset_ep(code: str, payload: FixedAssetUpdate, db: Session = Depends(get_db)) -> FixedAssetOut:
    return service.update_asset(db, code, payload)


@router.put("/items/{code}/books", response_model=FaDeprBookOut, dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))])
def assign_book_ep(code: str, payload: FaDeprBookAssignIn, db: Session = Depends(get_db)) -> FaDeprBookOut:
    return FaDeprBookOut.model_validate(service.assign_depreciation_book(db, code, payload))


@router.post("/acquisitions/post", response_model=FaPostOut, status_code=status.HTTP_201_CREATED)
def post_acquisition_ep(
    payload: FaAcquisitionPostIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.FA_POST)),
) -> FaPostOut:
    return posting.post_acquisition(db, payload, user_id=auth.effective_actor())


@router.post("/depreciation/run", response_model=FaDepreciationRunOut, status_code=status.HTTP_201_CREATED)
def run_depreciation_ep(
    payload: FaDepreciationRunIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.FA_POST)),
) -> FaDepreciationRunOut:
    return posting.run_depreciation(db, payload, user_id=auth.effective_actor())


@router.post("/write-downs/post", response_model=FaPostOut, status_code=status.HTTP_201_CREATED)
def post_write_down_ep(
    payload: FaWriteDownPostIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.FA_POST)),
) -> FaPostOut:
    return posting.post_write_down(db, payload, user_id=auth.effective_actor())


@router.post("/disposals/post", response_model=FaPostOut, status_code=status.HTTP_201_CREATED)
def post_disposal_ep(
    payload: FaDisposalPostIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.FA_POST)),
) -> FaPostOut:
    return posting.post_disposal(db, payload, user_id=auth.effective_actor())


@router.post("/maintenance/post", response_model=FaPostOut, status_code=status.HTTP_201_CREATED)
def post_maintenance_ep(
    payload: FaMaintenancePostIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.FA_POST)),
) -> FaPostOut:
    return posting.post_maintenance(db, payload, user_id=auth.effective_actor())


@router.get("/ledger-entries", response_model=list[FaLedgerEntryOut], dependencies=[Depends(require_permission(Permission.FA_READ))])
def list_ledger_entries_ep(
    fa_code: str | None = Query(default=None),
    depreciation_book_code: str | None = Query(default=None),
    db: Session = Depends(get_db),
) -> list[FaLedgerEntryOut]:
    return [
        FaLedgerEntryOut.model_validate(r)
        for r in posting.list_ledger_entries(db, fa_code=fa_code, depreciation_book_code=depreciation_book_code)
    ]


@router.get("/reports/book-value", response_model=FaBookValueReportOut, dependencies=[Depends(require_permission(Permission.FA_READ))])
def get_book_value_report_ep(
    as_of_date: date = Query(...),
    depreciation_book_code: str | None = Query(default=None),
    db: Session = Depends(get_db),
) -> FaBookValueReportOut:
    return posting.get_book_value_report(
        db, as_of_date=as_of_date, depreciation_book_code=depreciation_book_code
    )
