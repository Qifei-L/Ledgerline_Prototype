"""Stage 3：不可变已过账单据归档生成器（对标 BC Table 120/121, 122/123, 124/125）。"""

from __future__ import annotations

from datetime import date
from decimal import Decimal

from sqlalchemy import func, select
from sqlalchemy.orm import Session

from app.modules.purchases.models import (
    PostedPurchaseCrMemoHeader,
    PostedPurchaseCrMemoLine,
    PostedPurchaseInvoiceHeader,
    PostedPurchaseInvoiceLine,
    PostedPurchaseReceiptHeader,
    PostedPurchaseReceiptLine,
    PurchaseLineType,
)
from app.modules.purchases.posting.buffer import PurchasePostingContext


def next_posted_receipt_no(db: Session, ref_date: date) -> str:
    cnt = int(db.execute(select(func.count(PostedPurchaseReceiptHeader.id))).scalar_one() or 0) + 1
    return f"PR-{ref_date.strftime('%Y%m%d')}-{cnt:04d}"


def next_posted_invoice_no(db: Session, ref_date: date) -> str:
    cnt = int(db.execute(select(func.count(PostedPurchaseInvoiceHeader.id))).scalar_one() or 0) + 1
    return f"PPI-{ref_date.strftime('%Y%m%d')}-{cnt:04d}"


def next_posted_cm_no(db: Session, ref_date: date) -> str:
    cnt = int(db.execute(select(func.count(PostedPurchaseCrMemoHeader.id))).scalar_one() or 0) + 1
    return f"PPCM-{ref_date.strftime('%Y%m%d')}-{cnt:04d}"


def create_posted_receipt_archive(
    db: Session,
    ctx: PurchasePostingContext,
    *,
    receipt_no: str,
    line_ile_map: dict[int, int],
) -> PostedPurchaseReceiptHeader:
    hdr = ctx.header
    rcpt = PostedPurchaseReceiptHeader(
        receipt_no=receipt_no,
        order_no=hdr.document_no,
        vendor_code=hdr.vendor_code,
        posting_date=ctx.posting_date,
        gl_transaction_no=None,
        description=hdr.description or f"Receipt for {hdr.document_no}",
        created_by=ctx.user_id,
    )
    db.add(rcpt)
    db.flush()

    for cl in ctx.computed_lines:
        if cl.qty_to_receive <= 0 or cl.line.line_type != PurchaseLineType.ITEM.value:
            continue
        ln = cl.line
        rcpt.lines.append(
            PostedPurchaseReceiptLine(
                line_no=ln.line_no,
                order_no=hdr.document_no,
                order_line_no=ln.line_no,
                item_code=ln.item_code or "",
                location_code=ln.location_code or "",
                uom_code=ln.uom_code,
                description=ln.description,
                quantity=cl.qty_to_receive,
                quantity_invoiced=cl.qty_to_invoice if ctx.invoice else Decimal("0"),
                unit_cost=cl.effective_unit_cost,
                vat_prod_group_code=ln.vat_prod_group_code,
                item_ledger_entry_no=line_ile_map.get(ln.line_no),
                is_correction=False,
                undone=False,
            )
        )
    db.flush()
    return rcpt


