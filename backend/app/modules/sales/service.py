"""销售单据 CRUD、生命周期管理（Release/Reopen/Void/Quote转Order）、Get Shipment Lines 与已过账归档查询。"""

from __future__ import annotations

from app.modules.sales.posting import (
    cancel_or_correct_posted_sales_invoice,
    post_sales_prepayment_credit_memo as _post_prepmt_cm,
    post_sales_prepayment_invoice as _post_prepmt_inv,
)

from datetime import date
from decimal import Decimal

from sqlalchemy import func, select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, NotFoundError, ValidationError
from app.modules.assets import get_asset_dto
from app.modules.gl import get_account
from app.modules.inventory import get_item_dto
from app.modules.receivables import get_customer_dto
from app.modules.sales.models import (
    PostedSalesCrMemoHeader,
    PostedSalesInvoiceHeader,
    PostedSalesShipmentHeader,
    SalesDocStatus,
    SalesDocType,
    SalesHeader,
    SalesLine,
    SalesLineType,
)
from app.modules.sales.posting import (
    execute_sales_posting,
    preview_sales_posting as _preview_posting,
    undo_sales_shipment,
)
from app.modules.sales.posting.buffer import get_lcy_step, round_lcy
from app.modules.sales.pricing import (
    SalesDiscType,
    SalesPriceType,
    assign_customer_groups,
    calculate_sales_invoice_discount,
    create_sales_invoice_discount,
    create_sales_line_discount,
    create_sales_price,
    list_sales_prices,
    resolve_best_sales_price,
    upsert_customer_disc_group,
    upsert_customer_price_group,
)
from app.modules.sales.supply_chain import (
    combine_shipments_to_invoices,
    get_sales_document_statistics,
    make_order_from_blanket,
)

from app.modules.sales.schemas import (
    GetShipmentLinesIn,
    SalesDocumentCreate,
    SalesDocumentUpdate,
    SalesLineCreate,
    SalesPostIn,
    SalesPostOut,
    SalesPreviewOut,
    UndoShipmentIn,
    UndoShipmentOut,
)


def _next_doc_no(db: Session, doc_type: SalesDocType, ref_date: date) -> str:
    prefix = {
        "quote": "SQ",
        "order": "SO",
        "invoice": "SI",
        "credit_memo": "SCM",
        "return_order": "SRO",
        "blanket_order": "SBO",
    }[doc_type.value]
    cnt = int(db.execute(select(func.count(SalesHeader.id))).scalar_one() or 0) + 1
    return f"{prefix}-{ref_date.strftime('%Y%m%d')}-{cnt:04d}"


