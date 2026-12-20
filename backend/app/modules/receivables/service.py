"""应收子账（AR）服务：客户主数据、信用额度控制、收款核销、账龄报表与总账守卫。"""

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
from app.modules.receivables.models import (
    Customer,
    CustomerApplicationEntry,
    CustomerDocType,
    CustomerLedgerEntry,
    CustomerPostingGroup,
)
from app.modules.receivables.schemas import (
    ArAgingReportOut,
    ArAgingRowOut,
    ArGlTieRowOut,
    CustomerApplyIn,
    CustomerCreate,
    CustomerLedgerEntryOut,
    CustomerOut,
    CustomerPostingGroupUpsert,
    CustomerReceiptPostIn,
    CustomerReceiptPostOut,
    CustomerUpdate,
)


def _round_lcy(value: Decimal, step: Decimal) -> Decimal:
    sign = Decimal("-1") if value < 0 else Decimal("1")
    units = (abs(value) / step).quantize(Decimal("1"), rounding=ROUND_HALF_UP)
    res = (units * step) * sign
    return Decimal("0") if res == 0 else res


def _lcy_step(db: Session) -> Decimal:
    setup = get_gl_setup(db)
    return get_currency_rounding_precision(db, setup.lcy_code)


def list_posting_groups(db: Session) -> list[CustomerPostingGroup]:
    return list(db.execute(select(CustomerPostingGroup).order_by(CustomerPostingGroup.code)).scalars().all())


def get_posting_group(db: Session, code: str) -> CustomerPostingGroup:
    row = db.get(CustomerPostingGroup, normalize_code(code, "customer_posting_group_code"))
    if row is None:
        raise NotFoundError(f"客户过账组不存在: {code}")
    return row


def upsert_posting_group(db: Session, payload: CustomerPostingGroupUpsert) -> CustomerPostingGroup:
    code = normalize_code(payload.code, "customer_posting_group_code")
    for aid in (
        payload.receivables_account_id,
        payload.sales_revenue_account_id,
        payload.payment_disc_account_id,
        payload.prepayment_account_id,
    ):
        if aid is not None:
            get_account(db, aid)

    row = db.get(CustomerPostingGroup, code)
    if row is None:
        row = CustomerPostingGroup(
            code=code,
            name=payload.name.strip(),
            receivables_account_id=payload.receivables_account_id,
            sales_revenue_account_id=payload.sales_revenue_account_id,
            payment_disc_account_id=payload.payment_disc_account_id,
            prepayment_account_id=payload.prepayment_account_id,
        )
        db.add(row)
    else:
        row.name = payload.name.strip()
        row.receivables_account_id = payload.receivables_account_id
        row.sales_revenue_account_id = payload.sales_revenue_account_id
        row.payment_disc_account_id = payload.payment_disc_account_id
        row.prepayment_account_id = payload.prepayment_account_id
    db.flush()
    db.refresh(row)
    return row


def get_customer(db: Session, code: str) -> Customer:
    row = db.get(Customer, normalize_code(code, "customer_code"))
    if row is None:
        raise NotFoundError(f"客户不存在: {code}")
    return row


def _customer_balance(db: Session, customer_code: str) -> Decimal:
    val = db.execute(
        select(func.coalesce(func.sum(CustomerLedgerEntry.remaining_amount_lcy), 0)).where(
            CustomerLedgerEntry.customer_code == customer_code
        )
    ).scalar_one()
    return Decimal(val)


def _customer_to_out(db: Session, c: Customer) -> CustomerOut:
    out = CustomerOut.model_validate(c)
    out.balance_lcy = _customer_balance(db, c.code)
    return out


def get_customer_dto(db: Session, code: str) -> CustomerOut:
    return _customer_to_out(db, get_customer(db, code))


def resolve_customer_accounts(db: Session, customer_code: str) -> tuple[int, int | None]:
    """返回 (receivables_account_id, default_sales_revenue_account_id)。"""
    c = get_customer(db, customer_code)
    pg = get_posting_group(db, c.customer_posting_group_code)
    return pg.receivables_account_id, pg.sales_revenue_account_id


def list_customers(db: Session) -> list[CustomerOut]:
    rows = list(db.execute(select(Customer).order_by(Customer.code)).scalars().all())
    return [_customer_to_out(db, r) for r in rows]


