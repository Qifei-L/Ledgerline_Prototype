"""应付子账（AP）运营能力：反核销（Unapply）、供应商对账单（Vendor Statement）、智能付款建议与批量付款执行。"""

from __future__ import annotations

from collections import defaultdict
from datetime import date
from decimal import Decimal

from sqlalchemy import or_, select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, NotFoundError, ValidationError
from app.modules.payables.models import Vendor, VendorApplicationEntry, VendorLedgerEntry
from app.modules.payables.schemas import (
    ApAgingBucketOut,
    BatchVendorPaymentIn,
    BatchVendorPaymentOut,
    PaymentSuggestionInvoiceOut,
    PaymentSuggestionVendorOut,
    SuggestVendorPaymentsIn,
    SuggestVendorPaymentsOut,
    VendorApplicationOut,
    VendorPaymentPostIn,
    VendorStatementLineOut,
    VendorStatementOut,
    VendorUnapplyIn,
    VendorUnapplyOut,
)


def list_vendor_applications(
    db: Session,
    *,
    vendor_code: str | None = None,
    entry_no: int | None = None,
    include_unapplied: bool = True,
) -> list[VendorApplicationOut]:
    stmt = select(VendorApplicationEntry).order_by(VendorApplicationEntry.entry_no.desc())
    if not include_unapplied:
        stmt = stmt.where(VendorApplicationEntry.unapplied.is_(False))
    if entry_no is not None:
        stmt = stmt.where(
            or_(
                VendorApplicationEntry.source_entry_no == entry_no,
                VendorApplicationEntry.target_entry_no == entry_no,
            )
        )
    rows = list(db.execute(stmt).scalars().all())

    vcode_filter = vendor_code.strip().upper() if vendor_code else None
    out: list[VendorApplicationOut] = []
    for r in rows:
        src = db.get(VendorLedgerEntry, r.source_entry_no)
        tgt = db.get(VendorLedgerEntry, r.target_entry_no)
        if src is None or tgt is None:
            continue
        if vcode_filter and src.vendor_code != vcode_filter:
            continue
        out.append(
            VendorApplicationOut(
                entry_no=r.entry_no,
                vendor_code=src.vendor_code,
                posting_date=r.posting_date,
                source_entry_no=r.source_entry_no,
                source_document_no=src.document_no,
                target_entry_no=r.target_entry_no,
                target_document_no=tgt.document_no,
                amount_applied_lcy=Decimal(r.amount_applied_lcy),
                unapplied=r.unapplied,
                unapplied_date=r.unapplied_date,
                unapplied_by=r.unapplied_by,
                unapply_reason=r.unapply_reason,
            )
        )
    return out


def unapply_vendor_application(
    db: Session,
    application_entry_no: int,
    payload: VendorUnapplyIn,
    *,
    user_id: str,
) -> VendorUnapplyOut:
    """BC Codeunit 227 风格审计安全反核销：标记原核销记录已反核销，恢复双方未核销余额并重开分录。"""
    app_row = db.get(VendorApplicationEntry, application_entry_no)
    if app_row is None:
        raise NotFoundError(f"应付核销记录不存在: #{application_entry_no}")
    if app_row.unapplied:
        raise ConflictError(f"应付核销记录 #{application_entry_no} 已经反核销，不可重复操作")

    src = db.get(VendorLedgerEntry, app_row.source_entry_no)
    tgt = db.get(VendorLedgerEntry, app_row.target_entry_no)
    if src is None or tgt is None:
        raise NotFoundError("关联的供应商台账分录不存在")

    amt = Decimal(app_row.amount_applied_lcy)
    if Decimal(src.original_amount_lcy) > 0:
        new_src_rem = Decimal(src.remaining_amount_lcy) + amt
        new_tgt_rem = Decimal(tgt.remaining_amount_lcy) - amt
    else:
        new_src_rem = Decimal(src.remaining_amount_lcy) - amt
        new_tgt_rem = Decimal(tgt.remaining_amount_lcy) + amt

    if abs(new_src_rem) > abs(Decimal(src.original_amount_lcy)) or abs(new_tgt_rem) > abs(Decimal(tgt.original_amount_lcy)):
        raise ConflictError("反核销后余额将超过原始单据金额，数据状态异常")

    src.remaining_amount_lcy = new_src_rem
    tgt.remaining_amount_lcy = new_tgt_rem
    src.open = new_src_rem != 0
    tgt.open = new_tgt_rem != 0

    app_row.unapplied = True
    app_row.unapplied_date = payload.unapply_date or date.today()
    app_row.unapplied_by = user_id
    app_row.unapply_reason = payload.reason.strip()
    db.flush()

    return VendorUnapplyOut(
        application_entry_no=app_row.entry_no,
        vendor_code=src.vendor_code,
        source_entry_no=src.entry_no,
        target_entry_no=tgt.entry_no,
        unapplied_amount_lcy=amt,
        source_remaining_lcy=new_src_rem,
        target_remaining_lcy=new_tgt_rem,
        source_open=src.open,
        target_open=tgt.open,
        unapplied_date=app_row.unapplied_date,
    )


