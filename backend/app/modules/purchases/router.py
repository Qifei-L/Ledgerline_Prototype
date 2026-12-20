"""采购模块完整 REST API 路由（/api/v1/purchases，18 个业务端点）。"""

from __future__ import annotations

from fastapi import APIRouter, Depends, Query
from sqlalchemy.orm import Session

from app.infra.auth import CurrentUser, Permission, require_permission
from app.infra.db import get_db
from app.modules.purchases import service
from app.modules.purchases.models import PurchaseDocStatus, PurchaseDocType
from app.modules.purchases.schemas import (
    CombineReceiptsIn,
    CombineReceiptsOut,
    InvoiceDiscountApplyOut,
    MakeOrderFromBlanketIn,
    PurchaseInvoiceDiscountCreate,
    PurchaseInvoiceDiscountOut,
    PurchaseLineDiscountCreate,
    PurchaseLineDiscountOut,
    PurchasePriceCreate,
    PurchasePriceOut,
    PurchasePriceResolveIn,
    PurchasePriceResolveOut,
    PurchaseStatisticsOut,
    CancelPostedPurchaseInvoiceIn,
    CancelPostedPurchaseInvoiceOut,
    GetReceiptLinesIn,
    PostedPurchaseCrMemoOut,
    PostedPurchaseInvoiceOut,
    PostedPurchaseReceiptOut,
    PurchaseCopyDocumentIn,
    PurchaseDocumentCreate,
    PurchaseDocumentOut,
    PurchaseDocumentUpdate,
    PurchasePostIn,
    PurchasePostOut,
    PurchasePrepaymentPostIn,
    PurchasePrepaymentPostOut,
    PurchasePreviewOut,
    UndoReceiptIn,
    UndoReceiptOut,
)

router = APIRouter(prefix="/api/v1/purchases", tags=["Purchases"])


# ---------------------------------------------------------------------------
# Working Documents (Quotes / Orders / Invoices / Credit Memos / Return Orders)
# ---------------------------------------------------------------------------


@router.get("/documents", response_model=list[PurchaseDocumentOut])
def list_documents(
    document_type: PurchaseDocType | None = Query(default=None),
    vendor_code: str | None = Query(default=None),
    status: PurchaseDocStatus | None = Query(default=None),
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.PURCHASE_READ)),
) -> list[PurchaseDocumentOut]:
    rows = service.list_purchase_documents(
        db, document_type=document_type, vendor_code=vendor_code, status=status
    )
    return [PurchaseDocumentOut.model_validate(r) for r in rows]


@router.post("/documents", response_model=PurchaseDocumentOut, status_code=201)
def create_document(
    payload: PurchaseDocumentCreate,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.PURCHASE_POST)),
) -> PurchaseDocumentOut:
    row = service.create_purchase_document(db, payload, user_id=auth.user_id)
    db.commit()
    return PurchaseDocumentOut.model_validate(row)


@router.get("/documents/{document_no}", response_model=PurchaseDocumentOut)
def get_document(
    document_no: str,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.PURCHASE_READ)),
) -> PurchaseDocumentOut:
    return PurchaseDocumentOut.model_validate(service.get_purchase_document(db, document_no))


@router.patch("/documents/{document_no}", response_model=PurchaseDocumentOut)
def update_document(
    document_no: str,
    payload: PurchaseDocumentUpdate,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.PURCHASE_POST)),
) -> PurchaseDocumentOut:
    row = service.update_purchase_document(db, document_no, payload)
    db.commit()
    return PurchaseDocumentOut.model_validate(row)


@router.post("/documents/{document_no}/release", response_model=PurchaseDocumentOut)
def release_document(
    document_no: str,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.PURCHASE_POST)),
) -> PurchaseDocumentOut:
    row = service.release_purchase_document(db, document_no)
    db.commit()
    return PurchaseDocumentOut.model_validate(row)


