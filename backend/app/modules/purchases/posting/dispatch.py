"""Stage 4：采购子账分发引擎（将存货、固定资产、物料附加费、费用与税金统一写入总账缓冲器）。"""

from __future__ import annotations

from decimal import Decimal

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import ValidationError
from app.modules.assets import FaAcquisitionPostIn, post_acquisition
from app.modules.gl import PostingLineInput
from app.modules.inventory import (
    ExpectedCostFinalizeIn,
    ItemChargePostIn,
    ItemJournalPostIn,
    finalize_expected_cost,
    post_item_charge,
    post_item_journal,
)
from app.modules.purchases.models import PostedPurchaseReceiptLine, PurchaseLineType
from app.modules.purchases.posting.buffer import PurchasePostingContext, round_lcy


def dispatch_purchase_receive(
    db: Session,
    ctx: PurchasePostingContext,
    *,
    receipt_no: str,
) -> dict[int, int]:
    """
    执行物理收货（仅收货模式 -> Expected Cost 暂估入库）。
    返回 {order_line_no: item_ledger_entry_no}。
    """
    hdr = ctx.header
    line_ile_map: dict[int, int] = {}

    for cl in ctx.computed_lines:
        if cl.qty_to_receive <= 0 or cl.line.line_type != PurchaseLineType.ITEM.value:
            continue
        ln = cl.line
        res = post_item_journal(
            db,
            ItemJournalPostIn(
                posting_date=ctx.posting_date,
                entry_type="purchase",
                document_type="purchase_receipt",
                document_no=receipt_no,
                item_code=ln.item_code,  # type: ignore[arg-type]
                location_code=ln.location_code,  # type: ignore[arg-type]
                uom_code=ln.uom_code,
                quantity=cl.qty_to_receive,
                unit_cost=cl.effective_unit_cost,
                expected_cost=True,
                lot_no=ln.lot_no,
                serial_no=ln.serial_no,
                description=f"PO Receipt {hdr.document_no} L{ln.line_no}",
                dimensions=ctx.dimensions or {},
            ),
            user_id=ctx.user_id,
            gl_buffer=ctx.gl_buffer.lines,
        )
        ile_no = res.ledger_entries[0].entry_no
        line_ile_map[ln.line_no] = ile_no
        ctx.created_ile_nos.append(ile_no)
        ctx.created_ve_nos.extend(v.entry_no for v in res.value_entries)
        ctx.received_item_entry_nos.append(ile_no)
        ln.receipt_item_entry_no = ile_no

    return line_ile_map


