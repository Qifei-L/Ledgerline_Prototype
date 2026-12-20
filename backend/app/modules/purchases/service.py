"""采购单据 CRUD、生命周期管理（Release/Reopen/Void/Quote转Order）、Get Receipt Lines 与已过账归档查询。"""

from __future__ import annotations

from app.modules.purchases.pricing import (
    PurchaseInvoiceDiscount,
    PurchaseLineDiscount,
    PurchasePrice,
    calculate_purchase_invoice_discount,
    create_purchase_invoice_discount,
    create_purchase_line_discount,
    create_purchase_price,
    list_purchase_prices,
    resolve_best_purchase_price,
)
from app.modules.purchases.supply_chain import (
    combine_receipts_to_invoices,
    get_purchase_document_statistics,
    make_order_from_blanket,
)

from app.modules.purchases.posting import (
    cancel_or_correct_posted_purchase_invoice,
    post_purchase_prepayment_credit_memo as _post_prepmt_cm,
    post_purchase_prepayment_invoice as _post_prepmt_inv,
)

from datetime import date
from decimal import Decimal

from sqlalchemy import func, select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, NotFoundError, ValidationError
from app.modules.assets import get_asset_dto
from app.modules.gl import get_account
from app.modules.inventory import get_item_dto
from app.modules.payables import get_vendor_dto
from app.modules.purchases.models import (
    PostedPurchaseCrMemoHeader,
    PostedPurchaseInvoiceHeader,
    PostedPurchaseReceiptHeader,
    PostedPurchaseReceiptLine,
    PurchaseDocStatus,
    PurchaseDocType,
    PurchaseHeader,
    PurchaseLine,
    PurchaseLineType,
)
from app.modules.purchases.posting import (
    execute_purchase_posting,
    preview_purchase_posting as _preview_posting,
    undo_purchase_receipt,
)
from app.modules.purchases.posting.buffer import get_lcy_step, round_lcy
from app.modules.purchases.schemas import (
    GetReceiptLinesIn,
    PurchaseDocumentCreate,
    PurchaseDocumentUpdate,
    PurchaseLineCreate,
    PurchasePostIn,
    PurchasePostOut,
    PurchasePreviewOut,
    UndoReceiptIn,
    UndoReceiptOut,
)


def _next_doc_no(db: Session, doc_type: PurchaseDocType, ref_date: date) -> str:
    prefix = {
        "quote": "PQ",
        "order": "PO",
        "invoice": "PI",
        "credit_memo": "PCM",
        "return_order": "PRO",
        "blanket_order": "PBO",
    }[doc_type.value]
    cnt = int(db.execute(select(func.count(PurchaseHeader.id))).scalar_one() or 0) + 1
    return f"{prefix}-{ref_date.strftime('%Y%m%d')}-{cnt:04d}"


