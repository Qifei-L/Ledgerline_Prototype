"""应付子账（AP）REST API 路由（/api/v1/payables/*）。"""

from __future__ import annotations

from datetime import date
from decimal import Decimal

from fastapi import APIRouter, Depends, Query, status
from sqlalchemy.orm import Session

from app.infra.auth import CurrentUser, Permission, require_permission
from app.infra.db import get_db
from app.modules.payables import service
from app.modules.payables.schemas import (
    ApAgingReportOut,
    VendorApplyIn,
    VendorCreate,
    VendorLedgerEntryOut,
    VendorOut,
    VendorPaymentPostIn,
    VendorPaymentPostOut,
    VendorPostingGroupOut,
    VendorPostingGroupUpsert,
    BatchVendorPaymentIn,
    BatchVendorPaymentOut,
    SuggestVendorPaymentsIn,
    SuggestVendorPaymentsOut,
    VendorApplicationOut,
    VendorStatementOut,
    VendorUnapplyIn,
    VendorUnapplyOut,
    VendorUpdate,
)

router = APIRouter(prefix="/api/v1/payables", tags=["Accounts Payable"])


@router.get("/posting-groups", response_model=list[VendorPostingGroupOut], dependencies=[Depends(require_permission(Permission.AP_READ))])
def list_pg_ep(db: Session = Depends(get_db)) -> list[VendorPostingGroupOut]:
    return [VendorPostingGroupOut.model_validate(r) for r in service.list_posting_groups(db)]


@router.put("/posting-groups/{code}", response_model=VendorPostingGroupOut, dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))])
def upsert_pg_ep(code: str, payload: VendorPostingGroupUpsert, db: Session = Depends(get_db)) -> VendorPostingGroupOut:
    payload.code = code
    return VendorPostingGroupOut.model_validate(service.upsert_posting_group(db, payload))


@router.get("/vendors", response_model=list[VendorOut], dependencies=[Depends(require_permission(Permission.AP_READ))])
def list_vendors_ep(db: Session = Depends(get_db)) -> list[VendorOut]:
    return service.list_vendors(db)


@router.get("/vendors/{code}", response_model=VendorOut, dependencies=[Depends(require_permission(Permission.AP_READ))])
def get_vendor_ep(code: str, db: Session = Depends(get_db)) -> VendorOut:
    return service.get_vendor_dto(db, code)


@router.post("/vendors", response_model=VendorOut, status_code=status.HTTP_201_CREATED, dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))])
def create_vendor_ep(payload: VendorCreate, db: Session = Depends(get_db)) -> VendorOut:
    return service.create_vendor(db, payload)


@router.patch("/vendors/{code}", response_model=VendorOut, dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))])
def update_vendor_ep(code: str, payload: VendorUpdate, db: Session = Depends(get_db)) -> VendorOut:
    return service.update_vendor(db, code, payload)


@router.post("/apply", response_model=dict[str, Decimal])
def apply_entries_ep(
    payload: VendorApplyIn,
    db: Session = Depends(get_db),
    _auth: CurrentUser = Depends(require_permission(Permission.AP_POST)),
) -> dict[str, Decimal]:
    amt = service.apply_vendor_entries(db, payload)
    return {"applied_amount_lcy": amt}


@router.get("/ledger-entries", response_model=list[VendorLedgerEntryOut], dependencies=[Depends(require_permission(Permission.AP_READ))])
def list_vle_ep(
    vendor_code: str | None = Query(default=None),
    open_only: bool = Query(default=False),
    db: Session = Depends(get_db),
) -> list[VendorLedgerEntryOut]:
    return [
        VendorLedgerEntryOut.model_validate(r)
        for r in service.list_vendor_ledger_entries(db, vendor_code=vendor_code, open_only=open_only)
    ]


@router.get("/reports/aging", response_model=ApAgingReportOut, dependencies=[Depends(require_permission(Permission.AP_READ))])
def get_aging_ep(as_of_date: date = Query(...), db: Session = Depends(get_db)) -> ApAgingReportOut:
    return service.get_ap_aging(db, as_of_date=as_of_date)


# ---------------------------------------------------------------------------
# P2 AP Operations Routes (Unapply / Statement / Suggest & Batch Payments)
# ---------------------------------------------------------------------------


@router.get("/applications", response_model=list[VendorApplicationOut], dependencies=[Depends(require_permission(Permission.AP_READ))])
def list_applications_ep(
    vendor_code: str | None = Query(default=None),
    entry_no: int | None = Query(default=None),
    include_unapplied: bool = Query(default=True),
    db: Session = Depends(get_db),
) -> list[VendorApplicationOut]:
    return service.list_vendor_applications(
        db, vendor_code=vendor_code, entry_no=entry_no, include_unapplied=include_unapplied
    )


@router.post("/applications/{application_entry_no}/unapply", response_model=VendorUnapplyOut)
def unapply_application_ep(
    application_entry_no: int,
    payload: VendorUnapplyIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.AP_POST)),
) -> VendorUnapplyOut:
    return service.unapply_vendor_application(
        db, application_entry_no, payload, user_id=auth.effective_actor()
    )


@router.get("/vendors/{code}/statement", response_model=VendorStatementOut, dependencies=[Depends(require_permission(Permission.AP_READ))])
def get_vendor_statement_ep(
    code: str,
    from_date: date = Query(...),
    to_date: date = Query(...),
    include_closed: bool = Query(default=True),
    db: Session = Depends(get_db),
) -> VendorStatementOut:
    return service.get_vendor_statement(
        db, code, from_date=from_date, to_date=to_date, include_closed=include_closed
    )


@router.post("/payments/suggest", response_model=SuggestVendorPaymentsOut, dependencies=[Depends(require_permission(Permission.AP_READ))])
def suggest_payments_ep(
    payload: SuggestVendorPaymentsIn,
    db: Session = Depends(get_db),
) -> SuggestVendorPaymentsOut:
    return service.suggest_vendor_payments(db, payload)