def get_vendor_statement(
    db: Session,
    vendor_code: str,
    *,
    from_date: date,
    to_date: date,
    include_closed: bool = True,
) -> VendorStatementOut:
    """BC Report 322 风格供应商往来对账单：期初余额 + 本期借贷流水余额 + 期末余额与账龄汇总。"""
    if to_date < from_date:
        raise ValidationError("截止日期 to_date 不能早于起始日期 from_date")

    v = db.get(Vendor, vendor_code.strip().upper())
    if v is None:
        raise NotFoundError(f"供应商不存在: {vendor_code}")

    entries = list(
        db.execute(
            select(VendorLedgerEntry)
            .where(
                VendorLedgerEntry.vendor_code == v.code,
                VendorLedgerEntry.posting_date <= to_date,
            )
            .order_by(VendorLedgerEntry.posting_date.asc(), VendorLedgerEntry.entry_no.asc())
        )
        .scalars()
        .all()
    )

    opening = Decimal("0")
    period_debits = Decimal("0")
    period_credits = Decimal("0")
    running = Decimal("0")
    lines: list[VendorStatementLineOut] = []

    b_cur = Decimal("0")
    b_1_30 = Decimal("0")
    b_31_60 = Decimal("0")
    b_61_90 = Decimal("0")
    b_90p = Decimal("0")

    for e in entries:
        orig = Decimal(e.original_amount_lcy)
        # AP 视角：应付增加（发票，orig < 0）记为贷方正值；应付减少（付款/红字，orig > 0）记为借方正值
        payable_delta = -orig

        # Aging as of to_date (using current remaining on open entries)
        if e.open and Decimal(e.remaining_amount_lcy) != 0:
            rem_payable = -Decimal(e.remaining_amount_lcy)
            overdue = (to_date - e.due_date).days
            if overdue <= 0:
                b_cur += rem_payable
            elif overdue <= 30:
                b_1_30 += rem_payable
            elif overdue <= 60:
                b_31_60 += rem_payable
            elif overdue <= 90:
                b_61_90 += rem_payable
            else:
                b_90p += rem_payable

        if e.posting_date < from_date:
            opening += payable_delta
            running = opening
            continue

        debit = orig if orig > 0 else Decimal("0")
        credit = -orig if orig < 0 else Decimal("0")
        period_debits += debit
        period_credits += credit
        running += payable_delta

        if not include_closed and not e.open:
            continue

        lines.append(
            VendorStatementLineOut(
                entry_no=e.entry_no,
                posting_date=e.posting_date,
                due_date=e.due_date,
                document_type=e.document_type,
                document_no=e.document_no,
                external_document_no=e.external_document_no,
                description=e.description,
                debit_lcy=debit,
                credit_lcy=credit,
                remaining_payable_lcy=-Decimal(e.remaining_amount_lcy),
                running_balance_lcy=running,
                open=e.open,
            )
        )

    closing = opening + period_credits - period_debits
    open_bal = b_cur + b_1_30 + b_31_60 + b_61_90 + b_90p

    return VendorStatementOut(
        vendor_code=v.code,
        vendor_name=v.name,
        currency_code=v.currency_code,
        from_date=from_date,
        to_date=to_date,
        opening_balance_lcy=opening,
        period_debits_lcy=period_debits,
        period_credits_lcy=period_credits,
        closing_balance_lcy=closing,
        open_balance_lcy=open_bal,
        aging=ApAgingBucketOut(
            current=b_cur,
            days_1_30=b_1_30,
            days_31_60=b_31_60,
            days_61_90=b_61_90,
            days_over_90=b_90p,
            total_lcy=open_bal,
        ),
        lines=lines,
    )