def _build_sales_lines(
    db: Session,
    lines_in: list[SalesLineCreate],
    *,
    lcy_step: Decimal,
    start_line_no: int = 10000,
    customer_code: str | None = None,
    as_of_date: date | None = None,
    auto_price: bool = False,
) -> tuple[list[SalesLine], Decimal]:
    rows: list[SalesLine] = []
    subtotal = Decimal("0")
    for idx, ln in enumerate(lines_in):
        line_no = start_line_no + idx * 10000
        vat_prod = ln.vat_prod_group_code.strip().upper() if ln.vat_prod_group_code else None
        desc = ln.description.strip()

        item_code: str | None = None
        fa_code: str | None = None
        gl_acct_id: int | None = None

        if ln.line_type == SalesLineType.ITEM:
            if not ln.item_code:
                raise ValidationError(f"销售行 #{line_no} 类型为 item，必须指定 item_code")
            item = get_item_dto(db, ln.item_code)
            if not ln.location_code:
                raise ValidationError(f"销售行 #{line_no} 物料 {item.code} 必须指定发货仓库 location_code")
            vat_prod = vat_prod or item.vat_prod_group_code
            desc = desc or item.name
            item_code = item.code
        elif ln.line_type == SalesLineType.FIXED_ASSET:
            if not ln.fa_code:
                raise ValidationError(f"销售行 #{line_no} 类型为 fixed_asset，必须指定 fa_code")
            fa = get_asset_dto(db, ln.fa_code)
            desc = desc or fa.name
            fa_code = fa.code
        else:
            if ln.gl_account_id is None:
                raise ValidationError(f"销售行 #{line_no} 类型为 gl_account，必须指定 gl_account_id")
            get_account(db, ln.gl_account_id)
            gl_acct_id = ln.gl_account_id

        eff_price = Decimal(ln.unit_price)
        disc_pct = Decimal(ln.line_discount_pct or 0)
        if auto_price and item_code and customer_code and as_of_date:
            best_price, best_disc = resolve_best_sales_price(
                db,
                customer_code=customer_code,
                item_code=item_code,
                quantity=Decimal(ln.quantity),
                as_of_date=as_of_date,
                uom_code=ln.uom_code,
            )
            if best_price is not None and eff_price == 0:
                eff_price = best_price
            if best_disc > 0 and disc_pct == 0:
                disc_pct = best_disc

        gross = round_lcy(Decimal(ln.quantity) * eff_price, lcy_step)
        disc_amt = round_lcy(gross * disc_pct / Decimal("100"), lcy_step) if disc_pct > 0 else Decimal("0")
        line_amt = gross - disc_amt
        subtotal += line_amt

        rows.append(
            SalesLine(
                line_no=line_no,
                line_type=ln.line_type.value,
                item_code=item_code,
                fa_code=fa_code,
                gl_account_id=gl_acct_id,
                location_code=ln.location_code.strip().upper() if ln.location_code else None,
                uom_code=ln.uom_code.strip().upper() if ln.uom_code else None,
                description=desc,
                quantity=ln.quantity,
                unit_price=eff_price,
                line_discount_pct=disc_pct,
                line_discount_amount_lcy=disc_amt,
                line_amount=line_amt,
                vat_prod_group_code=vat_prod,
                lot_no=ln.lot_no,
                serial_no=ln.serial_no,
                applies_to_item_entry_no=ln.applies_to_item_entry_no,
            )
        )
    return rows, subtotal


def list_sales_documents(
    db: Session,
    *,
    document_type: SalesDocType | None = None,
    customer_code: str | None = None,
    status: SalesDocStatus | None = None,
) -> list[SalesHeader]:
    stmt = select(SalesHeader).order_by(SalesHeader.id.desc())
    if document_type:
        stmt = stmt.where(SalesHeader.document_type == document_type.value)
    if customer_code:
        stmt = stmt.where(SalesHeader.customer_code == customer_code.strip().upper())
    if status:
        stmt = stmt.where(SalesHeader.status == status.value)
    return list(db.execute(stmt).scalars().all())


def get_sales_document(db: Session, document_no: str) -> SalesHeader:
    row = db.execute(
        select(SalesHeader).where(SalesHeader.document_no == document_no.strip().upper())
    ).scalars().first()
    if row is None:
        raise NotFoundError(f"销售单据不存在: {document_no}")
    return row


