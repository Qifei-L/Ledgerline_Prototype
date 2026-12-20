"""已过账采购发票一键取消（Cancel）与更正（Correct）引擎（对标 BC Codeunit 1314 Correct Posted Purch. Invoice）。"""

from __future__ import annotations

from decimal import Decimal

from sqlalchemy import func, select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, NotFoundError, ValidationError
from app.modules.payables import get_vendor_entry_dto
from app.modules.purchases.models import (
    PostedPurchaseInvoiceHeader,
    PurchaseDocStatus,
    PurchaseDocType,
    PurchaseHeader,
    PurchaseLine,
    PurchaseLineType,
)
from app.modules.purchases.posting.pipeline import execute_purchase_posting
from app.modules.purchases.schemas import (
    CancelPostedPurchaseInvoiceIn,
    CancelPostedPurchaseInvoiceOut,
    PurchaseDocumentOut,
    PurchasePostIn,
)


def _next_work_doc_no(db: Session, prefix: str, ref_date) -> str:
    cnt = int(db.execute(select(func.count(PurchaseHeader.id))).scalar_one() or 0) + 1
    return f"{prefix}-{ref_date.strftime('%Y%m%d')}-{cnt:04d}"


def cancel_or_correct_posted_purchase_invoice(
    db: Session,
    invoice_no: str,
    payload: CancelPostedPurchaseInvoiceIn,
    *,
    create_correction_draft: bool,
    user_id: str,
) -> CancelPostedPurchaseInvoiceOut:
    """
    一键取消或更正已过账采购发票：
    1) 阻断条件检查：不得重复取消、不得为预付发票、原 AP 分录不得已被付款核销、不得含固定资产/物料附加费；
    2) 自动构建镜像红字采购贷项通知单（applies_to_doc_no = invoice_no）；
    3) 通过标准 7 阶段过账管线原子过账红字贷项通知单（冲回存货、费用、进项税、WHT，并自动核销原发票 AP 分录）；
    4) 标记原已过账发票 cancelled=True, cancelled_by_cm_no=cm_no；
    5) 若 create_correction_draft=True（Correct 模式），自动生成一张全新草稿发票供财务修改重过。
    """
    inv = (
        db.execute(
            select(PostedPurchaseInvoiceHeader).where(
                PostedPurchaseInvoiceHeader.invoice_no == invoice_no.strip()
            )
        )
        .scalars()
        .first()
    )
    if inv is None:
        raise NotFoundError(f"已过账采购发票不存在: {invoice_no}")
    if inv.cancelled:
        raise ConflictError(f"已过账采购发票 {inv.invoice_no} 已被 {inv.cancelled_by_cm_no} 取消，不可重复取消")
    if inv.is_prepayment:
        raise ConflictError("预付款发票请通过采购订单的预付款贷项通知单接口冲销")
    if Decimal(inv.prepayment_deducted_lcy or 0) > 0:
        raise ConflictError("已冲减预付款的最终发票暂不支持一键取消，请手工开具贷项通知单处理")

    # 检查 AP 分录是否已被核销
    if inv.vendor_ledger_entry_no is not None:
        vle = get_vendor_entry_dto(db, inv.vendor_ledger_entry_no)
        if Decimal(vle.remaining_amount_lcy) != Decimal(vle.original_amount_lcy):
            raise ConflictError(
                f"已过账采购发票 {inv.invoice_no} 对应的应付分录 #{vle.entry_no} 已被部分或全部核销，禁止直接取消"
            )

    for ln in inv.lines:
        if ln.line_type == PurchaseLineType.FIXED_ASSET.value:
            raise ValidationError(
                f"发票 {inv.invoice_no} 包含固定资产行，请通过固定资产处置或冲销处理，不支持一键取消"
            )
        if ln.line_type == PurchaseLineType.ITEM_CHARGE.value and ln.applies_to_item_entry_no is None:
            raise ValidationError(
                f"发票 {inv.invoice_no} 的物料附加费行 #{ln.line_no} 缺少原目标入库分录号，无法自动冲销"
            )

    pdate = payload.posting_date or inv.posting_date
    cm_work_no = _next_work_doc_no(db, "PCM-CANC", pdate)
    cm_hdr = PurchaseHeader(
        document_type=PurchaseDocType.CREDIT_MEMO.value,
        document_no=cm_work_no,
        vendor_code=inv.vendor_code,
        vendor_invoice_no=f"CANCEL-{inv.vendor_invoice_no}" if inv.vendor_invoice_no else "",
        order_date=pdate,
        posting_date=pdate,
        due_date=pdate,
        currency_code=inv.currency_code,
        vat_bus_group_code=inv.vat_bus_group_code,
        prices_include_vat=inv.prices_include_vat,
        invoice_discount_pct=Decimal("0"),
        invoice_discount_amount_lcy=Decimal(inv.invoice_discount_lcy or 0),
        wht_tax_type_code=inv.wht_tax_type_code,
        applies_to_doc_no=inv.invoice_no,
        status=PurchaseDocStatus.RELEASED.value,
        description=(payload.reason.strip() or f"Cancel Posted Purchase Invoice {inv.invoice_no}"),
        created_by=user_id,
    )
    for ln in inv.lines:
        cm_hdr.lines.append(
            PurchaseLine(
                line_no=ln.line_no,
                line_type=ln.line_type,
                item_code=ln.item_code,
                fa_code=ln.fa_code,
                gl_account_id=ln.gl_account_id,
                location_code=ln.location_code,
                description=ln.description,
                quantity=Decimal(ln.quantity),
                unit_cost=Decimal(ln.unit_cost),
                line_discount_pct=Decimal(ln.line_discount_pct or 0),
                line_discount_amount_lcy=Decimal(ln.line_discount_lcy or 0),
                line_amount=Decimal(ln.net_amount_lcy or 0),
                vat_prod_group_code=ln.vat_prod_group_code,
                applies_to_item_entry_no=ln.applies_to_item_entry_no,
            )
        )
    db.add(cm_hdr)
    db.flush()

    post_out, _ctx = execute_purchase_posting(
        db,
        cm_hdr,
        PurchasePostIn(
            posting_date=pdate,
            receive=False,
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

    correction_draft_out: PurchaseDocumentOut | None = None
    if create_correction_draft:
        draft_no = _next_work_doc_no(db, "PI-CORR", pdate)
        draft = PurchaseHeader(
            document_type=PurchaseDocType.INVOICE.value,
            document_no=draft_no,
            vendor_code=inv.vendor_code,
            vendor_invoice_no="",
            order_date=pdate,
            posting_date=pdate,
            due_date=inv.due_date,
            currency_code=inv.currency_code,
            vat_bus_group_code=inv.vat_bus_group_code,
            prices_include_vat=inv.prices_include_vat,
            invoice_discount_pct=Decimal("0"),
            invoice_discount_amount_lcy=Decimal(inv.invoice_discount_lcy or 0),
            wht_tax_type_code=inv.wht_tax_type_code,
            status=PurchaseDocStatus.DRAFT.value,
            description=f"Correction of {inv.invoice_no}",
            created_by=user_id,
        )
        for ln in inv.lines:
            draft.lines.append(
                PurchaseLine(
                    line_no=ln.line_no,
                    line_type=ln.line_type,
                    item_code=ln.item_code,
                    fa_code=ln.fa_code,
                    gl_account_id=ln.gl_account_id,
                    location_code=ln.location_code,
                    description=ln.description,
                    quantity=Decimal(ln.quantity),
                    unit_cost=Decimal(ln.unit_cost),
                    line_discount_pct=Decimal(ln.line_discount_pct or 0),
                    line_discount_amount_lcy=Decimal(ln.line_discount_lcy or 0),
                    line_amount=Decimal(ln.net_amount_lcy or 0),
                    vat_prod_group_code=ln.vat_prod_group_code,
                    applies_to_item_entry_no=ln.applies_to_item_entry_no,
                )
            )
        db.add(draft)
        db.flush()
        db.refresh(draft)
        correction_draft_out = PurchaseDocumentOut.model_validate(draft)

    return CancelPostedPurchaseInvoiceOut(
        cancelled_invoice_no=inv.invoice_no,
        credit_memo_no=posted_cm_no,
        gl_transaction_no=post_out.gl_transaction_no,
        vendor_ledger_entry_no=post_out.vendor_ledger_entry_no,
        applied_entry_no=post_out.applied_entry_no,
        applied_amount_lcy=post_out.applied_amount_lcy,
        correction_draft=correction_draft_out,
    )