def suggest_vendor_payments(db: Session, payload: SuggestVendorPaymentsIn) -> SuggestVendorPaymentsOut:
    """BC Report 393 风格智能付款建议：按到期日筛选、扣减可用供应商贷项、支持现金预算上限。"""
    stmt = (
        select(VendorLedgerEntry)
        .where(
            VendorLedgerEntry.open.is_(True),
            VendorLedgerEntry.remaining_amount_lcy < 0,
            VendorLedgerEntry.due_date <= payload.last_payment_date,
        )
        .order_by(VendorLedgerEntry.due_date.asc(), VendorLedgerEntry.entry_no.asc())
    )
    if payload.vendor_code:
        stmt = stmt.where(VendorLedgerEntry.vendor_code == payload.vendor_code.strip().upper())

    open_invs = list(db.execute(stmt).scalars().all())

    # Pre-fetch unapplied vendor credits (remaining > 0) per vendor if net_vendor_credits=True
    credit_pool: dict[str, Decimal] = defaultdict(Decimal)
    if payload.net_vendor_credits:
        c_stmt = select(VendorLedgerEntry).where(
            VendorLedgerEntry.open.is_(True),
            VendorLedgerEntry.remaining_amount_lcy > 0,
        )
        if payload.vendor_code:
            c_stmt = c_stmt.where(VendorLedgerEntry.vendor_code == payload.vendor_code.strip().upper())
        for ce in db.execute(c_stmt).scalars().all():
            credit_pool[ce.vendor_code] += Decimal(ce.remaining_amount_lcy)

    budget_left = Decimal(payload.max_total_lcy) if payload.max_total_lcy is not None else None
    budget_capped = False

    by_vendor: dict[str, list[PaymentSuggestionInvoiceOut]] = defaultdict(list)
    vendor_cache: dict[str, Vendor] = {}

    for inv in open_invs:
        v = vendor_cache.get(inv.vendor_code)
        if v is None:
            v = db.get(Vendor, inv.vendor_code)
            if v is None or v.blocked:
                continue
            vendor_cache[inv.vendor_code] = v
        elif v.blocked:
            continue

        payable = -Decimal(inv.remaining_amount_lcy)
        if payable <= 0:
            continue

        # Offset any unapplied vendor credit for this vendor first
        avail_credit = credit_pool.get(inv.vendor_code, Decimal("0"))
        if avail_credit > 0:
            offset = min(avail_credit, payable)
            payable -= offset
            credit_pool[inv.vendor_code] = avail_credit - offset
        if payable <= 0:
            continue

        pay_amt = payable
        if budget_left is not None:
            if budget_left <= 0:
                budget_capped = True
                break
            if pay_amt > budget_left:
                pay_amt = budget_left
                budget_capped = True
            budget_left -= pay_amt

        by_vendor[inv.vendor_code].append(
            PaymentSuggestionInvoiceOut(
                entry_no=inv.entry_no,
                document_no=inv.document_no,
                external_document_no=inv.external_document_no,
                posting_date=inv.posting_date,
                due_date=inv.due_date,
                days_overdue=max(0, (payload.last_payment_date - inv.due_date).days),
                remaining_payable_lcy=-Decimal(inv.remaining_amount_lcy),
                suggested_pay_lcy=pay_amt,
            )
        )

    vendor_rows: list[PaymentSuggestionVendorOut] = []
    grand_total = Decimal("0")
    for vcode, inv_lines in sorted(by_vendor.items()):
        v = vendor_cache[vcode]
        v_total = sum((ln.suggested_pay_lcy for ln in inv_lines), Decimal("0"))
        grand_total += v_total
        vendor_rows.append(
            PaymentSuggestionVendorOut(
                vendor_code=vcode,
                vendor_name=v.name,
                currency_code=v.currency_code,
                earliest_due_date=min(ln.due_date for ln in inv_lines),
                invoice_count=len(inv_lines),
                suggested_amount_lcy=v_total,
                lines=inv_lines,
            )
        )

    return SuggestVendorPaymentsOut(
        last_payment_date=payload.last_payment_date,
        max_total_lcy=payload.max_total_lcy,
        budget_capped=budget_capped,
        vendor_count=len(vendor_rows),
        total_suggested_lcy=grand_total,
        vendors=vendor_rows,
    )


def execute_batch_vendor_payments(
    db: Session,
    payload: BatchVendorPaymentIn,
    *,
    user_id: str,
) -> BatchVendorPaymentOut:
    """根据付款建议批量过账供应商付款并核销对应发票。"""
    from app.modules.payables.service import post_vendor_payment

    if not payload.items:
        raise ValidationError("批量付款明细 items 不能为空")

    results = []
    total_paid = Decimal("0")
    for idx, item in enumerate(payload.items, start=1):
        doc_no = item.document_no or f"AP-BPAY-{payload.posting_date.strftime('%Y%m%d')}-{idx:03d}"
        out = post_vendor_payment(
            db,
            VendorPaymentPostIn(
                posting_date=payload.posting_date,
                vendor_code=item.vendor_code,
                amount=item.amount,
                bank_gl_account_id=payload.bank_gl_account_id,
                document_no=doc_no,
                apply_to_entry_nos=item.apply_to_entry_nos,
                auto_apply_oldest=not bool(item.apply_to_entry_nos),
                description=item.description or payload.description or f"Batch Payment {item.vendor_code}",
                dimensions=payload.dimensions,
            ),
            user_id=user_id,
        )
        results.append(out)
        total_paid += Decimal(item.amount)

    return BatchVendorPaymentOut(
        posting_date=payload.posting_date,
        payment_count=len(results),
        total_paid_lcy=total_paid,
        payments=results,
    )