def create_sales_document(
    db: Session,
    payload: SalesDocumentCreate,
    *,
    user_id: str,
) -> SalesHeader:
    customer = get_customer_dto(db, payload.customer_code)
    if customer.blocked:
        raise ConflictError(f"客户 {customer.code} 已停用/锁定")

    pdate = payload.posting_date or payload.order_date
    doc_no = (payload.document_no or _next_doc_no(db, payload.document_type, pdate)).strip().upper()
    dup = db.execute(select(SalesHeader.id).where(SalesHeader.document_no == doc_no)).first()
    if dup is not None:
        raise ConflictError(f"销售单号已存在: {doc_no}")

    lcy_step = get_lcy_step(db)
    vat_bus = payload.vat_bus_group_code.strip().upper() if payload.vat_bus_group_code else customer.vat_bus_group_code

    hdr = SalesHeader(
        document_type=payload.document_type.value,
        document_no=doc_no,
        customer_code=customer.code,
        external_document_no=payload.external_document_no.strip(),
        order_date=payload.order_date,
        posting_date=pdate,
        due_date=payload.due_date,
        currency_code=customer.currency_code,
        vat_bus_group_code=vat_bus,
        prices_include_vat=payload.prices_include_vat,
        invoice_discount_pct=payload.invoice_discount_pct,
        invoice_discount_amount_lcy=payload.invoice_discount_amount_lcy,
        applies_to_doc_no=payload.applies_to_doc_no.strip() if payload.applies_to_doc_no else None,
        prepayment_pct=payload.prepayment_pct,
        status=SalesDocStatus.DRAFT.value,
        description=payload.description.strip(),
        created_by=user_id,
    )
    db.add(hdr)
    db.flush()

    lines, subtotal = _build_sales_lines(
        db,
        payload.lines,
        lcy_step=lcy_step,
        customer_code=customer.code,
        as_of_date=payload.order_date,
        auto_price=payload.auto_price,
    )
    hdr.lines.extend(lines)
    hdr.subtotal_lcy = subtotal
    hdr.total_amount_lcy = subtotal
    db.flush()
    db.refresh(hdr)
    return hdr


def update_sales_document(
    db: Session,
    document_no: str,
    payload: SalesDocumentUpdate,
) -> SalesHeader:
    hdr = get_sales_document(db, document_no)
    if hdr.status != SalesDocStatus.DRAFT.value:
        raise ConflictError(f"销售单 {hdr.document_no} 当前状态为 {hdr.status}，仅草稿状态允许修改（请先 Reopen）")

    if payload.external_document_no is not None:
        hdr.external_document_no = payload.external_document_no.strip()
    if payload.posting_date is not None:
        hdr.posting_date = payload.posting_date
    if payload.due_date is not None:
        hdr.due_date = payload.due_date
    if payload.vat_bus_group_code is not None:
        hdr.vat_bus_group_code = payload.vat_bus_group_code.strip().upper() or None
    if payload.prices_include_vat is not None:
        hdr.prices_include_vat = payload.prices_include_vat
    if payload.invoice_discount_pct is not None:
        hdr.invoice_discount_pct = payload.invoice_discount_pct
    if payload.invoice_discount_amount_lcy is not None:
        hdr.invoice_discount_amount_lcy = payload.invoice_discount_amount_lcy
    if payload.applies_to_doc_no is not None:
        hdr.applies_to_doc_no = payload.applies_to_doc_no.strip() or None
    if payload.prepayment_pct is not None:
        hdr.prepayment_pct = payload.prepayment_pct
    if payload.description is not None:
        hdr.description = payload.description.strip()

    if payload.lines is not None:
        if not payload.lines:
            raise ValidationError("明细行不能为空")
        lcy_step = get_lcy_step(db)
        hdr.lines.clear()
        db.flush()
        new_lines, subtotal = _build_sales_lines(db, payload.lines, lcy_step=lcy_step)
        hdr.lines.extend(new_lines)
        hdr.subtotal_lcy = subtotal
        hdr.total_amount_lcy = subtotal

    db.flush()
    db.refresh(hdr)
    return hdr


def release_sales_document(db: Session, document_no: str) -> SalesHeader:
    hdr = get_sales_document(db, document_no)
    if hdr.status != SalesDocStatus.DRAFT.value:
        raise ConflictError(f"仅草稿状态销售单允许下达（Release），当前状态: {hdr.status}")
    if not hdr.lines:
        raise ValidationError("无明细行的销售单不能下达")
    hdr.status = SalesDocStatus.RELEASED.value
    db.flush()
    db.refresh(hdr)
    return hdr