@router.post("/documents/{document_no}/reopen", response_model=PurchaseDocumentOut)
def reopen_document(
    document_no: str,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.PURCHASE_POST)),
) -> PurchaseDocumentOut:
    row = service.reopen_purchase_document(db, document_no)
    db.commit()
    return PurchaseDocumentOut.model_validate(row)


@router.post("/documents/{document_no}/void", response_model=PurchaseDocumentOut)
def void_document(
    document_no: str,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.PURCHASE_POST)),
) -> PurchaseDocumentOut:
    row = service.void_purchase_document(db, document_no)
    db.commit()
    return PurchaseDocumentOut.model_validate(row)


@router.post("/documents/{document_no}/convert-to-order", response_model=PurchaseDocumentOut, status_code=201)
def convert_quote_to_order(
    document_no: str,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.PURCHASE_POST)),
) -> PurchaseDocumentOut:
    row = service.convert_quote_to_order(db, document_no, user_id=auth.user_id)
    db.commit()
    return PurchaseDocumentOut.model_validate(row)


@router.post("/documents/{document_no}/get-receipt-lines", response_model=PurchaseDocumentOut)
def get_receipt_lines(
    document_no: str,
    payload: GetReceiptLinesIn,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.PURCHASE_POST)),
) -> PurchaseDocumentOut:
    row = service.get_receipt_lines_into_invoice(db, document_no, payload)
    db.commit()
    return PurchaseDocumentOut.model_validate(row)


@router.post("/documents/{document_no}/preview-posting", response_model=PurchasePreviewOut)
def preview_posting(
    document_no: str,
    payload: PurchasePostIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.PURCHASE_READ)),
) -> PurchasePreviewOut:
    return service.preview_purchase_posting(db, document_no, payload, user_id=auth.user_id)


@router.post("/documents/{document_no}/post", response_model=PurchasePostOut)
def post_document(
    document_no: str,
    payload: PurchasePostIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.PURCHASE_POST)),
) -> PurchasePostOut:
    res = service.post_purchase_document(db, document_no, payload, user_id=auth.user_id)
    db.commit()
    return res


# ---------------------------------------------------------------------------
# Immutable Posted Archives (Receipts / Invoices / Credit Memos + Undo Receipt)
# ---------------------------------------------------------------------------


@router.get("/receipts", response_model=list[PostedPurchaseReceiptOut])
def list_receipts(
    vendor_code: str | None = Query(default=None),
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.PURCHASE_READ)),
) -> list[PostedPurchaseReceiptOut]:
    rows = service.list_posted_receipts(db, vendor_code=vendor_code)
    return [PostedPurchaseReceiptOut.model_validate(r) for r in rows]


@router.get("/receipts/{receipt_no}", response_model=PostedPurchaseReceiptOut)
def get_receipt(
    receipt_no: str,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.PURCHASE_READ)),
) -> PostedPurchaseReceiptOut:
    return PostedPurchaseReceiptOut.model_validate(service.get_posted_receipt(db, receipt_no))


@router.post("/receipts/{receipt_no}/undo", response_model=UndoReceiptOut)
def undo_receipt(
    receipt_no: str,
    payload: UndoReceiptIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.PURCHASE_POST)),
) -> UndoReceiptOut:
    res = service.undo_receipt(db, receipt_no, payload, user_id=auth.user_id)
    db.commit()
    return res


@router.get("/invoices", response_model=list[PostedPurchaseInvoiceOut])
def list_invoices(
    vendor_code: str | None = Query(default=None),
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.PURCHASE_READ)),
) -> list[PostedPurchaseInvoiceOut]:
    rows = service.list_posted_invoices(db, vendor_code=vendor_code)
    return [PostedPurchaseInvoiceOut.model_validate(r) for r in rows]


@router.get("/invoices/{invoice_no}", response_model=PostedPurchaseInvoiceOut)
def get_invoice(
    invoice_no: str,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.PURCHASE_READ)),
) -> PostedPurchaseInvoiceOut:
    return PostedPurchaseInvoiceOut.model_validate(service.get_posted_invoice(db, invoice_no))


