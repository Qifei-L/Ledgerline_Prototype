"""采购订单预付款发票与预付款贷项通知单过账器（对标 BC Codeunit 444 Purch.-Post Prepayments）。"""

from __future__ import annotations

from decimal import Decimal

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, ValidationError
from app.modules.gl import PostingLineInput, resolve_dimension_set
from app.modules.payables import (
    VendorDocType,
    apply_vendor_entry_to_doc,
    get_vendor_dto,
    record_vendor_ledger_entry,
    resolve_vendor_payables_account_id,
    resolve_vendor_prepayment_account_id,
)
from app.modules.purchases.models import (
    PostedPurchaseCrMemoHeader,
    PostedPurchaseCrMemoLine,
    PostedPurchaseInvoiceHeader,
    PostedPurchaseInvoiceLine,
    PurchaseDocStatus,
    PurchaseDocType,
    PurchaseHeader,
    PurchaseLineType,
)
from app.modules.purchases.posting.buffer import GlPostingBuffer, get_lcy_step, round_lcy
from app.modules.purchases.posting.posted_docs import next_posted_cm_no, next_posted_invoice_no
from app.modules.purchases.schemas import PurchasePrepaymentPostIn, PurchasePrepaymentPostOut
from app.modules.tax import (
    AllocationDirection,
    commit_trade_vat_entries,
    prepare_trade_vat_to_buffer,
)


def _compute_order_net_base(hdr: PurchaseHeader, step: Decimal) -> Decimal:
    total = Decimal("0")
    for ln in hdr.lines:
        qty = Decimal(ln.quantity)
        uc = Decimal(ln.unit_cost)
        sign = Decimal("-1") if qty < 0 else Decimal("1")
        gross = round_lcy(abs(qty) * uc, step)
        disc_pct = Decimal(ln.line_discount_pct or 0)
        disc = round_lcy(gross * disc_pct / Decimal("100"), step) if disc_pct > 0 else Decimal("0")
        total += (gross - disc) * sign
    if Decimal(hdr.invoice_discount_amount_lcy or 0) > 0:
        total -= min(round_lcy(Decimal(hdr.invoice_discount_amount_lcy), step), max(Decimal("0"), total))
    elif Decimal(hdr.invoice_discount_pct or 0) > 0 and total > 0:
        total -= round_lcy(total * Decimal(hdr.invoice_discount_pct) / Decimal("100"), step)
    return max(Decimal("0"), round_lcy(total, step))


def _resolve_vat_prod_group(hdr: PurchaseHeader, override: str | None) -> str | None:
    if override:
        return override.strip().upper()
    for ln in hdr.lines:
        if ln.vat_prod_group_code:
            return ln.vat_prod_group_code
    return None


