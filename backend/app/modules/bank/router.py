from __future__ import annotations

from datetime import date

from fastapi import APIRouter, Depends, Query, Response, status
from sqlalchemy.orm import Session

from app.infra.auth import CurrentUser, Permission, require_permission
from app.infra.db import get_db
from app.modules.bank import posting, reconciliation, service
from app.modules.bank.schemas import (
    BankAccountCreate,
    BankAccountOut,
    BankAccountUpdate,
    BankGlTieReportOut,
    BankLedgerEntryOut,
    BankPostedResultOut,
    BankPostingGroupOut,
    BankPostingGroupUpsert,
    BankReconciliationCreate,
    BankReconciliationOut,
    BankReconMatchIn,
    BankReconTestReportOut,
    BankReverseIn,
    BankTransactionPostIn,
    BankTransferPostIn,
    PaymentMethodOut,
    PaymentMethodUpsert,
)

router = APIRouter(prefix="/api/v1/bank", tags=["Bank"])


# --- 银行过账组 ---


@router.get(
    "/posting-groups",
    response_model=list[BankPostingGroupOut],
    dependencies=[Depends(require_permission(Permission.BANK_READ))],
)
def list_posting_groups(db: Session = Depends(get_db)) -> list[BankPostingGroupOut]:
    return service.list_posting_groups(db)


