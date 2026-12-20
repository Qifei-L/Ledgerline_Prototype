"""Stage 5–7：采购 7 阶段主过账管线编排器（对标 BC Codeunit 90）与撤销收货（Undo Receipt）。"""

from __future__ import annotations

from decimal import Decimal

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, NotFoundError, ValidationError
from app.modules.assets import bind_fa_gl_transaction
from app.modules.gl import resolve_dimension_set
from app.modules.inventory import (
    AdjustCostIn,
    ItemJournalPostIn,
    adjust_cost_item_entries,
    bind_inventory_gl_transaction,
    post_item_journal,
)
from app.modules.payables import (
    VendorDocType,
    apply_vendor_entry_to_doc,
    get_vendor_dto,
    record_vendor_ledger_entry,
    resolve_vendor_payables_account_id,
)
from app.modules.purchases.models import (
    PostedPurchaseReceiptHeader,
    PostedPurchaseReceiptLine,
    PurchaseDocStatus,
    PurchaseDocType,
    PurchaseHeader,
    PurchaseLine,
    PurchaseLineType,
)
from app.modules.purchases.posting.buffer import (
    GlPostingBuffer,
    PurchasePostingContext,
    get_lcy_step,
)
from app.modules.purchases.posting.calculator import calculate_purchase_amounts
from app.modules.purchases.posting.dispatch import (
    dispatch_purchase_invoice,
    dispatch_purchase_receive,
)
from app.modules.purchases.posting.posted_docs import (
    create_posted_cr_memo_archive,
    create_posted_invoice_archive,
    create_posted_receipt_archive,
    next_posted_cm_no,
    next_posted_invoice_no,
    next_posted_receipt_no,
)
from app.modules.purchases.posting.validator import validate_purchase_posting
from app.modules.purchases.schemas import (
    PurchaseDocumentOut,
    PurchasePostIn,
    PurchasePostOut,
    UndoReceiptIn,
    UndoReceiptOut,
)
from app.modules.tax import commit_trade_vat_entries, commit_trade_wht_entry


