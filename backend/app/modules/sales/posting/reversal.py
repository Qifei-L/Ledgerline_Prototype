"""已过账销售发票一键取消（Cancel）与更正（Correct）引擎（对标 BC Codeunit 1301 Correct Posted Sales Invoice）。"""

from __future__ import annotations

from decimal import Decimal

from sqlalchemy import func, select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, NotFoundError, ValidationError
from app.modules.receivables import get_customer_entry_dto
from app.modules.sales.models import (
    PostedSalesInvoiceHeader,
    SalesDocStatus,
    SalesDocType,
    SalesHeader,
    SalesLine,
    SalesLineType,
)
from app.modules.sales.posting.pipeline import execute_sales_posting
from app.modules.sales.schemas import (
    CancelPostedSalesInvoiceIn,
    CancelPostedSalesInvoiceOut,
    SalesDocumentOut,
    SalesPostIn,
)


def _next_work_doc_no(db: Session, prefix: str, ref_date) -> str:
    cnt = int(db.execute(select(func.count(SalesHeader.id))).scalar_one() or 0) + 1
    return f"{prefix}-{ref_date.strftime('%Y%m%d')}-{cnt:04d}"


def cancel_or_correct_posted_sales_invoice(
    db: Session,
    invoice_no: str,
    payload: CancelPostedSalesInvoiceIn,
    *,
    create_correction_draft: bool,
    user_id: str,
) -> CancelPostedSalesInvoiceOut:
    """
    一键取消或更正已过账销售发票：
    1) 阻断检查：不可重复取消、不可直接取消预收款发票、原 AR 分录未被收款核销、不含固定资产处置行；
    2) 自动构建镜像红字销售贷项通知单（applies_to_doc_no = invoice_no）并走标准 7 阶段管线过账；
    3) 标记原已过账发票 cancelled=True, cancelled_by_cm_no=cm_no；
    4) Correct 模式下自动生成一份全新草稿发票供财务修改重过。
    """
    inv = (
        db.execute(
            select(PostedSalesInvoiceHeader).where(
                PostedSalesInvoiceHeader.invoice_no == invoice_no.strip()
            )
        )
        .scalars()
        .first()
    )
    if inv is None:
        raise NotFoundError(f"已过账销售发票不存在: {invoice_no}")
    if inv.cancelled:
        raise ConflictError(f"已过账销售发票 {inv.invoice_no} 已被 {inv.cancelled_by_cm_no} 取消，不可重复取消")
    if inv.is_prepayment:
        raise ConflictError("预收款发票请通过销售订单的预收款贷项通知单接口冲销")
    if Decimal(inv.prepayment_deducted_lcy or 0) > 0:
        raise ConflictError("已冲减预收款的最终发票暂不支持一键取消，请手工开具贷项通知单处理")

    if inv.customer_ledger_entry_no is not None:
        cle = get_customer_entry_dto(db, inv.customer_ledger_entry_no)
        if Decimal(cle.remaining_amount_lcy) != Decimal(cle.original_amount_lcy):
            raise ConflictError(
                f"已过账销售发票 {inv.invoice_no} 对应的应收分录 #{cle.entry_no} 已被部分或全部核销，禁止直接取消"
            )

    for ln in inv.lines:
        if ln.line_type == SalesLineType.FIXED_ASSET.value:
            raise ValidationError(f"发票 {inv.invoice_no} 包含固定资产处置行，不支持一键取消")

    pdate = payload.posting_date or inv.posting_date
    cm_work_no = _next_work_doc_no(db, "SCM-CANC", pdate)
    cm_hdr = SalesHeader(
        document_type=SalesDocType.CREDIT_MEMO.value,
        document_no=cm_work_no,
        customer_code=inv.customer_code,
        external_document_no=f"CANCEL-{inv.external_document_no}" if inv.external_document_no else "",
        order_date=pdate,
        posting_date=pdate,
        due_date=pdate,
        currency_code=inv.currency_code,
        vat_bus_group_code=inv.vat_bus_group_code,
        prices_include_vat=inv.prices_include_vat,
        invoice_discount_pct=Decimal("0"),
        invoice_discount_amount_lcy=Decimal(inv.invoice_discount_lcy or 0),
        applies_to_doc_no=inv.invoice_no,
        status=SalesDocStatus.RELEASED.value,
        description=(payload.reason.strip() or f"Cancel Posted Sales Invoice {inv.invoice_no}"),
        created_by=user_id,
    )
    for ln in inv.lines:
        cm_hdr.lines.append(
            SalesLine(
                line_no=ln.line_no,
                line_type=ln.line_type,
                item_code=ln.item_code,
                fa_code=ln.fa_code,
                gl_account_id=ln.gl_account_id,
                location_code=ln.location_code,
                description=ln.description,
                quantity=Decimal(ln.quantity),
                unit_price=Decimal(ln.unit_price),
                line_discount_pct=Decimal(ln.line_discount_pct or 0),
                line_discount_amount_lcy=Decimal(ln.line_discount_lcy or 0),
                line_amount=Decimal(ln.net_amount_lcy or 0),
                vat_prod_group_code=ln.vat_prod_group_code,
            )
        )
    db.add(cm_hdr)
    db.flush()

    post_out, _ctx = execute_sales_posting(
        db,
        cm_hdr,
        SalesPostIn(
            posting_date=pdate,
            ship=False,
            invoice=True,
            applies_to_doc_no=inv.invoice_no,
            dimensions=payload.dimensions,
        ),
        user_id=user_id,
    )

    posted_cm_no = post_out.posted_credit_memo_no or cm_hdr.document_no
    inv.cancelled = True
    inv.cancelled_by_cm_no = posted_cm_no
    db.flush()

    correction_draft_out: SalesDocumentOut | None = None
    if create_correction_draft:
        draft_no = _next_work_doc_no(db, "SI-CORR", pdate)
        draft = SalesHeader(
            document_type=SalesDocType.INVOICE.value,
            document_no=draft_no,
            customer_code=inv.customer_code,
            external_document_no="",
            order_date=pdate,
            posting_date=pdate,
            due_date=inv.due_date,
            currency_code=inv.currency_code,
            vat_bus_group_code=inv.vat_bus_group_code,
            prices_include_vat=inv.prices_include_vat,
            invoice_discount_pct=Decimal("0"),
            invoice_discount_amount_lcy=Decimal(inv.invoice_discount_lcy or 0),
            status=SalesDocStatus.DRAFT.value,
            description=f"Correction of {inv.invoice_no}",
            created_by=user_id,
        )
        for ln in inv.lines:
            draft.lines.append(
                SalesLine(
                    line_no=ln.line_no,
                    line_type=ln.line_type,
                    item_code=ln.item_code,
                    fa_code=ln.fa_code,
                    gl_account_id=ln.gl_account_id,
                    location_code=ln.location_code,
                    description=ln.description,
                    quantity=Decimal(ln.quantity),
                    unit_price=Decimal(ln.unit_price),
                    line_discount_pct=Decimal(ln.line_discount_pct or 0),
                    line_discount_amount_lcy=Decimal(ln.line_discount_lcy or 0),
                    line_amount=Decimal(ln.net_amount_lcy or 0),
                    vat_prod_group_code=ln.vat_prod_group_code,
                )
            )
        db.add(draft)
        db.flush()
        db.refresh(draft)
        correction_draft_out = SalesDocumentOut.model_validate(draft)

    return CancelPostedSalesInvoiceOut(
        cancelled_invoice_no=inv.invoice_no,
        credit_memo_no=posted_cm_no,
        gl_transaction_no=post_out.gl_transaction_no,
        customer_ledger_entry_no=post_out.customer_ledger_entry_no,
        applied_entry_no=post_out.applied_entry_no,
        applied_amount_lcy=post_out.applied_amount_lcy,
        correction_draft=correction_draft_out,
    )
