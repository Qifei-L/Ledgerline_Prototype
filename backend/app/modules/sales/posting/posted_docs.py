"""Stage 3：不可变已过账销售单据归档生成器（对标 BC Table 110/111, 112/113, 114/115）。"""

from __future__ import annotations

from datetime import date
from decimal import Decimal

from sqlalchemy import func, select
from sqlalchemy.orm import Session

from app.modules.sales.models import (
    PostedSalesCrMemoHeader,
    PostedSalesCrMemoLine,
    PostedSalesInvoiceHeader,
    PostedSalesInvoiceLine,
    PostedSalesShipmentHeader,
    PostedSalesShipmentLine,
    SalesLineType,
)
from app.modules.sales.posting.buffer import SalesPostingContext


def next_posted_shipment_no(db: Session, ref_date: date) -> str:
    cnt = int(db.execute(select(func.count(PostedSalesShipmentHeader.id))).scalar_one() or 0) + 1
    return f"SS-{ref_date.strftime('%Y%m%d')}-{cnt:04d}"


def next_posted_invoice_no(db: Session, ref_date: date) -> str:
    cnt = int(db.execute(select(func.count(PostedSalesInvoiceHeader.id))).scalar_one() or 0) + 1
    return f"PSI-{ref_date.strftime('%Y%m%d')}-{cnt:04d}"


def next_posted_cm_no(db: Session, ref_date: date) -> str:
    cnt = int(db.execute(select(func.count(PostedSalesCrMemoHeader.id))).scalar_one() or 0) + 1
    return f"PSCM-{ref_date.strftime('%Y%m%d')}-{cnt:04d}"


def create_posted_shipment_archive(
    db: Session,
    ctx: SalesPostingContext,
    *,
    shipment_no: str,
    line_ile_map: dict[int, int],
) -> PostedSalesShipmentHeader:
    hdr = ctx.header
    ship = PostedSalesShipmentHeader(
        shipment_no=shipment_no,
        order_no=hdr.document_no,
        customer_code=hdr.customer_code,
        posting_date=ctx.posting_date,
        gl_transaction_no=None,
        description=hdr.description or f"Shipment for {hdr.document_no}",
        created_by=ctx.user_id,
    )
    db.add(ship)
    db.flush()

    for cl in ctx.computed_lines:
        if cl.qty_to_ship <= 0 or cl.line.line_type != SalesLineType.ITEM.value:
            continue
        ln = cl.line
        ship.lines.append(
            PostedSalesShipmentLine(
                line_no=ln.line_no,
                order_no=hdr.document_no,
                order_line_no=ln.line_no,
                item_code=ln.item_code or "",
                location_code=ln.location_code or "",
                uom_code=ln.uom_code,
                description=ln.description,
                quantity=cl.qty_to_ship,
                quantity_invoiced=cl.qty_to_invoice if ctx.invoice else Decimal("0"),
                unit_price=cl.effective_unit_price,
                vat_prod_group_code=ln.vat_prod_group_code,
                item_ledger_entry_no=line_ile_map.get(ln.line_no),
                is_correction=False,
                undone=False,
            )
        )
    db.flush()
    return ship


def create_posted_invoice_archive(
    db: Session,
    ctx: SalesPostingContext,
    *,
    invoice_no: str,
) -> PostedSalesInvoiceHeader:
    hdr = ctx.header
    inv = PostedSalesInvoiceHeader(
        invoice_no=invoice_no,
        source_document_no=hdr.document_no,
        customer_code=hdr.customer_code,
        external_document_no=hdr.external_document_no,
        posting_date=ctx.posting_date,
        due_date=hdr.due_date,
        currency_code=hdr.currency_code,
        subtotal_lcy=ctx.subtotal_lcy,
        invoice_discount_lcy=ctx.invoice_discount_lcy,
        tax_amount_lcy=ctx.tax_amount_lcy,
        total_amount_lcy=ctx.total_amount_lcy,
        gl_transaction_no=None,
        customer_ledger_entry_no=None,
        vat_bus_group_code=hdr.vat_bus_group_code,
        prices_include_vat=hdr.prices_include_vat,
        is_prepayment=False,
        prepayment_deducted_lcy=ctx.prepayment_deducted_lcy,
        cancelled=False,
        cancelled_by_cm_no=None,
        description=hdr.description or f"Sales Invoice for {hdr.document_no}",
        created_by=ctx.user_id,
    )
    db.add(inv)
    db.flush()

    for cl in ctx.computed_lines:
        if cl.qty_to_invoice == 0:
            continue
        ln = cl.line
        inv.lines.append(
            PostedSalesInvoiceLine(
                line_no=ln.line_no,
                line_type=ln.line_type,
                item_code=ln.item_code,
                fa_code=ln.fa_code,
                gl_account_id=ln.gl_account_id,
                location_code=ln.location_code,
                description=ln.description,
                quantity=cl.qty_to_invoice,
                unit_price=cl.effective_unit_price,
                line_discount_lcy=cl.line_discount_lcy,
                invoice_discount_lcy=cl.invoice_discount_lcy,
                net_amount_lcy=cl.net_excl_vat_lcy,
                vat_amount_lcy=cl.vat_amount_lcy,
                shipment_no=ln.shipment_no or ctx.posted_shipment_no,
                shipment_line_no=ln.shipment_line_no or (ln.line_no if ctx.posted_shipment_no else None),
                vat_prod_group_code=ln.vat_prod_group_code,
                line_discount_pct=Decimal(ln.line_discount_pct or 0),
            )
        )
    db.flush()
    return inv


def create_posted_cr_memo_archive(
    db: Session,
    ctx: SalesPostingContext,
    *,
    cm_no: str,
) -> PostedSalesCrMemoHeader:
    hdr = ctx.header
    cm = PostedSalesCrMemoHeader(
        credit_memo_no=cm_no,
        source_document_no=hdr.document_no,
        customer_code=hdr.customer_code,
        external_document_no=hdr.external_document_no,
        posting_date=ctx.posting_date,
        currency_code=hdr.currency_code,
        subtotal_lcy=ctx.subtotal_lcy,
        tax_amount_lcy=ctx.tax_amount_lcy,
        total_amount_lcy=ctx.total_amount_lcy,
        gl_transaction_no=None,
        customer_ledger_entry_no=None,
        description=hdr.description or f"Sales Credit Memo for {hdr.document_no}",
        created_by=ctx.user_id,
    )
    db.add(cm)
    db.flush()

    for cl in ctx.computed_lines:
        if cl.qty_to_invoice == 0:
            continue
        ln = cl.line
        cm.lines.append(
            PostedSalesCrMemoLine(
                line_no=ln.line_no,
                line_type=ln.line_type,
                item_code=ln.item_code,
                fa_code=ln.fa_code,
                gl_account_id=ln.gl_account_id,
                location_code=ln.location_code,
                description=ln.description,
                quantity=cl.qty_to_invoice,
                unit_price=cl.effective_unit_price,
                net_amount_lcy=cl.net_excl_vat_lcy,
                vat_amount_lcy=cl.vat_amount_lcy,
            )
        )
    db.flush()
    return cm