@router.get("/credit-memos", response_model=list[PostedPurchaseCrMemoOut])
def list_credit_memos(
    vendor_code: str | None = Query(default=None),
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.PURCHASE_READ)),
) -> list[PostedPurchaseCrMemoOut]:
    rows = service.list_posted_credit_memos(db, vendor_code=vendor_code)
    return [PostedPurchaseCrMemoOut.model_validate(r) for r in rows]


@router.get("/credit-memos/{credit_memo_no}", response_model=PostedPurchaseCrMemoOut)
def get_credit_memo(
    credit_memo_no: str,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.PURCHASE_READ)),
) -> PostedPurchaseCrMemoOut:
    return PostedPurchaseCrMemoOut.model_validate(service.get_posted_credit_memo(db, credit_memo_no))


# ---------------------------------------------------------------------------
# P0 Financial Closure Routes (Copy Document / Prepayment / Cancel & Correct)
# ---------------------------------------------------------------------------


@router.post("/documents/copy", response_model=PurchaseDocumentOut, status_code=201)
def copy_document(
    payload: PurchaseCopyDocumentIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.PURCHASE_POST)),
) -> PurchaseDocumentOut:
    hdr = service.copy_purchase_document(db, payload, user_id=auth.user_id)
    db.commit()
    return PurchaseDocumentOut.model_validate(hdr)


@router.post("/documents/{document_no}/post-prepayment", response_model=PurchasePrepaymentPostOut)
def post_prepayment(
    document_no: str,
    payload: PurchasePrepaymentPostIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.PURCHASE_POST)),
) -> PurchasePrepaymentPostOut:
    res = service.post_prepayment_invoice(db, document_no, payload, user_id=auth.user_id)
    db.commit()
    return res


@router.post(
    "/documents/{document_no}/post-prepayment-credit-memo",
    response_model=PurchasePrepaymentPostOut,
)
def post_prepayment_cm(
    document_no: str,
    payload: PurchasePrepaymentPostIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.PURCHASE_POST)),
) -> PurchasePrepaymentPostOut:
    res = service.post_prepayment_credit_memo(db, document_no, payload, user_id=auth.user_id)
    db.commit()
    return res


@router.post("/invoices/{invoice_no}/cancel", response_model=CancelPostedPurchaseInvoiceOut)
def cancel_invoice(
    invoice_no: str,
    payload: CancelPostedPurchaseInvoiceIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.PURCHASE_POST)),
) -> CancelPostedPurchaseInvoiceOut:
    res = service.cancel_posted_invoice(db, invoice_no, payload, user_id=auth.user_id)
    db.commit()
    return res


@router.post("/invoices/{invoice_no}/correct", response_model=CancelPostedPurchaseInvoiceOut)
def correct_invoice(
    invoice_no: str,
    payload: CancelPostedPurchaseInvoiceIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.PURCHASE_POST)),
) -> CancelPostedPurchaseInvoiceOut:
    res = service.correct_posted_invoice(db, invoice_no, payload, user_id=auth.user_id)
    db.commit()
    return res


# ---------------------------------------------------------------------------
# P1 Supply Chain & Pricing Routes
# ---------------------------------------------------------------------------


@router.post("/pricing/prices", response_model=PurchasePriceOut, status_code=201)
def add_purchase_price(
    payload: PurchasePriceCreate,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.PURCHASE_POST)),
) -> PurchasePriceOut:
    row = service.create_purchase_price(
        db,
        vendor_code=payload.vendor_code,
        item_code=payload.item_code,
        uom_code=payload.uom_code,
        min_quantity=payload.min_quantity,
        starting_date=payload.starting_date,
        ending_date=payload.ending_date,
        unit_cost=payload.unit_cost,
    )
    db.commit()
    return PurchasePriceOut.model_validate(row)


