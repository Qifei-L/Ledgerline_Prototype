"""Stage 5–7：销售 7 阶段主过账管线编排器（对标 BC Codeunit 80）与撤销发货（Undo Shipment）。"""

from __future__ import annotations

from decimal import Decimal

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, NotFoundError, ValidationError
from app.modules.assets import bind_fa_gl_transaction
from app.modules.gl import resolve_dimension_set
from app.modules.inventory import (
    ItemJournalPostIn,
    bind_inventory_gl_transaction,
    get_item_dto,
    post_item_journal,
    resolve_inventory_accounts,
)
from app.modules.receivables import (
    CustomerDocType,
    apply_customer_entry_to_doc,
    get_customer_dto,
    record_customer_ledger_entry,
    resolve_customer_accounts,
)
from app.modules.sales.models import (
    PostedSalesShipmentHeader,
    PostedSalesShipmentLine,
    SalesDocStatus,
    SalesDocType,
    SalesHeader,
    SalesLineType,
)
from app.modules.sales.posting.buffer import (
    SalesGlPostingBuffer,
    SalesPostingContext,
    get_lcy_step,
)
from app.modules.sales.posting.calculator import calculate_sales_amounts
from app.modules.sales.posting.dispatch import (
    dispatch_sales_invoice,
    dispatch_sales_ship,
)
from app.modules.sales.posting.posted_docs import (
    create_posted_cr_memo_archive,
    create_posted_invoice_archive,
    create_posted_shipment_archive,
    next_posted_cm_no,
    next_posted_invoice_no,
    next_posted_shipment_no,
)
from app.modules.sales.posting.validator import validate_sales_posting
from app.modules.sales.schemas import (
    SalesDocumentOut,
    SalesPostIn,
    SalesPostOut,
    UndoShipmentIn,
    UndoShipmentOut,
)
from app.modules.tax import commit_trade_vat_entries


