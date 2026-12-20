"""应付子账（AP）服务：供应商主数据、应付台账写入、付款核销、账龄报表与总账守卫。"""

from __future__ import annotations

from collections import defaultdict
from datetime import date, timedelta
from decimal import Decimal, ROUND_HALF_UP

from sqlalchemy import func, select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, NotFoundError, ValidationError, normalize_code
from app.modules.gl import (
    PostingLineInput,
    get_account,
    get_currency_rounding_precision,
    get_gl_setup,
    get_trial_balance,
    post_entries,
    register_account_delete_guard,
    register_direct_posting_guard,
    resolve_dimension_set,
)
from app.modules.payables.models import (
    Vendor,
    VendorApplicationEntry,
    VendorDocType,
    VendorLedgerEntry,
    VendorPostingGroup,
)
from app.modules.payables.schemas import (
    ApAgingReportOut,
    ApAgingRowOut,
    ApGlTieRowOut,
    VendorApplyIn,
    VendorCreate,
    VendorLedgerEntryOut,
    VendorOut,
    VendorPaymentPostIn,
    VendorPaymentPostOut,
    VendorPostingGroupUpsert,
    VendorUpdate,
)


def _round_lcy(value: Decimal, step: Decimal) -> Decimal:
    sign = Decimal("-1") if value < 0 else Decimal("1")
    units = (abs(value) / step).quantize(Decimal("1"), rounding=ROUND_HALF_UP)
    res = (units * step) * sign
    return Decimal("0") if res == 0 else res


def _lcy_step(db: Session) -> Decimal:
    setup = get_gl_setup(db)
    return get_currency_rounding_precision(db, setup.lcy_code)


def list_posting_groups(db: Session) -> list[VendorPostingGroup]:
    return list(db.execute(select(VendorPostingGroup).order_by(VendorPostingGroup.code)).scalars().all())


def get_posting_group(db: Session, code: str) -> VendorPostingGroup:
    row = db.get(VendorPostingGroup, normalize_code(code, "vendor_posting_group_code"))
    if row is None:
        raise NotFoundError(f"供应商过账组不存在: {code}")
    return row


def upsert_posting_group(db: Session, payload: VendorPostingGroupUpsert) -> VendorPostingGroup:
    code = normalize_code(payload.code, "vendor_posting_group_code")
    get_account(db, payload.payables_account_id)
    if payload.payment_disc_account_id is not None:
        get_account(db, payload.payment_disc_account_id)
    if payload.prepayment_account_id is not None:
        get_account(db, payload.prepayment_account_id)

    row = db.get(VendorPostingGroup, code)
    if row is None:
        row = VendorPostingGroup(
            code=code,
            name=payload.name.strip(),
            payables_account_id=payload.payables_account_id,
            payment_disc_account_id=payload.payment_disc_account_id,
            prepayment_account_id=payload.prepayment_account_id,
        )
        db.add(row)
    else:
        row.name = payload.name.strip()
        row.payables_account_id = payload.payables_account_id
        row.payment_disc_account_id = payload.payment_disc_account_id
        row.prepayment_account_id = payload.prepayment_account_id
    db.flush()
    db.refresh(row)
    return row


def get_vendor(db: Session, code: str) -> Vendor:
    row = db.get(Vendor, normalize_code(code, "vendor_code"))
    if row is None:
        raise NotFoundError(f"供应商不存在: {code}")
    return row


def _vendor_balance(db: Session, vendor_code: str) -> Decimal:
    val = db.execute(
        select(func.coalesce(func.sum(VendorLedgerEntry.remaining_amount_lcy), 0)).where(
            VendorLedgerEntry.vendor_code == vendor_code
        )
    ).scalar_one()
    return Decimal(val)


def _vendor_to_out(db: Session, v: Vendor) -> VendorOut:
    out = VendorOut.model_validate(v)
    out.balance_lcy = _vendor_balance(db, v.code)
    return out


def get_vendor_dto(db: Session, code: str) -> VendorOut:
    return _vendor_to_out(db, get_vendor(db, code))


def resolve_vendor_payables_account_id(db: Session, vendor_code: str) -> int:
    v = get_vendor(db, vendor_code)
    pg = get_posting_group(db, v.vendor_posting_group_code)
    return pg.payables_account_id


