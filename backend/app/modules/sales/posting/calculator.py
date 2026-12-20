"""Stage 2：销售金额、正负行混排、三级折扣、销项税（VAT/GST）与预收款自动冲减计算引擎。"""

from __future__ import annotations

from decimal import Decimal

from sqlalchemy.orm import Session

from app.core.primitives import ValidationError
from app.modules.receivables import resolve_customer_prepayment_account_id
from app.modules.sales.models import SalesDocType
from app.modules.sales.posting.buffer import (
    ComputedSalesLine,
    SalesPostingContext,
    round_lcy,
)
from app.modules.sales.schemas import SalesPostIn
from app.modules.tax import AllocationDirection, prepare_trade_vat_to_buffer


def calculate_sales_amounts(
    db: Session,
    ctx: SalesPostingContext,
    payload: SalesPostIn,
    *,
    qty_to_ship_map: dict[int, Decimal],
    qty_to_inv_map: dict[int, Decimal],
    posted_doc_no: str,
) -> None:
    hdr = ctx.header
    step = ctx.lcy_step
    overrides = payload.unit_price_overrides or {}
    sign_mult = -1 if ctx.is_credit else 1
    doc_type_str = "sales_credit_memo" if ctx.is_credit else "sales_invoice"

    computed: list[ComputedSalesLine] = []
    total_positive_after_line_disc = Decimal("0")

    for ln in hdr.lines:
        q_ship = qty_to_ship_map.get(ln.line_no, Decimal("0"))
        q_inv = qty_to_inv_map.get(ln.line_no, Decimal("0"))
        eff_up = Decimal(overrides[ln.line_no]) if ln.line_no in overrides else Decimal(ln.unit_price)

        cl = ComputedSalesLine(
            line=ln,
            qty_to_ship=q_ship,
            qty_to_invoice=q_inv,
            effective_unit_price=eff_up,
        )
        if ctx.invoice and q_inv != 0:
            line_sign = Decimal("-1") if q_inv < 0 else Decimal("1")
            abs_gross = round_lcy(abs(q_inv) * eff_up, step)
            disc_pct = Decimal(ln.line_discount_pct or 0)
            abs_line_disc = (
                round_lcy(abs_gross * disc_pct / Decimal("100"), step) if disc_pct > 0 else Decimal("0")
            )
            after_line_disc = (abs_gross - abs_line_disc) * line_sign
            cl.gross_before_discount_lcy = abs_gross * line_sign
            cl.line_discount_lcy = abs_line_disc * line_sign
            cl.net_excl_vat_lcy = after_line_disc
            if after_line_disc > 0:
                total_positive_after_line_disc += after_line_disc
        computed.append(cl)

    if not ctx.invoice:
        ctx.computed_lines = computed
        return

    # 整单发票折扣分摊（仅对正向行分摊）
    inv_disc_total = Decimal("0")
    if total_positive_after_line_disc > 0:
        if Decimal(hdr.invoice_discount_amount_lcy or 0) > 0:
            inv_disc_total = min(
                round_lcy(Decimal(hdr.invoice_discount_amount_lcy), step),
                total_positive_after_line_disc,
            )
        elif Decimal(hdr.invoice_discount_pct or 0) > 0:
            inv_disc_total = round_lcy(
                total_positive_after_line_disc * Decimal(hdr.invoice_discount_pct) / Decimal("100"), step
            )

    pos_invoiceable = [c for c in computed if c.qty_to_invoice > 0 and c.net_excl_vat_lcy > 0]
    if inv_disc_total > 0 and pos_invoiceable and total_positive_after_line_disc > 0:
        allocated = Decimal("0")
        for idx, cl in enumerate(pos_invoiceable):
            if idx == len(pos_invoiceable) - 1:
                share = inv_disc_total - allocated
            else:
                share = round_lcy(inv_disc_total * cl.net_excl_vat_lcy / total_positive_after_line_disc, step)
                allocated += share
            cl.invoice_discount_lcy = share
            cl.net_excl_vat_lcy = cl.net_excl_vat_lcy - share

    subtotal = Decimal("0")
    total_tax = Decimal("0")
    total_gross = Decimal("0")
    first_vat_prod_group: str | None = None

    for cl in computed:
        if cl.qty_to_invoice == 0:
            continue
        ln = cl.line
        line_sign_int = -1 if cl.qty_to_invoice < 0 else 1
        line_sign_dec = Decimal(line_sign_int)
        if hdr.vat_bus_group_code and ln.vat_prod_group_code:
            if first_vat_prod_group is None:
                first_vat_prod_group = ln.vat_prod_group_code
            vat_res = prepare_trade_vat_to_buffer(
                db,
                direction=AllocationDirection.SALES,
                posting_date=ctx.posting_date,
                document_type=doc_type_str,
                document_no=posted_doc_no,
                bus_group_code=hdr.vat_bus_group_code,
                prod_group_code=ln.vat_prod_group_code,
                amount=abs(cl.net_excl_vat_lcy),
                quantity=abs(cl.qty_to_invoice),
                prices_include_vat=hdr.prices_include_vat,
                sign_multiplier=sign_mult * line_sign_int,
                counterparty_type="customer",
                counterparty_no=ctx.customer.code,
                counterparty_name=ctx.customer.name,
                counterparty_tin=ctx.customer.tax_id,
                description=ln.description or f"Sales {posted_doc_no}",
                dimension_set_id=ctx.dimension_set_id,
                source_code="SALES",
            )
            cl.net_excl_vat_lcy = vat_res.net_amount_lcy * line_sign_dec
            cl.vat_amount_lcy = vat_res.total_tax_lcy * line_sign_dec
            cl.gross_incl_vat_lcy = vat_res.gross_amount_lcy * line_sign_dec
            cl.tax_gl_lines = vat_res.gl_lines
            cl.pending_vat_rows = vat_res.pending_vat_rows
        else:
            cl.vat_amount_lcy = Decimal("0")
            cl.gross_incl_vat_lcy = cl.net_excl_vat_lcy

        subtotal += cl.net_excl_vat_lcy
        total_tax += cl.vat_amount_lcy
        total_gross += cl.gross_incl_vat_lcy
        ctx.pending_vat_rows.extend(cl.pending_vat_rows)

    if not ctx.is_credit and total_gross < 0:
        raise ValidationError(
            f"销售发票 {hdr.document_no} 含税总额为负数 ({total_gross})，请改用销售贷项通知单"
        )

    # 销售订单预收款自动冲减（Prepayment Deduction）
    prepmt_deduct_net = Decimal("0")
    prepmt_deduct_vat = Decimal("0")
    prepmt_deduct_gross = Decimal("0")
    rem_prepmt = Decimal(hdr.prepayment_invoiced_lcy or 0) - Decimal(hdr.prepayment_deducted_lcy or 0)
    if (
        not ctx.is_credit
        and hdr.document_type == SalesDocType.ORDER.value
        and rem_prepmt > 0
        and subtotal > 0
    ):
        will_complete = all(
            abs(Decimal(cl.line.quantity_invoiced) + cl.qty_to_invoice) >= abs(Decimal(cl.line.quantity))
            for cl in computed
        )
        if will_complete:
            prepmt_deduct_net = min(rem_prepmt, subtotal)
        else:
            pct = Decimal(hdr.prepayment_pct or 0)
            prop = round_lcy(subtotal * pct / Decimal("100"), step) if pct > 0 else rem_prepmt
            prepmt_deduct_net = min(rem_prepmt, prop, subtotal)

        if prepmt_deduct_net > 0:
            ctx.prepayment_account_id = resolve_customer_prepayment_account_id(db, hdr.customer_code)
            if hdr.vat_bus_group_code and first_vat_prod_group:
                pv = prepare_trade_vat_to_buffer(
                    db,
                    direction=AllocationDirection.SALES,
                    posting_date=ctx.posting_date,
                    document_type=doc_type_str,
                    document_no=posted_doc_no,
                    bus_group_code=hdr.vat_bus_group_code,
                    prod_group_code=first_vat_prod_group,
                    amount=prepmt_deduct_net,
                    quantity=Decimal("1"),
                    prices_include_vat=False,
                    sign_multiplier=-1,
                    counterparty_type="customer",
                    counterparty_no=ctx.customer.code,
                    counterparty_name=ctx.customer.name,
                    counterparty_tin=ctx.customer.tax_id,
                    description=f"Sales Prepayment Deduction VAT {posted_doc_no}",
                    dimension_set_id=ctx.dimension_set_id,
                    source_code="SALES",
                )
                prepmt_deduct_vat = pv.total_tax_lcy
                prepmt_deduct_gross = pv.gross_amount_lcy
                ctx.prepayment_tax_gl_lines = pv.gl_lines
                ctx.pending_vat_rows.extend(pv.pending_vat_rows)
            else:
                prepmt_deduct_gross = prepmt_deduct_net

    ctx.computed_lines = computed
    ctx.subtotal_lcy = round_lcy(subtotal, step)
    ctx.invoice_discount_lcy = round_lcy(inv_disc_total, step)
    ctx.tax_amount_lcy = round_lcy(total_tax - prepmt_deduct_vat, step)
    ctx.prepayment_deducted_lcy = round_lcy(prepmt_deduct_net, step)
    ctx.prepayment_deducted_vat_lcy = round_lcy(prepmt_deduct_vat, step)
    ctx.prepayment_deducted_gross_lcy = round_lcy(prepmt_deduct_gross, step)
    ctx.total_amount_lcy = round_lcy(total_gross, step)
    ctx.net_receivable_lcy = round_lcy(total_gross - prepmt_deduct_gross, step)