def create_customer(db: Session, payload: CustomerCreate) -> CustomerOut:
    code = normalize_code(payload.code, "customer_code")
    if db.get(Customer, code) is not None:
        raise ConflictError(f"客户编码已存在: {code}")
    pg = get_posting_group(db, payload.customer_posting_group_code)
    c = Customer(
        code=code,
        name=payload.name.strip(),
        customer_posting_group_code=pg.code,
        vat_bus_group_code=normalize_code(payload.vat_bus_group_code, "vat_bus_group_code")
        if payload.vat_bus_group_code
        else None,
        currency_code=payload.currency_code.strip().upper(),
        payment_terms_days=payload.payment_terms_days,
        credit_limit_lcy=payload.credit_limit_lcy,
        tax_id=payload.tax_id.strip(),
        email=payload.email.strip(),
        phone=payload.phone.strip(),
        address=payload.address.strip(),
        blocked=payload.blocked,
    )
    db.add(c)
    db.flush()
    db.refresh(c)
    return _customer_to_out(db, c)


def update_customer(db: Session, code: str, payload: CustomerUpdate) -> CustomerOut:
    c = get_customer(db, code)
    if payload.name is not None:
        c.name = payload.name.strip()
    if payload.customer_posting_group_code is not None:
        c.customer_posting_group_code = get_posting_group(db, payload.customer_posting_group_code).code
    if payload.vat_bus_group_code is not None:
        c.vat_bus_group_code = (
            normalize_code(payload.vat_bus_group_code, "vat_bus_group_code")
            if payload.vat_bus_group_code.strip()
            else None
        )
    if payload.payment_terms_days is not None:
        c.payment_terms_days = payload.payment_terms_days
    if payload.credit_limit_lcy is not None:
        c.credit_limit_lcy = payload.credit_limit_lcy
    if payload.tax_id is not None:
        c.tax_id = payload.tax_id.strip()
    if payload.email is not None:
        c.email = payload.email.strip()
    if payload.phone is not None:
        c.phone = payload.phone.strip()
    if payload.address is not None:
        c.address = payload.address.strip()
    if payload.blocked is not None:
        c.blocked = payload.blocked
    db.flush()
    db.refresh(c)
    return _customer_to_out(db, c)