def list_vendors(db: Session) -> list[VendorOut]:
    rows = list(db.execute(select(Vendor).order_by(Vendor.code)).scalars().all())
    return [_vendor_to_out(db, r) for r in rows]


def create_vendor(db: Session, payload: VendorCreate) -> VendorOut:
    code = normalize_code(payload.code, "vendor_code")
    if db.get(Vendor, code) is not None:
        raise ConflictError(f"供应商编码已存在: {code}")
    pg = get_posting_group(db, payload.vendor_posting_group_code)
    v = Vendor(
        code=code,
        name=payload.name.strip(),
        vendor_posting_group_code=pg.code,
        vat_bus_group_code=normalize_code(payload.vat_bus_group_code, "vat_bus_group_code")
        if payload.vat_bus_group_code
        else None,
        currency_code=payload.currency_code.strip().upper(),
        payment_terms_days=payload.payment_terms_days,
        tax_id=payload.tax_id.strip(),
        email=payload.email.strip(),
        phone=payload.phone.strip(),
        address=payload.address.strip(),
        blocked=payload.blocked,
    )
    db.add(v)
    db.flush()
    db.refresh(v)
    return _vendor_to_out(db, v)


def update_vendor(db: Session, code: str, payload: VendorUpdate) -> VendorOut:
    v = get_vendor(db, code)
    if payload.name is not None:
        v.name = payload.name.strip()
    if payload.vendor_posting_group_code is not None:
        v.vendor_posting_group_code = get_posting_group(db, payload.vendor_posting_group_code).code
    if payload.vat_bus_group_code is not None:
        v.vat_bus_group_code = (
            normalize_code(payload.vat_bus_group_code, "vat_bus_group_code")
            if payload.vat_bus_group_code.strip()
            else None
        )
    if payload.payment_terms_days is not None:
        v.payment_terms_days = payload.payment_terms_days
    if payload.tax_id is not None:
        v.tax_id = payload.tax_id.strip()
    if payload.email is not None:
        v.email = payload.email.strip()
    if payload.phone is not None:
        v.phone = payload.phone.strip()
    if payload.address is not None:
        v.address = payload.address.strip()
    if payload.blocked is not None:
        v.blocked = payload.blocked
    db.flush()
    db.refresh(v)
    return _vendor_to_out(db, v)


# ---------------------------------------------------------------------------
# Sub-ledger Posting & Application (callable by purchases or standalone AP)
# ---------------------------------------------------------------------------


def record_vendor_ledger_entry(
    db: Session,
    *,
    vendor_code: str,
    posting_date: date,
    due_date: date | None,
    document_type: VendorDocType,
    document_no: str,
    external_document_no: str = "",
    signed_amount_lcy: Decimal,
    gl_transaction_no: int | None,
    description: str,
    user_id: str,
) -> VendorLedgerEntryOut:
    """记录供应商应付台账分录（发票贷方为负数，红字/付款借方为正数）。"""
    v = get_vendor(db, vendor_code)
    if v.blocked:
        raise ConflictError(f"供应商 {v.code} 已停用/锁定，禁止过账")
    eff_due = due_date or (posting_date + timedelta(days=v.payment_terms_days))
    entry = VendorLedgerEntry(
        vendor_code=v.code,
        posting_date=posting_date,
        due_date=eff_due,
        document_type=document_type.value,
        document_no=document_no.strip(),
        external_document_no=external_document_no.strip(),
        currency_code=v.currency_code,
        original_amount_lcy=signed_amount_lcy,
        remaining_amount_lcy=signed_amount_lcy,
        open=(signed_amount_lcy != 0),
        gl_transaction_no=gl_transaction_no,
        description=description.strip(),
        created_by=user_id,
    )
    db.add(entry)
    db.flush()
    db.refresh(entry)
    return VendorLedgerEntryOut.model_validate(entry)


