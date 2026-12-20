"""销售模块完整 REST API 路由（/api/v1/sales，18 个业务端点）。"""

from __future__ import annotations

from fastapi import APIRouter, Depends, Query
from sqlalchemy.orm import Session

from app.infra.auth import CurrentUser, Permission, require_permission
from app.infra.db import get_db
from app.modules.sales import service
from app.modules.sales.models import SalesDocStatus, SalesDocType
from app.modules.sales.schemas import (
    CancelPostedSalesInvoiceIn,
    CancelPostedSalesInvoiceOut,
    GetShipmentLinesIn,
    PostedSalesCrMemoOut,
    PostedSalesInvoiceOut,
    PostedSalesShipmentOut,
    SalesCopyDocumentIn,
    SalesDocumentCreate,
    SalesDocumentOut,
    SalesDocumentUpdate,
    SalesPostIn,
    SalesPostOut,
    SalesPrepaymentPostIn,
    SalesPrepaymentPostOut,
    SalesPreviewOut,
    CombineShipmentsIn,
    CombineShipmentsOut,
    CustomerDiscGroupOut,
    CustomerDiscGroupUpsert,
    CustomerGroupAssignIn,
    CustomerGroupAssignOut,
    CustomerPriceGroupOut,
    CustomerPriceGroupUpsert,
    MakeSalesOrderFromBlanketIn,
    SalesInvoiceDiscountApplyOut,
    SalesInvoiceDiscountCreate,
    SalesInvoiceDiscountOut,
    SalesLineDiscountCreate,
    SalesLineDiscountOut,
    SalesPriceCreate,
    SalesPriceOut,
    SalesPriceResolveIn,
    SalesPriceResolveOut,
    SalesStatisticsOut,
    UndoShipmentIn,
    UndoShipmentOut,
)
from app.modules.sales.pricing import SalesDiscType, SalesPriceType

router = APIRouter(prefix="/api/v1/sales", tags=["Sales"])


@router.get("/documents", response_model=list[SalesDocumentOut])
def list_documents(
    document_type: SalesDocType | None = Query(default=None),
    customer_code: str | None = Query(default=None),
    status: SalesDocStatus | None = Query(default=None),
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.SALES_READ)),
) -> list[SalesDocumentOut]:
    rows = service.list_sales_documents(
        db, document_type=document_type, customer_code=customer_code, status=status
    )
    return [SalesDocumentOut.model_validate(r) for r in rows]


@router.post("/documents", response_model=SalesDocumentOut, status_code=201)
def create_document(
    payload: SalesDocumentCreate,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.SALES_POST)),
) -> SalesDocumentOut:
    row = service.create_sales_document(db, payload, user_id=auth.user_id)
    db.commit()
    return SalesDocumentOut.model_validate(row)


@router.get("/documents/{document_no}", response_model=SalesDocumentOut)
def get_document(
    document_no: str,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.SALES_READ)),
) -> SalesDocumentOut:
    return SalesDocumentOut.model_validate(service.get_sales_document(db, document_no))


@router.patch("/documents/{document_no}", response_model=SalesDocumentOut)
def update_document(
    document_no: str,
    payload: SalesDocumentUpdate,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.SALES_POST)),
) -> SalesDocumentOut:
    row = service.update_sales_document(db, document_no, payload)
    db.commit()
    return SalesDocumentOut.model_validate(row)


@router.post("/documents/{document_no}/release", response_model=SalesDocumentOut)
def release_document(
    document_no: str,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.SALES_POST)),
) -> SalesDocumentOut:
    row = service.release_sales_document(db, document_no)
    db.commit()
    return SalesDocumentOut.model_validate(row)


@router.post("/documents/{document_no}/reopen", response_model=SalesDocumentOut)
def reopen_document(
    document_no: str,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.SALES_POST)),
) -> SalesDocumentOut:
    row = service.reopen_sales_document(db, document_no)
    db.commit()
    return SalesDocumentOut.model_validate(row)


@router.post("/documents/{document_no}/void", response_model=SalesDocumentOut)
def void_document(
    document_no: str,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.SALES_POST)),
) -> SalesDocumentOut:
    row = service.void_sales_document(db, document_no)
    db.commit()
    return SalesDocumentOut.model_validate(row)