@router.put(
    "/posting-groups/{code}",
    response_model=BankPostingGroupOut,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def upsert_posting_group(
    code: str, payload: BankPostingGroupUpsert, db: Session = Depends(get_db)
) -> BankPostingGroupOut:
    return service.upsert_posting_group(db, payload.model_copy(update={"code": code}))


@router.delete(
    "/posting-groups/{code}",
    status_code=status.HTTP_204_NO_CONTENT,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def delete_posting_group(code: str, db: Session = Depends(get_db)) -> Response:
    service.delete_posting_group(db, code)
    return Response(status_code=status.HTTP_204_NO_CONTENT)


# --- 银行账户 ---


@router.post(
    "/accounts",
    response_model=BankAccountOut,
    status_code=status.HTTP_201_CREATED,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def create_bank_account(
    payload: BankAccountCreate, db: Session = Depends(get_db)
) -> BankAccountOut:
    return service.create_bank_account(db, payload)


@router.get(
    "/accounts",
    response_model=list[BankAccountOut],
    dependencies=[Depends(require_permission(Permission.BANK_READ))],
)
def list_bank_accounts(
    include_blocked: bool = True, db: Session = Depends(get_db)
) -> list[BankAccountOut]:
    return service.list_bank_accounts(db, include_blocked=include_blocked)


@router.get(
    "/accounts/{bank_account_id}",
    response_model=BankAccountOut,
    dependencies=[Depends(require_permission(Permission.BANK_READ))],
)
def get_bank_account(bank_account_id: int, db: Session = Depends(get_db)) -> BankAccountOut:
    return service.get_bank_account(db, bank_account_id)


@router.patch(
    "/accounts/{bank_account_id}",
    response_model=BankAccountOut,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def update_bank_account(
    bank_account_id: int, payload: BankAccountUpdate, db: Session = Depends(get_db)
) -> BankAccountOut:
    return service.update_bank_account(db, bank_account_id, payload)


@router.delete(
    "/accounts/{bank_account_id}",
    status_code=status.HTTP_204_NO_CONTENT,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def delete_bank_account(bank_account_id: int, db: Session = Depends(get_db)) -> Response:
    service.delete_bank_account(db, bank_account_id)
    return Response(status_code=status.HTTP_204_NO_CONTENT)


# --- 付款方式 ---


@router.get(
    "/payment-methods",
    response_model=list[PaymentMethodOut],
    dependencies=[Depends(require_permission(Permission.BANK_READ))],
)
def list_payment_methods(db: Session = Depends(get_db)) -> list[PaymentMethodOut]:
    return service.list_payment_methods(db)


@router.put(
    "/payment-methods/{code}",
    response_model=PaymentMethodOut,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def upsert_payment_method(
    code: str, payload: PaymentMethodUpsert, db: Session = Depends(get_db)
) -> PaymentMethodOut:
    return service.upsert_payment_method(db, payload.model_copy(update={"code": code}))


@router.delete(
    "/payment-methods/{code}",
    status_code=status.HTTP_204_NO_CONTENT,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def delete_payment_method(code: str, db: Session = Depends(get_db)) -> Response:
    service.delete_payment_method(db, code)
    return Response(status_code=status.HTTP_204_NO_CONTENT)


# --- 银行交易、划拨、冲销与流水查询 ---


@router.get(
    "/entries",
    response_model=list[BankLedgerEntryOut],
    dependencies=[Depends(require_permission(Permission.BANK_READ))],
)
def list_bank_entries(
    bank_account_id: int | None = None,
    open_only: bool = False,
    from_date: date | None = None,
    to_date: date | None = None,
    db: Session = Depends(get_db),
) -> list[BankLedgerEntryOut]:
    rows = service.list_bank_entries(
        db,
        bank_account_id=bank_account_id,
        open_only=open_only,
        from_date=from_date,
        to_date=to_date,
    )
    return [BankLedgerEntryOut.model_validate(r) for r in rows]


# --- 银行对账 ---


@router.post(
    "/reconciliations",
    response_model=BankReconciliationOut,
    status_code=status.HTTP_201_CREATED,
    dependencies=[Depends(require_permission(Permission.BANK_POST))],
)
def create_reconciliation(
    payload: BankReconciliationCreate, db: Session = Depends(get_db)
) -> BankReconciliationOut:
    return reconciliation.create_reconciliation(db, payload)


@router.get(
    "/reconciliations",
    response_model=list[BankReconciliationOut],
    dependencies=[Depends(require_permission(Permission.BANK_READ))],
)
def list_reconciliations(
    bank_account_id: int | None = None, db: Session = Depends(get_db)
) -> list[BankReconciliationOut]:
    return reconciliation.list_reconciliations(db, bank_account_id=bank_account_id)


@router.get(
    "/reconciliations/{recon_id}",
    response_model=BankReconciliationOut,
    dependencies=[Depends(require_permission(Permission.BANK_READ))],
)
def get_reconciliation(
    recon_id: int, db: Session = Depends(get_db)
) -> BankReconciliationOut:
    return reconciliation.get_reconciliation(db, recon_id)


@router.post(
    "/reconciliations/{recon_id}/match",
    response_model=BankReconciliationOut,
    dependencies=[Depends(require_permission(Permission.BANK_POST))],
)
def match_reconciliation_line(
    recon_id: int, payload: BankReconMatchIn, db: Session = Depends(get_db)
) -> BankReconciliationOut:
    return reconciliation.match_reconciliation_line(db, recon_id, payload)


@router.post(
    "/reconciliations/{recon_id}/auto-match",
    response_model=BankReconciliationOut,
    dependencies=[Depends(require_permission(Permission.BANK_POST))],
)
def auto_match_reconciliation(
    recon_id: int,
    max_day_diff: int = Query(default=5, ge=0, le=31),
    db: Session = Depends(get_db),
) -> BankReconciliationOut:
    return reconciliation.auto_match_reconciliation(db, recon_id, max_day_diff=max_day_diff)


@router.get(
    "/reconciliations/{recon_id}/test-report",
    response_model=BankReconTestReportOut,
    dependencies=[Depends(require_permission(Permission.BANK_READ))],
)
def test_reconciliation(recon_id: int, db: Session = Depends(get_db)) -> BankReconTestReportOut:
    return reconciliation.test_reconciliation(db, recon_id)


@router.post(
    "/reconciliations/{recon_id}/post",
    response_model=BankReconciliationOut,
)
def post_reconciliation(
    recon_id: int,
    db: Session = Depends(get_db),
    user: CurrentUser = Depends(require_permission(Permission.BANK_POST)),
) -> BankReconciliationOut:
    return reconciliation.post_reconciliation(db, recon_id, user_id=user.effective_actor())


# --- 银行报表与总账勾稽 ---


@router.get(
    "/reports/gl-tie",
    response_model=BankGlTieReportOut,
    dependencies=[Depends(require_permission(Permission.BANK_READ))],
)
def get_bank_gl_tie_report(
    as_of_date: date | None = Query(default=None),
    db: Session = Depends(get_db),
) -> BankGlTieReportOut:
    return service.get_bank_gl_tie_report(db, as_of_date=as_of_date)