def _apply_pair(
    db: Session,
    *,
    posting_date: date,
    source: VendorLedgerEntry,
    target: VendorLedgerEntry,
    requested_amount: Decimal | None = None,
) -> Decimal:
    if source.vendor_code != target.vendor_code:
        raise ValidationError("核销双方的供应商必须一致")
    s_rem = Decimal(source.remaining_amount_lcy)
    t_rem = Decimal(target.remaining_amount_lcy)
    if s_rem == 0 or t_rem == 0:
        return Decimal("0")
    if (s_rem > 0 and t_rem > 0) or (s_rem < 0 and t_rem < 0):
        raise ValidationError("应付核销双方方向必须相反（例如付款/红字核销发票）")

    max_apply = min(abs(s_rem), abs(t_rem))
    amt = min(max_apply, Decimal(requested_amount)) if requested_amount is not None else max_apply
    if amt <= 0:
        return Decimal("0")

    if s_rem > 0:
        source.remaining_amount_lcy = s_rem - amt
        target.remaining_amount_lcy = t_rem + amt
    else:
        source.remaining_amount_lcy = s_rem + amt
        target.remaining_amount_lcy = t_rem - amt

    source.open = Decimal(source.remaining_amount_lcy) != 0
    target.open = Decimal(target.remaining_amount_lcy) != 0

    db.add(
        VendorApplicationEntry(
            posting_date=posting_date,
            source_entry_no=source.entry_no,
            target_entry_no=target.entry_no,
            amount_applied_lcy=amt,
        )
    )
    db.flush()
    return amt


def apply_vendor_entries(db: Session, payload: VendorApplyIn) -> Decimal:
    src = db.get(VendorLedgerEntry, payload.source_entry_no)
    tgt = db.get(VendorLedgerEntry, payload.target_entry_no)
    if src is None or tgt is None:
        raise NotFoundError("待核销的供应商台账分录不存在")
    return _apply_pair(
        db,
        posting_date=payload.posting_date,
        source=src,
        target=tgt,
        requested_amount=payload.amount,
    )


def resolve_vendor_prepayment_account_id(db: Session, vendor_code: str) -> int:
    v = get_vendor(db, vendor_code)
    pg = get_posting_group(db, v.vendor_posting_group_code)
    if pg.prepayment_account_id is None:
        raise ConflictError(f"供应商过账组 {pg.code} 未配置预付账款科目 (prepayment_account_id)")
    return pg.prepayment_account_id


def get_vendor_entry_dto(db: Session, entry_no: int) -> VendorLedgerEntryOut:
    row = db.get(VendorLedgerEntry, entry_no)
    if row is None:
        raise NotFoundError(f"供应商台账分录不存在: #{entry_no}")
    return VendorLedgerEntryOut.model_validate(row)


def apply_vendor_entry_to_doc(
    db: Session,
    *,
    source_entry_no: int,
    target_document_no: str,
    posting_date: date,
) -> tuple[int, Decimal]:
    src = db.get(VendorLedgerEntry, source_entry_no)
    if src is None:
        raise NotFoundError(f"供应商台账分录不存在: #{source_entry_no}")
    tgt = (
        db.execute(
            select(VendorLedgerEntry).where(
                VendorLedgerEntry.vendor_code == src.vendor_code,
                VendorLedgerEntry.document_no == target_document_no.strip(),
                VendorLedgerEntry.open.is_(True),
            )
        )
        .scalars()
        .first()
    )
    if tgt is None:
        raise NotFoundError(f"未找到供应商 {src.vendor_code} 的未核销单据分录: {target_document_no}")
    amt = _apply_pair(db, posting_date=posting_date, source=src, target=tgt)
    return tgt.entry_no, amt