@router.post("/documents/{document_no}/convert-to-order", response_model=SalesDocumentOut, status_code=201)
def convert_quote_to_order(
    document_no: str,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.SALES_POST)),
) -> SalesDocumentOut:
    row = service.convert_quote_to_order(db, document_no, user_id=auth.user_id)
    db.commit()
    return SalesDocumentOut.model_validate(row)


@router.post("/documents/{document_no}/get-shipment-lines", response_model=SalesDocumentOut)
def get_shipment_lines(
    document_no: str,
    payload: GetShipmentLinesIn,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.SALES_POST)),
) -> SalesDocumentOut:
    row = service.get_shipment_lines_into_invoice(db, document_no, payload)
    db.commit()
    return SalesDocumentOut.model_validate(row)


@router.post("/documents/{document_no}/preview-posting", response_model=SalesPreviewOut)
def preview_posting(
    document_no: str,
    payload: SalesPostIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.SALES_READ)),
) -> SalesPreviewOut:
    return service.preview_sales_posting(db, document_no, payload, user_id=auth.user_id)


@router.post("/documents/{document_no}/post", response_model=SalesPostOut)
def post_document(
    document_no: str,
    payload: SalesPostIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.SALES_POST)),
) -> SalesPostOut:
    res = service.post_sales_document(db, document_no, payload, user_id=auth.user_id)
    db.commit()
    return res


@router.get("/shipments", response_model=list[PostedSalesShipmentOut])
def list_shipments(
    customer_code: str | None = Query(default=None),
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.SALES_READ)),
) -> list[PostedSalesShipmentOut]:
    rows = service.list_posted_shipments(db, customer_code=customer_code)
    return [PostedSalesShipmentOut.model_validate(r) for r in rows]


@router.get("/shipments/{shipment_no}", response_model=PostedSalesShipmentOut)
def get_shipment(
    shipment_no: str,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.SALES_READ)),
) -> PostedSalesShipmentOut:
    return PostedSalesShipmentOut.model_validate(service.get_posted_shipment(db, shipment_no))


@router.post("/shipments/{shipment_no}/undo", response_model=UndoShipmentOut)
def undo_shipment(
    shipment_no: str,
    payload: UndoShipmentIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.SALES_POST)),
) -> UndoShipmentOut:
    res = service.undo_shipment(db, shipment_no, payload, user_id=auth.user_id)
    db.commit()
    return res


@router.get("/invoices", response_model=list[PostedSalesInvoiceOut])
def list_invoices(
    customer_code: str | None = Query(default=None),
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.SALES_READ)),
) -> list[PostedSalesInvoiceOut]:
    rows = service.list_posted_invoices(db, customer_code=customer_code)
    return [PostedSalesInvoiceOut.model_validate(r) for r in rows]


@router.get("/invoices/{invoice_no}", response_model=PostedSalesInvoiceOut)
def get_invoice(
    invoice_no: str,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.SALES_READ)),
) -> PostedSalesInvoiceOut:
    return PostedSalesInvoiceOut.model_validate(service.get_posted_invoice(db, invoice_no))


@router.get("/credit-memos", response_model=list[PostedSalesCrMemoOut])
def list_credit_memos(
    customer_code: str | None = Query(default=None),
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.SALES_READ)),
) -> list[PostedSalesCrMemoOut]:
    rows = service.list_posted_credit_memos(db, customer_code=customer_code)
    return [PostedSalesCrMemoOut.model_validate(r) for r in rows]


@router.get("/credit-memos/{credit_memo_no}", response_model=PostedSalesCrMemoOut)
def get_credit_memo(
    credit_memo_no: str,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.SALES_READ)),
) -> PostedSalesCrMemoOut:
    return PostedSalesCrMemoOut.model_validate(service.get_posted_credit_memo(db, credit_memo_no))


# ---------------------------------------------------------------------------
# P0 Financial Closure Routes (Copy Document / Prepayment / Cancel & Correct)
# ---------------------------------------------------------------------------