@router.get("/pricing/prices", response_model=list[PurchasePriceOut])
def get_purchase_prices(
    vendor_code: str | None = Query(default=None),
    item_code: str | None = Query(default=None),
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.PURCHASE_READ)),
) -> list[PurchasePriceOut]:
    return [
        PurchasePriceOut.model_validate(r)
        for r in service.list_purchase_prices(db, vendor_code=vendor_code, item_code=item_code)
    ]


@router.post("/pricing/line-discounts", response_model=PurchaseLineDiscountOut, status_code=201)
def add_purchase_line_discount(
    payload: PurchaseLineDiscountCreate,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.PURCHASE_POST)),
) -> PurchaseLineDiscountOut:
    row = service.create_purchase_line_discount(
        db,
        vendor_code=payload.vendor_code,
        item_code=payload.item_code,
        min_quantity=payload.min_quantity,
        starting_date=payload.starting_date,
        ending_date=payload.ending_date,
        discount_pct=payload.discount_pct,
    )
    db.commit()
    return PurchaseLineDiscountOut.model_validate(row)


@router.post("/pricing/invoice-discounts", response_model=PurchaseInvoiceDiscountOut, status_code=201)
def add_purchase_invoice_discount(
    payload: PurchaseInvoiceDiscountCreate,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.PURCHASE_POST)),
) -> PurchaseInvoiceDiscountOut:
    row = service.create_purchase_invoice_discount(
        db,
        vendor_code=payload.vendor_code,
        min_amount_lcy=payload.min_amount_lcy,
        discount_pct=payload.discount_pct,
    )
    db.commit()
    return PurchaseInvoiceDiscountOut.model_validate(row)


@router.post("/pricing/resolve", response_model=PurchasePriceResolveOut)
def resolve_purchase_price(
    payload: PurchasePriceResolveIn,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.PURCHASE_READ)),
) -> PurchasePriceResolveOut:
    uc, dp = service.resolve_best_purchase_price(
        db,
        vendor_code=payload.vendor_code,
        item_code=payload.item_code,
        quantity=payload.quantity,
        as_of_date=payload.as_of_date,
        uom_code=payload.uom_code,
    )
    return PurchasePriceResolveOut(
        vendor_code=payload.vendor_code.strip().upper(),
        item_code=payload.item_code.strip().upper(),
        resolved_unit_cost=uc,
        resolved_line_discount_pct=dp,
    )


@router.post("/documents/{document_no}/calculate-invoice-discount", response_model=InvoiceDiscountApplyOut)
def calc_invoice_discount(
    document_no: str,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.PURCHASE_POST)),
) -> InvoiceDiscountApplyOut:
    hdr = service.get_purchase_document(db, document_no)
    pct, amt = service.calculate_purchase_invoice_discount(db, hdr)
    db.commit()
    return InvoiceDiscountApplyOut(
        document_no=hdr.document_no,
        invoice_discount_pct=pct,
        invoice_discount_amount_lcy=amt,
    )


@router.get("/documents/{document_no}/statistics", response_model=PurchaseStatisticsOut)
def document_statistics(
    document_no: str,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.PURCHASE_READ)),
) -> PurchaseStatisticsOut:
    hdr = service.get_purchase_document(db, document_no)
    return service.get_purchase_document_statistics(db, hdr)


@router.post("/blanket-orders/{document_no}/make-order", response_model=PurchaseDocumentOut, status_code=201)
def blanket_make_order(
    document_no: str,
    payload: MakeOrderFromBlanketIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.PURCHASE_POST)),
) -> PurchaseDocumentOut:
    blanket = service.get_purchase_document(db, document_no)
    order_hdr = service.make_order_from_blanket(db, blanket, payload, user_id=auth.user_id)
    db.commit()
    return PurchaseDocumentOut.model_validate(order_hdr)


@router.post("/receipts/combine-invoice", response_model=CombineReceiptsOut)
def combine_receipts(
    payload: CombineReceiptsIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.PURCHASE_POST)),
) -> CombineReceiptsOut:
    res = service.combine_receipts_to_invoices(db, payload, user_id=auth.user_id)
    db.commit()
    return res