def post_vendor_payment(
    db: Session,
    payload: VendorPaymentPostIn,
    *,
    user_id: str,
) -> VendorPaymentPostOut:
    v = get_vendor(db, payload.vendor_code)
    if v.blocked:
        raise ConflictError(f"供应商 {v.code} 已停用/锁定")
    pg = get_posting_group(db, v.vendor_posting_group_code)
    get_account(db, payload.bank_gl_account_id)

    amt = _round_lcy(Decimal(payload.amount), _lcy_step(db))
    dim_set_id = resolve_dimension_set(db, payload.dimensions) if payload.dimensions else None
    doc_no = (payload.document_no or f"AP-PAY-{payload.posting_date.strftime('%Y%m%d')}").strip()

    tx_no_raw, _reg, _gl = post_entries(
        db,
        [
            PostingLineInput(
                line_no=1,
                account_id=pg.payables_account_id,
                posting_date=payload.posting_date,
                document_date=payload.posting_date,
                document_no=doc_no,
                amount=amt,  # 借方冲减应付账款
                description=payload.description or f"AP Payment {v.code}",
                document_type="vendor_payment",
                dimension_set_id=dim_set_id,
                source_code="APJNL",
                system_created=True,
            ),
            PostingLineInput(
                line_no=2,
                account_id=payload.bank_gl_account_id,
                posting_date=payload.posting_date,
                document_date=payload.posting_date,
                document_no=doc_no,
                amount=-amt,  # 贷方银行存款/现金
                description=payload.description or f"AP Payment Bank {v.code}",
                document_type="vendor_payment",
                dimension_set_id=dim_set_id,
                source_code="APJNL",
            ),
        ],
        user_id=user_id,
    )
    tx_no = int(tx_no_raw)

    pay_entry = VendorLedgerEntry(
        vendor_code=v.code,
        posting_date=payload.posting_date,
        due_date=payload.posting_date,
        document_type=VendorDocType.PAYMENT.value,
        document_no=doc_no,
        currency_code=v.currency_code,
        original_amount_lcy=amt,
        remaining_amount_lcy=amt,
        open=True,
        gl_transaction_no=tx_no,
        description=payload.description.strip() or f"Payment to {v.name}",
        created_by=user_id,
    )
    db.add(pay_entry)
    db.flush()

    applied_nos: list[int] = []
    total_applied = Decimal("0")

    targets: list[VendorLedgerEntry] = []
    if payload.apply_to_entry_nos:
        for eno in payload.apply_to_entry_nos:
            row = db.get(VendorLedgerEntry, eno)
            if row is None:
                raise NotFoundError(f"应付分录不存在: #{eno}")
            targets.append(row)
    elif payload.auto_apply_oldest:
        targets = list(
            db.execute(
                select(VendorLedgerEntry)
                .where(
                    VendorLedgerEntry.vendor_code == v.code,
                    VendorLedgerEntry.open.is_(True),
                    VendorLedgerEntry.remaining_amount_lcy < 0,
                )
                .order_by(VendorLedgerEntry.due_date.asc(), VendorLedgerEntry.entry_no.asc())
            )
            .scalars()
            .all()
        )

    for tgt in targets:
        if Decimal(pay_entry.remaining_amount_lcy) <= 0:
            break
        applied = _apply_pair(db, posting_date=payload.posting_date, source=pay_entry, target=tgt)
        if applied > 0:
            applied_nos.append(tgt.entry_no)
            total_applied += applied

    db.refresh(pay_entry)
    return VendorPaymentPostOut(
        gl_transaction_no=tx_no,
        payment_entry=VendorLedgerEntryOut.model_validate(pay_entry),
        applied_entry_nos=applied_nos,
        applied_amount_lcy=total_applied,
    )


def list_vendor_ledger_entries(
    db: Session,
    *,
    vendor_code: str | None = None,
    open_only: bool = False,
) -> list[VendorLedgerEntry]:
    stmt = select(VendorLedgerEntry).order_by(VendorLedgerEntry.entry_no)
    if vendor_code:
        stmt = stmt.where(VendorLedgerEntry.vendor_code == normalize_code(vendor_code, "vendor_code"))
    if open_only:
        stmt = stmt.where(VendorLedgerEntry.open.is_(True))
    return list(db.execute(stmt).scalars().all())


