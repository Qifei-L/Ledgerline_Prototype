"""Stage 1：采购过账前置校验器（对标 BC Codeunit 90 CheckAndUpdate）。"""

from __future__ import annotations

from decimal import Decimal

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, ValidationError
from app.modules.purchases.models import (
    PostedPurchaseInvoiceHeader,
    PurchaseDocStatus,
    PurchaseDocType,
    PurchaseHeader,
    PurchaseLineType,
)
from app.modules.purchases.schemas import PurchasePostIn


def validate_purchase_posting(
    db: Session,
    hdr: PurchaseHeader,
    payload: PurchasePostIn,
    *,
    vendor_blocked: bool,
) -> tuple[dict[int, Decimal], dict[int, Decimal]]:
    """
    执行 Stage 1 全量前置校验，并返回按行号解析后的 (qty_to_receive_map, qty_to_invoice_map)。
    """
    if hdr.document_type == PurchaseDocType.QUOTE.value:
        raise ConflictError(f"采购报价单 {hdr.document_no} 不能直接过账，请先转换为采购订单")
    if hdr.document_type == PurchaseDocType.BLANKET_ORDER.value:
        raise ConflictError(f"框架协议采购单 {hdr.document_no} 不能直接过账，请通过 Make Order 分批下推正式采购订单")
    if hdr.status in (PurchaseDocStatus.POSTED.value, PurchaseDocStatus.VOIDED.value):
        raise ConflictError(f"采购单 {hdr.document_no} 状态为 {hdr.status}，不可重复过账")
    if vendor_blocked:
        raise ConflictError(f"供应商 {hdr.vendor_code} 已停用/锁定，禁止过账")
    if not payload.receive and not payload.invoice:
        raise ValidationError("receive 与 invoice 至少需要启用一项")
    if not hdr.lines:
        raise ValidationError(f"采购单 {hdr.document_no} 没有任何明细行")

    is_credit = hdr.document_type in (PurchaseDocType.CREDIT_MEMO.value, PurchaseDocType.RETURN_ORDER.value)
    if is_credit and payload.receive and not payload.invoice:
        raise ValidationError("采购贷项通知单/退货单请使用 invoice=True 完成退货与红字冲销")

    # 供应商发票号防重复校验（对标 BC Ext. Doc. No. Mandatory / Duplicate Check）
    eff_vendor_inv_no = (payload.vendor_invoice_no or hdr.vendor_invoice_no or "").strip()
    if payload.invoice and not is_credit and eff_vendor_inv_no:
        dup = db.execute(
            select(PostedPurchaseInvoiceHeader.invoice_no).where(
                PostedPurchaseInvoiceHeader.vendor_code == hdr.vendor_code,
                PostedPurchaseInvoiceHeader.vendor_invoice_no == eff_vendor_inv_no,
            )
        ).first()
        if dup is not None:
            raise ConflictError(
                f"供应商 {hdr.vendor_code} 的外部发票号 {eff_vendor_inv_no} 已在已过账发票 {dup[0]} 中使用，禁止重复入账"
            )

    rec_overrides = payload.qty_to_receive_overrides or {}
    inv_overrides = payload.qty_to_invoice_overrides or {}

    qty_to_rec_map: dict[int, Decimal] = {}
    qty_to_inv_map: dict[int, Decimal] = {}
    has_any_action = False

    for ln in hdr.lines:
        qty = Decimal(ln.quantity)
        q_rec = Decimal(ln.quantity_received)
        q_inv = Decimal(ln.quantity_invoiced)
        rem_rec = qty - q_rec
        rem_inv = qty - q_inv
        is_neg_line = qty < 0

        # 1) 解析本次收货数量（仅正向 ITEM 行参与物理收货；负行与来自 Get Receipt Lines 的行不走常规收货）
        this_rec = Decimal("0")
        if (
            payload.receive
            and not is_credit
            and not is_neg_line
            and ln.line_type == PurchaseLineType.ITEM.value
            and not ln.receipt_no
        ):
            if ln.line_no in rec_overrides:
                this_rec = Decimal(rec_overrides[ln.line_no])
            elif Decimal(ln.qty_to_receive) > 0:
                this_rec = Decimal(ln.qty_to_receive)
            else:
                this_rec = rem_rec
            if this_rec < 0:
                raise ValidationError(f"行 #{ln.line_no} 收货数量不能为负数")
            if this_rec > rem_rec:
                tol_pct = Decimal(hdr.over_receipt_tolerance_pct or 0)
                max_allowed = rem_rec * (Decimal("1") + tol_pct / Decimal("100"))
                if tol_pct > 0 and this_rec <= max_allowed:
                    # 在超收容差内，自动调增采购行订购数量以保持收货与开票一致
                    ln.quantity = q_rec + this_rec
                    qty = Decimal(ln.quantity)
                    rem_rec = qty - q_rec
                    rem_inv = qty - q_inv
                else:
                    raise ValidationError(
                        f"行 #{ln.line_no} 本次收货数量 {this_rec} 超过未收货余额 {rem_rec}（超收容差 {tol_pct}%）"
                    )

        # 2) 解析本次开票数量（支持正负行混排）
        this_inv = Decimal("0")
        if payload.invoice:
            if ln.line_no in inv_overrides:
                this_inv = Decimal(inv_overrides[ln.line_no])
            elif Decimal(ln.qty_to_invoice) != 0:
                this_inv = Decimal(ln.qty_to_invoice)
            else:
                if (
                    hdr.document_type == PurchaseDocType.ORDER.value
                    and ln.line_type == PurchaseLineType.ITEM.value
                    and not payload.receive
                    and not is_neg_line
                ):
                    this_inv = q_rec - q_inv
                else:
                    this_inv = rem_inv

            if this_inv != 0:
                if is_neg_line and this_inv > 0:
                    raise ValidationError(f"行 #{ln.line_no} 为负数折让/退回行，本次开票数量必须 <= 0")
                if not is_neg_line and this_inv < 0:
                    raise ValidationError(f"行 #{ln.line_no} 开票数量不能为负数")
                if abs(this_inv) > abs(rem_inv):
                    raise ValidationError(
                        f"行 #{ln.line_no} 本次开票数量 {this_inv} 超过未开票余额 {rem_inv}"
                    )

            # 正向 PO 物料行：开票数量不得超过（已收货 + 本次收货）总量
            if (
                hdr.document_type == PurchaseDocType.ORDER.value
                and ln.line_type == PurchaseLineType.ITEM.value
                and not is_credit
                and not is_neg_line
            ):
                max_invoiceable = (q_rec + this_rec) - q_inv
                if this_inv > max_invoiceable:
                    raise ValidationError(
                        f"行 #{ln.line_no} 本次开票数量 {this_inv} 超过已收货未开票数量 {max_invoiceable}，请先收货或同时勾选 receive=True"
                    )

        # Item Charge 行必须绑定目标存货分录
        if ln.line_type == PurchaseLineType.ITEM_CHARGE.value and this_inv != 0:
            if ln.applies_to_item_entry_no is None:
                raise ValidationError(
                    f"行 #{ln.line_no} 为物料附加费（item_charge），必须指定 applies_to_item_entry_no"
                )

        qty_to_rec_map[ln.line_no] = this_rec
        qty_to_inv_map[ln.line_no] = this_inv
        if this_rec != 0 or this_inv != 0:
            has_any_action = True

    if not has_any_action:
        raise ValidationError(f"采购单 {hdr.document_no} 没有可执行收货或开票的数量")

    return qty_to_rec_map, qty_to_inv_map
