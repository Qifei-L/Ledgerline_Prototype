"""Stage 4：销售子账分发引擎（存货出库/COGS、固定资产处置、主营收入、销项税统一写入 GL Buffer）。"""

from __future__ import annotations

from decimal import Decimal

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import ValidationError
from app.modules.assets import FaDisposalPostIn, post_disposal
from app.modules.gl import PostingLineInput
from app.modules.inventory import (
    ExpectedCostFinalizeIn,
    ItemJournalPostIn,
    finalize_expected_cost,
    get_item_dto,
    post_item_journal,
    resolve_inventory_accounts,
)
from app.modules.sales.models import PostedSalesShipmentLine, SalesLineType
from app.modules.sales.posting.buffer import SalesPostingContext


def dispatch_sales_ship(
    db: Session,
    ctx: SalesPostingContext,
    *,
    shipment_no: str,
) -> dict[int, int]:
    """仅发货模式（Expected COGS 暂估出库），返回 {order_line_no: item_ledger_entry_no}。"""
    hdr = ctx.header
    line_ile_map: dict[int, int] = {}

    for cl in ctx.computed_lines:
        if cl.qty_to_ship <= 0 or cl.line.line_type != SalesLineType.ITEM.value:
            continue
        ln = cl.line
        res = post_item_journal(
            db,
            ItemJournalPostIn(
                posting_date=ctx.posting_date,
                entry_type="sale",
                document_type="sales_shipment",
                document_no=shipment_no,
                item_code=ln.item_code,  # type: ignore[arg-type]
                location_code=ln.location_code,  # type: ignore[arg-type]
                uom_code=ln.uom_code,
                quantity=cl.qty_to_ship,
                expected_cost=True,
                lot_no=ln.lot_no,
                serial_no=ln.serial_no,
                applies_to_entry_no=ln.applies_to_item_entry_no,
                description=f"SO Shipment {hdr.document_no} L{ln.line_no}",
                dimensions=ctx.dimensions or {},
            ),
            user_id=ctx.user_id,
            gl_buffer=ctx.gl_buffer.lines,
        )
        ile_no = res.ledger_entries[0].entry_no
        line_ile_map[ln.line_no] = ile_no
        ctx.created_ile_nos.append(ile_no)
        ctx.created_ve_nos.extend(v.entry_no for v in res.value_entries)
        ctx.shipped_item_entry_nos.append(ile_no)
        ln.shipment_item_entry_no = ile_no

    return line_ile_map