def reopen_sales_document(db: Session, document_no: str) -> SalesHeader:
    hdr = get_sales_document(db, document_no)
    if hdr.status != SalesDocStatus.RELEASED.value:
        raise ConflictError(f"仅已下达（released）且未过账单据允许重新打开，当前状态: {hdr.status}")
    hdr.status = SalesDocStatus.DRAFT.value
    db.flush()
    db.refresh(hdr)
    return hdr


def void_sales_document(db: Session, document_no: str) -> SalesHeader:
    hdr = get_sales_document(db, document_no)
    if hdr.status in (SalesDocStatus.PARTIALLY_POSTED.value, SalesDocStatus.POSTED.value):
        raise ConflictError(f"销售单 {hdr.document_no} 已有过账记录，禁止直接作废（请使用撤销发货或贷项通知单）")
    hdr.status = SalesDocStatus.VOIDED.value
    db.flush()
    db.refresh(hdr)
    return hdr


def convert_quote_to_order(
    db: Session,
    quote_no: str,
    *,
    user_id: str,
) -> SalesHeader:
    q = get_sales_document(db, quote_no)
    if q.document_type != SalesDocType.QUOTE.value:
        raise ValidationError(f"单据 {q.document_no} 类型为 {q.document_type}，非报价单")
    if q.status == SalesDocStatus.VOIDED.value:
        raise ConflictError(f"报价单 {q.document_no} 已作废，无法转单")

    order_no = _next_doc_no(db, SalesDocType.ORDER, q.posting_date)
    order = SalesHeader(
        document_type=SalesDocType.ORDER.value,
        document_no=order_no,
        customer_code=q.customer_code,
        external_document_no=q.external_document_no,
        order_date=q.order_date,
        posting_date=q.posting_date,
        due_date=q.due_date,
        currency_code=q.currency_code,
        vat_bus_group_code=q.vat_bus_group_code,
        prices_include_vat=q.prices_include_vat,
        invoice_discount_pct=q.invoice_discount_pct,
        invoice_discount_amount_lcy=q.invoice_discount_amount_lcy,
        status=SalesDocStatus.DRAFT.value,
        source_quote_no=q.document_no,
        description=q.description or f"Converted from Quote {q.document_no}",
        subtotal_lcy=q.subtotal_lcy,
        total_amount_lcy=q.total_amount_lcy,
        created_by=user_id,
    )
    db.add(order)
    db.flush()

    for ln in q.lines:
        order.lines.append(
            SalesLine(
                line_no=ln.line_no,
                line_type=ln.line_type,
                item_code=ln.item_code,
                fa_code=ln.fa_code,
                gl_account_id=ln.gl_account_id,
                location_code=ln.location_code,
                uom_code=ln.uom_code,
                description=ln.description,
                quantity=ln.quantity,
                unit_price=ln.unit_price,
                line_discount_pct=ln.line_discount_pct,
                line_discount_amount_lcy=ln.line_discount_amount_lcy,
                line_amount=ln.line_amount,
                vat_prod_group_code=ln.vat_prod_group_code,
                lot_no=ln.lot_no,
                serial_no=ln.serial_no,
                applies_to_item_entry_no=ln.applies_to_item_entry_no,
            )
        )
    q.status = SalesDocStatus.POSTED.value
    db.flush()
    db.refresh(order)
    return order