def post_purchase_prepayment_invoice(
    db: Session,
    hdr: PurchaseHeader,
    payload: PurchasePrepaymentPostIn,
    *,
    user_id: str,
) -> PurchasePrepaymentPostOut:
    """
    为采购订单开具预付款发票：
    Dr 预付账款 (Prepayment Asset)
    Dr 进项税 (Input VAT, 若适用)
        Cr 应付账款 (AP)
    同时写入不可变 PostedPurchaseInvoiceHeader(is_prepayment=True)、VendorLedgerEntry 与 VatEntry。
    """
    if hdr.document_type != PurchaseDocType.ORDER.value:
        raise ValidationError("仅采购订单（order）支持开具预付款发票")
    if hdr.status in (PurchaseDocStatus.POSTED.value, PurchaseDocStatus.VOIDED.value):
        raise ConflictError(f"采购订单 {hdr.document_no} 状态为 {hdr.status}，不可开具预付款发票")
    pct = Decimal(hdr.prepayment_pct or 0)
    if pct <= 0:
        raise ValidationError(f"采购订单 {hdr.document_no} 的预付比例 prepayment_pct 为 0，无法开具预付款发票")

    vendor = get_vendor_dto(db, hdr.vendor_code)
    if vendor.blocked:
        raise ConflictError(f"供应商 {hdr.vendor_code} 已停用/锁定")

    step = get_lcy_step(db)
    pdate = payload.posting_date or hdr.posting_date
    order_base = _compute_order_net_base(hdr, step)
    target_prepmt = round_lcy(order_base * pct / Decimal("100"), step)
    already = Decimal(hdr.prepayment_invoiced_lcy or 0)
    prepmt_net = round_lcy(target_prepmt - already, step)
    if prepmt_net <= 0:
        raise ConflictError(
            f"采购订单 {hdr.document_no} 预付款已全部开具（目标 {target_prepmt}，已开 {already}）"
        )

    eff_vendor_inv_no = (payload.vendor_invoice_no or "").strip()
    if eff_vendor_inv_no:
        dup = db.execute(
            select(PostedPurchaseInvoiceHeader.invoice_no).where(
                PostedPurchaseInvoiceHeader.vendor_code == hdr.vendor_code,
                PostedPurchaseInvoiceHeader.vendor_invoice_no == eff_vendor_inv_no,
            )
        ).first()
        if dup is not None:
            raise ConflictError(
                f"供应商 {hdr.vendor_code} 的外部发票号 {eff_vendor_inv_no} 已被 {dup[0]} 使用"
            )

    ap_acct_id = resolve_vendor_payables_account_id(db, hdr.vendor_code)
    prepmt_acct_id = resolve_vendor_prepayment_account_id(db, hdr.vendor_code)
    dim_set_id = resolve_dimension_set(db, payload.dimensions) if payload.dimensions else None
    posted_inv_no = next_posted_invoice_no(db, pdate)

    buf = GlPostingBuffer()
    buf.add(
        PostingLineInput(
            line_no=0,
            account_id=prepmt_acct_id,
            posting_date=pdate,
            document_date=pdate,
            document_no=posted_inv_no,
            amount=prepmt_net,
            description=f"Prepayment {hdr.document_no} ({pct}%)",
            document_type="purchase_prepayment_invoice",
            dimension_set_id=dim_set_id,
            source_code="PURCH",
            system_created=True,
        )
    )
    buf.add(
        PostingLineInput(
            line_no=0,
            account_id=ap_acct_id,
            posting_date=pdate,
            document_date=pdate,
            document_no=posted_inv_no,
            amount=-prepmt_net,
            description=f"AP Prepayment {hdr.vendor_code} {posted_inv_no}",
            document_type="purchase_prepayment_invoice",
            dimension_set_id=dim_set_id,
            source_code="PURCH",
            system_created=True,
        )
    )

    prepmt_vat = Decimal("0")
    prepmt_gross = prepmt_net
    pending_vat_rows: list[dict] = []
    vat_prod_group = _resolve_vat_prod_group(hdr, payload.vat_prod_group_code)
    if hdr.vat_bus_group_code and vat_prod_group:
        vr = prepare_trade_vat_to_buffer(
            db,
            direction=AllocationDirection.PURCHASE,
            posting_date=pdate,
            document_type="purchase_prepayment_invoice",
            document_no=posted_inv_no,
            bus_group_code=hdr.vat_bus_group_code,
            prod_group_code=vat_prod_group,
            amount=prepmt_net,
            quantity=Decimal("1"),
            prices_include_vat=False,
            sign_multiplier=1,
            counterparty_type="vendor",
            counterparty_no=vendor.code,
            counterparty_name=vendor.name,
            counterparty_tin=vendor.tax_id,
            description=f"Prepayment VAT {posted_inv_no}",
            dimension_set_id=dim_set_id,
            source_code="PURCH",
        )
        prepmt_vat = vr.deductible_tax_lcy
        prepmt_gross = vr.gross_amount_lcy
        pending_vat_rows = vr.pending_vat_rows
        tax_net_gl = Decimal("0")
        for tgl in vr.gl_lines:
            buf.add(tgl)
            tax_net_gl += Decimal(tgl.amount)
        if tax_net_gl != 0:
            buf.add(
                PostingLineInput(
                    line_no=0,
                    account_id=ap_acct_id,
                    posting_date=pdate,
                    document_date=pdate,
                    document_no=posted_inv_no,
                    amount=-tax_net_gl,
                    description=f"AP Prepayment VAT {hdr.vendor_code} {posted_inv_no}",
                    document_type="purchase_prepayment_invoice",
                    dimension_set_id=dim_set_id,
                    source_code="PURCH",
                    system_created=True,
                )
            )

    tx_no = buf.flush_to_gl(db, user_id=user_id)
    assert tx_no is not None

    vat_entry_nos: list[int] = []
    if pending_vat_rows:
        vat_entry_nos = commit_trade_vat_entries(
            db, pending_vat_rows=pending_vat_rows, gl_transaction_no=tx_no
        )

    vle = record_vendor_ledger_entry(
        db,
        vendor_code=hdr.vendor_code,
        posting_date=pdate,
        due_date=hdr.due_date,
        document_type=VendorDocType.INVOICE,
        document_no=posted_inv_no,
        external_document_no=eff_vendor_inv_no,
        signed_amount_lcy=-prepmt_gross,
        gl_transaction_no=tx_no,
        description=f"Prepayment Invoice for {hdr.document_no}",
        user_id=user_id,
    )

    inv_archive = PostedPurchaseInvoiceHeader(
        invoice_no=posted_inv_no,
        source_document_no=hdr.document_no,
        vendor_code=hdr.vendor_code,
        vendor_invoice_no=eff_vendor_inv_no,
        posting_date=pdate,
        due_date=hdr.due_date,
        currency_code=hdr.currency_code,
        subtotal_lcy=prepmt_net,
        invoice_discount_lcy=Decimal("0"),
        tax_amount_lcy=prepmt_vat,
        non_deductible_vat_lcy=Decimal("0"),
        wht_amount_lcy=Decimal("0"),
        total_amount_lcy=prepmt_gross,
        net_payable_lcy=prepmt_gross,
        gl_transaction_no=tx_no,
        vendor_ledger_entry_no=vle.entry_no,
        vat_bus_group_code=hdr.vat_bus_group_code,
        prices_include_vat=False,
        is_prepayment=True,
        prepayment_deducted_lcy=Decimal("0"),
        cancelled=False,
        description=f"Prepayment Invoice ({pct}%) for {hdr.document_no}",
        created_by=user_id,
    )
    inv_archive.lines.append(
        PostedPurchaseInvoiceLine(
            line_no=1,
            line_type=PurchaseLineType.GL_ACCOUNT.value,
            gl_account_id=prepmt_acct_id,
            description=f"Prepayment {hdr.document_no} ({pct}%)",
            quantity=Decimal("1"),
            unit_cost=prepmt_net,
            net_amount_lcy=prepmt_net,
            vat_amount_lcy=prepmt_vat,
            vat_prod_group_code=vat_prod_group,
        )
    )
    db.add(inv_archive)

    hdr.prepayment_invoiced_lcy = already + prepmt_net
    hdr.last_prepmt_invoice_no = posted_inv_no
    db.flush()

    return PurchasePrepaymentPostOut(
        order_no=hdr.document_no,
        posted_document_no=posted_inv_no,
        is_credit_memo=False,
        gl_transaction_no=tx_no,
        vendor_ledger_entry_no=vle.entry_no,
        vat_entry_nos=vat_entry_nos,
        prepayment_net_lcy=prepmt_net,
        prepayment_vat_lcy=prepmt_vat,
        prepayment_gross_lcy=prepmt_gross,
        order_prepayment_invoiced_lcy=Decimal(hdr.prepayment_invoiced_lcy),
    )