def get_ap_aging(db: Session, *, as_of_date: date) -> ApAgingReportOut:
    entries = list(
        db.execute(
            select(VendorLedgerEntry).where(
                VendorLedgerEntry.posting_date <= as_of_date,
                VendorLedgerEntry.open.is_(True),
            )
        )
        .scalars()
        .all()
    )

    by_vendor: dict[str, list[Decimal]] = defaultdict(lambda: [Decimal("0")] * 5)
    sub_by_acct: dict[int, Decimal] = defaultdict(lambda: Decimal("0"))

    # GL Tie 需要包含全部截至 as_of_date 的应付分录净额（含已核销但跨期）
    all_entries = list(
        db.execute(select(VendorLedgerEntry).where(VendorLedgerEntry.posting_date <= as_of_date))
        .scalars()
        .all()
    )
    for e in all_entries:
        acct_id = resolve_vendor_payables_account_id(db, e.vendor_code)
        sub_by_acct[acct_id] += Decimal(e.original_amount_lcy)

    for e in entries:
        # 应付余额以正数展示（-remaining_amount_lcy）
        payable_amt = -Decimal(e.remaining_amount_lcy)
        overdue = (as_of_date - e.due_date).days
        if overdue <= 0:
            idx = 0
        elif overdue <= 30:
            idx = 1
        elif overdue <= 60:
            idx = 2
        elif overdue <= 90:
            idx = 3
        else:
            idx = 4
        by_vendor[e.vendor_code][idx] += payable_amt

    rows: list[ApAgingRowOut] = []
    grand_total = Decimal("0")
    for vcode, buckets in sorted(by_vendor.items()):
        v = get_vendor(db, vcode)
        tot = sum(buckets, Decimal("0"))
        grand_total += tot
        rows.append(
            ApAgingRowOut(
                vendor_code=v.code,
                vendor_name=v.name,
                current=buckets[0],
                days_1_30=buckets[1],
                days_31_60=buckets[2],
                days_61_90=buckets[3],
                days_over_90=buckets[4],
                total_payable_lcy=tot,
            )
        )

    gl_tie: list[ApGlTieRowOut] = []
    if sub_by_acct:
        tb = get_trial_balance(db, from_date=date(1900, 1, 1), to_date=as_of_date)
        gl_bal_by_id = {r.account_id: Decimal(r.closing_balance) for r in tb.rows}
        for acct_id, sub_val in sorted(sub_by_acct.items()):
            gl_val = gl_bal_by_id.get(acct_id, Decimal("0"))
            diff = sub_val - gl_val
            gl_tie.append(
                ApGlTieRowOut(
                    payables_account_id=acct_id,
                    subledger_balance_lcy=sub_val,
                    gl_balance_lcy=gl_val,
                    difference_lcy=diff,
                    tied=(diff == 0),
                )
            )

    return ApAgingReportOut(
        as_of_date=as_of_date,
        total_payable_lcy=grand_total,
        rows=rows,
        gl_tie=gl_tie,
    )


# ---------------------------------------------------------------------------
# GL Control Account Guards
# ---------------------------------------------------------------------------


def _ap_delete_guard(db: Session, account_id: int, account_code: str) -> str | None:
    pg = db.execute(
        select(VendorPostingGroup).where(
            (VendorPostingGroup.payables_account_id == account_id)
            | (VendorPostingGroup.payment_disc_account_id == account_id)
            | (VendorPostingGroup.prepayment_account_id == account_id)
        )
    ).scalars().first()
    if pg is not None:
        return f"总账科目 {account_code} 已被供应商过账组 {pg.code} 引用，禁止删除"
    return None


def _ap_direct_posting_guard(db: Session, account_id: int, account_code: str) -> str | None:
    pg = db.execute(
        select(VendorPostingGroup).where(VendorPostingGroup.payables_account_id == account_id)
    ).scalars().first()
    if pg is not None:
        return f"总账科目 {account_code} 已绑定供应商过账组 {pg.code}（应付控制科目），必须通过应付/采购子账过账，禁止开启 direct_posting"
    return None


_guards_registered = False


def register_payables_guards() -> None:
    global _guards_registered
    if _guards_registered:
        return
    register_account_delete_guard(_ap_delete_guard)
    register_direct_posting_guard(_ap_direct_posting_guard)
    _guards_registered = True


# P2 AP Operations
from app.modules.payables.operations import (  # noqa: E402, F401
    execute_batch_vendor_payments,
    get_vendor_statement,
    list_vendor_applications,
    suggest_vendor_payments,
    unapply_vendor_application,
)


def assert_vendor_tx_reversible(db: Session, original_tx_no: int) -> None:
    """跨模块冲销前置守卫：若供应商分录已参与核销，强制先执行反核销（unapply）后再冲销。"""
    entries = list(
        db.execute(
            select(VendorLedgerEntry).where(VendorLedgerEntry.gl_transaction_no == original_tx_no)
        )
        .scalars()
        .all()
    )
    for e in entries:
        if Decimal(e.remaining_amount_lcy) != Decimal(e.original_amount_lcy):
            raise ConflictError(
                f"供应商分录 #{e.entry_no}（{e.document_no}）已参与核销，请先执行反核销（unapply）后再冲销"
            )