def get_shipment_lines_into_invoice(
    db: Session,
    invoice_doc_no: str,
    payload: GetShipmentLinesIn,
) -> SalesHeader:
    """BC 风格 Get Shipment Lines（多张发货单合并开一张汇总销售发票）。"""
    inv = get_sales_document(db, invoice_doc_no)
    if inv.document_type != SalesDocType.INVOICE.value:
        raise ValidationError("仅销售发票（invoice）支持拉取发货单行（Get Shipment Lines）")
    if inv.status != SalesDocStatus.DRAFT.value:
        raise ConflictError(f"发票 {inv.document_no} 状态为 {inv.status}，仅草稿状态允许拉取发货行")

    lcy_step = get_lcy_step(db)
    next_line_no = max((ln.line_no for ln in inv.lines), default=0) + 10000
    added = 0

    for sno in payload.shipment_nos:
        ship = get_posted_shipment(db, sno)
        if ship.customer_code != inv.customer_code:
            raise ValidationError(
                f"发货单 {ship.shipment_no} 客户 ({ship.customer_code}) 与发票客户 ({inv.customer_code}) 不一致"
            )
        for sln in ship.lines:
            if sln.is_correction or sln.undone:
                continue
            rem_qty = Decimal(sln.quantity) - Decimal(sln.quantity_invoiced)
            if rem_qty <= 0:
                continue
            line_amt = round_lcy(rem_qty * Decimal(sln.unit_price), lcy_step)
            inv.lines.append(
                SalesLine(
                    line_no=next_line_no,
                    line_type=SalesLineType.ITEM.value,
                    item_code=sln.item_code,
                    location_code=sln.location_code,
                    uom_code=sln.uom_code,
                    description=sln.description or f"From {ship.shipment_no} L{sln.line_no}",
                    quantity=rem_qty,
                    unit_price=sln.unit_price,
                    line_amount=line_amt,
                    vat_prod_group_code=sln.vat_prod_group_code,
                    quantity_shipped=rem_qty,
                    quantity_invoiced=Decimal("0"),
                    shipment_item_entry_no=sln.item_ledger_entry_no,
                    shipment_no=ship.shipment_no,
                    shipment_line_no=sln.line_no,
                )
            )
            inv.subtotal_lcy = Decimal(inv.subtotal_lcy) + line_amt
            inv.total_amount_lcy = Decimal(inv.total_amount_lcy) + line_amt
            next_line_no += 10000
            added += 1

    if added == 0:
        raise ValidationError("指定的发货单中没有可拉取的未开票发货行")

    db.flush()
    db.refresh(inv)
    return inv


# ---------------------------------------------------------------------------
# Posting Facades
# ---------------------------------------------------------------------------


def post_sales_document(
    db: Session,
    document_no: str,
    payload: SalesPostIn,
    *,
    user_id: str,
) -> SalesPostOut:
    hdr = get_sales_document(db, document_no)
    out, _ctx = execute_sales_posting(db, hdr, payload, user_id=user_id)
    return out


def preview_sales_posting(
    db: Session,
    document_no: str,
    payload: SalesPostIn,
    *,
    user_id: str,
) -> SalesPreviewOut:
    hdr = get_sales_document(db, document_no)
    return _preview_posting(db, hdr, payload, user_id=user_id)


def undo_shipment(
    db: Session,
    shipment_no: str,
    payload: UndoShipmentIn,
    *,
    user_id: str,
) -> UndoShipmentOut:
    return undo_sales_shipment(db, shipment_no, payload, user_id=user_id)


# ---------------------------------------------------------------------------
# Posted Archive Queries
# ---------------------------------------------------------------------------


def list_posted_shipments(db: Session, *, customer_code: str | None = None) -> list[PostedSalesShipmentHeader]:
    stmt = select(PostedSalesShipmentHeader).order_by(PostedSalesShipmentHeader.id.desc())
    if customer_code:
        stmt = stmt.where(PostedSalesShipmentHeader.customer_code == customer_code.strip().upper())
    return list(db.execute(stmt).scalars().all())


def get_posted_shipment(db: Session, shipment_no: str) -> PostedSalesShipmentHeader:
    row = db.execute(
        select(PostedSalesShipmentHeader).where(
            PostedSalesShipmentHeader.shipment_no == shipment_no.strip().upper()
        )
    ).scalars().first()
    if row is None:
        raise NotFoundError(f"已过账销售发货单不存在: {shipment_no}")
    return row


