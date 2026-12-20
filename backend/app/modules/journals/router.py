"""跨子账一般日记账（Composite General Journal）REST API 路由（/api/v1/journals/*）。"""

from __future__ import annotations

from fastapi import APIRouter, Depends, Query, status
from fastapi.responses import HTMLResponse
from sqlalchemy.orm import Session

from app.infra.auth import CurrentUser, Permission, require_permission
from app.infra.db import get_db
from app.modules.journals import service
from app.modules.journals.models import JournalStatus
from app.modules.journals.schemas import (
    BatchPostOut,
    CompositeJournalCopyIn,
    CompositeJournalCreate,
    CompositeJournalReverseIn,
    CompositeJournalOut,
    CompositeJournalPostIn,
    CompositeJournalPostOut,
    CompositeJournalPreviewOut,
    CompositeJournalUpdate,
    PaymentBatchFromSuggestionIn,
    PaymentBatchFromSuggestionOut,
)

router = APIRouter(prefix="/api/v1/journals", tags=["Composite Journals"])


@router.get("/vouchers", response_model=list[CompositeJournalOut])
def list_vouchers_ep(
    batch_code: str | None = Query(default=None),
    status_filter: JournalStatus | None = Query(default=None, alias="status"),
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.GL_READ)),
) -> list[CompositeJournalOut]:
    return [
        CompositeJournalOut.model_validate(r)
        for r in service.list_vouchers(db, batch_code=batch_code, status=status_filter)
    ]


@router.post("/vouchers", response_model=CompositeJournalOut, status_code=status.HTTP_201_CREATED)
def create_voucher_ep(
    payload: CompositeJournalCreate,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.GL_POST)),
) -> CompositeJournalOut:
    row = service.create_voucher(db, payload, user_id=auth.effective_actor())
    return CompositeJournalOut.model_validate(row)


@router.get("/vouchers/{voucher_no}", response_model=CompositeJournalOut)
def get_voucher_ep(
    voucher_no: str,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.GL_READ)),
) -> CompositeJournalOut:
    return CompositeJournalOut.model_validate(service.get_voucher(db, voucher_no))


@router.patch("/vouchers/{voucher_no}", response_model=CompositeJournalOut)
def update_voucher_ep(
    voucher_no: str,
    payload: CompositeJournalUpdate,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.GL_POST)),
) -> CompositeJournalOut:
    return CompositeJournalOut.model_validate(service.update_voucher(db, voucher_no, payload))


@router.post("/vouchers/{voucher_no}/void", response_model=CompositeJournalOut)
def void_voucher_ep(
    voucher_no: str,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.GL_POST)),
) -> CompositeJournalOut:
    return CompositeJournalOut.model_validate(service.void_voucher(db, voucher_no))


@router.post("/vouchers/{voucher_no}/preview-posting", response_model=CompositeJournalPreviewOut)
def preview_voucher_ep(
    voucher_no: str,
    payload: CompositeJournalPostIn,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.GL_READ)),
) -> CompositeJournalPreviewOut:
    return service.preview_voucher(db, voucher_no, payload)


@router.post("/vouchers/{voucher_no}/post", response_model=CompositeJournalPostOut)
def post_voucher_ep(
    voucher_no: str,
    payload: CompositeJournalPostIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.GL_POST)),
) -> CompositeJournalPostOut:
    return service.post_voucher(db, voucher_no, payload, user_id=auth.effective_actor())


@router.post("/batches/{batch_code}/post", response_model=BatchPostOut)
def post_batch_ep(
    batch_code: str,
    payload: CompositeJournalPostIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.GL_POST)),
) -> BatchPostOut:
    return service.post_batch(db, batch_code, payload, user_id=auth.effective_actor())


@router.post("/vouchers/{voucher_no}/copy", response_model=CompositeJournalOut, status_code=status.HTTP_201_CREATED)
def copy_voucher_ep(
    voucher_no: str,
    payload: CompositeJournalCopyIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.GL_POST)),
) -> CompositeJournalOut:
    return CompositeJournalOut.model_validate(
        service.copy_voucher(db, voucher_no, payload, user_id=auth.effective_actor())
    )


@router.post("/vouchers/{voucher_no}/reverse", response_model=CompositeJournalPostOut)
def reverse_voucher_ep(
    voucher_no: str,
    payload: CompositeJournalReverseIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.GL_POST)),
) -> CompositeJournalPostOut:
    return service.reverse_voucher(db, voucher_no, payload, user_id=auth.effective_actor())


@router.get("/vouchers/{voucher_no}/export", response_class=HTMLResponse)
def export_voucher_ep(
    voucher_no: str,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.REPORTS_READ)),
) -> HTMLResponse:
    return HTMLResponse(content=service.render_voucher_export_html(db, voucher_no))


@router.post(
    "/payments/from-suggestion",
    response_model=PaymentBatchFromSuggestionOut,
    status_code=status.HTTP_201_CREATED,
)
def create_payment_batch_from_suggestion_ep(
    payload: PaymentBatchFromSuggestionIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.GL_POST)),
) -> PaymentBatchFromSuggestionOut:
    return service.create_payment_batch_from_suggestion(db, payload, user_id=auth.effective_actor())
