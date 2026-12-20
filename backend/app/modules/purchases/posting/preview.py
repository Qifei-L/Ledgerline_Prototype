"""BC 风格预过账模拟（Preview Posting）：基于数据库 Savepoint 全真演练后强制回滚，零数据污染。"""

from __future__ import annotations

from decimal import Decimal

from sqlalchemy.orm import Session

from app.modules.purchases.models import PurchaseHeader
from app.modules.purchases.posting.pipeline import execute_purchase_posting
from app.modules.purchases.schemas import (
    PreviewGlLineOut,
    PurchasePostIn,
    PurchasePreviewOut,
)


def preview_purchase_posting(
    db: Session,
    hdr: PurchaseHeader,
    payload: PurchasePostIn,
    *,
    user_id: str,
) -> PurchasePreviewOut:
    """
    在嵌套事务 Savepoint (`db.begin_nested()`) 中执行真实 7 阶段过账管线，
    捕获完整总账借贷预览、税账/存货/应付影响后立即回滚 Savepoint。
    """
    sp = db.begin_nested()
    try:
        out, ctx = execute_purchase_posting(db, hdr, payload, user_id=user_id)
        gl_preview = [
            PreviewGlLineOut(
                account_id=ln.account_id,
                amount=Decimal(ln.amount),
                description=ln.description,
                document_no=ln.document_no,
                source_code=ln.source_code or "PURCH",
            )
            for ln in ctx.gl_buffer.lines
        ]
        result = PurchasePreviewOut(
            document_no=hdr.document_no,
            simulated_status=out.status,
            gl_lines=gl_preview,
            total_debit_lcy=ctx.gl_buffer.total_debit,
            total_credit_lcy=ctx.gl_buffer.total_credit,
            balanced=(ctx.gl_buffer.net_balance == 0),
            vat_entry_count=len(ctx.vat_entry_nos),
            has_wht_entry=(ctx.wht_entry_no is not None),
            inventory_entry_count=len(ctx.created_ile_nos),
            vendor_payable_lcy=ctx.net_payable_lcy,
            subtotal_lcy=out.subtotal_lcy,
            invoice_discount_lcy=out.invoice_discount_lcy,
            tax_amount_lcy=out.tax_amount_lcy,
            non_deductible_vat_lcy=out.non_deductible_vat_lcy,
            wht_amount_lcy=out.wht_amount_lcy,
            total_amount_lcy=out.total_amount_lcy,
        )
    finally:
        sp.rollback()
        db.expire_all()
    return result