def execute_sales_posting(
    db: Session,
    hdr: SalesHeader,
    payload: SalesPostIn,
    *,
    user_id: str,
) -> tuple[SalesPostOut, SalesPostingContext]:
    customer = get_customer_dto(db, hdr.customer_code)
    pdate = payload.posting_date or hdr.posting_date
    if payload.external_document_no:
        hdr.external_document_no = payload.external_document_no.strip()

    # Stage 1: 全量前置校验
    qty_to_ship_map, qty_to_inv_map = validate_sales_posting(
        db, hdr, payload, customer_blocked=customer.blocked
    )

    is_credit = hdr.document_type in (SalesDocType.CREDIT_MEMO.value, SalesDocType.RETURN_ORDER.value)
    dim_set_id = resolve_dimension_set(db, payload.dimensions) if payload.dimensions else None
    ar_acct_id, rev_acct_id = resolve_customer_accounts(db, hdr.customer_code)

    ctx = SalesPostingContext(
        header=hdr,
        customer=customer,
        posting_date=pdate,
        lcy_step=get_lcy_step(db),
        ar_account_id=ar_acct_id,
        revenue_account_id=rev_acct_id,
        dimension_set_id=dim_set_id,
        dimensions=payload.dimensions,
        user_id=user_id,
        ship=payload.ship,
        invoice=payload.invoice,
        is_credit=is_credit,
    )

    shipment_no: str | None = None
    has_item_ship = any(
        qty_to_ship_map.get(ln.line_no, Decimal("0")) > 0 and ln.line_type == SalesLineType.ITEM.value
        for ln in hdr.lines
    )
    if payload.ship and not is_credit and has_item_ship:
        shipment_no = next_posted_shipment_no(db, pdate)
        ctx.posted_shipment_no = shipment_no

    posted_fin_no = hdr.document_no
    if payload.invoice:
        if is_credit:
            posted_fin_no = next_posted_cm_no(db, pdate)
            ctx.posted_credit_memo_no = posted_fin_no
        else:
            posted_fin_no = next_posted_invoice_no(db, pdate)
            ctx.posted_invoice_no = posted_fin_no

    # Stage 2: 折扣与销项税计算
    calculate_sales_amounts(
        db,
        ctx,
        payload,
        qty_to_ship_map=qty_to_ship_map,
        qty_to_inv_map=qty_to_inv_map,
        posted_doc_no=posted_fin_no,
    )

    # 客户信用额度检查必须在写总账/存货前优先执行（或者依赖 record_customer_ledger_entry 抛 409 回滚）
    # Stage 4: 子账分发
    line_ile_map: dict[int, int] = {}
    if payload.ship and not payload.invoice:
        assert shipment_no is not None
        line_ile_map = dispatch_sales_ship(db, ctx, shipment_no=shipment_no)
    else:
        line_ile_map = dispatch_sales_invoice(db, ctx, posted_doc_no=posted_fin_no)

    # Stage 3: 写入不可变归档表
    ship_archive = None
    if shipment_no is not None and line_ile_map:
        ship_archive = create_posted_shipment_archive(db, ctx, shipment_no=shipment_no, line_ile_map=line_ile_map)
        hdr.last_shipment_no = shipment_no

    inv_archive = None
    cm_archive = None
    if payload.invoice:
        if is_credit:
            cm_archive = create_posted_cr_memo_archive(db, ctx, cm_no=posted_fin_no)
            hdr.last_invoice_no = posted_fin_no
        else:
            inv_archive = create_posted_invoice_archive(db, ctx, invoice_no=posted_fin_no)
            hdr.last_invoice_no = posted_fin_no

    # Stage 5: 写入客户应收台账（含信用额度 409 校验；若超限则整个事务自动回滚） + 单一总账凭证过账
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
        if ship_archive is not None:
            ship_archive.gl_transaction_no = tx_no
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

    if payload.invoice:
        ar_net = ctx.net_receivable_lcy if not is_credit else ctx.total_amount_lcy
        signed_ar = -ar_net if is_credit else ar_net
        cle = record_customer_ledger_entry(
            db,
            customer_code=hdr.customer_code,
            posting_date=pdate,
            due_date=hdr.due_date,
            document_type=CustomerDocType.CREDIT_MEMO if is_credit else CustomerDocType.INVOICE,
            document_no=posted_fin_no,
            external_document_no=hdr.external_document_no,
            signed_amount_lcy=signed_ar,
            gl_transaction_no=tx_no,
            description=hdr.description or f"{hdr.document_type} {hdr.document_no}",
            user_id=user_id,
        )
        ctx.customer_ledger_entry_no = cle.entry_no
        if inv_archive is not None:
            inv_archive.customer_ledger_entry_no = cle.entry_no
        if cm_archive is not None:
            cm_archive.customer_ledger_entry_no = cle.entry_no

        eff_applies_to = (payload.applies_to_doc_no or hdr.applies_to_doc_no or "").strip()
        if eff_applies_to:
            applied_eno, applied_amt = apply_customer_entry_to_doc(
                db,
                source_entry_no=cle.entry_no,
                target_document_no=eff_applies_to,
                posting_date=pdate,
            )
            ctx.applied_entry_no = applied_eno
            ctx.applied_amount_lcy = applied_amt

    # Stage 6: 回写原始销售单行数量与单据状态
    for cl in ctx.computed_lines:
        ln = cl.line
        if cl.qty_to_ship > 0:
            ln.quantity_shipped = Decimal(ln.quantity_shipped) + cl.qty_to_ship
        if cl.qty_to_invoice != 0:
            ln.quantity_invoiced = Decimal(ln.quantity_invoiced) + cl.qty_to_invoice
        ln.qty_to_ship = Decimal("0")
        ln.qty_to_invoice = Decimal("0")

    if payload.invoice:
        hdr.subtotal_lcy = ctx.subtotal_lcy
        hdr.tax_amount_lcy = ctx.tax_amount_lcy
        hdr.total_amount_lcy = ctx.total_amount_lcy
        if ctx.prepayment_deducted_lcy > 0:
            hdr.prepayment_deducted_lcy = Decimal(hdr.prepayment_deducted_lcy or 0) + ctx.prepayment_deducted_lcy

    all_invoiced = all(abs(Decimal(ln.quantity_invoiced)) >= abs(Decimal(ln.quantity)) for ln in hdr.lines)
    hdr.status = SalesDocStatus.POSTED.value if all_invoiced else SalesDocStatus.PARTIALLY_POSTED.value

    db.flush()
    db.refresh(hdr)

    gl_tx_nos = [tx_no] if tx_no is not None else []
    out = SalesPostOut(
        document=SalesDocumentOut.model_validate(hdr),
        document_no=hdr.document_no,
        status=hdr.status,
        gl_transaction_no=tx_no,
        gl_transaction_nos=gl_tx_nos,
        posted_shipment_no=ctx.posted_shipment_no,
        posted_invoice_no=ctx.posted_invoice_no,
        posted_credit_memo_no=ctx.posted_credit_memo_no,
        shipped_item_entry_nos=ctx.shipped_item_entry_nos,
        customer_ledger_entry_no=ctx.customer_ledger_entry_no,
        vat_entry_nos=ctx.vat_entry_nos,
        subtotal_lcy=ctx.subtotal_lcy if payload.invoice else Decimal(hdr.subtotal_lcy),
        invoice_discount_lcy=ctx.invoice_discount_lcy,
        tax_amount_lcy=ctx.tax_amount_lcy if payload.invoice else Decimal(hdr.tax_amount_lcy),
        total_amount_lcy=ctx.total_amount_lcy if payload.invoice else Decimal(hdr.total_amount_lcy),
        prepayment_deducted_lcy=ctx.prepayment_deducted_lcy,
        net_receivable_lcy=ctx.net_receivable_lcy if payload.invoice else Decimal("0"),
        applied_entry_no=ctx.applied_entry_no,
        applied_amount_lcy=ctx.applied_amount_lcy,
    )
    return out, ctx