def post_purchase_prepayment_credit_memo(
    db: Session,
    hdr: PurchaseHeader,
    payload: PurchasePrepaymentPostIn,
    *,
    user_id: str,
) -> PurchasePrepaymentPostOut:
    """
    冲销采购订单尚未被最终发票抵扣的预付款（开具预付款贷项通知单并自动核销原预付发票）。
    """
    if hdr.document_type != PurchaseDocType.ORDER.value:
        raise ValidationError("仅采购订单（order）支持开具预付款贷项通知单")

    rem_prepmt = Decimal(hdr.prepayment_invoiced_lcy or 0) - Decimal(hdr.prepayment_deducted_lcy or 0)
    if rem_prepmt <= 0:
        raise ConflictError(f"采购订单 {hdr.document_no} 没有可冲销的未抵扣预付款余额")

    vendor = get_vendor_dto(db, hdr.vendor_code)
    pdate = payload.posting_date or hdr.posting_date
    ap_acct_id = resolve_vendor_payables_account_id(db, hdr.vendor_code)
    prepmt_acct_id = resolve_vendor_prepayment_account_id(db, hdr.vendor_code)
    dim_set_id = resolve_dimension_set(db, payload.dimensions) if payload.dimensions else None
    cm_no = next_posted_cm_no(db, pdate)

    buf = GlPostingBuffer()
    buf.add(
        PostingLineInput(
            line_no=0,
            account_id=prepmt_acct_id,
            posting_date=pdate,
            document_date=pdate,
            document_no=cm_no,
            amount=-rem_prepmt,
            description=f"Prepayment Credit Memo {hdr.document_no}",
            document_type="purchase_prepayment_credit_memo",
            dimension_set_id=dim_set_id,
            source_code="PURCH",
            system_created=True,
        )
    )
    buf.add(
        PostingLineInput(
            line_no=0,
            account_id=ap_acct_id,
            posting_date=pdate,
            document_date=pdate,
            document_no=cm_no,
            amount=rem_prepmt,
            description=f"AP Prepayment CM {hdr.vendor_code} {cm_no}",
            document_type="purchase_prepayment_credit_memo",
            dimension_set_id=dim_set_id,
            source_code="PURCH",
            system_created=True,
        )
    )

    prepmt_vat = Decimal("0")
    prepmt_gross = rem_prepmt
    pending_vat_rows: list[dict] = []
    vat_prod_group = _resolve_vat_prod_group(hdr, payload.vat_prod_group_code)
    if hdr.vat_bus_group_code and vat_prod_group:
        vr = prepare_trade_vat_to_buffer(
            db,
            direction=AllocationDirection.PURCHASE,
            posting_date=pdate,
            document_type="purchase_prepayment_credit_memo",
            document_no=cm_no,
            bus_group_code=hdr.vat_bus_group_code,
            prod_group_code=vat_prod_group,
            amount=rem_prepmt,
            quantity=Decimal("1"),
            prices_include_vat=False,
            sign_multiplier=-1,
            counterparty_type="vendor",
            counterparty_no=vendor.code,
            counterparty_name=vendor.name,
            counterparty_tin=vendor.tax_id,
            description=f"Prepayment CM VAT {cm_no}",
            dimension_set_id=dim_set_id,
            source_code="PURCH",
        )
        prepmt_vat = vr.deductible_tax_lcy
        prepmt_gross = vr.gross_amount_lcy
        pending_vat_rows = vr.pending_vat_rows
        tax_net_gl = Decimal("0")
        for tgl in vr.gl_lines:
            buf.add(tgl)
            tax_net_gl += Decimal(tgl.amount)
        if tax_net_gl != 0:
            buf.add(
                PostingLineInput(
                    line_no=0,
                    account_id=ap_acct_id,
                    posting_date=pdate,
                    document_date=pdate,
                    document_no=cm_no,
                    amount=-tax_net_gl,
                    description=f"AP Prepayment CM VAT {hdr.vendor_code} {cm_no}",
                    document_type="purchase_prepayment_credit_memo",
                    dimension_set_id=dim_set_id,
                    source_code="PURCH",
                    system_created=True,
                )
            )

    tx_no = buf.flush_to_gl(db, user_id=user_id)
    assert tx_no is not None

    vat_entry_nos: list[int] = []
    if pending_vat_rows:
        vat_entry_nos = commit_trade_vat_entries(
            db, pending_vat_rows=pending_vat_rows, gl_transaction_no=tx_no
        )

    vle = record_vendor_ledger_entry(
        db,
        vendor_code=hdr.vendor_code,
        posting_date=pdate,
        due_date=pdate,
        document_type=VendorDocType.CREDIT_MEMO,
        document_no=cm_no,
        external_document_no=(payload.vendor_invoice_no or "").strip(),
        signed_amount_lcy=prepmt_gross,
        gl_transaction_no=tx_no,
        description=f"Prepayment Credit Memo for {hdr.document_no}",
        user_id=user_id,
    )

    applied_eno: int | None = None
    applied_amt = Decimal("0")
    if hdr.last_prepmt_invoice_no:
        try:
            applied_eno, applied_amt = apply_vendor_entry_to_doc(
                db,
                source_entry_no=vle.entry_no,
                target_document_no=hdr.last_prepmt_invoice_no,
                posting_date=pdate,
            )
        except Exception:
            pass

    cm_archive = PostedPurchaseCrMemoHeader(
        credit_memo_no=cm_no,
        source_document_no=hdr.document_no,
        vendor_code=hdr.vendor_code,
        vendor_cr_memo_no=(payload.vendor_invoice_no or "").strip(),
        posting_date=pdate,
        currency_code=hdr.currency_code,
        subtotal_lcy=rem_prepmt,
        tax_amount_lcy=prepmt_vat,
        total_amount_lcy=prepmt_gross,
        gl_transaction_no=tx_no,
        vendor_ledger_entry_no=vle.entry_no,
        description=f"Prepayment Credit Memo for {hdr.document_no}",
        created_by=user_id,
    )
    cm_archive.lines.append(
        PostedPurchaseCrMemoLine(
            line_no=1,
            line_type=PurchaseLineType.GL_ACCOUNT.value,
            gl_account_id=prepmt_acct_id,
            description=f"Reverse Prepayment {hdr.document_no}",
            quantity=Decimal("1"),
            unit_cost=rem_prepmt,
            net_amount_lcy=rem_prepmt,
            vat_amount_lcy=prepmt_vat,
        )
    )
    db.add(cm_archive)

    hdr.prepayment_invoiced_lcy = Decimal(hdr.prepayment_invoiced_lcy or 0) - rem_prepmt
    db.flush()

    return PurchasePrepaymentPostOut(
        order_no=hdr.document_no,
        posted_document_no=cm_no,
        is_credit_memo=True,
        gl_transaction_no=tx_no,
        vendor_ledger_entry_no=vle.entry_no,
        vat_entry_nos=vat_entry_nos,
        prepayment_net_lcy=rem_prepmt,
        prepayment_vat_lcy=prepmt_vat,
        prepayment_gross_lcy=prepmt_gross,
        order_prepayment_invoiced_lcy=Decimal(hdr.prepayment_invoiced_lcy),
        applied_entry_no=applied_eno,
        applied_amount_lcy=applied_amt,
    )
