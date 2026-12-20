"""应收子账（AR）运营能力：反核销（Unapply）、客户对账单（Customer Statement）与逾期催款提醒（Reminders / Dunning）。"""

from __future__ import annotations

from collections import defaultdict
from datetime import date, datetime, timedelta, timezone
from decimal import Decimal, ROUND_HALF_UP

from sqlalchemy import Date, DateTime, ForeignKey, Integer, String, func, or_, select
from sqlalchemy.orm import Mapped, Session, mapped_column, relationship

from app.core.primitives import ConflictError, NotFoundError, ValidationError
from app.infra.db import Base, ExactDecimal
from app.modules.gl import PostingLineInput, get_account, post_entries
from app.modules.receivables.models import (
    Customer,
    CustomerApplicationEntry,
    CustomerDocType,
    CustomerLedgerEntry,
    CustomerPostingGroup,
)
from app.modules.receivables.schemas import (
    ArAgingBucketOut,
    CustomerApplicationOut,
    CustomerReminderHeaderOut,
    CustomerReminderIssueIn,
    CustomerReminderIssueOut,
    CustomerReminderLineOut,
    CustomerReminderSuggestCustomerOut,
    CustomerReminderSuggestIn,
    CustomerReminderSuggestLineOut,
    CustomerReminderSuggestOut,
    CustomerStatementLineOut,
    CustomerStatementOut,
    CustomerUnapplyIn,
    CustomerUnapplyOut,
)


def _utcnow() -> datetime:
    return datetime.now(timezone.utc)


def _round2(val: Decimal) -> Decimal:
    return val.quantize(Decimal("0.01"), rounding=ROUND_HALF_UP)


class CustomerReminderHeader(Base):
    """已签发客户催款提醒单（对标 BC Table 297 Issued Reminder Header）。"""

    __tablename__ = "ar_reminder_header"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    reminder_no: Mapped[str] = mapped_column(String(40), unique=True, nullable=False)
    customer_code: Mapped[str] = mapped_column(
        String(40), ForeignKey("ar_customer.code", ondelete="RESTRICT"), nullable=False
    )
    posting_date: Mapped[date] = mapped_column(Date, nullable=False)
    due_date: Mapped[date] = mapped_column(Date, nullable=False)
    reminder_level: Mapped[int] = mapped_column(Integer, nullable=False, default=1)
    overdue_principal_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    interest_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    fee_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    total_due_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    gl_transaction_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    charge_ledger_entry_no: Mapped[int | None] = mapped_column(Integer, nullable=True)
    created_by: Mapped[str] = mapped_column(String(64), nullable=False, default="system")
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)

    lines: Mapped[list[CustomerReminderLine]] = relationship(
        "CustomerReminderLine",
        back_populates="header",
        cascade="all, delete-orphan",
        order_by="CustomerReminderLine.line_no",
    )


class CustomerReminderLine(Base):
    __tablename__ = "ar_reminder_line"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    header_id: Mapped[int] = mapped_column(
        Integer, ForeignKey("ar_reminder_header.id", ondelete="CASCADE"), nullable=False
    )
    line_no: Mapped[int] = mapped_column(Integer, nullable=False)
    customer_ledger_entry_no: Mapped[int] = mapped_column(Integer, nullable=False)
    document_no: Mapped[str] = mapped_column(String(40), nullable=False)
    due_date: Mapped[date] = mapped_column(Date, nullable=False)
    days_overdue: Mapped[int] = mapped_column(Integer, nullable=False)
    remaining_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    interest_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))

    header: Mapped[CustomerReminderHeader] = relationship("CustomerReminderHeader", back_populates="lines")


