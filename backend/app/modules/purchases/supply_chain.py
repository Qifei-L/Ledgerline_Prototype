"""采购供应链能力：框架协议下推（Blanket Order → Make Order）、批量合并开票（Combine Receipts）与单据实时统计（Statistics）。"""

from __future__ import annotations

from collections import defaultdict
from datetime import date
from decimal import Decimal

from sqlalchemy import func, select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, ValidationError
from app.modules.payables import get_vendor_dto
from app.modules.purchases.models import (
    PostedPurchaseReceiptHeader,
    PostedPurchaseReceiptLine,
    PurchaseDocStatus,
    PurchaseDocType,
    PurchaseHeader,
    PurchaseLine,
    PurchaseLineType,
)
from app.modules.purchases.posting.buffer import get_lcy_step, round_lcy
from app.modules.purchases.posting.pipeline import execute_purchase_posting
from app.modules.purchases.schemas import (
    CombineReceiptsIn,
    CombineReceiptsOut,
    MakeOrderFromBlanketIn,
    PurchaseDocumentOut,
    PurchasePostIn,
    PurchaseStatisticsOut,
)
from app.modules.tax import AllocationDirection, WhtDirection, prepare_trade_vat_to_buffer, prepare_trade_wht_to_buffer


def _next_doc_no(db: Session, prefix: str, ref_date: date) -> str:
    cnt = int(db.execute(select(func.count(PurchaseHeader.id))).scalar_one() or 0) + 1
    return f"{prefix}-{ref_date.strftime('%Y%m%d')}-{cnt:04d}"


def make_order_from_blanket(
    db: Session,
    blanket: PurchaseHeader,
    payload: MakeOrderFromBlanketIn,
    *,
    user_id: str,
) -> PurchaseHeader:
    """BC 风格框架协议采购单分批下推正式采购订单（Blanket Order → Make Order）。"""
    if blanket.document_type != PurchaseDocType.BLANKET_ORDER.value:
        raise ValidationError(f"单据 {blanket.document_no} 不是框架协议采购单（blanket_order）")
    if blanket.status in (PurchaseDocStatus.POSTED.value, PurchaseDocStatus.VOIDED.value):
        raise ConflictError(f"框架协议 {blanket.document_no} 状态为 {blanket.status}，无法继续下推")

    step = get_lcy_step(db)
    odate = payload.order_date or blanket.order_date
    pdate = payload.posting_date or odate
    overrides = payload.qty_overrides or {}

    new_lines: list[PurchaseLine] = []
    subtotal = Decimal("0")
    next_ln = 1
    for bln in blanket.lines:
        rem = Decimal(bln.quantity) - Decimal(bln.quantity_ordered or 0)
        if rem <= 0:
            continue
        call_qty = Decimal(overrides[bln.line_no]) if bln.line_no in overrides else rem
        if call_qty <= 0:
            continue
        if call_qty > rem:
            raise ValidationError(
                f"框架协议行 #{bln.line_no} 下推数量 {call_qty} 超过剩余协议额度 {rem}"
            )
        gross = round_lcy(call_qty * Decimal(bln.unit_cost), step)
        disc_pct = Decimal(bln.line_discount_pct or 0)
        disc_amt = round_lcy(gross * disc_pct / Decimal("100"), step) if disc_pct > 0 else Decimal("0")
        line_amt = gross - disc_amt
        subtotal += line_amt

        new_lines.append(
            PurchaseLine(
                line_no=next_ln,
                line_type=bln.line_type,
                item_code=bln.item_code,
                fa_code=bln.fa_code,
                gl_account_id=bln.gl_account_id,
                location_code=bln.location_code,
                uom_code=bln.uom_code,
                description=bln.description,
                quantity=call_qty,
                unit_cost=Decimal(bln.unit_cost),
                line_discount_pct=disc_pct,
                line_discount_amount_lcy=disc_amt,
                line_amount=line_amt,
                vat_prod_group_code=bln.vat_prod_group_code,
                blanket_order_no=blanket.document_no,
                blanket_order_line_no=bln.line_no,
            )
        )
        bln.quantity_ordered = Decimal(bln.quantity_ordered or 0) + call_qty
        next_ln += 1

    if not new_lines:
        raise ValidationError(f"框架协议 {blanket.document_no} 没有可下推的剩余数量")

    order_no = _next_doc_no(db, "PO", odate)
    order_hdr = PurchaseHeader(
        document_type=PurchaseDocType.ORDER.value,
        document_no=order_no,
        vendor_code=blanket.vendor_code,
        order_date=odate,
        posting_date=pdate,
        due_date=blanket.due_date,
        currency_code=blanket.currency_code,
        vat_bus_group_code=blanket.vat_bus_group_code,
        prices_include_vat=blanket.prices_include_vat,
        invoice_discount_pct=Decimal(blanket.invoice_discount_pct or 0),
        wht_tax_type_code=blanket.wht_tax_type_code,
        prepayment_pct=Decimal(blanket.prepayment_pct or 0),
        over_receipt_tolerance_pct=Decimal(blanket.over_receipt_tolerance_pct or 0),
        blanket_order_no=blanket.document_no,
        status=PurchaseDocStatus.DRAFT.value,
        description=f"Call-off from Blanket {blanket.document_no}",
        subtotal_lcy=subtotal,
        total_amount_lcy=subtotal,
        created_by=user_id,
    )
    order_hdr.lines = new_lines
    db.add(order_hdr)

    all_called_off = all(Decimal(ln.quantity_ordered or 0) >= Decimal(ln.quantity) for ln in blanket.lines)
    blanket.status = (
        PurchaseDocStatus.POSTED.value if all_called_off else PurchaseDocStatus.PARTIALLY_POSTED.value
    )
    db.flush()
    db.refresh(order_hdr)
    return order_hdr