def dispatch_purchase_invoice(
    db: Session,
    ctx: PurchasePostingContext,
    *,
    posted_doc_no: str,
    receipt_no: str | None = None,
) -> dict[int, int]:
    """
    执行发票/贷项通知单子账分发：
    - ITEM：暂估转正（含部分开票/Get Receipt Lines）/ 直接采购入库 / 红字退货出库
    - FIXED_ASSET：固定资产购置入账（含不可抵扣进项税资本化）
    - ITEM_CHARGE：物料附加费分摊到目标存货分录
    - GL_ACCOUNT：直接费用/服务入账（含不可抵扣进项税资本化）
    - TAX：写入可抵扣 VAT 缓冲行与 WHT 缓冲行
    所有总账分录均进入 ctx.gl_buffer，不单独触发 gl.post_entries()。
    """
    hdr = ctx.header
    line_ile_map: dict[int, int] = {}
    doc_type_str = "purchase_credit_memo" if ctx.is_credit else "purchase_invoice"

    ordered_lines = sorted(
        ctx.computed_lines,
        key=lambda c: (1 if c.line.line_type == PurchaseLineType.ITEM_CHARGE.value else 0, c.line.line_no),
    )
    for cl in ordered_lines:
        if cl.qty_to_invoice == 0:
            continue
        ln = cl.line
        cap_cost = cl.capitalized_cost_lcy

        if ln.line_type == PurchaseLineType.ITEM.value:
            if ctx.is_credit or cl.qty_to_invoice < 0:
                # 采购退货出库（含发票负行退回）
                res = post_item_journal(
                    db,
                    ItemJournalPostIn(
                        posting_date=ctx.posting_date,
                        entry_type="negative_adjmt",
                        document_type=doc_type_str,
                        document_no=posted_doc_no,
                        item_code=ln.item_code,  # type: ignore[arg-type]
                        location_code=ln.location_code,  # type: ignore[arg-type]
                        uom_code=ln.uom_code,
                        quantity=abs(cl.qty_to_invoice),
                        offset_gl_account_id=ctx.ap_account_id,
                        lot_no=ln.lot_no,
                        serial_no=ln.serial_no,
                        applies_to_entry_no=ln.applies_to_item_entry_no,
                        description=f"Purchase Return {posted_doc_no} L{ln.line_no}",
                        dimensions=ctx.dimensions or {},
                    ),
                    user_id=ctx.user_id,
                    gl_buffer=ctx.gl_buffer.lines,
                )
                ctx.created_ile_nos.extend(e.entry_no for e in res.ledger_entries)
                ctx.created_ve_nos.extend(v.entry_no for v in res.value_entries)
                ctx.inventory_actual_cost_touched = True
            else:
                # 判断是「对已有暂估收货分录转正」还是「收货并开票/直接采购发票」
                target_ile_no = _resolve_target_receipt_ile(db, ln)
                if target_ile_no is not None and cl.qty_to_receive == 0:
                    eff_actual_uc = (cap_cost / cl.qty_to_invoice) if cl.qty_to_invoice > 0 else cl.effective_unit_cost
                    res = finalize_expected_cost(
                        db,
                        ExpectedCostFinalizeIn(
                            posting_date=ctx.posting_date,
                            document_no=posted_doc_no,
                            target_entry_no=target_ile_no,
                            invoiced_quantity=cl.qty_to_invoice,
                            actual_unit_cost=eff_actual_uc,
                            offset_gl_account_id=ctx.ap_account_id,
                            auto_adjust_cost=False,
                            description=f"Finalize {posted_doc_no} L{ln.line_no}",
                            dimensions=ctx.dimensions or {},
                        ),
                        user_id=ctx.user_id,
                        gl_buffer=ctx.gl_buffer.lines,
                    )
                    ctx.created_ve_nos.extend(v.entry_no for v in res.value_entries)
                    ctx.inventory_actual_cost_touched = True
                    # 若来自 Get Receipt Lines，回写原收货行的 quantity_invoiced
                    if ln.receipt_no and ln.receipt_line_no:
                        _mark_receipt_line_invoiced(db, ln.receipt_no, ln.receipt_line_no, cl.qty_to_invoice)
                else:
                    # 直接收货+开票一步到位（actual cost，含不可抵扣进项税资本化）
                    eff_uc = (cap_cost / cl.qty_to_invoice) if cl.qty_to_invoice > 0 else cl.effective_unit_cost
                    res = post_item_journal(
                        db,
                        ItemJournalPostIn(
                            posting_date=ctx.posting_date,
                            entry_type="purchase",
                            document_type="purchase_invoice",
                            document_no=posted_doc_no,
                            item_code=ln.item_code,  # type: ignore[arg-type]
                            location_code=ln.location_code,  # type: ignore[arg-type]
                            uom_code=ln.uom_code,
                            quantity=cl.qty_to_invoice,
                            unit_cost=eff_uc,
                            expected_cost=False,
                            offset_gl_account_id=ctx.ap_account_id,
                            lot_no=ln.lot_no,
                            serial_no=ln.serial_no,
                            description=f"Purchase {posted_doc_no} L{ln.line_no}",
                            dimensions=ctx.dimensions or {},
                        ),
                        user_id=ctx.user_id,
                        gl_buffer=ctx.gl_buffer.lines,
                    )
                    ile_no = res.ledger_entries[0].entry_no
                    line_ile_map[ln.line_no] = ile_no
                    ln.receipt_item_entry_no = ile_no
                    ctx.created_ile_nos.append(ile_no)
                    ctx.created_ve_nos.extend(v.entry_no for v in res.value_entries)
                    ctx.received_item_entry_nos.append(ile_no)
                    ctx.inventory_actual_cost_touched = True

        elif ln.line_type == PurchaseLineType.FIXED_ASSET.value:
            if ctx.is_credit:
                raise ValidationError("固定资产退回/处置请通过固定资产处置或销售单据处理")
            fa_res = post_acquisition(
                db,
                FaAcquisitionPostIn(
                    fa_code=ln.fa_code,  # type: ignore[arg-type]
                    depreciation_book_code="COMPANY",
                    posting_date=ctx.posting_date,
                    document_no=posted_doc_no,
                    amount=cap_cost,
                    offset_gl_account_id=ctx.ap_account_id,
                    description=f"FA Purchase {posted_doc_no} L{ln.line_no}",
                    dimensions=ctx.dimensions or {},
                ),
                user_id=ctx.user_id,
                gl_buffer=ctx.gl_buffer.lines,
            )
            ctx.created_fa_entry_nos.extend(e.entry_no for e in fa_res.ledger_entries)

        elif ln.line_type == PurchaseLineType.ITEM_CHARGE.value:
            charge_amt = -cap_cost if ctx.is_credit else cap_cost
            chg_res = post_item_charge(
                db,
                ItemChargePostIn(
                    posting_date=ctx.posting_date,
                    document_no=posted_doc_no,
                    item_charge_code=(ln.item_code or "FREIGHT"),
                    total_charge_amount=charge_amt,
                    offset_gl_account_id=ctx.ap_account_id,
                    target_inbound_entry_nos=[ln.applies_to_item_entry_no],  # type: ignore[list-item]
                    description=ln.description or f"Item Charge {posted_doc_no} L{ln.line_no}",
                    dimensions=ctx.dimensions or {},
                ),
                user_id=ctx.user_id,
                gl_buffer=ctx.gl_buffer.lines,
            )
            ctx.created_ve_nos.extend(v.entry_no for v in chg_res.value_entries)
            ctx.inventory_actual_cost_touched = True

        else:
            # GL_ACCOUNT 直接费用/服务行（含不可抵扣进项税资本化）
            sign = Decimal("-1") if ctx.is_credit else Decimal("1")
            ctx.gl_buffer.add(
                PostingLineInput(
                    line_no=0,
                    account_id=ln.gl_account_id,  # type: ignore[arg-type]
                    posting_date=ctx.posting_date,
                    document_date=ctx.posting_date,
                    document_no=posted_doc_no,
                    amount=cap_cost * sign,
                    description=ln.description or f"Purchase {posted_doc_no} L{ln.line_no}",
                    document_type=doc_type_str,
                    dimension_set_id=ctx.dimension_set_id,
                    source_code="PURCH",
                    system_created=True,
                )
            )
            ctx.gl_buffer.add(
                PostingLineInput(
                    line_no=0,
                    account_id=ctx.ap_account_id,
                    posting_date=ctx.posting_date,
                    document_date=ctx.posting_date,
                    document_no=posted_doc_no,
                    amount=-cap_cost * sign,
                    description=f"AP {hdr.vendor_code} {posted_doc_no} L{ln.line_no}",
                    document_type=doc_type_str,
                    dimension_set_id=ctx.dimension_set_id,
                    source_code="PURCH",
                    system_created=True,
                )
            )

        # 写入该行可抵扣进项税 GL 行及 AP 配平腿
        if cl.tax_gl_lines:
            tax_net_gl = Decimal("0")
            for tgl in cl.tax_gl_lines:
                ctx.gl_buffer.add(tgl)
                tax_net_gl += Decimal(tgl.amount)
            if tax_net_gl != 0:
                ctx.gl_buffer.add(
                    PostingLineInput(
                        line_no=0,
                        account_id=ctx.ap_account_id,
                        posting_date=ctx.posting_date,
                        document_date=ctx.posting_date,
                        document_no=posted_doc_no,
                        amount=-tax_net_gl,
                        description=f"AP Tax {hdr.vendor_code} {posted_doc_no} L{ln.line_no}",
                        document_type=doc_type_str,
                        dimension_set_id=ctx.dimension_set_id,
                        source_code="PURCH",
                        system_created=True,
                    )
                )

    # 写入订单预付款自动冲减 GL 行及 AP 扣减腿
    if ctx.prepayment_deducted_lcy > 0 and ctx.prepayment_account_id is not None:
        ctx.gl_buffer.add(
            PostingLineInput(
                line_no=0,
                account_id=ctx.prepayment_account_id,
                posting_date=ctx.posting_date,
                document_date=ctx.posting_date,
                document_no=posted_doc_no,
                amount=-ctx.prepayment_deducted_lcy,
                description=f"Prepayment Deduction {hdr.vendor_code} {posted_doc_no}",
                document_type=doc_type_str,
                dimension_set_id=ctx.dimension_set_id,
                source_code="PURCH",
                system_created=True,
            )
        )
        ctx.gl_buffer.add(
            PostingLineInput(
                line_no=0,
                account_id=ctx.ap_account_id,
                posting_date=ctx.posting_date,
                document_date=ctx.posting_date,
                document_no=posted_doc_no,
                amount=ctx.prepayment_deducted_lcy,
                description=f"AP Prepayment Deduction {hdr.vendor_code} {posted_doc_no}",
                document_type=doc_type_str,
                dimension_set_id=ctx.dimension_set_id,
                source_code="PURCH",
                system_created=True,
            )
        )
        if ctx.prepayment_tax_gl_lines:
            ptax_net = Decimal("0")
            for tgl in ctx.prepayment_tax_gl_lines:
                ctx.gl_buffer.add(tgl)
                ptax_net += Decimal(tgl.amount)
            if ptax_net != 0:
                ctx.gl_buffer.add(
                    PostingLineInput(
                        line_no=0,
                        account_id=ctx.ap_account_id,
                        posting_date=ctx.posting_date,
                        document_date=ctx.posting_date,
                        document_no=posted_doc_no,
                        amount=-ptax_net,
                        description=f"AP Prepayment Tax Deduction {hdr.vendor_code} {posted_doc_no}",
                        document_type=doc_type_str,
                        dimension_set_id=ctx.dimension_set_id,
                        source_code="PURCH",
                        system_created=True,
                    )
                )

    # 写入整单预提税（WHT）GL 行及 AP 扣减腿
    if ctx.wht_gl_line is not None and Decimal(ctx.wht_gl_line.amount) != 0:
        ctx.gl_buffer.add(ctx.wht_gl_line)
        ctx.gl_buffer.add(
            PostingLineInput(
                line_no=0,
                account_id=ctx.ap_account_id,
                posting_date=ctx.posting_date,
                document_date=ctx.posting_date,
                document_no=posted_doc_no,
                amount=-Decimal(ctx.wht_gl_line.amount),
                description=f"AP WHT Deduction {hdr.vendor_code} {posted_doc_no}",
                document_type=doc_type_str,
                dimension_set_id=ctx.dimension_set_id,
                source_code="PURCH",
                system_created=True,
            )
        )

    return line_ile_map