def execute_purchase_posting(
    db: Session,
    hdr: PurchaseHeader,
    payload: PurchasePostIn,
    *,
    user_id: str,
) -> tuple[PurchasePostOut, PurchasePostingContext]:
    """
    执行完整的 7 阶段采购过账管线（返回 PurchasePostOut 与 ctx 供 Preview Posting 读取缓冲明细）。
    """
    vendor = get_vendor_dto(db, hdr.vendor_code)
    pdate = payload.posting_date or hdr.posting_date
    if payload.vendor_invoice_no:
        hdr.vendor_invoice_no = payload.vendor_invoice_no.strip()

    # Stage 1: 全量前置校验
    qty_to_rec_map, qty_to_inv_map = validate_purchase_posting(
        db, hdr, payload, vendor_blocked=vendor.blocked
    )

    is_credit = hdr.document_type in (PurchaseDocType.CREDIT_MEMO.value, PurchaseDocType.RETURN_ORDER.value)
    dim_set_id = resolve_dimension_set(db, payload.dimensions) if payload.dimensions else None
    ap_acct_id = resolve_vendor_payables_account_id(db, hdr.vendor_code)

    ctx = PurchasePostingContext(
        header=hdr,
        vendor=vendor,
        posting_date=pdate,
        lcy_step=get_lcy_step(db),
        ap_account_id=ap_acct_id,
        dimension_set_id=dim_set_id,
        dimensions=payload.dimensions,
        user_id=user_id,
        receive=payload.receive,
        invoice=payload.invoice,
        is_credit=is_credit,
        auto_apply_credit=payload.auto_apply_credit,
    )

    # 预先生成不可变归档单号，供税账与总账凭证全文引用同一单号
    receipt_no: str | None = None
    has_item_receive = any(
        qty_to_rec_map.get(ln.line_no, Decimal("0")) > 0 and ln.line_type == PurchaseLineType.ITEM.value
        for ln in hdr.lines
    )
    if payload.receive and not is_credit and has_item_receive:
        receipt_no = next_posted_receipt_no(db, pdate)
        ctx.posted_receipt_no = receipt_no

    posted_fin_no = hdr.document_no
    if payload.invoice:
        if is_credit:
            posted_fin_no = next_posted_cm_no(db, pdate)
            ctx.posted_credit_memo_no = posted_fin_no
        else:
            posted_fin_no = next_posted_invoice_no(db, pdate)
            ctx.posted_invoice_no = posted_fin_no

    # Stage 2: 三级折扣 + VAT（含不可抵扣资本化）+ WHT 金额计算
    calculate_purchase_amounts(
        db,
        ctx,
        payload,
        qty_to_rec_map=qty_to_rec_map,
        qty_to_inv_map=qty_to_inv_map,
        posted_doc_no=posted_fin_no,
    )

    # Stage 4: 子账分发（所有总账行进入 ctx.gl_buffer，不分散过账总账）
    line_ile_map: dict[int, int] = {}
    if payload.receive and not payload.invoice:
        assert receipt_no is not None
        line_ile_map = dispatch_purchase_receive(db, ctx, receipt_no=receipt_no)
    else:
        line_ile_map = dispatch_purchase_invoice(
            db, ctx, posted_doc_no=posted_fin_no, receipt_no=receipt_no
        )

    # Stage 3: 写入不可变已过账单据归档表
    rcpt_archive = None
    if receipt_no is not None and line_ile_map:
        rcpt_archive = create_posted_receipt_archive(db, ctx, receipt_no=receipt_no, line_ile_map=line_ile_map)
        hdr.last_receipt_no = receipt_no

    inv_archive = None
    cm_archive = None
    if payload.invoice:
        if is_credit:
            cm_archive = create_posted_cr_memo_archive(db, ctx, cm_no=posted_fin_no)
            hdr.last_invoice_no = posted_fin_no
        else:
            inv_archive = create_posted_invoice_archive(db, ctx, invoice_no=posted_fin_no)
            hdr.last_invoice_no = posted_fin_no

    # Stage 5: 单一原子总账过账（整张单据只有唯一 gl_transaction_no！）+ 税账 & AP 子账落库
    tx_no = ctx.gl_buffer.flush_to_gl(db, user_id=user_id)
    ctx.gl_transaction_no = tx_no

    if tx_no is not None:
        if ctx.created_ile_nos or ctx.created_ve_nos:
            bind_inventory_gl_transaction(
                db,
                ile_nos=ctx.created_ile_nos,
                ve_nos=ctx.created_ve_nos,
                gl_transaction_no=tx_no,
            )
        if ctx.created_fa_entry_nos:
            bind_fa_gl_transaction(
                db,
                fa_entry_nos=ctx.created_fa_entry_nos,
                gl_transaction_no=tx_no,
            )
        if rcpt_archive is not None:
            rcpt_archive.gl_transaction_no = tx_no
        if inv_archive is not None:
            inv_archive.gl_transaction_no = tx_no
        if cm_archive is not None:
            cm_archive.gl_transaction_no = tx_no

        if ctx.pending_vat_rows:
            ctx.vat_entry_nos = commit_trade_vat_entries(
                db,
                pending_vat_rows=ctx.pending_vat_rows,
                gl_transaction_no=tx_no,
            )
        if ctx.pending_wht_row is not None:
            ctx.wht_entry_no = commit_trade_wht_entry(
                db,
                pending_wht_row=ctx.pending_wht_row,
                gl_transaction_no=tx_no,
            )

    # 写入供应商应付子账（VendorLedgerEntry）
    if payload.invoice:
        signed_ap = ctx.net_payable_lcy if is_credit else -ctx.net_payable_lcy
        vle = record_vendor_ledger_entry(
            db,
            vendor_code=hdr.vendor_code,
            posting_date=pdate,
            due_date=hdr.due_date,
            document_type=VendorDocType.CREDIT_MEMO if is_credit else VendorDocType.INVOICE,
            document_no=posted_fin_no,
            external_document_no=hdr.vendor_invoice_no,
            signed_amount_lcy=signed_ap,
            gl_transaction_no=tx_no,
            description=hdr.description or f"{hdr.document_type} {hdr.document_no}",
            user_id=user_id,
        )
        ctx.vendor_ledger_entry_no = vle.entry_no
        if inv_archive is not None:
            inv_archive.vendor_ledger_entry_no = vle.entry_no
        if cm_archive is not None:
            cm_archive.vendor_ledger_entry_no = vle.entry_no

        eff_applies_to = (payload.applies_to_doc_no or hdr.applies_to_doc_no or "").strip()
        if eff_applies_to:
            applied_eno, applied_amt = apply_vendor_entry_to_doc(
                db,
                source_entry_no=vle.entry_no,
                target_document_no=eff_applies_to,
                posting_date=pdate,
            )
            ctx.applied_entry_no = applied_eno
            ctx.applied_amount_lcy = applied_amt

    # Stage 6: 回写原始采购单行已收/已开数量与单据状态
    for cl in ctx.computed_lines:
        ln = cl.line
        if cl.qty_to_receive > 0:
            ln.quantity_received = Decimal(ln.quantity_received) + cl.qty_to_receive
        if cl.qty_to_invoice != 0:
            ln.quantity_invoiced = Decimal(ln.quantity_invoiced) + cl.qty_to_invoice
            if cl.non_deductible_vat_lcy != 0:
                ln.non_deductible_vat_amount_lcy = (
                    Decimal(ln.non_deductible_vat_amount_lcy) + cl.non_deductible_vat_lcy
                )
        ln.qty_to_receive = Decimal("0")
        ln.qty_to_invoice = Decimal("0")

    if payload.invoice:
        hdr.subtotal_lcy = ctx.subtotal_lcy
        hdr.tax_amount_lcy = ctx.tax_amount_lcy
        hdr.non_deductible_vat_lcy = ctx.non_deductible_vat_lcy
        hdr.wht_amount_lcy = ctx.wht_amount_lcy
        hdr.total_amount_lcy = ctx.total_amount_lcy
        if ctx.prepayment_deducted_lcy > 0:
            hdr.prepayment_deducted_lcy = Decimal(hdr.prepayment_deducted_lcy or 0) + ctx.prepayment_deducted_lcy

    all_invoiced = all(abs(Decimal(ln.quantity_invoiced)) >= abs(Decimal(ln.quantity)) for ln in hdr.lines)
    if all_invoiced:
        hdr.status = PurchaseDocStatus.POSTED.value
    else:
        hdr.status = PurchaseDocStatus.PARTIALLY_POSTED.value

    db.flush()

    # Stage 7: 自动触发存货成本调整传导（Adjust Cost — 多跳传递价差/附加费）
    gl_tx_nos = [tx_no] if tx_no is not None else []
    if ctx.inventory_actual_cost_touched:
        adj_res = adjust_cost_item_entries(
            db, AdjustCostIn(posting_date=pdate), user_id=user_id
        )
        gl_tx_nos.extend(adj_res.gl_transaction_nos)

    db.refresh(hdr)
    out = PurchasePostOut(
        document=PurchaseDocumentOut.model_validate(hdr),
        document_no=hdr.document_no,
        status=hdr.status,
        gl_transaction_no=tx_no,
        gl_transaction_nos=gl_tx_nos,
        posted_receipt_no=ctx.posted_receipt_no,
        posted_invoice_no=ctx.posted_invoice_no,
        posted_credit_memo_no=ctx.posted_credit_memo_no,
        received_item_entry_nos=ctx.received_item_entry_nos,
        vendor_ledger_entry_no=ctx.vendor_ledger_entry_no,
        vat_entry_nos=ctx.vat_entry_nos,
        wht_entry_no=ctx.wht_entry_no,
        subtotal_lcy=ctx.subtotal_lcy if payload.invoice else Decimal(hdr.subtotal_lcy),
        invoice_discount_lcy=ctx.invoice_discount_lcy,
        tax_amount_lcy=ctx.tax_amount_lcy if payload.invoice else Decimal(hdr.tax_amount_lcy),
        non_deductible_vat_lcy=ctx.non_deductible_vat_lcy,
        wht_amount_lcy=ctx.wht_amount_lcy,
        total_amount_lcy=ctx.total_amount_lcy if payload.invoice else Decimal(hdr.total_amount_lcy),
        prepayment_deducted_lcy=ctx.prepayment_deducted_lcy,
        net_payable_lcy=ctx.net_payable_lcy,
        applied_entry_no=ctx.applied_entry_no,
        applied_amount_lcy=ctx.applied_amount_lcy,
    )
    return out, ctx


