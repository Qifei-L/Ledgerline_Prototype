"""销售供应链能力：框架协议下推（Blanket Order → Make Order）、批量合并发货开票（Combine Shipments）与单据实时统计（Statistics）。"""

from __future__ import annotations

from collections import defaultdict
from datetime import date
from decimal import Decimal

from sqlalchemy import func, select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, ValidationError
from app.modules.receivables import get_customer_dto
from app.modules.sales.models import (
    PostedSalesShipmentHeader,
    PostedSalesShipmentLine,
    SalesDocStatus,
    SalesDocType,
    SalesHeader,
    SalesLine,
    SalesLineType,
)
from app.modules.sales.posting.buffer import get_lcy_step, round_lcy
from app.modules.sales.posting.pipeline import execute_sales_posting
from app.modules.sales.schemas import (
    CombineShipmentsIn,
    CombineShipmentsOut,
    MakeSalesOrderFromBlanketIn,
    SalesDocumentOut,
    SalesPostIn,
    SalesStatisticsOut,
)
from app.modules.tax import AllocationDirection, prepare_trade_vat_to_buffer


def _next_doc_no(db: Session, prefix: str, ref_date: date) -> str:
    cnt = int(db.execute(select(func.count(SalesHeader.id))).scalar_one() or 0) + 1
    return f"{prefix}-{ref_date.strftime('%Y%m%d')}-{cnt:04d}"