def _build_purchase_lines(
    db: Session,
    lines_in: list[PurchaseLineCreate],
    *,
    lcy_step: Decimal,
    start_line_no: int = 10000,
    vendor_code: str | None = None,
    as_of_date: date | None = None,
    auto_price: bool = False,
) -> tuple[list[PurchaseLine], Decimal]:
    rows: list[PurchaseLine] = []
    subtotal = Decimal("0")
    for idx, ln in enumerate(lines_in):
        line_no = start_line_no + idx * 10000
        vat_prod = ln.vat_prod_group_code.strip().upper() if ln.vat_prod_group_code else None
        desc = ln.description.strip()

        item_code: str | None = None
        fa_code: str | None = None
        gl_acct_id: int | None = None

        if ln.line_type == PurchaseLineType.ITEM:
            if not ln.item_code:
                raise ValidationError(f"采购行 #{line_no} 类型为 item，必须指定 item_code")
            item = get_item_dto(db, ln.item_code)
            if not ln.location_code:
                raise ValidationError(f"采购行 #{line_no} 物料 {item.code} 必须指定收货仓库 location_code")
            vat_prod = vat_prod or item.vat_prod_group_code
            desc = desc or item.name
            item_code = item.code
        elif ln.line_type == PurchaseLineType.FIXED_ASSET:
            if not ln.fa_code:
                raise ValidationError(f"采购行 #{line_no} 类型为 fixed_asset，必须指定 fa_code")
            fa = get_asset_dto(db, ln.fa_code)
            desc = desc or fa.name
            fa_code = fa.code
        elif ln.line_type == PurchaseLineType.ITEM_CHARGE:
            if ln.applies_to_item_entry_no is None:
                raise ValidationError(
                    f"采购行 #{line_no} 类型为 item_charge，必须指定 applies_to_item_entry_no"
                )
            desc = desc or "Item Charge"
        else:
            if ln.gl_account_id is None:
                raise ValidationError(f"采购行 #{line_no} 类型为 gl_account，必须指定 gl_account_id")
            get_account(db, ln.gl_account_id)
            gl_acct_id = ln.gl_account_id

        eff_cost = Decimal(ln.unit_cost)
        disc_pct = Decimal(ln.line_discount_pct or 0)
        if auto_price and item_code and vendor_code and as_of_date:
            best_cost, best_disc = resolve_best_purchase_price(
                db,
                vendor_code=vendor_code,
                item_code=item_code,
                quantity=Decimal(ln.quantity),
                as_of_date=as_of_date,
                uom_code=ln.uom_code,
            )
            if best_cost is not None and eff_cost == 0:
                eff_cost = best_cost
            if best_disc > 0 and disc_pct == 0:
                disc_pct = best_disc

        gross = round_lcy(Decimal(ln.quantity) * eff_cost, lcy_step)
        disc_amt = round_lcy(gross * disc_pct / Decimal("100"), lcy_step) if disc_pct > 0 else Decimal("0")
        line_amt = gross - disc_amt
        subtotal += line_amt

        rows.append(
            PurchaseLine(
                line_no=line_no,
                line_type=ln.line_type.value,
                item_code=item_code,
                fa_code=fa_code,
                gl_account_id=gl_acct_id,
                location_code=ln.location_code.strip().upper() if ln.location_code else None,
                uom_code=ln.uom_code.strip().upper() if ln.uom_code else None,
                description=desc,
                quantity=ln.quantity,
                unit_cost=eff_cost,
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


# ---------------------------------------------------------------------------
# Working Document CRUD & Lifecycle
# ---------------------------------------------------------------------------


def list_purchase_documents(
    db: Session,
    *,
    document_type: PurchaseDocType | None = None,
    vendor_code: str | None = None,
    status: PurchaseDocStatus | None = None,
) -> list[PurchaseHeader]:
    stmt = select(PurchaseHeader).order_by(PurchaseHeader.id.desc())
    if document_type:
        stmt = stmt.where(PurchaseHeader.document_type == document_type.value)
    if vendor_code:
        stmt = stmt.where(PurchaseHeader.vendor_code == vendor_code.strip().upper())
    if status:
        stmt = stmt.where(PurchaseHeader.status == status.value)
    return list(db.execute(stmt).scalars().all())


def get_purchase_document(db: Session, document_no: str) -> PurchaseHeader:
    row = db.execute(
        select(PurchaseHeader).where(PurchaseHeader.document_no == document_no.strip().upper())
    ).scalars().first()
    if row is None:
        raise NotFoundError(f"采购单据不存在: {document_no}")
    return row


def create_purchase_document(
    db: Session,
    payload: PurchaseDocumentCreate,
    *,
    user_id: str,
) -> PurchaseHeader:
    vendor = get_vendor_dto(db, payload.vendor_code)
    if vendor.blocked:
        raise ConflictError(f"供应商 {vendor.code} 已停用/锁定")

    pdate = payload.posting_date or payload.order_date
    doc_no = (payload.document_no or _next_doc_no(db, payload.document_type, pdate)).strip().upper()
    dup = db.execute(select(PurchaseHeader.id).where(PurchaseHeader.document_no == doc_no)).first()
    if dup is not None:
        raise ConflictError(f"采购单号已存在: {doc_no}")

    lcy_step = get_lcy_step(db)
    vat_bus = payload.vat_bus_group_code.strip().upper() if payload.vat_bus_group_code else vendor.vat_bus_group_code

    hdr = PurchaseHeader(
        document_type=payload.document_type.value,
        document_no=doc_no,
        vendor_code=vendor.code,
        vendor_invoice_no=payload.vendor_invoice_no.strip(),
        order_date=payload.order_date,
        posting_date=pdate,
        due_date=payload.due_date,
        currency_code=vendor.currency_code,
        vat_bus_group_code=vat_bus,
        prices_include_vat=payload.prices_include_vat,
        invoice_discount_pct=payload.invoice_discount_pct,
        invoice_discount_amount_lcy=payload.invoice_discount_amount_lcy,
        wht_tax_type_code=payload.wht_tax_type_code.strip().upper() if payload.wht_tax_type_code else None,
        applies_to_doc_no=payload.applies_to_doc_no.strip() if payload.applies_to_doc_no else None,
        prepayment_pct=payload.prepayment_pct,
        over_receipt_tolerance_pct=payload.over_receipt_tolerance_pct,
        status=PurchaseDocStatus.DRAFT.value,
        description=payload.description.strip(),
        created_by=user_id,
    )
    db.add(hdr)
    db.flush()

    lines, subtotal = _build_purchase_lines(
        db,
        payload.lines,
        lcy_step=lcy_step,
        vendor_code=vendor.code,
        as_of_date=payload.order_date,
        auto_price=payload.auto_price,
    )
    hdr.lines.extend(lines)
    hdr.subtotal_lcy = subtotal
    hdr.total_amount_lcy = subtotal
    db.flush()
    db.refresh(hdr)
    return hdr


def update_purchase_document(
    db: Session,
    document_no: str,
    payload: PurchaseDocumentUpdate,
) -> PurchaseHeader:
    hdr = get_purchase_document(db, document_no)
    if hdr.status != PurchaseDocStatus.DRAFT.value:
        raise ConflictError(f"采购单 {hdr.document_no} 当前状态为 {hdr.status}，仅草稿状态允许修改（请先 Reopen）")

    if payload.vendor_invoice_no is not None:
        hdr.vendor_invoice_no = payload.vendor_invoice_no.strip()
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
    if payload.wht_tax_type_code is not None:
        hdr.wht_tax_type_code = payload.wht_tax_type_code.strip().upper() or None
    if payload.applies_to_doc_no is not None:
        hdr.applies_to_doc_no = payload.applies_to_doc_no.strip() or None
    if payload.prepayment_pct is not None:
        hdr.prepayment_pct = payload.prepayment_pct
    if payload.over_receipt_tolerance_pct is not None:
        hdr.over_receipt_tolerance_pct = payload.over_receipt_tolerance_pct
    if payload.description is not None:
        hdr.description = payload.description.strip()

    if payload.lines is not None:
        if not payload.lines:
            raise ValidationError("明细行不能为空")
        lcy_step = get_lcy_step(db)
        hdr.lines.clear()
        db.flush()
        new_lines, subtotal = _build_purchase_lines(db, payload.lines, lcy_step=lcy_step)
        hdr.lines.extend(new_lines)
        hdr.subtotal_lcy = subtotal
        hdr.total_amount_lcy = subtotal

    db.flush()
    db.refresh(hdr)
    return hdr


def release_purchase_document(db: Session, document_no: str) -> PurchaseHeader:
    hdr = get_purchase_document(db, document_no)
    if hdr.status != PurchaseDocStatus.DRAFT.value:
        raise ConflictError(f"仅草稿状态采购单允许下达（Release），当前状态: {hdr.status}")
    if not hdr.lines:
        raise ValidationError("无明细行的采购单不能下达")
    hdr.status = PurchaseDocStatus.RELEASED.value
    db.flush()
    db.refresh(hdr)
    return hdr


def reopen_purchase_document(db: Session, document_no: str) -> PurchaseHeader:
    hdr = get_purchase_document(db, document_no)
    if hdr.status != PurchaseDocStatus.RELEASED.value:
        raise ConflictError(f"仅已下达（released）且未过账单据允许重新打开，当前状态: {hdr.status}")
    hdr.status = PurchaseDocStatus.DRAFT.value
    db.flush()
    db.refresh(hdr)
    return hdr


def void_purchase_document(db: Session, document_no: str) -> PurchaseHeader:
    hdr = get_purchase_document(db, document_no)
    if hdr.status in (PurchaseDocStatus.PARTIALLY_POSTED.value, PurchaseDocStatus.POSTED.value):
        raise ConflictError(f"采购单 {hdr.document_no} 已有过账记录，禁止直接作废（请使用撤销收货或贷项通知单）")
    hdr.status = PurchaseDocStatus.VOIDED.value
    db.flush()
    db.refresh(hdr)
    return hdr


def convert_quote_to_order(
    db: Session,
    quote_no: str,
    *,
    user_id: str,
) -> PurchaseHeader:
    """将采购报价单（Quote）一键转换为正式采购订单（Order）。"""
    q = get_purchase_document(db, quote_no)
    if q.document_type != PurchaseDocType.QUOTE.value:
        raise ValidationError(f"单据 {q.document_no} 类型为 {q.document_type}，非报价单")
    if q.status == PurchaseDocStatus.VOIDED.value:
        raise ConflictError(f"报价单 {q.document_no} 已作废，无法转单")

    order_no = _next_doc_no(db, PurchaseDocType.ORDER, q.posting_date)
    order = PurchaseHeader(
        document_type=PurchaseDocType.ORDER.value,
        document_no=order_no,
        vendor_code=q.vendor_code,
        vendor_invoice_no=q.vendor_invoice_no,
        order_date=q.order_date,
        posting_date=q.posting_date,
        due_date=q.due_date,
        currency_code=q.currency_code,
        vat_bus_group_code=q.vat_bus_group_code,
        prices_include_vat=q.prices_include_vat,
        invoice_discount_pct=q.invoice_discount_pct,
        invoice_discount_amount_lcy=q.invoice_discount_amount_lcy,
        wht_tax_type_code=q.wht_tax_type_code,
        status=PurchaseDocStatus.DRAFT.value,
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
            PurchaseLine(
                line_no=ln.line_no,
                line_type=ln.line_type,
                item_code=ln.item_code,
                fa_code=ln.fa_code,
                gl_account_id=ln.gl_account_id,
                location_code=ln.location_code,
                uom_code=ln.uom_code,
                description=ln.description,
                quantity=ln.quantity,
                unit_cost=ln.unit_cost,
                line_discount_pct=ln.line_discount_pct,
                line_discount_amount_lcy=ln.line_discount_amount_lcy,
                line_amount=ln.line_amount,
                vat_prod_group_code=ln.vat_prod_group_code,
                lot_no=ln.lot_no,
                serial_no=ln.serial_no,
                applies_to_item_entry_no=ln.applies_to_item_entry_no,
            )
        )
    q.status = PurchaseDocStatus.POSTED.value
    db.flush()
    db.refresh(order)
    return order


def get_receipt_lines_into_invoice(
    db: Session,
    invoice_doc_no: str,
    payload: GetReceiptLinesIn,
) -> PurchaseHeader:
    """
    BC 风格 Get Receipt Lines（多张收货单合并开一张汇总发票）：
    将一张或多张已过账采购收货单中尚未开票的收货行拉入指定的草稿采购发票中。
    """
    inv = get_purchase_document(db, invoice_doc_no)
    if inv.document_type != PurchaseDocType.INVOICE.value:
        raise ValidationError("仅采购发票（invoice）支持拉取收货单行（Get Receipt Lines）")
    if inv.status != PurchaseDocStatus.DRAFT.value:
        raise ConflictError(f"发票 {inv.document_no} 状态为 {inv.status}，仅草稿状态允许拉取收货行")

    lcy_step = get_lcy_step(db)
    next_line_no = max((ln.line_no for ln in inv.lines), default=0) + 10000
    added = 0

    for rno in payload.receipt_nos:
        rcpt = get_posted_receipt(db, rno)
        if rcpt.vendor_code != inv.vendor_code:
            raise ValidationError(
                f"收货单 {rcpt.receipt_no} 供应商 ({rcpt.vendor_code}) 与发票供应商 ({inv.vendor_code}) 不一致"
            )
        for rln in rcpt.lines:
            if rln.is_correction or rln.undone:
                continue
            rem_qty = Decimal(rln.quantity) - Decimal(rln.quantity_invoiced)
            if rem_qty <= 0:
                continue
            line_amt = round_lcy(rem_qty * Decimal(rln.unit_cost), lcy_step)
            inv.lines.append(
                PurchaseLine(
                    line_no=next_line_no,
                    line_type=PurchaseLineType.ITEM.value,
                    item_code=rln.item_code,
                    location_code=rln.location_code,
                    uom_code=rln.uom_code,
                    description=rln.description or f"From {rcpt.receipt_no} L{rln.line_no}",
                    quantity=rem_qty,
                    unit_cost=rln.unit_cost,
                    line_amount=line_amt,
                    vat_prod_group_code=rln.vat_prod_group_code,
                    quantity_received=rem_qty,
                    quantity_invoiced=Decimal("0"),
                    receipt_item_entry_no=rln.item_ledger_entry_no,
                    receipt_no=rcpt.receipt_no,
                    receipt_line_no=rln.line_no,
                )
            )
            inv.subtotal_lcy = Decimal(inv.subtotal_lcy) + line_amt
            inv.total_amount_lcy = Decimal(inv.total_amount_lcy) + line_amt
            next_line_no += 10000
            added += 1

    if added == 0:
        raise ValidationError("指定的收货单中没有可拉取的未开票收货行")

    db.flush()
    db.refresh(inv)
    return inv


# ---------------------------------------------------------------------------
# Posting Facades (delegate to purchases/posting/ 7-stage pipeline)
# ---------------------------------------------------------------------------


def post_purchase_document(
    db: Session,
    document_no: str,
    payload: PurchasePostIn,
    *,
    user_id: str,
) -> PurchasePostOut:
    hdr = get_purchase_document(db, document_no)
    out, _ctx = execute_purchase_posting(db, hdr, payload, user_id=user_id)
    return out


def preview_purchase_posting(
    db: Session,
    document_no: str,
    payload: PurchasePostIn,
    *,
    user_id: str,
) -> PurchasePreviewOut:
    hdr = get_purchase_document(db, document_no)
    return _preview_posting(db, hdr, payload, user_id=user_id)


def undo_receipt(
    db: Session,
    receipt_no: str,
    payload: UndoReceiptIn,
    *,
    user_id: str,
) -> UndoReceiptOut:
    return undo_purchase_receipt(db, receipt_no, payload, user_id=user_id)


# ---------------------------------------------------------------------------
# Posted Document Archive Queries
# ---------------------------------------------------------------------------


def list_posted_receipts(db: Session, *, vendor_code: str | None = None) -> list[PostedPurchaseReceiptHeader]:
    stmt = select(PostedPurchaseReceiptHeader).order_by(PostedPurchaseReceiptHeader.id.desc())
    if vendor_code:
        stmt = stmt.where(PostedPurchaseReceiptHeader.vendor_code == vendor_code.strip().upper())
    return list(db.execute(stmt).scalars().all())


def get_posted_receipt(db: Session, receipt_no: str) -> PostedPurchaseReceiptHeader:
    row = db.execute(
        select(PostedPurchaseReceiptHeader).where(
            PostedPurchaseReceiptHeader.receipt_no == receipt_no.strip().upper()
        )
    ).scalars().first()
    if row is None:
        raise NotFoundError(f"已过账采购收货单不存在: {receipt_no}")
    return row


def list_posted_invoices(db: Session, *, vendor_code: str | None = None) -> list[PostedPurchaseInvoiceHeader]:
    stmt = select(PostedPurchaseInvoiceHeader).order_by(PostedPurchaseInvoiceHeader.id.desc())
    if vendor_code:
        stmt = stmt.where(PostedPurchaseInvoiceHeader.vendor_code == vendor_code.strip().upper())
    return list(db.execute(stmt).scalars().all())


def get_posted_invoice(db: Session, invoice_no: str) -> PostedPurchaseInvoiceHeader:
    row = db.execute(
        select(PostedPurchaseInvoiceHeader).where(
            PostedPurchaseInvoiceHeader.invoice_no == invoice_no.strip().upper()
        )
    ).scalars().first()
    if row is None:
        raise NotFoundError(f"已过账采购发票不存在: {invoice_no}")
    return row


def list_posted_credit_memos(db: Session, *, vendor_code: str | None = None) -> list[PostedPurchaseCrMemoHeader]:
    stmt = select(PostedPurchaseCrMemoHeader).order_by(PostedPurchaseCrMemoHeader.id.desc())
    if vendor_code:
        stmt = stmt.where(PostedPurchaseCrMemoHeader.vendor_code == vendor_code.strip().upper())
    return list(db.execute(stmt).scalars().all())


def get_posted_credit_memo(db: Session, cm_no: str) -> PostedPurchaseCrMemoHeader:
    row = db.execute(
        select(PostedPurchaseCrMemoHeader).where(
            PostedPurchaseCrMemoHeader.credit_memo_no == cm_no.strip().upper()
        )
    ).scalars().first()
    if row is None:
        raise NotFoundError(f"已过账采购贷项通知单不存在: {cm_no}")
    return row


# ---------------------------------------------------------------------------
# P0 Financial Closure Operations (Copy Document / Prepayment / Cancel & Correct)
# ---------------------------------------------------------------------------


def copy_purchase_document(
    db: Session,
    payload: PurchaseCopyDocumentIn,
    *,
    user_id: str,
) -> PurchaseHeader:
    src_no = payload.source_document_no.strip()
    lines_in: list[PurchaseLineCreate] = []
    vendor_code: str
    order_date = payload.order_date
    posting_date = payload.posting_date
    vat_bus: str | None = None
    prices_inc = False
    inv_disc_pct = Decimal("0")
    inv_disc_amt = Decimal("0")
    wht_code: str | None = None
    desc = f"Copied from {payload.source_type} {src_no}"

    if payload.source_type == "draft":
        src = get_purchase_document(db, src_no)
        vendor_code = payload.vendor_code or src.vendor_code
        order_date = order_date or src.order_date
        posting_date = posting_date or src.posting_date
        if payload.include_header:
            vat_bus = src.vat_bus_group_code
            prices_inc = src.prices_include_vat
            inv_disc_pct = Decimal(src.invoice_discount_pct or 0)
            inv_disc_amt = Decimal(src.invoice_discount_amount_lcy or 0)
            wht_code = src.wht_tax_type_code
        for ln in src.lines:
            lines_in.append(
                PurchaseLineCreate(
                    line_type=PurchaseLineType(ln.line_type),
                    item_code=ln.item_code,
                    fa_code=ln.fa_code,
                    gl_account_id=ln.gl_account_id,
                    location_code=ln.location_code,
                    uom_code=ln.uom_code,
                    description=ln.description,
                    quantity=Decimal(ln.quantity),
                    unit_cost=Decimal(ln.unit_cost),
                    line_discount_pct=Decimal(ln.line_discount_pct or 0),
                    vat_prod_group_code=ln.vat_prod_group_code,
                    applies_to_item_entry_no=ln.applies_to_item_entry_no,
                )
            )
    elif payload.source_type == "posted_invoice":
        src = get_posted_invoice(db, src_no)
        vendor_code = payload.vendor_code or src.vendor_code
        order_date = order_date or src.posting_date
        posting_date = posting_date or src.posting_date
        if payload.include_header:
            vat_bus = src.vat_bus_group_code
            prices_inc = src.prices_include_vat
            inv_disc_amt = Decimal(src.invoice_discount_lcy or 0)
            wht_code = src.wht_tax_type_code
        for ln in src.lines:
            lines_in.append(
                PurchaseLineCreate(
                    line_type=PurchaseLineType(ln.line_type),
                    item_code=ln.item_code,
                    fa_code=ln.fa_code,
                    gl_account_id=ln.gl_account_id,
                    location_code=ln.location_code,
                    description=ln.description,
                    quantity=Decimal(ln.quantity),
                    unit_cost=Decimal(ln.unit_cost),
                    line_discount_pct=Decimal(ln.line_discount_pct or 0),
                    vat_prod_group_code=ln.vat_prod_group_code,
                )
            )
    elif payload.source_type == "posted_credit_memo":
        src = get_posted_credit_memo(db, src_no)
        vendor_code = payload.vendor_code or src.vendor_code
        order_date = order_date or src.posting_date
        posting_date = posting_date or src.posting_date
        for ln in src.lines:
            lines_in.append(
                PurchaseLineCreate(
                    line_type=PurchaseLineType(ln.line_type),
                    item_code=ln.item_code,
                    fa_code=ln.fa_code,
                    gl_account_id=ln.gl_account_id,
                    location_code=ln.location_code,
                    description=ln.description,
                    quantity=Decimal(ln.quantity),
                    unit_cost=Decimal(ln.unit_cost),
                )
            )
    else:  # posted_receipt
        src = get_posted_receipt(db, src_no)
        vendor_code = payload.vendor_code or src.vendor_code
        order_date = order_date or src.posting_date
        posting_date = posting_date or src.posting_date
        for ln in src.lines:
            if ln.is_correction or ln.undone:
                continue
            lines_in.append(
                PurchaseLineCreate(
                    line_type=PurchaseLineType.ITEM,
                    item_code=ln.item_code,
                    location_code=ln.location_code,
                    uom_code=ln.uom_code,
                    description=ln.description,
                    quantity=Decimal(ln.quantity),
                    unit_cost=Decimal(ln.unit_cost),
                    vat_prod_group_code=ln.vat_prod_group_code,
                )
            )

    if not lines_in:
        raise ValidationError(f"来源单据 {src_no} 没有可复制的明细行")

    assert order_date is not None
    return create_purchase_document(
        db,
        PurchaseDocumentCreate(
            document_type=payload.target_document_type,
            document_no=payload.target_document_no,
            vendor_code=vendor_code,
            order_date=order_date,
            posting_date=posting_date or order_date,
            vat_bus_group_code=vat_bus,
            prices_include_vat=prices_inc,
            invoice_discount_pct=inv_disc_pct,
            invoice_discount_amount_lcy=inv_disc_amt,
            wht_tax_type_code=wht_code,
            description=desc,
            lines=lines_in,
        ),
        user_id=user_id,
    )


def post_prepayment_invoice(
    db: Session,
    document_no: str,
    payload: PurchasePrepaymentPostIn,
    *,
    user_id: str,
) -> PurchasePrepaymentPostOut:
    hdr = get_purchase_document(db, document_no)
    return _post_prepmt_inv(db, hdr, payload, user_id=user_id)


def post_prepayment_credit_memo(
    db: Session,
    document_no: str,
    payload: PurchasePrepaymentPostIn,
    *,
    user_id: str,
) -> PurchasePrepaymentPostOut:
    hdr = get_purchase_document(db, document_no)
    return _post_prepmt_cm(db, hdr, payload, user_id=user_id)


def cancel_posted_invoice(
    db: Session,
    invoice_no: str,
    payload: CancelPostedPurchaseInvoiceIn,
    *,
    user_id: str,
) -> CancelPostedPurchaseInvoiceOut:
    return cancel_or_correct_posted_purchase_invoice(
        db, invoice_no, payload, create_correction_draft=False, user_id=user_id
    )


def correct_posted_invoice(
    db: Session,
    invoice_no: str,
    payload: CancelPostedPurchaseInvoiceIn,
    *,
    user_id: str,
) -> CancelPostedPurchaseInvoiceOut:
    return cancel_or_correct_posted_purchase_invoice(
        db, invoice_no, payload, create_correction_draft=True, user_id=user_id
    )