def _resolve_target_receipt_ile(db: Session, ln) -> int | None:
    if ln.receipt_item_entry_no is not None:
        return int(ln.receipt_item_entry_no)
    if ln.receipt_no and ln.receipt_line_no:
        from app.modules.purchases.models import PostedPurchaseReceiptHeader

        rcpt_ln = db.execute(
            select(PostedPurchaseReceiptLine)
            .join(PostedPurchaseReceiptHeader, PostedPurchaseReceiptLine.header_id == PostedPurchaseReceiptHeader.id)
            .where(
                PostedPurchaseReceiptHeader.receipt_no == ln.receipt_no,
                PostedPurchaseReceiptLine.line_no == ln.receipt_line_no,
            )
        ).scalars().first()
        if rcpt_ln and rcpt_ln.item_ledger_entry_no is not None:
            return int(rcpt_ln.item_ledger_entry_no)
    return None


def _mark_receipt_line_invoiced(db: Session, receipt_no: str, receipt_line_no: int, qty_invoiced: Decimal) -> None:
    from app.modules.purchases.models import PostedPurchaseReceiptHeader

    rcpt_ln = db.execute(
        select(PostedPurchaseReceiptLine)
        .join(PostedPurchaseReceiptHeader, PostedPurchaseReceiptLine.header_id == PostedPurchaseReceiptHeader.id)
        .where(
            PostedPurchaseReceiptHeader.receipt_no == receipt_no,
            PostedPurchaseReceiptLine.line_no == receipt_line_no,
        )
    ).scalars().first()
    if rcpt_ln is not None:
        rcpt_ln.quantity_invoiced = Decimal(rcpt_ln.quantity_invoiced) + qty_invoiced
        db.flush()