def list_posted_invoices(db: Session, *, customer_code: str | None = None) -> list[PostedSalesInvoiceHeader]:
    stmt = select(PostedSalesInvoiceHeader).order_by(PostedSalesInvoiceHeader.id.desc())
    if customer_code:
        stmt = stmt.where(PostedSalesInvoiceHeader.customer_code == customer_code.strip().upper())
    return list(db.execute(stmt).scalars().all())


def get_posted_invoice(db: Session, invoice_no: str) -> PostedSalesInvoiceHeader:
    row = db.execute(
        select(PostedSalesInvoiceHeader).where(
            PostedSalesInvoiceHeader.invoice_no == invoice_no.strip().upper()
        )
    ).scalars().first()
    if row is None:
        raise NotFoundError(f"已过账销售发票不存在: {invoice_no}")
    return row


def list_posted_credit_memos(db: Session, *, customer_code: str | None = None) -> list[PostedSalesCrMemoHeader]:
    stmt = select(PostedSalesCrMemoHeader).order_by(PostedSalesCrMemoHeader.id.desc())
    if customer_code:
        stmt = stmt.where(PostedSalesCrMemoHeader.customer_code == customer_code.strip().upper())
    return list(db.execute(stmt).scalars().all())


def get_posted_credit_memo(db: Session, cm_no: str) -> PostedSalesCrMemoHeader:
    row = db.execute(
        select(PostedSalesCrMemoHeader).where(
            PostedSalesCrMemoHeader.credit_memo_no == cm_no.strip().upper()
        )
    ).scalars().first()
    if row is None:
        raise NotFoundError(f"已过账销售贷项通知单不存在: {cm_no}")
    return row


# ---------------------------------------------------------------------------
# P0 Financial Closure Operations (Copy Document / Prepayment / Cancel & Correct)
# ---------------------------------------------------------------------------