def make_order_from_blanket(
    db: Session,
    blanket: SalesHeader,
    payload: MakeSalesOrderFromBlanketIn,
    *,
    user_id: str,
) -> SalesHeader:
    """BC 风格框架协议销售单分批下推正式销售订单（Blanket Order → Make Order）。"""
    if blanket.document_type != SalesDocType.BLANKET_ORDER.value:
        raise ValidationError(f"单据 {blanket.document_no} 不是框架协议销售单（blanket_order）")
    if blanket.status in (SalesDocStatus.POSTED.value, SalesDocStatus.VOIDED.value):
        raise ConflictError(f"框架协议 {blanket.document_no} 状态为 {blanket.status}，无法继续下推")

    step = get_lcy_step(db)
    odate = payload.order_date or blanket.order_date
    pdate = payload.posting_date or odate
    overrides = payload.qty_overrides or {}

    new_lines: list[SalesLine] = []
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
        gross = round_lcy(call_qty * Decimal(bln.unit_price), step)
        disc_pct = Decimal(bln.line_discount_pct or 0)
        disc_amt = round_lcy(gross * disc_pct / Decimal("100"), step) if disc_pct > 0 else Decimal("0")
        line_amt = gross - disc_amt
        subtotal += line_amt

        new_lines.append(
            SalesLine(
                line_no=next_ln,
                line_type=bln.line_type,
                item_code=bln.item_code,
                fa_code=bln.fa_code,
                gl_account_id=bln.gl_account_id,
                location_code=bln.location_code,
                uom_code=bln.uom_code,
                description=bln.description,
                quantity=call_qty,
                unit_price=Decimal(bln.unit_price),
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

    order_no = _next_doc_no(db, "SO", odate)
    order_hdr = SalesHeader(
        document_type=SalesDocType.ORDER.value,
        document_no=order_no,
        customer_code=blanket.customer_code,
        order_date=odate,
        posting_date=pdate,
        due_date=blanket.due_date,
        currency_code=blanket.currency_code,
        vat_bus_group_code=blanket.vat_bus_group_code,
        prices_include_vat=blanket.prices_include_vat,
        invoice_discount_pct=Decimal(blanket.invoice_discount_pct or 0),
        prepayment_pct=Decimal(blanket.prepayment_pct or 0),
        blanket_order_no=blanket.document_no,
        status=SalesDocStatus.DRAFT.value,
        description=f"Call-off from Blanket {blanket.document_no}",
        subtotal_lcy=subtotal,
        total_amount_lcy=subtotal,
        created_by=user_id,
    )
    order_hdr.lines = new_lines
    db.add(order_hdr)

    all_called_off = all(Decimal(ln.quantity_ordered or 0) >= Decimal(ln.quantity) for ln in blanket.lines)
    blanket.status = SalesDocStatus.POSTED.value if all_called_off else SalesDocStatus.PARTIALLY_POSTED.value
    db.flush()
    db.refresh(order_hdr)
    return order_hdr


def combine_shipments_to_invoices(
    db: Session,
    payload: CombineShipmentsIn,
    *,
    user_id: str,
) -> CombineShipmentsOut:
    """
    BC Report 295 风格批量合并发货单开票（Combine Shipments Batch）：
    按客户自动聚合所有未开票发货行，为每个客户生成一张合并销售发票草稿（可选 auto_post=True 直接过账）。
    """
    stmt = select(PostedSalesShipmentHeader).order_by(PostedSalesShipmentHeader.id)
    if payload.customer_code:
        stmt = stmt.where(PostedSalesShipmentHeader.customer_code == payload.customer_code.strip().upper())
    if payload.shipment_nos:
        norm_nos = [s.strip().upper() for s in payload.shipment_nos]
        stmt = stmt.where(PostedSalesShipmentHeader.shipment_no.in_(norm_nos))
    shipments = list(db.execute(stmt).scalars().all())

    by_customer: dict[str, list[tuple[PostedSalesShipmentHeader, PostedSalesShipmentLine, Decimal]]] = defaultdict(list)
    for ship in shipments:
        for sln in ship.lines:
            if sln.is_correction or sln.undone:
                continue
            rem = Decimal(sln.quantity) - Decimal(sln.quantity_invoiced)
            if rem > 0:
                by_customer[ship.customer_code].append((ship, sln, rem))

    if not by_customer:
        raise ValidationError("没有符合条件的未开票销售发货行可供合并")

    step = get_lcy_step(db)
    created_docs: list[SalesDocumentOut] = []
    posted_inv_nos: list[str] = []

    for ccode, items in sorted(by_customer.items()):
        customer = get_customer_dto(db, ccode)
        inv_no = _next_doc_no(db, "SI-COMB", payload.posting_date)
        hdr = SalesHeader(
            document_type=SalesDocType.INVOICE.value,
            document_no=inv_no,
            customer_code=ccode,
            order_date=payload.posting_date,
            posting_date=payload.posting_date,
            currency_code=customer.currency_code,
            vat_bus_group_code=customer.vat_bus_group_code,
            status=SalesDocStatus.DRAFT.value,
            description=f"Combined Shipments Invoice ({len(items)} lines)",
            created_by=user_id,
        )
        subtotal = Decimal("0")
        for idx, (ship, sln, rem) in enumerate(items, start=1):
            amt = round_lcy(rem * Decimal(sln.unit_price), step)
            subtotal += amt
            hdr.lines.append(
                SalesLine(
                    line_no=idx,
                    line_type=SalesLineType.ITEM.value,
                    item_code=sln.item_code,
                    location_code=sln.location_code,
                    uom_code=sln.uom_code,
                    description=sln.description or f"Shipment {ship.shipment_no} L{sln.line_no}",
                    quantity=rem,
                    unit_price=Decimal(sln.unit_price),
                    line_amount=amt,
                    vat_prod_group_code=sln.vat_prod_group_code,
                    shipment_item_entry_no=sln.item_ledger_entry_no,
                    shipment_no=ship.shipment_no,
                    shipment_line_no=sln.line_no,
                )
            )
        hdr.subtotal_lcy = subtotal
        hdr.total_amount_lcy = subtotal
        db.add(hdr)
        db.flush()

        if payload.auto_post:
            post_out, _ctx = execute_sales_posting(
                db,
                hdr,
                SalesPostIn(posting_date=payload.posting_date, ship=False, invoice=True),
                user_id=user_id,
            )
            if post_out.posted_invoice_no:
                posted_inv_nos.append(post_out.posted_invoice_no)

        db.refresh(hdr)
        created_docs.append(SalesDocumentOut.model_validate(hdr))

    return CombineShipmentsOut(
        created_invoice_count=len(created_docs),
        posted_invoice_nos=posted_inv_nos,
        documents=created_docs,
    )


def get_sales_document_statistics(db: Session, hdr: SalesHeader) -> SalesStatisticsOut:
    """BC Page 402 风格销售单实时统计视图。"""
    step = get_lcy_step(db)
    customer = get_customer_dto(db, hdr.customer_code)
    gross_before = Decimal("0")
    line_disc = Decimal("0")
    after_line_disc = Decimal("0")
    qty_ord = Decimal("0")
    qty_ship = Decimal("0")
    qty_inv = Decimal("0")

    for ln in hdr.lines:
        q = Decimal(ln.quantity)
        sign = Decimal("-1") if q < 0 else Decimal("1")
        g = round_lcy(abs(q) * Decimal(ln.unit_price), step)
        dp = Decimal(ln.line_discount_pct or 0)
        d = round_lcy(g * dp / Decimal("100"), step) if dp > 0 else Decimal("0")
        gross_before += g * sign
        line_disc += d * sign
        after_line_disc += (g - d) * sign
        qty_ord += q
        qty_ship += Decimal(ln.quantity_shipped or 0)
        qty_inv += Decimal(ln.quantity_invoiced or 0)

    inv_disc = Decimal("0")
    if after_line_disc > 0:
        if Decimal(hdr.invoice_discount_amount_lcy or 0) > 0:
            inv_disc = min(round_lcy(Decimal(hdr.invoice_discount_amount_lcy), step), after_line_disc)
        elif Decimal(hdr.invoice_discount_pct or 0) > 0:
            inv_disc = round_lcy(after_line_disc * Decimal(hdr.invoice_discount_pct) / Decimal("100"), step)

    net_base = after_line_disc - inv_disc
    est_vat = Decimal("0")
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
                direction=AllocationDirection.SALES,
                posting_date=hdr.posting_date,
                document_type="sales_invoice",
                document_no=hdr.document_no,
                bus_group_code=hdr.vat_bus_group_code,
                prod_group_code=ln.vat_prod_group_code,
                amount=abs(ln_net),
                quantity=abs(q),
                prices_include_vat=hdr.prices_include_vat,
                sign_multiplier=sign_int,
                counterparty_type="customer",
                counterparty_no=customer.code,
                counterparty_name=customer.name,
                counterparty_tin=customer.tax_id,
                description="Stats",
                dimension_set_id=None,
                source_code="SALES",
            )
            est_vat += vr.total_tax_lcy * sign_dec
            est_gross += vr.gross_amount_lcy * sign_dec
        else:
            est_gross += ln_net

    rem_prepmt = Decimal(hdr.prepayment_invoiced_lcy or 0) - Decimal(hdr.prepayment_deducted_lcy or 0)
    return SalesStatisticsOut(
        document_no=hdr.document_no,
        document_type=hdr.document_type,
        status=hdr.status,
        line_count=len(hdr.lines),
        qty_ordered=qty_ord,
        qty_shipped=qty_ship,
        qty_invoiced=qty_inv,
        subtotal_before_discount_lcy=round_lcy(gross_before, step),
        line_discount_lcy=round_lcy(line_disc, step),
        invoice_discount_lcy=round_lcy(inv_disc, step),
        net_excl_vat_lcy=round_lcy(net_base, step),
        estimated_vat_lcy=round_lcy(est_vat, step),
        total_incl_vat_lcy=round_lcy(est_gross, step),
        prepayment_invoiced_lcy=Decimal(hdr.prepayment_invoiced_lcy or 0),
        prepayment_deducted_lcy=Decimal(hdr.prepayment_deducted_lcy or 0),
        estimated_net_receivable_lcy=round_lcy(est_gross - max(Decimal("0"), rem_prepmt), step),
    )