@router.post("/documents/copy", response_model=SalesDocumentOut, status_code=201)
def copy_document(
    payload: SalesCopyDocumentIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.SALES_POST)),
) -> SalesDocumentOut:
    hdr = service.copy_sales_document(db, payload, user_id=auth.user_id)
    db.commit()
    return SalesDocumentOut.model_validate(hdr)


@router.post("/documents/{document_no}/post-prepayment", response_model=SalesPrepaymentPostOut)
def post_prepayment(
    document_no: str,
    payload: SalesPrepaymentPostIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.SALES_POST)),
) -> SalesPrepaymentPostOut:
    res = service.post_prepayment_invoice(db, document_no, payload, user_id=auth.user_id)
    db.commit()
    return res


@router.post(
    "/documents/{document_no}/post-prepayment-credit-memo",
    response_model=SalesPrepaymentPostOut,
)
def post_prepayment_cm(
    document_no: str,
    payload: SalesPrepaymentPostIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.SALES_POST)),
) -> SalesPrepaymentPostOut:
    res = service.post_prepayment_credit_memo(db, document_no, payload, user_id=auth.user_id)
    db.commit()
    return res


@router.post("/invoices/{invoice_no}/cancel", response_model=CancelPostedSalesInvoiceOut)
def cancel_invoice(
    invoice_no: str,
    payload: CancelPostedSalesInvoiceIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.SALES_POST)),
) -> CancelPostedSalesInvoiceOut:
    res = service.cancel_posted_invoice(db, invoice_no, payload, user_id=auth.user_id)
    db.commit()
    return res


@router.post("/invoices/{invoice_no}/correct", response_model=CancelPostedSalesInvoiceOut)
def correct_invoice(
    invoice_no: str,
    payload: CancelPostedSalesInvoiceIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.SALES_POST)),
) -> CancelPostedSalesInvoiceOut:
    res = service.correct_posted_invoice(db, invoice_no, payload, user_id=auth.user_id)
    db.commit()
    return res


# ---------------------------------------------------------------------------
# P1 Supply Chain & Pricing Routes
# ---------------------------------------------------------------------------


@router.put("/pricing/customer-price-groups/{code}", response_model=CustomerPriceGroupOut)
def upsert_price_group(
    code: str,
    payload: CustomerPriceGroupUpsert,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.SALES_POST)),
) -> CustomerPriceGroupOut:
    row = service.upsert_customer_price_group(db, code=code, description=payload.description)
    db.commit()
    return CustomerPriceGroupOut.model_validate(row)


@router.put("/pricing/customer-disc-groups/{code}", response_model=CustomerDiscGroupOut)
def upsert_disc_group(
    code: str,
    payload: CustomerDiscGroupUpsert,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.SALES_POST)),
) -> CustomerDiscGroupOut:
    row = service.upsert_customer_disc_group(db, code=code, description=payload.description)
    db.commit()
    return CustomerDiscGroupOut.model_validate(row)


@router.put("/pricing/customers/{customer_code}/groups", response_model=CustomerGroupAssignOut)
def assign_customer_pricing_groups(
    customer_code: str,
    payload: CustomerGroupAssignIn,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.SALES_POST)),
) -> CustomerGroupAssignOut:
    row = service.assign_customer_groups(
        db,
        customer_code=customer_code,
        price_group_code=payload.price_group_code,
        disc_group_code=payload.disc_group_code,
    )
    db.commit()
    return CustomerGroupAssignOut.model_validate(row)


@router.post("/pricing/prices", response_model=SalesPriceOut, status_code=201)
def add_sales_price(
    payload: SalesPriceCreate,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.SALES_POST)),
) -> SalesPriceOut:
    row = service.create_sales_price(
        db,
        sales_type=SalesPriceType(payload.sales_type),
        sales_code=payload.sales_code,
        item_code=payload.item_code,
        uom_code=payload.uom_code,
        min_quantity=payload.min_quantity,
        starting_date=payload.starting_date,
        ending_date=payload.ending_date,
        unit_price=payload.unit_price,
    )
    db.commit()
    return SalesPriceOut.model_validate(row)