def undo_purchase_receipt(
    db: Session,
    receipt_no: str,
    payload: UndoReceiptIn,
    *,
    user_id: str,
) -> UndoReceiptOut:
    """
    BC 风格撤销收货（Undo Receipt）：
    - 仅允许撤销尚未开票（quantity_invoiced == 0）且尚未撤销的收货行；
    - 生成反向红字存货出库分录冲销原收货数量与暂估成本；
    - 在已过账收货单上追加一条 is_correction=True 负数量冲正行（绝不物理删除归档！）；
    - 回退原采购订单行的 quantity_received 与状态。
    """
    rcpt = db.execute(
        select(PostedPurchaseReceiptHeader).where(
            PostedPurchaseReceiptHeader.receipt_no == receipt_no.strip().upper()
        )
    ).scalars().first()
    if rcpt is None:
        raise NotFoundError(f"已过账采购收货单不存在: {receipt_no}")

    target_line_nos = set(payload.line_nos) if payload.line_nos else None
    pdate = payload.posting_date or rcpt.posting_date
    buf = GlPostingBuffer()
    reversed_lines: list[int] = []
    reversed_iles: list[int] = []
    created_iles: list[int] = []
    created_ves: list[int] = []

    orig_lines = [ln for ln in rcpt.lines if not ln.is_correction]
    max_line_no = max((ln.line_no for ln in rcpt.lines), default=0)

    for ln in orig_lines:
        if target_line_nos is not None and ln.line_no not in target_line_nos:
            continue
        if ln.undone:
            raise ConflictError(f"收货单 {rcpt.receipt_no} 行 #{ln.line_no} 已被撤销，不可重复撤销")
        if Decimal(ln.quantity_invoiced) > 0:
            raise ConflictError(
                f"收货单 {rcpt.receipt_no} 行 #{ln.line_no} 已开票 {ln.quantity_invoiced}，禁止撤销收货（请改用采购贷项通知单）"
            )

        res = post_item_journal(
            db,
            ItemJournalPostIn(
                posting_date=pdate,
                entry_type="negative_adjmt",
                document_type="undo_purchase_receipt",
                document_no=f"UNDO-{rcpt.receipt_no}",
                item_code=ln.item_code,
                location_code=ln.location_code,
                uom_code=ln.uom_code,
                quantity=Decimal(ln.quantity),
                expected_cost=True,
                applies_to_entry_no=ln.item_ledger_entry_no,
                description=payload.reason or f"Undo Receipt {rcpt.receipt_no} L{ln.line_no}",
            ),
            user_id=user_id,
            gl_buffer=buf.lines,
        )
        rev_ile_no = res.ledger_entries[0].entry_no
        created_iles.append(rev_ile_no)
        created_ves.extend(v.entry_no for v in res.value_entries)
        reversed_iles.append(rev_ile_no)
        reversed_lines.append(ln.line_no)

        ln.undone = True
        max_line_no += 10000
        rcpt.lines.append(
            PostedPurchaseReceiptLine(
                line_no=max_line_no,
                order_no=ln.order_no,
                order_line_no=ln.order_line_no,
                item_code=ln.item_code,
                location_code=ln.location_code,
                uom_code=ln.uom_code,
                description=f"[UNDO] {ln.description}",
                quantity=-Decimal(ln.quantity),
                quantity_invoiced=Decimal("0"),
                unit_cost=ln.unit_cost,
                vat_prod_group_code=ln.vat_prod_group_code,
                item_ledger_entry_no=rev_ile_no,
                is_correction=True,
                undone=True,
            )
        )

        # 回退原 PO 行的 quantity_received
        if ln.order_no and ln.order_line_no:
            po_hdr = db.execute(
                select(PurchaseHeader).where(PurchaseHeader.document_no == ln.order_no)
            ).scalars().first()
            if po_hdr is not None:
                for po_ln in po_hdr.lines:
                    if po_ln.line_no == ln.order_line_no:
                        po_ln.quantity_received = max(
                            Decimal("0"), Decimal(po_ln.quantity_received) - Decimal(ln.quantity)
                        )
                        if po_ln.receipt_item_entry_no == ln.item_ledger_entry_no:
                            po_ln.receipt_item_entry_no = None
                all_zero = all(
                    Decimal(x.quantity_received) == 0 and Decimal(x.quantity_invoiced) == 0
                    for x in po_hdr.lines
                )
                if all_zero and po_hdr.status == PurchaseDocStatus.PARTIALLY_POSTED.value:
                    po_hdr.status = PurchaseDocStatus.RELEASED.value

    if not reversed_lines:
        raise ValidationError(f"收货单 {rcpt.receipt_no} 没有可撤销的行")

    tx_no = buf.flush_to_gl(db, user_id=user_id)
    if tx_no is not None:
        bind_inventory_gl_transaction(
            db, ile_nos=created_iles, ve_nos=created_ves, gl_transaction_no=tx_no
        )
    db.flush()

    return UndoReceiptOut(
        receipt_no=rcpt.receipt_no,
        gl_transaction_no=tx_no,
        reversed_line_nos=reversed_lines,
        reversed_item_entry_nos=reversed_iles,
    )