def list_customer_applications(
    db: Session,
    *,
    customer_code: str | None = None,
    entry_no: int | None = None,
    include_unapplied: bool = True,
) -> list[CustomerApplicationOut]:
    stmt = select(CustomerApplicationEntry).order_by(CustomerApplicationEntry.entry_no.desc())
    if not include_unapplied:
        stmt = stmt.where(CustomerApplicationEntry.unapplied.is_(False))
    if entry_no is not None:
        stmt = stmt.where(
            or_(
                CustomerApplicationEntry.source_entry_no == entry_no,
                CustomerApplicationEntry.target_entry_no == entry_no,
            )
        )
    rows = list(db.execute(stmt).scalars().all())

    ccode_filter = customer_code.strip().upper() if customer_code else None
    out: list[CustomerApplicationOut] = []
    for r in rows:
        src = db.get(CustomerLedgerEntry, r.source_entry_no)
        tgt = db.get(CustomerLedgerEntry, r.target_entry_no)
        if src is None or tgt is None:
            continue
        if ccode_filter and src.customer_code != ccode_filter:
            continue
        out.append(
            CustomerApplicationOut(
                entry_no=r.entry_no,
                customer_code=src.customer_code,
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


def unapply_customer_application(
    db: Session,
    application_entry_no: int,
    payload: CustomerUnapplyIn,
    *,
    user_id: str,
) -> CustomerUnapplyOut:
    """BC Codeunit 226 风格审计安全反核销：标记原核销记录已反核销，恢复双方未核销余额并重开分录。"""
    app_row = db.get(CustomerApplicationEntry, application_entry_no)
    if app_row is None:
        raise NotFoundError(f"应收核销记录不存在: #{application_entry_no}")
    if app_row.unapplied:
        raise ConflictError(f"应收核销记录 #{application_entry_no} 已经反核销，不可重复操作")

    src = db.get(CustomerLedgerEntry, app_row.source_entry_no)
    tgt = db.get(CustomerLedgerEntry, app_row.target_entry_no)
    if src is None or tgt is None:
        raise NotFoundError("关联的客户台账分录不存在")

    amt = Decimal(app_row.amount_applied_lcy)
    if Decimal(src.original_amount_lcy) < 0:
        new_src_rem = Decimal(src.remaining_amount_lcy) - amt
        new_tgt_rem = Decimal(tgt.remaining_amount_lcy) + amt
    else:
        new_src_rem = Decimal(src.remaining_amount_lcy) + amt
        new_tgt_rem = Decimal(tgt.remaining_amount_lcy) - amt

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

    return CustomerUnapplyOut(
        application_entry_no=app_row.entry_no,
        customer_code=src.customer_code,
        source_entry_no=src.entry_no,
        target_entry_no=tgt.entry_no,
        unapplied_amount_lcy=amt,
        source_remaining_lcy=new_src_rem,
        target_remaining_lcy=new_tgt_rem,
        source_open=src.open,
        target_open=tgt.open,
        unapplied_date=app_row.unapplied_date,
    )


def get_customer_statement(
    db: Session,
    customer_code: str,
    *,
    from_date: date,
    to_date: date,
    include_closed: bool = True,
) -> CustomerStatementOut:
    """BC Report 116 风格客户往来对账单：期初余额 + 本期借贷流水余额 + 期末余额与账龄汇总。"""
    if to_date < from_date:
        raise ValidationError("截止日期 to_date 不能早于起始日期 from_date")

    c = db.get(Customer, customer_code.strip().upper())
    if c is None:
        raise NotFoundError(f"客户不存在: {customer_code}")

    entries = list(
        db.execute(
            select(CustomerLedgerEntry)
            .where(
                CustomerLedgerEntry.customer_code == c.code,
                CustomerLedgerEntry.posting_date <= to_date,
            )
            .order_by(CustomerLedgerEntry.posting_date.asc(), CustomerLedgerEntry.entry_no.asc())
        )
        .scalars()
        .all()
    )

    opening = Decimal("0")
    period_debits = Decimal("0")
    period_credits = Decimal("0")
    running = Decimal("0")
    lines: list[CustomerStatementLineOut] = []

    b_cur = Decimal("0")
    b_1_30 = Decimal("0")
    b_31_60 = Decimal("0")
    b_61_90 = Decimal("0")
    b_90p = Decimal("0")

    for e in entries:
        orig = Decimal(e.original_amount_lcy)

        if e.open and Decimal(e.remaining_amount_lcy) != 0:
            rem_rec = Decimal(e.remaining_amount_lcy)
            overdue = (to_date - e.due_date).days
            if overdue <= 0:
                b_cur += rem_rec
            elif overdue <= 30:
                b_1_30 += rem_rec
            elif overdue <= 60:
                b_31_60 += rem_rec
            elif overdue <= 90:
                b_61_90 += rem_rec
            else:
                b_90p += rem_rec

        if e.posting_date < from_date:
            opening += orig
            running = opening
            continue

        debit = orig if orig > 0 else Decimal("0")
        credit = -orig if orig < 0 else Decimal("0")
        period_debits += debit
        period_credits += credit
        running += orig

        if not include_closed and not e.open:
            continue

        lines.append(
            CustomerStatementLineOut(
                entry_no=e.entry_no,
                posting_date=e.posting_date,
                due_date=e.due_date,
                document_type=e.document_type,
                document_no=e.document_no,
                external_document_no=e.external_document_no,
                description=e.description,
                debit_lcy=debit,
                credit_lcy=credit,
                remaining_receivable_lcy=Decimal(e.remaining_amount_lcy),
                running_balance_lcy=running,
                open=e.open,
            )
        )

    closing = opening + period_debits - period_credits
    open_bal = b_cur + b_1_30 + b_31_60 + b_61_90 + b_90p

    return CustomerStatementOut(
        customer_code=c.code,
        customer_name=c.name,
        currency_code=c.currency_code,
        from_date=from_date,
        to_date=to_date,
        opening_balance_lcy=opening,
        period_debits_lcy=period_debits,
        period_credits_lcy=period_credits,
        closing_balance_lcy=closing,
        open_balance_lcy=open_bal,
        aging=ArAgingBucketOut(
            current=b_cur,
            days_1_30=b_1_30,
            days_31_60=b_31_60,
            days_61_90=b_61_90,
            days_over_90=b_90p,
            total_lcy=open_bal,
        ),
        lines=lines,
    )


def _dunning_level(max_days: int) -> int:
    if max_days <= 30:
        return 1
    if max_days <= 60:
        return 2
    return 3


def suggest_customer_reminders(db: Session, payload: CustomerReminderSuggestIn) -> CustomerReminderSuggestOut:
    """BC 风格客户逾期催款建议：按宽限期筛选逾期应收，计算催款等级、滞纳利息与催款手续费。"""
    cutoff = payload.as_of_date - timedelta(days=payload.grace_days)
    stmt = (
        select(CustomerLedgerEntry)
        .where(
            CustomerLedgerEntry.open.is_(True),
            CustomerLedgerEntry.remaining_amount_lcy > 0,
            CustomerLedgerEntry.due_date < cutoff,
        )
        .order_by(CustomerLedgerEntry.due_date.asc(), CustomerLedgerEntry.entry_no.asc())
    )
    if payload.customer_code:
        stmt = stmt.where(CustomerLedgerEntry.customer_code == payload.customer_code.strip().upper())

    entries = list(db.execute(stmt).scalars().all())
    by_cust: dict[str, list[CustomerReminderSuggestLineOut]] = defaultdict(list)
    cust_cache: dict[str, Customer] = {}

    for e in entries:
        c = cust_cache.get(e.customer_code)
        if c is None:
            c = db.get(Customer, e.customer_code)
            if c is None or c.blocked:
                continue
            cust_cache[e.customer_code] = c
        elif c.blocked:
            continue

        days_over = (payload.as_of_date - e.due_date).days
        rem = Decimal(e.remaining_amount_lcy)
        interest = Decimal("0")
        if payload.interest_rate_annual_pct > 0 and days_over > 0:
            interest = _round2(rem * (Decimal(payload.interest_rate_annual_pct) / Decimal("100")) * Decimal(days_over) / Decimal("365"))

        by_cust[e.customer_code].append(
            CustomerReminderSuggestLineOut(
                entry_no=e.entry_no,
                document_no=e.document_no,
                posting_date=e.posting_date,
                due_date=e.due_date,
                days_overdue=days_over,
                remaining_amount_lcy=rem,
                interest_lcy=interest,
            )
        )

    cust_rows: list[CustomerReminderSuggestCustomerOut] = []
    total_overdue = Decimal("0")
    total_interest = Decimal("0")
    total_fees = Decimal("0")

    for ccode, clines in sorted(by_cust.items()):
        principal = sum((ln.remaining_amount_lcy for ln in clines), Decimal("0"))
        if principal < Decimal(payload.min_overdue_amount_lcy):
            continue
        c = cust_cache[ccode]
        intr = sum((ln.interest_lcy for ln in clines), Decimal("0"))
        fee = _round2(Decimal(payload.reminder_fee_lcy))
        max_days = max(ln.days_overdue for ln in clines)
        total_overdue += principal
        total_interest += intr
        total_fees += fee
        cust_rows.append(
            CustomerReminderSuggestCustomerOut(
                customer_code=ccode,
                customer_name=c.name,
                email=c.email,
                reminder_level=_dunning_level(max_days),
                max_days_overdue=max_days,
                overdue_principal_lcy=principal,
                interest_lcy=intr,
                fee_lcy=fee,
                total_due_lcy=principal + intr + fee,
                lines=clines,
            )
        )

    return CustomerReminderSuggestOut(
        as_of_date=payload.as_of_date,
        customer_count=len(cust_rows),
        total_overdue_lcy=total_overdue,
        total_interest_lcy=total_interest,
        total_fees_lcy=total_fees,
        customers=cust_rows,
    )


def issue_customer_reminders(
    db: Session,
    payload: CustomerReminderIssueIn,
    *,
    user_id: str,
) -> CustomerReminderIssueOut:
    """正式签发客户催款提醒单（持久化归档，可选将催款手续费与滞纳利息记入应收与总账）。"""
    suggestion = suggest_customer_reminders(
        db,
        CustomerReminderSuggestIn(
            as_of_date=payload.posting_date,
            customer_code=payload.customer_code,
            grace_days=payload.grace_days,
            min_overdue_amount_lcy=payload.min_overdue_amount_lcy,
            interest_rate_annual_pct=payload.interest_rate_annual_pct,
            reminder_fee_lcy=payload.reminder_fee_lcy,
        ),
    )
    if not suggestion.customers:
        raise ValidationError("没有符合条件的逾期客户可签发催款提醒单")

    if payload.post_fee_and_interest:
        if payload.interest_income_account_id is None:
            raise ValidationError("启用 post_fee_and_interest=True 时必须指定 interest_income_account_id")
        get_account(db, payload.interest_income_account_id)

    issued: list[CustomerReminderHeaderOut] = []
    base_cnt = int(db.execute(select(func.count(CustomerReminderHeader.id))).scalar_one() or 0)

    for idx, cust_sug in enumerate(suggestion.customers, start=1):
        rem_no = f"REM-{payload.posting_date.strftime('%Y%m%d')}-{base_cnt + idx:04d}"
        due_d = payload.posting_date + timedelta(days=payload.payment_grace_days)

        gl_tx_no: int | None = None
        charge_entry_no: int | None = None
        charge_total = _round2(cust_sug.interest_lcy + cust_sug.fee_lcy)

        if payload.post_fee_and_interest and charge_total > 0:
            c = db.get(Customer, cust_sug.customer_code)
            assert c is not None
            pg = db.get(CustomerPostingGroup, c.customer_posting_group_code)
            assert pg is not None
            assert payload.interest_income_account_id is not None

            tx_raw, _reg, _gl = post_entries(
                db,
                [
                    PostingLineInput(
                        line_no=1,
                        account_id=pg.receivables_account_id,
                        posting_date=payload.posting_date,
                        document_date=payload.posting_date,
                        document_no=rem_no,
                        amount=charge_total,
                        description=f"Reminder Fee & Interest {c.code}",
                        document_type="finance_charge",
                        source_code="ARREM",
                        system_created=True,
                    ),
                    PostingLineInput(
                        line_no=2,
                        account_id=payload.interest_income_account_id,
                        posting_date=payload.posting_date,
                        document_date=payload.posting_date,
                        document_no=rem_no,
                        amount=-charge_total,
                        description=f"Reminder Fee & Interest Income {c.code}",
                        document_type="finance_charge",
                        source_code="ARREM",
                    ),
                ],
                user_id=user_id,
            )
            gl_tx_no = int(tx_raw)

            cle = CustomerLedgerEntry(
                customer_code=c.code,
                posting_date=payload.posting_date,
                due_date=due_d,
                document_type=CustomerDocType.FINANCE_CHARGE.value,
                document_no=rem_no,
                currency_code=c.currency_code,
                original_amount_lcy=charge_total,
                remaining_amount_lcy=charge_total,
                open=True,
                gl_transaction_no=gl_tx_no,
                description=f"Reminder {rem_no} Fee & Interest",
                created_by=user_id,
            )
            db.add(cle)
            db.flush()
            charge_entry_no = cle.entry_no

        hdr = CustomerReminderHeader(
            reminder_no=rem_no,
            customer_code=cust_sug.customer_code,
            posting_date=payload.posting_date,
            due_date=due_d,
            reminder_level=cust_sug.reminder_level,
            overdue_principal_lcy=cust_sug.overdue_principal_lcy,
            interest_lcy=cust_sug.interest_lcy,
            fee_lcy=cust_sug.fee_lcy,
            total_due_lcy=cust_sug.total_due_lcy,
            gl_transaction_no=gl_tx_no,
            charge_ledger_entry_no=charge_entry_no,
            created_by=user_id,
        )
        for l_idx, sln in enumerate(cust_sug.lines, start=1):
            hdr.lines.append(
                CustomerReminderLine(
                    line_no=l_idx,
                    customer_ledger_entry_no=sln.entry_no,
                    document_no=sln.document_no,
                    due_date=sln.due_date,
                    days_overdue=sln.days_overdue,
                    remaining_amount_lcy=sln.remaining_amount_lcy,
                    interest_lcy=sln.interest_lcy,
                )
            )
        db.add(hdr)
        db.flush()
        db.refresh(hdr)
        issued.append(CustomerReminderHeaderOut.model_validate(hdr))

    return CustomerReminderIssueOut(issued_count=len(issued), reminders=issued)


def list_customer_reminders(
    db: Session,
    *,
    customer_code: str | None = None,
) -> list[CustomerReminderHeaderOut]:
    stmt = select(CustomerReminderHeader).order_by(CustomerReminderHeader.id.desc())
    if customer_code:
        stmt = stmt.where(CustomerReminderHeader.customer_code == customer_code.strip().upper())
    rows = list(db.execute(stmt).scalars().all())
    return [CustomerReminderHeaderOut.model_validate(r) for r in rows]