def combine_receipts_to_invoices(
    db: Session,
    payload: CombineReceiptsIn,
    *,
    user_id: str,
) -> CombineReceiptsOut:
    """
    BC Report 499 风格批量合并收货单开票（Combine Receipts Batch）：
    按供应商自动聚合所有未开票收货行，为每个供应商生成一张合并采购发票草稿（可选 auto_post=True 直接过账）。
    """
    stmt = select(PostedPurchaseReceiptHeader).order_by(PostedPurchaseReceiptHeader.id)
    if payload.vendor_code:
        stmt = stmt.where(PostedPurchaseReceiptHeader.vendor_code == payload.vendor_code.strip().upper())
    if payload.receipt_nos:
        norm_nos = [r.strip().upper() for r in payload.receipt_nos]
        stmt = stmt.where(PostedPurchaseReceiptHeader.receipt_no.in_(norm_nos))
    receipts = list(db.execute(stmt).scalars().all())

    by_vendor: dict[str, list[tuple[PostedPurchaseReceiptHeader, PostedPurchaseReceiptLine, Decimal]]] = defaultdict(list)
    for rcpt in receipts:
        for rln in rcpt.lines:
            if rln.is_correction or rln.undone:
                continue
            rem = Decimal(rln.quantity) - Decimal(rln.quantity_invoiced)
            if rem > 0:
                by_vendor[rcpt.vendor_code].append((rcpt, rln, rem))

    if not by_vendor:
        raise ValidationError("没有符合条件的未开票采购收货行可供合并")

    step = get_lcy_step(db)
    created_docs: list[PurchaseDocumentOut] = []
    posted_inv_nos: list[str] = []

    for vcode, items in sorted(by_vendor.items()):
        vendor = get_vendor_dto(db, vcode)
        inv_no = _next_doc_no(db, "PI-COMB", payload.posting_date)
        hdr = PurchaseHeader(
            document_type=PurchaseDocType.INVOICE.value,
            document_no=inv_no,
            vendor_code=vcode,
            order_date=payload.posting_date,
            posting_date=payload.posting_date,
            currency_code=vendor.currency_code,
            vat_bus_group_code=vendor.vat_bus_group_code,
            status=PurchaseDocStatus.DRAFT.value,
            description=f"Combined Receipts Invoice ({len(items)} lines)",
            created_by=user_id,
        )
        subtotal = Decimal("0")
        for idx, (rcpt, rln, rem) in enumerate(items, start=1):
            amt = round_lcy(rem * Decimal(rln.unit_cost), step)
            subtotal += amt
            hdr.lines.append(
                PurchaseLine(
                    line_no=idx,
                    line_type=PurchaseLineType.ITEM.value,
                    item_code=rln.item_code,
                    location_code=rln.location_code,
                    uom_code=rln.uom_code,
                    description=rln.description or f"Receipt {rcpt.receipt_no} L{rln.line_no}",
                    quantity=rem,
                    unit_cost=Decimal(rln.unit_cost),
                    line_amount=amt,
                    vat_prod_group_code=rln.vat_prod_group_code,
                    receipt_item_entry_no=rln.item_ledger_entry_no,
                    receipt_no=rcpt.receipt_no,
                    receipt_line_no=rln.line_no,
                )
            )
        hdr.subtotal_lcy = subtotal
        hdr.total_amount_lcy = subtotal
        db.add(hdr)
        db.flush()

        if payload.auto_post:
            post_out, _ctx = execute_purchase_posting(
                db,
                hdr,
                PurchasePostIn(posting_date=payload.posting_date, receive=False, invoice=True),
                user_id=user_id,
            )
            if post_out.posted_invoice_no:
                posted_inv_nos.append(post_out.posted_invoice_no)

        db.refresh(hdr)
        created_docs.append(PurchaseDocumentOut.model_validate(hdr))

    return CombineReceiptsOut(
        created_invoice_count=len(created_docs),
        posted_invoice_nos=posted_inv_nos,
        documents=created_docs,
    )


