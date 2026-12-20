"""Stage 1：销售过账前置校验器（对标 BC Codeunit 80 CheckAndUpdate）。"""

from __future__ import annotations

from decimal import Decimal

from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, ValidationError
from app.modules.sales.models import (
    SalesDocStatus,
    SalesDocType,
    SalesHeader,
    SalesLineType,
)
from app.modules.sales.schemas import SalesPostIn


def validate_sales_posting(
    db: Session,
    hdr: SalesHeader,
    payload: SalesPostIn,
    *,
    customer_blocked: bool,
) -> tuple[dict[int, Decimal], dict[int, Decimal]]:
    if hdr.document_type == SalesDocType.QUOTE.value:
        raise ConflictError(f"销售报价单 {hdr.document_no} 不能直接过账，请先转换为销售订单")
    if hdr.document_type == SalesDocType.BLANKET_ORDER.value:
        raise ConflictError(f"销售框架协议 {hdr.document_no} 不能直接过账，请通过 Make Order 分批下推正式销售订单")
    if hdr.status in (SalesDocStatus.POSTED.value, SalesDocStatus.VOIDED.value):
        raise ConflictError(f"销售单 {hdr.document_no} 状态为 {hdr.status}，不可重复过账")
    if customer_blocked:
        raise ConflictError(f"客户 {hdr.customer_code} 已停用/锁定，禁止过账")
    if not payload.ship and not payload.invoice:
        raise ValidationError("ship 与 invoice 至少需要启用一项")
    if not hdr.lines:
        raise ValidationError(f"销售单 {hdr.document_no} 没有任何明细行")

    is_credit = hdr.document_type in (SalesDocType.CREDIT_MEMO.value, SalesDocType.RETURN_ORDER.value)
    if is_credit and payload.ship and not payload.invoice:
        raise ValidationError("销售贷项通知单/退货单请使用 invoice=True 完成退货入库与红字冲销")

    ship_overrides = payload.qty_to_ship_overrides or {}
    inv_overrides = payload.qty_to_invoice_overrides or {}

    qty_to_ship_map: dict[int, Decimal] = {}
    qty_to_inv_map: dict[int, Decimal] = {}
    has_any_action = False

    for ln in hdr.lines:
        qty = Decimal(ln.quantity)
        q_ship = Decimal(ln.quantity_shipped)
        q_inv = Decimal(ln.quantity_invoiced)
        rem_ship = qty - q_ship
        rem_inv = qty - q_inv
        is_neg_line = qty < 0

        this_ship = Decimal("0")
        if (
            payload.ship
            and not is_credit
            and not is_neg_line
            and ln.line_type == SalesLineType.ITEM.value
            and not ln.shipment_no
        ):
            if ln.line_no in ship_overrides:
                this_ship = Decimal(ship_overrides[ln.line_no])
            elif Decimal(ln.qty_to_ship) > 0:
                this_ship = Decimal(ln.qty_to_ship)
            else:
                this_ship = rem_ship
            if this_ship < 0:
                raise ValidationError(f"行 #{ln.line_no} 发货数量不能为负数")
            if this_ship > rem_ship:
                raise ValidationError(f"行 #{ln.line_no} 本次发货数量 {this_ship} 超过未发余额 {rem_ship}")

        this_inv = Decimal("0")
        if payload.invoice:
            if ln.line_no in inv_overrides:
                this_inv = Decimal(inv_overrides[ln.line_no])
            elif Decimal(ln.qty_to_invoice) != 0:
                this_inv = Decimal(ln.qty_to_invoice)
            else:
                if (
                    hdr.document_type == SalesDocType.ORDER.value
                    and ln.line_type == SalesLineType.ITEM.value
                    and not payload.ship
                    and not is_neg_line
                ):
                    this_inv = q_ship - q_inv
                else:
                    this_inv = rem_inv

            if this_inv != 0:
                if is_neg_line and this_inv > 0:
                    raise ValidationError(f"行 #{ln.line_no} 为负数折让/退货行，本次开票数量必须 <= 0")
                if not is_neg_line and this_inv < 0:
                    raise ValidationError(f"行 #{ln.line_no} 开票数量不能为负数")
                if abs(this_inv) > abs(rem_inv):
                    raise ValidationError(f"行 #{ln.line_no} 本次开票数量 {this_inv} 超过未开票余额 {rem_inv}")

            if (
                hdr.document_type == SalesDocType.ORDER.value
                and ln.line_type == SalesLineType.ITEM.value
                and not is_credit
                and not is_neg_line
            ):
                max_inv = (q_ship + this_ship) - q_inv
                if this_inv > max_inv:
                    raise ValidationError(
                        f"行 #{ln.line_no} 本次开票数量 {this_inv} 超过已发货未开票数量 {max_inv}，请先发货或同时勾选 ship=True"
                    )

        qty_to_ship_map[ln.line_no] = this_ship
        qty_to_inv_map[ln.line_no] = this_inv
        if this_ship != 0 or this_inv != 0:
            has_any_action = True

    if not has_any_action:
        raise ValidationError(f"销售单 {hdr.document_no} 没有可执行发货或开票的数量")

    return qty_to_ship_map, qty_to_inv_map