def dispatch_sales_invoice(
    db: Session,
    ctx: SalesPostingContext,
    *,
    posted_doc_no: str,
) -> dict[int, int]:
    """
    执行销售发票/贷项通知单子账分发：
    - ITEM：暂估 COGS 转正 / 直接发货并开票 / 退货入库冲销 COGS，同时确认主营收入与应收
    - FIXED_ASSET：固定资产处置（冲原值+累折+计处置损益，直接借记应收）
    - GL_ACCOUNT：直接确认指定收入科目与应收
    - TAX：销项税 GL 行及应收配平腿
    """
    hdr = ctx.header
    line_ile_map: dict[int, int] = {}
    doc_type_str = "sales_credit_memo" if ctx.is_credit else "sales_invoice"
    sign = Decimal("-1") if ctx.is_credit else Decimal("1")

    for cl in ctx.computed_lines:
        if cl.qty_to_invoice == 0:
            continue
        ln = cl.line
        net_amt = cl.net_excl_vat_lcy

        if ln.line_type == SalesLineType.ITEM.value:
            # 1) 收入与应收（Dr AR / Cr Revenue；红字反向）
            if net_amt != 0:
                ctx.gl_buffer.add(
                    PostingLineInput(
                        line_no=0,
                        account_id=ctx.ar_account_id,
                        posting_date=ctx.posting_date,
                        document_date=ctx.posting_date,
                        document_no=posted_doc_no,
                        amount=net_amt * sign,
                        description=f"AR {hdr.customer_code} {posted_doc_no} L{ln.line_no}",
                        document_type=doc_type_str,
                        dimension_set_id=ctx.dimension_set_id,
                        source_code="SALES",
                        system_created=True,
                    )
                )
                ctx.gl_buffer.add(
                    PostingLineInput(
                        line_no=0,
                        account_id=ctx.revenue_account_id,
                        posting_date=ctx.posting_date,
                        document_date=ctx.posting_date,
                        document_no=posted_doc_no,
                        amount=-net_amt * sign,
                        description=ln.description or f"Sales Revenue {posted_doc_no} L{ln.line_no}",
                        document_type=doc_type_str,
                        dimension_set_id=ctx.dimension_set_id,
                        source_code="SALES",
                        system_created=True,
                    )
                )

            # 2) 存货与主营业务成本（COGS）
            if ctx.is_credit:
                item_dto = get_item_dto(db, ln.item_code)  # type: ignore[arg-type]
                inv_accts = resolve_inventory_accounts(
                    db,
                    location_code=ln.location_code,  # type: ignore[arg-type]
                    inv_posting_group_code=item_dto.inv_posting_group_code,
                )
                res = post_item_journal(
                    db,
                    ItemJournalPostIn(
                        posting_date=ctx.posting_date,
                        entry_type="positive_adjmt",
                        document_type="sales_credit_memo",
                        document_no=posted_doc_no,
                        item_code=ln.item_code,  # type: ignore[arg-type]
                        location_code=ln.location_code,  # type: ignore[arg-type]
                        uom_code=ln.uom_code,
                        quantity=cl.qty_to_invoice,
                        unit_cost=Decimal(item_dto.unit_cost),
                        expected_cost=False,
                        offset_gl_account_id=inv_accts.cogs_account_id,
                            interim_gl_account_id=inv_accts.interim_account_id or inv_accts.cogs_account_id,
                        lot_no=ln.lot_no,
                        serial_no=ln.serial_no,
                        description=f"Sales Return {posted_doc_no} L{ln.line_no}",
                        dimensions=ctx.dimensions or {},
                    ),
                    user_id=ctx.user_id,
                    gl_buffer=ctx.gl_buffer.lines,
                )
                ctx.created_ile_nos.extend(e.entry_no for e in res.ledger_entries)
                ctx.created_ve_nos.extend(v.entry_no for v in res.value_entries)
            else:
                target_ile_no = _resolve_target_shipment_ile(db, ln)
                if target_ile_no is not None and cl.qty_to_ship == 0:
                    item_dto = get_item_dto(db, ln.item_code)  # type: ignore[arg-type]
                    inv_accts = resolve_inventory_accounts(
                        db,
                        location_code=ln.location_code,  # type: ignore[arg-type]
                        inv_posting_group_code=item_dto.inv_posting_group_code,
                    )
                    res = finalize_expected_cost(
                        db,
                        ExpectedCostFinalizeIn(
                            posting_date=ctx.posting_date,
                            document_no=posted_doc_no,
                            target_entry_no=target_ile_no,
                            invoiced_quantity=cl.qty_to_invoice,
                            actual_unit_cost=Decimal("0"),
                            offset_gl_account_id=inv_accts.cogs_account_id,
                            interim_gl_account_id=inv_accts.interim_account_id or inv_accts.cogs_account_id,
                            auto_adjust_cost=False,
                            description=f"Finalize COGS {posted_doc_no} L{ln.line_no}",
                            dimensions=ctx.dimensions or {},
                        ),
                        user_id=ctx.user_id,
                        gl_buffer=ctx.gl_buffer.lines,
                    )
                    ctx.created_ve_nos.extend(v.entry_no for v in res.value_entries)
                    if ln.shipment_no and ln.shipment_line_no:
                        _mark_shipment_line_invoiced(db, ln.shipment_no, ln.shipment_line_no, cl.qty_to_invoice)
                else:
                    res = post_item_journal(
                        db,
                        ItemJournalPostIn(
                            posting_date=ctx.posting_date,
                            entry_type="sale",
                            document_type="sales_invoice",
                            document_no=posted_doc_no,
                            item_code=ln.item_code,  # type: ignore[arg-type]
                            location_code=ln.location_code,  # type: ignore[arg-type]
                            uom_code=ln.uom_code,
                            quantity=cl.qty_to_invoice,
                            expected_cost=False,
                            lot_no=ln.lot_no,
                            serial_no=ln.serial_no,
                            applies_to_entry_no=ln.applies_to_item_entry_no,
                            description=f"Sales Ship+Inv {posted_doc_no} L{ln.line_no}",
                            dimensions=ctx.dimensions or {},
                        ),
                        user_id=ctx.user_id,
                        gl_buffer=ctx.gl_buffer.lines,
                    )
                    ile_no = res.ledger_entries[0].entry_no
                    line_ile_map[ln.line_no] = ile_no
                    ln.shipment_item_entry_no = ile_no
                    ctx.created_ile_nos.append(ile_no)
                    ctx.created_ve_nos.extend(v.entry_no for v in res.value_entries)
                    ctx.shipped_item_entry_nos.append(ile_no)

        elif ln.line_type == SalesLineType.FIXED_ASSET.value:
            if ctx.is_credit:
                raise ValidationError("固定资产处置不可通过销售贷项通知单红字冲销")
            fa_res = post_disposal(
                db,
                FaDisposalPostIn(
                    fa_code=ln.fa_code,  # type: ignore[arg-type]
                    depreciation_book_code="COMPANY",
                    posting_date=ctx.posting_date,
                    document_no=posted_doc_no,
                    proceeds_amount=net_amt,
                    proceeds_gl_account_id=ctx.ar_account_id,
                    description=f"FA Disposal via {posted_doc_no} L{ln.line_no}",
                    dimensions=ctx.dimensions or {},
                ),
                user_id=ctx.user_id,
                gl_buffer=ctx.gl_buffer.lines,
            )
            ctx.created_fa_entry_nos.extend(e.entry_no for e in fa_res.ledger_entries)

        else:
            # GL_ACCOUNT 直接服务/其他收入行
            if net_amt != 0:
                ctx.gl_buffer.add(
                    PostingLineInput(
                        line_no=0,
                        account_id=ctx.ar_account_id,
                        posting_date=ctx.posting_date,
                        document_date=ctx.posting_date,
                        document_no=posted_doc_no,
                        amount=net_amt * sign,
                        description=f"AR {hdr.customer_code} {posted_doc_no} L{ln.line_no}",
                        document_type=doc_type_str,
                        dimension_set_id=ctx.dimension_set_id,
                        source_code="SALES",
                        system_created=True,
                    )
                )
                ctx.gl_buffer.add(
                    PostingLineInput(
                        line_no=0,
                        account_id=ln.gl_account_id,  # type: ignore[arg-type]
                        posting_date=ctx.posting_date,
                        document_date=ctx.posting_date,
                        document_no=posted_doc_no,
                        amount=-net_amt * sign,
                        description=ln.description or f"Sales {posted_doc_no} L{ln.line_no}",
                        document_type=doc_type_str,
                        dimension_set_id=ctx.dimension_set_id,
                        source_code="SALES",
                        system_created=True,
                    )
                )

        # 写入该行销项税 GL 行及 AR 配平腿
        if cl.tax_gl_lines:
            tax_net_gl = Decimal("0")
            for tgl in cl.tax_gl_lines:
                ctx.gl_buffer.add(tgl)
                tax_net_gl += Decimal(tgl.amount)
            if tax_net_gl != 0:
                ctx.gl_buffer.add(
                    PostingLineInput(
                        line_no=0,
                        account_id=ctx.ar_account_id,
                        posting_date=ctx.posting_date,
                        document_date=ctx.posting_date,
                        document_no=posted_doc_no,
                        amount=-tax_net_gl,
                        description=f"AR Tax {hdr.customer_code} {posted_doc_no} L{ln.line_no}",
                        document_type=doc_type_str,
                        dimension_set_id=ctx.dimension_set_id,
                        source_code="SALES",
                        system_created=True,
                    )
                )

    # 写入销售订单预收款自动冲减 GL 行及 AR 扣减腿
    if ctx.prepayment_deducted_lcy > 0 and ctx.prepayment_account_id is not None:
        ctx.gl_buffer.add(
            PostingLineInput(
                line_no=0,
                account_id=ctx.prepayment_account_id,
                posting_date=ctx.posting_date,
                document_date=ctx.posting_date,
                document_no=posted_doc_no,
                amount=ctx.prepayment_deducted_lcy,
                description=f"Customer Prepayment Deduction {hdr.customer_code} {posted_doc_no}",
                document_type=doc_type_str,
                dimension_set_id=ctx.dimension_set_id,
                source_code="SALES",
                system_created=True,
            )
        )
        ctx.gl_buffer.add(
            PostingLineInput(
                line_no=0,
                account_id=ctx.ar_account_id,
                posting_date=ctx.posting_date,
                document_date=ctx.posting_date,
                document_no=posted_doc_no,
                amount=-ctx.prepayment_deducted_lcy,
                description=f"AR Prepayment Deduction {hdr.customer_code} {posted_doc_no}",
                document_type=doc_type_str,
                dimension_set_id=ctx.dimension_set_id,
                source_code="SALES",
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
                        account_id=ctx.ar_account_id,
                        posting_date=ctx.posting_date,
                        document_date=ctx.posting_date,
                        document_no=posted_doc_no,
                        amount=-ptax_net,
                        description=f"AR Prepayment Tax Deduction {hdr.customer_code} {posted_doc_no}",
                        document_type=doc_type_str,
                        dimension_set_id=ctx.dimension_set_id,
                        source_code="SALES",
                        system_created=True,
                    )
                )

    return line_ile_map


