"""销售预过账模拟（Preview Posting）：Savepoint 全真演练后强制回滚，零数据污染。"""

from __future__ import annotations

from decimal import Decimal

from sqlalchemy.orm import Session

from app.modules.sales.models import SalesHeader
from app.modules.sales.posting.pipeline import execute_sales_posting
from app.modules.sales.schemas import (
    SalesPostIn,
    SalesPreviewGlLineOut,
    SalesPreviewOut,
)


def preview_sales_posting(
    db: Session,
    hdr: SalesHeader,
    payload: SalesPostIn,
    *,
    user_id: str,
) -> SalesPreviewOut:
    sp = db.begin_nested()
    try:
        out, ctx = execute_sales_posting(db, hdr, payload, user_id=user_id)
        gl_preview = [
            SalesPreviewGlLineOut(
                account_id=ln.account_id,
                amount=Decimal(ln.amount),
                description=ln.description,
                document_no=ln.document_no,
                source_code=ln.source_code or "SALES",
            )
            for ln in ctx.gl_buffer.lines
        ]
        result = SalesPreviewOut(
            document_no=hdr.document_no,
            simulated_status=out.status,
            gl_lines=gl_preview,
            total_debit_lcy=ctx.gl_buffer.total_debit,
            total_credit_lcy=ctx.gl_buffer.total_credit,
            balanced=(ctx.gl_buffer.net_balance == 0),
            vat_entry_count=len(ctx.vat_entry_nos),
            inventory_entry_count=len(ctx.created_ile_nos),
            customer_receivable_lcy=ctx.total_amount_lcy if payload.invoice else Decimal("0"),
            subtotal_lcy=out.subtotal_lcy,
            invoice_discount_lcy=out.invoice_discount_lcy,
            tax_amount_lcy=out.tax_amount_lcy,
            total_amount_lcy=out.total_amount_lcy,
        )
    finally:
        sp.rollback()
        db.expire_all()
    return result