def create_posted_invoice_archive(
    db: Session,
    ctx: PurchasePostingContext,
    *,
    invoice_no: str,
) -> PostedPurchaseInvoiceHeader:
    hdr = ctx.header
    inv = PostedPurchaseInvoiceHeader(
        invoice_no=invoice_no,
        source_document_no=hdr.document_no,
        vendor_code=hdr.vendor_code,
        vendor_invoice_no=hdr.vendor_invoice_no,
        posting_date=ctx.posting_date,
        due_date=hdr.due_date,
        currency_code=hdr.currency_code,
        subtotal_lcy=ctx.subtotal_lcy,
        invoice_discount_lcy=ctx.invoice_discount_lcy,
        tax_amount_lcy=ctx.tax_amount_lcy,
        non_deductible_vat_lcy=ctx.non_deductible_vat_lcy,
        wht_amount_lcy=ctx.wht_amount_lcy,
        total_amount_lcy=ctx.total_amount_lcy,
        net_payable_lcy=ctx.net_payable_lcy,
        gl_transaction_no=None,
        vendor_ledger_entry_no=None,
        vat_bus_group_code=hdr.vat_bus_group_code,
        prices_include_vat=hdr.prices_include_vat,
        wht_tax_type_code=hdr.wht_tax_type_code,
        is_prepayment=False,
        prepayment_deducted_lcy=ctx.prepayment_deducted_lcy,
        cancelled=False,
        cancelled_by_cm_no=None,
        description=hdr.description or f"Invoice for {hdr.document_no}",
        created_by=ctx.user_id,
    )
    db.add(inv)
    db.flush()

    for cl in ctx.computed_lines:
        if cl.qty_to_invoice == 0:
            continue
        ln = cl.line
        inv.lines.append(
            PostedPurchaseInvoiceLine(
                line_no=ln.line_no,
                line_type=ln.line_type,
                item_code=ln.item_code,
                fa_code=ln.fa_code,
                gl_account_id=ln.gl_account_id,
                location_code=ln.location_code,
                description=ln.description,
                quantity=cl.qty_to_invoice,
                unit_cost=cl.effective_unit_cost,
                line_discount_lcy=cl.line_discount_lcy,
                invoice_discount_lcy=cl.invoice_discount_lcy,
                net_amount_lcy=cl.net_excl_vat_lcy,
                vat_amount_lcy=cl.deductible_vat_lcy,
                non_deductible_vat_lcy=cl.non_deductible_vat_lcy,
                receipt_no=ln.receipt_no or ctx.posted_receipt_no,
                receipt_line_no=ln.receipt_line_no or (ln.line_no if ctx.posted_receipt_no else None),
                applies_to_item_entry_no=ln.applies_to_item_entry_no,
                vat_prod_group_code=ln.vat_prod_group_code,
                line_discount_pct=Decimal(ln.line_discount_pct or 0),
            )
        )
    db.flush()
    return inv


def create_posted_cr_memo_archive(
    db: Session,
    ctx: PurchasePostingContext,
    *,
    cm_no: str,
) -> PostedPurchaseCrMemoHeader:
    hdr = ctx.header
    cm = PostedPurchaseCrMemoHeader(
        credit_memo_no=cm_no,
        source_document_no=hdr.document_no,
        vendor_code=hdr.vendor_code,
        vendor_cr_memo_no=hdr.vendor_invoice_no,
        posting_date=ctx.posting_date,
        currency_code=hdr.currency_code,
        subtotal_lcy=ctx.subtotal_lcy,
        tax_amount_lcy=ctx.tax_amount_lcy,
        total_amount_lcy=ctx.total_amount_lcy,
        gl_transaction_no=None,
        vendor_ledger_entry_no=None,
        description=hdr.description or f"Credit Memo for {hdr.document_no}",
        created_by=ctx.user_id,
    )
    db.add(cm)
    db.flush()

    for cl in ctx.computed_lines:
        if cl.qty_to_invoice == 0:
            continue
        ln = cl.line
        cm.lines.append(
            PostedPurchaseCrMemoLine(
                line_no=ln.line_no,
                line_type=ln.line_type,
                item_code=ln.item_code,
                fa_code=ln.fa_code,
                gl_account_id=ln.gl_account_id,
                location_code=ln.location_code,
                description=ln.description,
                quantity=cl.qty_to_invoice,
                unit_cost=cl.effective_unit_cost,
                net_amount_lcy=cl.net_excl_vat_lcy,
                vat_amount_lcy=cl.deductible_vat_lcy,
            )
        )
    db.flush()
    return cm