def copy_sales_document(
    db: Session,
    payload: SalesCopyDocumentIn,
    *,
    user_id: str,
) -> SalesHeader:
    src_no = payload.source_document_no.strip()
    lines_in: list[SalesLineCreate] = []
    customer_code: str
    order_date = payload.order_date
    posting_date = payload.posting_date
    vat_bus: str | None = None
    prices_inc = False
    inv_disc_pct = Decimal("0")
    inv_disc_amt = Decimal("0")
    desc = f"Copied from {payload.source_type} {src_no}"

    if payload.source_type == "draft":
        src = get_sales_document(db, src_no)
        customer_code = payload.customer_code or src.customer_code
        order_date = order_date or src.order_date
        posting_date = posting_date or src.posting_date
        if payload.include_header:
            vat_bus = src.vat_bus_group_code
            prices_inc = src.prices_include_vat
            inv_disc_pct = Decimal(src.invoice_discount_pct or 0)
            inv_disc_amt = Decimal(src.invoice_discount_amount_lcy or 0)
        for ln in src.lines:
            lines_in.append(
                SalesLineCreate(
                    line_type=SalesLineType(ln.line_type),
                    item_code=ln.item_code,
                    fa_code=ln.fa_code,
                    gl_account_id=ln.gl_account_id,
                    location_code=ln.location_code,
                    uom_code=ln.uom_code,
                    description=ln.description,
                    quantity=Decimal(ln.quantity),
                    unit_price=Decimal(ln.unit_price),
                    line_discount_pct=Decimal(ln.line_discount_pct or 0),
                    vat_prod_group_code=ln.vat_prod_group_code,
                    applies_to_item_entry_no=ln.applies_to_item_entry_no,
                )
            )
    elif payload.source_type == "posted_invoice":
        src = get_posted_invoice(db, src_no)
        customer_code = payload.customer_code or src.customer_code
        order_date = order_date or src.posting_date
        posting_date = posting_date or src.posting_date
        if payload.include_header:
            vat_bus = src.vat_bus_group_code
            prices_inc = src.prices_include_vat
            inv_disc_amt = Decimal(src.invoice_discount_lcy or 0)
        for ln in src.lines:
            lines_in.append(
                SalesLineCreate(
                    line_type=SalesLineType(ln.line_type),
                    item_code=ln.item_code,
                    fa_code=ln.fa_code,
                    gl_account_id=ln.gl_account_id,
                    location_code=ln.location_code,
                    description=ln.description,
                    quantity=Decimal(ln.quantity),
                    unit_price=Decimal(ln.unit_price),
                    line_discount_pct=Decimal(ln.line_discount_pct or 0),
                    vat_prod_group_code=ln.vat_prod_group_code,
                )
            )
    elif payload.source_type == "posted_credit_memo":
        src = get_posted_credit_memo(db, src_no)
        customer_code = payload.customer_code or src.customer_code
        order_date = order_date or src.posting_date
        posting_date = posting_date or src.posting_date
        for ln in src.lines:
            lines_in.append(
                SalesLineCreate(
                    line_type=SalesLineType(ln.line_type),
                    item_code=ln.item_code,
                    fa_code=ln.fa_code,
                    gl_account_id=ln.gl_account_id,
                    location_code=ln.location_code,
                    description=ln.description,
                    quantity=Decimal(ln.quantity),
                    unit_price=Decimal(ln.unit_price),
                )
            )
    else:  # posted_shipment
        src = get_posted_shipment(db, src_no)
        customer_code = payload.customer_code or src.customer_code
        order_date = order_date or src.posting_date
        posting_date = posting_date or src.posting_date
        for ln in src.lines:
            if ln.is_correction or ln.undone:
                continue
            lines_in.append(
                SalesLineCreate(
                    line_type=SalesLineType.ITEM,
                    item_code=ln.item_code,
                    location_code=ln.location_code,
                    uom_code=ln.uom_code,
                    description=ln.description,
                    quantity=Decimal(ln.quantity),
                    unit_price=Decimal(ln.unit_price),
                    vat_prod_group_code=ln.vat_prod_group_code,
                )
            )

    if not lines_in:
        raise ValidationError(f"来源单据 {src_no} 没有可复制的明细行")

    assert order_date is not None
    return create_sales_document(
        db,
        SalesDocumentCreate(
            document_type=payload.target_document_type,
            document_no=payload.target_document_no,
            customer_code=customer_code,
            order_date=order_date,
            posting_date=posting_date or order_date,
            vat_bus_group_code=vat_bus,
            prices_include_vat=prices_inc,
            invoice_discount_pct=inv_disc_pct,
            invoice_discount_amount_lcy=inv_disc_amt,
            description=desc,
            lines=lines_in,
        ),
        user_id=user_id,
    )


def post_prepayment_invoice(
    db: Session,
    document_no: str,
    payload: SalesPrepaymentPostIn,
    *,
    user_id: str,
) -> SalesPrepaymentPostOut:
    hdr = get_sales_document(db, document_no)
    return _post_prepmt_inv(db, hdr, payload, user_id=user_id)


def post_prepayment_credit_memo(
    db: Session,
    document_no: str,
    payload: SalesPrepaymentPostIn,
    *,
    user_id: str,
) -> SalesPrepaymentPostOut:
    hdr = get_sales_document(db, document_no)
    return _post_prepmt_cm(db, hdr, payload, user_id=user_id)


def cancel_posted_invoice(
    db: Session,
    invoice_no: str,
    payload: CancelPostedSalesInvoiceIn,
    *,
    user_id: str,
) -> CancelPostedSalesInvoiceOut:
    return cancel_or_correct_posted_sales_invoice(
        db, invoice_no, payload, create_correction_draft=False, user_id=user_id
    )


def correct_posted_invoice(
    db: Session,
    invoice_no: str,
    payload: CancelPostedSalesInvoiceIn,
    *,
    user_id: str,
) -> CancelPostedSalesInvoiceOut:
    return cancel_or_correct_posted_sales_invoice(
        db, invoice_no, payload, create_correction_draft=True, user_id=user_id
    )