def get_purchase_document_statistics(db: Session, hdr: PurchaseHeader) -> PurchaseStatisticsOut:
    """BC Page 403 风格采购单实时统计视图（零落库估算净额、折扣、税额、预提税与预付净应付）。"""
    step = get_lcy_step(db)
    vendor = get_vendor_dto(db, hdr.vendor_code)
    gross_before = Decimal("0")
    line_disc = Decimal("0")
    after_line_disc = Decimal("0")
    qty_ord = Decimal("0")
    qty_rec = Decimal("0")
    qty_inv = Decimal("0")

    for ln in hdr.lines:
        q = Decimal(ln.quantity)
        sign = Decimal("-1") if q < 0 else Decimal("1")
        g = round_lcy(abs(q) * Decimal(ln.unit_cost), step)
        dp = Decimal(ln.line_discount_pct or 0)
        d = round_lcy(g * dp / Decimal("100"), step) if dp > 0 else Decimal("0")
        gross_before += g * sign
        line_disc += d * sign
        after_line_disc += (g - d) * sign
        qty_ord += q
        qty_rec += Decimal(ln.quantity_received or 0)
        qty_inv += Decimal(ln.quantity_invoiced or 0)

    inv_disc = Decimal("0")
    if after_line_disc > 0:
        if Decimal(hdr.invoice_discount_amount_lcy or 0) > 0:
            inv_disc = min(round_lcy(Decimal(hdr.invoice_discount_amount_lcy), step), after_line_disc)
        elif Decimal(hdr.invoice_discount_pct or 0) > 0:
            inv_disc = round_lcy(after_line_disc * Decimal(hdr.invoice_discount_pct) / Decimal("100"), step)

    net_base = after_line_disc - inv_disc
    est_vat = Decimal("0")
    est_non_ded = Decimal("0")
    est_gross = Decimal("0")
    for ln in hdr.lines:
        q = Decimal(ln.quantity)
        sign_int = -1 if q < 0 else 1
        sign_dec = Decimal(sign_int)
        ln_net = Decimal(ln.line_amount)
        if inv_disc > 0 and after_line_disc > 0 and ln_net > 0:
            ln_net = ln_net - round_lcy(inv_disc * ln_net / after_line_disc, step)
        if hdr.vat_bus_group_code and ln.vat_prod_group_code:
            vr = prepare_trade_vat_to_buffer(
                db,
                direction=AllocationDirection.PURCHASE,
                posting_date=hdr.posting_date,
                document_type="purchase_invoice",
                document_no=hdr.document_no,
                bus_group_code=hdr.vat_bus_group_code,
                prod_group_code=ln.vat_prod_group_code,
                amount=abs(ln_net),
                quantity=abs(q),
                prices_include_vat=hdr.prices_include_vat,
                sign_multiplier=sign_int,
                counterparty_type="vendor",
                counterparty_no=vendor.code,
                counterparty_name=vendor.name,
                counterparty_tin=vendor.tax_id,
                description="Stats",
                dimension_set_id=None,
                source_code="PURCH",
            )
            est_vat += vr.deductible_tax_lcy * sign_dec
            est_non_ded += vr.non_deductible_amount_lcy * sign_dec
            est_gross += vr.gross_amount_lcy * sign_dec
        else:
            est_gross += ln_net

    est_wht = Decimal("0")
    if hdr.wht_tax_type_code and net_base > 0:
        wr = prepare_trade_wht_to_buffer(
            db,
            tax_type_code=hdr.wht_tax_type_code,
            direction=WhtDirection.PAYABLE,
            posting_date=hdr.posting_date,
            document_type="purchase_invoice",
            document_no=hdr.document_no,
            taxable_base_lcy=net_base,
            sign_multiplier=1,
            counterparty_no=vendor.code,
            counterparty_name=vendor.name,
            counterparty_tin=vendor.tax_id,
            description="Stats WHT",
            dimension_set_id=None,
            source_code="PURCH",
        )
        est_wht = wr.wht_amount_lcy

    rem_prepmt = Decimal(hdr.prepayment_invoiced_lcy or 0) - Decimal(hdr.prepayment_deducted_lcy or 0)
    return PurchaseStatisticsOut(
        document_no=hdr.document_no,
        document_type=hdr.document_type,
        status=hdr.status,
        line_count=len(hdr.lines),
        qty_ordered=qty_ord,
        qty_received=qty_rec,
        qty_invoiced=qty_inv,
        subtotal_before_discount_lcy=round_lcy(gross_before, step),
        line_discount_lcy=round_lcy(line_disc, step),
        invoice_discount_lcy=round_lcy(inv_disc, step),
        net_excl_vat_lcy=round_lcy(net_base, step),
        estimated_vat_lcy=round_lcy(est_vat, step),
        estimated_non_deductible_vat_lcy=round_lcy(est_non_ded, step),
        estimated_wht_lcy=round_lcy(est_wht, step),
        total_incl_vat_lcy=round_lcy(est_gross, step),
        prepayment_invoiced_lcy=Decimal(hdr.prepayment_invoiced_lcy or 0),
        prepayment_deducted_lcy=Decimal(hdr.prepayment_deducted_lcy or 0),
        estimated_net_payable_lcy=round_lcy(est_gross - est_wht - max(Decimal("0"), rem_prepmt), step),
    )