def _resolve_target_shipment_ile(db: Session, ln) -> int | None:
    if ln.shipment_item_entry_no is not None:
        return int(ln.shipment_item_entry_no)
    if ln.shipment_no and ln.shipment_line_no:
        from app.modules.sales.models import PostedSalesShipmentHeader

        ship_ln = db.execute(
            select(PostedSalesShipmentLine)
            .join(PostedSalesShipmentHeader, PostedSalesShipmentLine.header_id == PostedSalesShipmentHeader.id)
            .where(
                PostedSalesShipmentHeader.shipment_no == ln.shipment_no,
                PostedSalesShipmentLine.line_no == ln.shipment_line_no,
            )
        ).scalars().first()
        if ship_ln and ship_ln.item_ledger_entry_no is not None:
            return int(ship_ln.item_ledger_entry_no)
    return None


def _mark_shipment_line_invoiced(db: Session, shipment_no: str, shipment_line_no: int, qty_invoiced: Decimal) -> None:
    from app.modules.sales.models import PostedSalesShipmentHeader

    ship_ln = db.execute(
        select(PostedSalesShipmentLine)
        .join(PostedSalesShipmentHeader, PostedSalesShipmentLine.header_id == PostedSalesShipmentHeader.id)
        .where(
            PostedSalesShipmentHeader.shipment_no == shipment_no,
            PostedSalesShipmentLine.line_no == shipment_line_no,
        )
    ).scalars().first()
    if ship_ln is not None:
        ship_ln.quantity_invoiced = Decimal(ship_ln.quantity_invoiced) + qty_invoiced
        db.flush()