def undo_sales_shipment(
    db: Session,
    shipment_no: str,
    payload: UndoShipmentIn,
    *,
    user_id: str,
) -> UndoShipmentOut:
    """BC 风格撤销发货（Undo Shipment）：仅允许撤销未开票发货行，追加红字冲正行并回退原 SO 已发数量。"""
    ship = db.execute(
        select(PostedSalesShipmentHeader).where(
            PostedSalesShipmentHeader.shipment_no == shipment_no.strip().upper()
        )
    ).scalars().first()
    if ship is None:
        raise NotFoundError(f"已过账销售发货单不存在: {shipment_no}")

    target_line_nos = set(payload.line_nos) if payload.line_nos else None
    pdate = payload.posting_date or ship.posting_date
    buf = SalesGlPostingBuffer()
    reversed_lines: list[int] = []
    reversed_iles: list[int] = []
    created_iles: list[int] = []
    created_ves: list[int] = []

    orig_lines = [ln for ln in ship.lines if not ln.is_correction]
    max_line_no = max((ln.line_no for ln in ship.lines), default=0)

    for ln in orig_lines:
        if target_line_nos is not None and ln.line_no not in target_line_nos:
            continue
        if ln.undone:
            raise ConflictError(f"发货单 {ship.shipment_no} 行 #{ln.line_no} 已被撤销")
        if Decimal(ln.quantity_invoiced) > 0:
            raise ConflictError(
                f"发货单 {ship.shipment_no} 行 #{ln.line_no} 已开票 {ln.quantity_invoiced}，禁止撤销发货（请改用销售贷项通知单）"
            )

        item_dto = get_item_dto(db, ln.item_code)
        inv_accts = resolve_inventory_accounts(
            db, location_code=ln.location_code, inv_posting_group_code=item_dto.inv_posting_group_code
        )
        res = post_item_journal(
            db,
            ItemJournalPostIn(
                posting_date=pdate,
                entry_type="positive_adjmt",
                document_type="undo_sales_shipment",
                document_no=f"UNDO-{ship.shipment_no}",
                item_code=ln.item_code,
                location_code=ln.location_code,
                uom_code=ln.uom_code,
                quantity=Decimal(ln.quantity),
                unit_cost=Decimal(item_dto.unit_cost),
                expected_cost=True,
                offset_gl_account_id=inv_accts.interim_account_id or inv_accts.cogs_account_id,
                description=payload.reason or f"Undo Shipment {ship.shipment_no} L{ln.line_no}",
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
        ship.lines.append(
            PostedSalesShipmentLine(
                line_no=max_line_no,
                order_no=ln.order_no,
                order_line_no=ln.order_line_no,
                item_code=ln.item_code,
                location_code=ln.location_code,
                uom_code=ln.uom_code,
                description=f"[UNDO] {ln.description}",
                quantity=-Decimal(ln.quantity),
                quantity_invoiced=Decimal("0"),
                unit_price=ln.unit_price,
                vat_prod_group_code=ln.vat_prod_group_code,
                item_ledger_entry_no=rev_ile_no,
                is_correction=True,
                undone=True,
            )
        )

        if ln.order_no and ln.order_line_no:
            so_hdr = db.execute(
                select(SalesHeader).where(SalesHeader.document_no == ln.order_no)
            ).scalars().first()
            if so_hdr is not None:
                for so_ln in so_hdr.lines:
                    if so_ln.line_no == ln.order_line_no:
                        so_ln.quantity_shipped = max(
                            Decimal("0"), Decimal(so_ln.quantity_shipped) - Decimal(ln.quantity)
                        )
                        if so_ln.shipment_item_entry_no == ln.item_ledger_entry_no:
                            so_ln.shipment_item_entry_no = None
                all_zero = all(
                    Decimal(x.quantity_shipped) == 0 and Decimal(x.quantity_invoiced) == 0
                    for x in so_hdr.lines
                )
                if all_zero and so_hdr.status == SalesDocStatus.PARTIALLY_POSTED.value:
                    so_hdr.status = SalesDocStatus.RELEASED.value

    if not reversed_lines:
        raise ValidationError(f"发货单 {ship.shipment_no} 没有可撤销的行")

    tx_no = buf.flush_to_gl(db, user_id=user_id)
    if tx_no is not None:
        bind_inventory_gl_transaction(
            db, ile_nos=created_iles, ve_nos=created_ves, gl_transaction_no=tx_no
        )
    db.flush()

    return UndoShipmentOut(
        shipment_no=ship.shipment_no,
        gl_transaction_no=tx_no,
        reversed_line_nos=reversed_lines,
        reversed_item_entry_nos=reversed_iles,
    )