@router.get("/pricing/prices", response_model=list[SalesPriceOut])
def get_sales_prices(
    item_code: str | None = Query(default=None),
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.SALES_READ)),
) -> list[SalesPriceOut]:
    return [SalesPriceOut.model_validate(r) for r in service.list_sales_prices(db, item_code=item_code)]


@router.post("/pricing/line-discounts", response_model=SalesLineDiscountOut, status_code=201)
def add_sales_line_discount(
    payload: SalesLineDiscountCreate,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.SALES_POST)),
) -> SalesLineDiscountOut:
    row = service.create_sales_line_discount(
        db,
        sales_type=SalesDiscType(payload.sales_type),
        sales_code=payload.sales_code,
        item_code=payload.item_code,
        min_quantity=payload.min_quantity,
        starting_date=payload.starting_date,
        ending_date=payload.ending_date,
        discount_pct=payload.discount_pct,
    )
    db.commit()
    return SalesLineDiscountOut.model_validate(row)


@router.post("/pricing/invoice-discounts", response_model=SalesInvoiceDiscountOut, status_code=201)
def add_sales_invoice_discount(
    payload: SalesInvoiceDiscountCreate,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.SALES_POST)),
) -> SalesInvoiceDiscountOut:
    row = service.create_sales_invoice_discount(
        db,
        customer_code=payload.customer_code,
        min_amount_lcy=payload.min_amount_lcy,
        discount_pct=payload.discount_pct,
    )
    db.commit()
    return SalesInvoiceDiscountOut.model_validate(row)


@router.post("/pricing/resolve", response_model=SalesPriceResolveOut)
def resolve_sales_price(
    payload: SalesPriceResolveIn,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.SALES_READ)),
) -> SalesPriceResolveOut:
    up, dp = service.resolve_best_sales_price(
        db,
        customer_code=payload.customer_code,
        item_code=payload.item_code,
        quantity=payload.quantity,
        as_of_date=payload.as_of_date,
        uom_code=payload.uom_code,
    )
    return SalesPriceResolveOut(
        customer_code=payload.customer_code.strip().upper(),
        item_code=payload.item_code.strip().upper(),
        resolved_unit_price=up,
        resolved_line_discount_pct=dp,
    )


@router.post("/documents/{document_no}/calculate-invoice-discount", response_model=SalesInvoiceDiscountApplyOut)
def calc_invoice_discount(
    document_no: str,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.SALES_POST)),
) -> SalesInvoiceDiscountApplyOut:
    hdr = service.get_sales_document(db, document_no)
    pct, amt = service.calculate_sales_invoice_discount(db, hdr)
    db.commit()
    return SalesInvoiceDiscountApplyOut(
        document_no=hdr.document_no,
        invoice_discount_pct=pct,
        invoice_discount_amount_lcy=amt,
    )


@router.get("/documents/{document_no}/statistics", response_model=SalesStatisticsOut)
def document_statistics(
    document_no: str,
    db: Session = Depends(get_db),
    _: CurrentUser = Depends(require_permission(Permission.SALES_READ)),
) -> SalesStatisticsOut:
    hdr = service.get_sales_document(db, document_no)
    return service.get_sales_document_statistics(db, hdr)


@router.post("/blanket-orders/{document_no}/make-order", response_model=SalesDocumentOut, status_code=201)
def blanket_make_order(
    document_no: str,
    payload: MakeSalesOrderFromBlanketIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.SALES_POST)),
) -> SalesDocumentOut:
    blanket = service.get_sales_document(db, document_no)
    order_hdr = service.make_order_from_blanket(db, blanket, payload, user_id=auth.user_id)
    db.commit()
    return SalesDocumentOut.model_validate(order_hdr)


@router.post("/shipments/combine-invoice", response_model=CombineShipmentsOut)
def combine_shipments(
    payload: CombineShipmentsIn,
    db: Session = Depends(get_db),
    auth: CurrentUser = Depends(require_permission(Permission.SALES_POST)),
) -> CombineShipmentsOut:
    res = service.combine_shipments_to_invoices(db, payload, user_id=auth.user_id)
    db.commit()
    return res