def record_customer_ledger_entry(
    db: Session,
    *,
    customer_code: str,
    posting_date: date,
    due_date: date | None,
    document_type: CustomerDocType,
    document_no: str,
    external_document_no: str = "",
    signed_amount_lcy: Decimal,
    gl_transaction_no: int | None,
    description: str,
    user_id: str,
) -> CustomerLedgerEntryOut:
    """记录客户应收台账分录（发票借方为正数，红字/收款贷方为负数）。"""
    c = get_customer(db, customer_code)
    if c.blocked:
        raise ConflictError(f"客户 {c.code} 已停用/锁定，禁止过账")
    if signed_amount_lcy > 0 and Decimal(c.credit_limit_lcy) > 0:
        cur_bal = _customer_balance(db, c.code)
        if cur_bal + signed_amount_lcy > Decimal(c.credit_limit_lcy):
            raise ConflictError(
                f"客户 {c.code} 信用额度超限：当前应收 {cur_bal} + 本次 {signed_amount_lcy} > 信用额度 {c.credit_limit_lcy}"
            )
    eff_due = due_date or (posting_date + timedelta(days=c.payment_terms_days))
    entry = CustomerLedgerEntry(
        customer_code=c.code,
        posting_date=posting_date,
        due_date=eff_due,
        document_type=document_type.value,
        document_no=document_no.strip(),
        external_document_no=external_document_no.strip(),
        currency_code=c.currency_code,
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
    return CustomerLedgerEntryOut.model_validate(entry)


def _apply_pair(
    db: Session,
    *,
    posting_date: date,
    source: CustomerLedgerEntry,
    target: CustomerLedgerEntry,
    requested_amount: Decimal | None = None,
) -> Decimal:
    if source.customer_code != target.customer_code:
        raise ValidationError("核销双方的客户必须一致")
    s_rem = Decimal(source.remaining_amount_lcy)
    t_rem = Decimal(target.remaining_amount_lcy)
    if s_rem == 0 or t_rem == 0:
        return Decimal("0")
    if (s_rem > 0 and t_rem > 0) or (s_rem < 0 and t_rem < 0):
        raise ValidationError("应收核销双方方向必须相反（例如收款/红字核销发票）")

    max_apply = min(abs(s_rem), abs(t_rem))
    amt = min(max_apply, Decimal(requested_amount)) if requested_amount is not None else max_apply
    if amt <= 0:
        return Decimal("0")

    if s_rem < 0:
        source.remaining_amount_lcy = s_rem + amt
        target.remaining_amount_lcy = t_rem - amt
    else:
        source.remaining_amount_lcy = s_rem - amt
        target.remaining_amount_lcy = t_rem + amt

    source.open = Decimal(source.remaining_amount_lcy) != 0
    target.open = Decimal(target.remaining_amount_lcy) != 0

    db.add(
        CustomerApplicationEntry(
            posting_date=posting_date,
            source_entry_no=source.entry_no,
            target_entry_no=target.entry_no,
            amount_applied_lcy=amt,
        )
    )
    db.flush()
    return amt


def apply_customer_entries(db: Session, payload: CustomerApplyIn) -> Decimal:
    src = db.get(CustomerLedgerEntry, payload.source_entry_no)
    tgt = db.get(CustomerLedgerEntry, payload.target_entry_no)
    if src is None or tgt is None:
        raise NotFoundError("待核销的客户台账分录不存在")
    return _apply_pair(
        db,
        posting_date=payload.posting_date,
        source=src,
        target=tgt,
        requested_amount=payload.amount,
    )


def resolve_customer_prepayment_account_id(db: Session, customer_code: str) -> int:
    c = get_customer(db, customer_code)
    pg = get_posting_group(db, c.customer_posting_group_code)
    if pg.prepayment_account_id is None:
        raise ConflictError(f"客户过账组 {pg.code} 未配置预收账款科目 (prepayment_account_id)")
    return pg.prepayment_account_id


def get_customer_entry_dto(db: Session, entry_no: int) -> CustomerLedgerEntryOut:
    row = db.get(CustomerLedgerEntry, entry_no)
    if row is None:
        raise NotFoundError(f"客户台账分录不存在: #{entry_no}")
    return CustomerLedgerEntryOut.model_validate(row)


def apply_customer_entry_to_doc(
    db: Session,
    *,
    source_entry_no: int,
    target_document_no: str,
    posting_date: date,
) -> tuple[int, Decimal]:
    src = db.get(CustomerLedgerEntry, source_entry_no)
    if src is None:
        raise NotFoundError(f"客户台账分录不存在: #{source_entry_no}")
    tgt = (
        db.execute(
            select(CustomerLedgerEntry).where(
                CustomerLedgerEntry.customer_code == src.customer_code,
                CustomerLedgerEntry.document_no == target_document_no.strip(),
                CustomerLedgerEntry.open.is_(True),
            )
        )
        .scalars()
        .first()
    )
    if tgt is None:
        raise NotFoundError(f"未找到客户 {src.customer_code} 的未核销单据分录: {target_document_no}")
    amt = _apply_pair(db, posting_date=posting_date, source=src, target=tgt)
    return tgt.entry_no, amt


def post_customer_receipt(
    db: Session,
    payload: CustomerReceiptPostIn,
    *,
    user_id: str,
) -> CustomerReceiptPostOut:
    c = get_customer(db, payload.customer_code)
    if c.blocked:
        raise ConflictError(f"客户 {c.code} 已停用/锁定")
    pg = get_posting_group(db, c.customer_posting_group_code)
    get_account(db, payload.bank_gl_account_id)

    amt = _round_lcy(Decimal(payload.amount), _lcy_step(db))
    dim_set_id = resolve_dimension_set(db, payload.dimensions) if payload.dimensions else None
    doc_no = (payload.document_no or f"AR-RCP-{payload.posting_date.strftime('%Y%m%d')}").strip()

    tx_no_raw, _reg, _gl = post_entries(
        db,
        [
            PostingLineInput(
                line_no=1,
                account_id=payload.bank_gl_account_id,
                posting_date=payload.posting_date,
                document_date=payload.posting_date,
                document_no=doc_no,
                amount=amt,  # 借方银行存款/现金
                description=payload.description or f"AR Receipt Bank {c.code}",
                document_type="customer_receipt",
                dimension_set_id=dim_set_id,
                source_code="ARJNL",
            ),
            PostingLineInput(
                line_no=2,
                account_id=pg.receivables_account_id,
                posting_date=payload.posting_date,
                document_date=payload.posting_date,
                document_no=doc_no,
                amount=-amt,  # 贷方冲减应收账款
                description=payload.description or f"AR Receipt {c.code}",
                document_type="customer_receipt",
                dimension_set_id=dim_set_id,
                source_code="ARJNL",
                system_created=True,
            ),
        ],
        user_id=user_id,
    )
    tx_no = int(tx_no_raw)

    rcp_entry = CustomerLedgerEntry(
        customer_code=c.code,
        posting_date=payload.posting_date,
        due_date=payload.posting_date,
        document_type=CustomerDocType.RECEIPT.value,
        document_no=doc_no,
        currency_code=c.currency_code,
        original_amount_lcy=-amt,
        remaining_amount_lcy=-amt,
        open=True,
        gl_transaction_no=tx_no,
        description=payload.description.strip() or f"Receipt from {c.name}",
        created_by=user_id,
    )
    db.add(rcp_entry)
    db.flush()

    applied_nos: list[int] = []
    total_applied = Decimal("0")

    targets: list[CustomerLedgerEntry] = []
    if payload.apply_to_entry_nos:
        for eno in payload.apply_to_entry_nos:
            row = db.get(CustomerLedgerEntry, eno)
            if row is None:
                raise NotFoundError(f"应收分录不存在: #{eno}")
            targets.append(row)
    elif payload.auto_apply_oldest:
        targets = list(
            db.execute(
                select(CustomerLedgerEntry)
                .where(
                    CustomerLedgerEntry.customer_code == c.code,
                    CustomerLedgerEntry.open.is_(True),
                    CustomerLedgerEntry.remaining_amount_lcy > 0,
                )
                .order_by(CustomerLedgerEntry.due_date.asc(), CustomerLedgerEntry.entry_no.asc())
            )
            .scalars()
            .all()
        )

    for tgt in targets:
        if Decimal(rcp_entry.remaining_amount_lcy) >= 0:
            break
        applied = _apply_pair(db, posting_date=payload.posting_date, source=rcp_entry, target=tgt)
        if applied > 0:
            applied_nos.append(tgt.entry_no)
            total_applied += applied

    db.refresh(rcp_entry)
    return CustomerReceiptPostOut(
        gl_transaction_no=tx_no,
        receipt_entry=CustomerLedgerEntryOut.model_validate(rcp_entry),
        applied_entry_nos=applied_nos,
        applied_amount_lcy=total_applied,
    )


def list_customer_ledger_entries(
    db: Session,
    *,
    customer_code: str | None = None,
    open_only: bool = False,
) -> list[CustomerLedgerEntry]:
    stmt = select(CustomerLedgerEntry).order_by(CustomerLedgerEntry.entry_no)
    if customer_code:
        stmt = stmt.where(CustomerLedgerEntry.customer_code == normalize_code(customer_code, "customer_code"))
    if open_only:
        stmt = stmt.where(CustomerLedgerEntry.open.is_(True))
    return list(db.execute(stmt).scalars().all())


def get_ar_aging(db: Session, *, as_of_date: date) -> ArAgingReportOut:
    open_entries = list(
        db.execute(
            select(CustomerLedgerEntry).where(
                CustomerLedgerEntry.posting_date <= as_of_date,
                CustomerLedgerEntry.open.is_(True),
            )
        )
        .scalars()
        .all()
    )

    all_entries = list(
        db.execute(select(CustomerLedgerEntry).where(CustomerLedgerEntry.posting_date <= as_of_date))
        .scalars()
        .all()
    )
    sub_by_acct: dict[int, Decimal] = defaultdict(lambda: Decimal("0"))
    for e in all_entries:
        ar_acct_id, _rev = resolve_customer_accounts(db, e.customer_code)
        sub_by_acct[ar_acct_id] += Decimal(e.original_amount_lcy)

    by_cust: dict[str, list[Decimal]] = defaultdict(lambda: [Decimal("0")] * 5)
    for e in open_entries:
        amt = Decimal(e.remaining_amount_lcy)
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
        by_cust[e.customer_code][idx] += amt

    rows: list[ArAgingRowOut] = []
    grand_total = Decimal("0")
    for ccode, buckets in sorted(by_cust.items()):
        c = get_customer(db, ccode)
        tot = sum(buckets, Decimal("0"))
        grand_total += tot
        rows.append(
            ArAgingRowOut(
                customer_code=c.code,
                customer_name=c.name,
                current=buckets[0],
                days_1_30=buckets[1],
                days_31_60=buckets[2],
                days_61_90=buckets[3],
                days_over_90=buckets[4],
                total_receivable_lcy=tot,
            )
        )

    gl_tie: list[ArGlTieRowOut] = []
    if sub_by_acct:
        tb = get_trial_balance(db, from_date=date(1900, 1, 1), to_date=as_of_date)
        gl_bal_by_id = {r.account_id: Decimal(r.closing_balance) for r in tb.rows}
        for acct_id, sub_val in sorted(sub_by_acct.items()):
            gl_val = gl_bal_by_id.get(acct_id, Decimal("0"))
            diff = sub_val - gl_val
            gl_tie.append(
                ArGlTieRowOut(
                    receivables_account_id=acct_id,
                    subledger_balance_lcy=sub_val,
                    gl_balance_lcy=gl_val,
                    difference_lcy=diff,
                    tied=(diff == 0),
                )
            )

    return ArAgingReportOut(
        as_of_date=as_of_date,
        total_receivable_lcy=grand_total,
        rows=rows,
        gl_tie=gl_tie,
    )


# ---------------------------------------------------------------------------
# GL Control Account Guards
# ---------------------------------------------------------------------------


def _ar_delete_guard(db: Session, account_id: int, account_code: str) -> str | None:
    pg = db.execute(
        select(CustomerPostingGroup).where(
            (CustomerPostingGroup.receivables_account_id == account_id)
            | (CustomerPostingGroup.sales_revenue_account_id == account_id)
            | (CustomerPostingGroup.payment_disc_account_id == account_id)
            | (CustomerPostingGroup.prepayment_account_id == account_id)
        )
    ).scalars().first()
    if pg is not None:
        return f"总账科目 {account_code} 已被客户过账组 {pg.code} 引用，禁止删除"
    return None


def _ar_direct_posting_guard(db: Session, account_id: int, account_code: str) -> str | None:
    pg = db.execute(
        select(CustomerPostingGroup).where(CustomerPostingGroup.receivables_account_id == account_id)
    ).scalars().first()
    if pg is not None:
        return f"总账科目 {account_code} 已绑定客户过账组 {pg.code}（应收控制科目），必须通过应收/销售子账过账，禁止开启 direct_posting"
    return None


_guards_registered = False


def register_receivables_guards() -> None:
    global _guards_registered
    if _guards_registered:
        return
    register_account_delete_guard(_ar_delete_guard)
    register_direct_posting_guard(_ar_direct_posting_guard)
    _guards_registered = True


# P2 AR Operations
from app.modules.receivables.operations import (  # noqa: E402, F401
    get_customer_statement,
    issue_customer_reminders,
    list_customer_applications,
    list_customer_reminders,
    suggest_customer_reminders,
    unapply_customer_application,
)


def assert_customer_tx_reversible(db: Session, original_tx_no: int) -> None:
    """跨模块冲销前置守卫：若客户分录已参与核销，强制先执行反核销（unapply）后再冲销。"""
    entries = list(
        db.execute(
            select(CustomerLedgerEntry).where(CustomerLedgerEntry.gl_transaction_no == original_tx_no)
        )
        .scalars()
        .all()
    )
    for e in entries:
        if Decimal(e.remaining_amount_lcy) != Decimal(e.original_amount_lcy):
            raise ConflictError(
                f"客户分录 #{e.entry_no}（{e.document_no}）已参与核销，请先执行反核销（unapply）后再冲销"
            )
