"""应收子账（AR）REST API 路由（/api/v1/receivables/*）。"""

from __future__ import annotations

from datetime import date
from decimal import Decimal

from fastapi import APIRouter, Depends, Query, status
from sqlalchemy.orm import Session

from app.infra.auth import CurrentUser, Permission, require_permission
from app.infra.db import get_db
from app.modules.receivables import service
from app.modules.receivables.schemas import (
    ArAgingReportOut,
    CustomerApplyIn,
    CustomerCreate,
    CustomerLedgerEntryOut,
    CustomerOut,
    CustomerPostingGroupOut,
    CustomerPostingGroupUpsert,
    CustomerReceiptPostIn,
    CustomerReceiptPostOut,
    CustomerApplicationOut,
    CustomerReminderHeaderOut,
    CustomerReminderIssueIn,
    CustomerReminderIssueOut,
    CustomerReminderSuggestIn,
    CustomerReminderSuggestOut,
    CustomerStatementOut,
    CustomerUnapplyIn,
    CustomerUnapplyOut,
    CustomerUpdate,
)

router = APIRouter(prefix="/api/v1/receivables", tags=["Accounts Receivable"])


@router.get("/posting-groups", response_model=list[CustomerPostingGroupOut], dependencies=[Depends(require_permission(Permission.AR_READ))])
def list_pg_ep(db: Session = Depends(get_db)) -> list[CustomerPostingGroupOut]:
    return [CustomerPostingGroupOut.model_validate(r) for r in service.list_posting_groups(db)]


@router.put("/posting-groups/{code}", response_model=CustomerPostingGroupOut, dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))])
def upsert_pg_ep(code: str, payload: CustomerPostingGroupUpsert, db: Session = Depends(get_db)) -> CustomerPostingGroupOut:
    payload.code = code
    return CustomerPostingGroupOut.model_validate(service.upsert_posting_group(db, payload))


@router.get("/customers", response_model=list[CustomerOut], dependencies=[Depends(require_permission(Permission.AR_READ))])
def list_customers_ep(db: Session = Depends(get_db)) -> list[CustomerOut]:
    return service.list_customers(db)


@router.get("/customers/{code}", response_model=CustomerOut, dependencies=[Depends(require_permission(Permission.AR_READ))])
def get_customer_ep(code: str, db: Session = Depends(get_db)) -> CustomerOut:
    return service.get_customer_dto(db, code)


@router.post("/customers", response_model=CustomerOut, status_code=status.HTTP_201_CREATED, dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))])
def create_customer_ep(payload: CustomerCreate, db: Session = Depends(get_db)) -> CustomerOut:
    return service.create_customer(db, payload)


@router.patch("/customers/{code}", response_model=CustomerOut, dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))])
def update_customer_ep(code: str, payload: CustomerUpdate, db: Session = Depends(get_db)) -> CustomerOut:
    return service.update_customer(db, code, payload)


@router.post("/apply", response_model=dict[str, Decimal])
def apply_entries_ep(
    payload: CustomerApplyIn,
    db: Session = Depends(get_db),
    _auth: CurrentUser = Depends(require_permission(Permission.AR_POST)),
) -> dict[str, Decimal]:
    amt = service.apply_customer_entries(db, payload)
    return {"applied_amount_lcy": amt}


@router.get("/ledger-entries", response_model=list[CustomerLedgerEntryOut], dependencies=[Depends(require_permission(Permission.AR_READ))])
def list_cle_ep(
    customer_code: str | None = Query(default=None),
    open_only: bool = Query(default=False),
    db: Session = Depends(get_db),
) -> list[CustomerLedgerEntryOut]:
    return [
        CustomerLedgerEntryOut.model_validate(r)
        for r in service.list_customer_ledger_entries(db, customer_code=customer_code, open_only=open_only)
    ]


@router.get("/reports/aging", response_model=ArAgingReportOut, dependencies=[Depends(require_permission(Permission.AR_READ))])
def get_aging_ep(as_of_date: date = Query(...), db: Session = Depends(get_db)) -> ArAgingReportOut:
    return service.get_ar_aging(db, as_of_date=as_of_date)


# ---------------------------------------------------------------------------
# P2 AR Operations Routes (Unapply / Statement / Customer Reminders)
# ---------------------------------------------------------------------------


@router.get("/applications", response_model=list[CustomerApplicationOut], dependencies=[Depends(require_permission(Permission.AR_READ))])
def list_applications_ep(
    customer_code: str | None = Query(default=None),
    entry_no: int | None = Query(default=None),
    include_unapplied: bool = Query(default=True),
    db: Session = Depends(get_db),
) -> list[CustomerApplicationOut]:
    return service.list_customer_applications(
        db, customer_code=customer_code, entry_no=entry_no, include_unapplied=include_unapplied
    )


@router.post("/applications/{application_entry_no}/unapply", response_model=CustomerUnapplyOut)
def unapply_application_ep(
    application_entry_no: int,
    payload: CustomerUnapplyIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.AR_POST)),
) -> CustomerUnapplyOut:
    return service.unapply_customer_application(
        db, application_entry_no, payload, user_id=auth.effective_actor()
    )


@router.get("/customers/{code}/statement", response_model=CustomerStatementOut, dependencies=[Depends(require_permission(Permission.AR_READ))])
def get_customer_statement_ep(
    code: str,
    from_date: date = Query(...),
    to_date: date = Query(...),
    include_closed: bool = Query(default=True),
    db: Session = Depends(get_db),
) -> CustomerStatementOut:
    return service.get_customer_statement(
        db, code, from_date=from_date, to_date=to_date, include_closed=include_closed
    )


@router.post("/reminders/suggest", response_model=CustomerReminderSuggestOut, dependencies=[Depends(require_permission(Permission.AR_READ))])
def suggest_reminders_ep(
    payload: CustomerReminderSuggestIn,
    db: Session = Depends(get_db),
) -> CustomerReminderSuggestOut:
    return service.suggest_customer_reminders(db, payload)


@router.post("/reminders/issue", response_model=CustomerReminderIssueOut, status_code=status.HTTP_201_CREATED)
def issue_reminders_ep(
    payload: CustomerReminderIssueIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.AR_POST)),
) -> CustomerReminderIssueOut:
    return service.issue_customer_reminders(db, payload, user_id=auth.effective_actor())


@router.get("/reminders", response_model=list[CustomerReminderHeaderOut], dependencies=[Depends(require_permission(Permission.AR_READ))])
def list_reminders_ep(
    customer_code: str | None = Query(default=None),
    db: Session = Depends(get_db),
) -> list[CustomerReminderHeaderOut]:
    return service.list_customer_reminders(db, customer_code=customer_code)
