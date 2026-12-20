from __future__ import annotations

import calendar
from collections import defaultdict
from datetime import date
from decimal import Decimal

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, NotFoundError, ValidationError
from app.infra.events import DomainEvent, EventType, stage_event
from app.modules.gl import posting, vouchers
from app.modules.gl.models import (
    AccountType,
    AccountingPeriod,
    GlAccount,
    GlEntry,
    IncomeBalance,
)
from app.modules.gl.schemas import (
    AccountingPeriodUpdate,
    CloseIncomeStatementOut,
    CloseIncomeStatementRequest,
    JournalVoucherCreate,
    JournalVoucherLineCreate,
    JournalVoucherOut,
)


def _add_months(year: int, month: int, offset: int) -> tuple[int, int]:
    total = (year * 12 + (month - 1)) + offset
    return total // 12, (total % 12) + 1


def create_fiscal_year(
    db: Session,
    *,
    fiscal_year: int,
    start_month: int = 1,
    num_periods: int = 12,
) -> list[AccountingPeriod]:
    """按月生成一整套财年会计期间（对应 BC Create Fiscal Year）。"""
    if fiscal_year < 1900 or fiscal_year > 2999:
        raise ValidationError(f"非法财年：{fiscal_year}")
    if start_month < 1 or start_month > 12:
        raise ValidationError("起始月份必须在 1~12 之间")
    if num_periods < 1 or num_periods > 12:
        raise ValidationError("期间数必须在 1~12 之间")

    exists = db.execute(
        select(AccountingPeriod.id).where(AccountingPeriod.fiscal_year == fiscal_year).limit(1)
    ).scalar_one_or_none()
    if exists is not None:
        raise ConflictError(f"财年 {fiscal_year} 的会计期间已存在")

    created: list[AccountingPeriod] = []
    for idx in range(num_periods):
        y, m = _add_months(fiscal_year, start_month, idx)
        last_day = calendar.monthrange(y, m)[1]
        start_dt = date(y, m, 1)
        end_dt = date(y, m, last_day)

        overlap = db.execute(
            select(AccountingPeriod.id).where(AccountingPeriod.starting_date == start_dt)
        ).scalar_one_or_none()
        if overlap is not None:
            raise ConflictError(f"起始日期 {start_dt} 已被其他会计期间占用")

        period = AccountingPeriod(
            starting_date=start_dt,
            end_date=end_dt,
            name=f"{y:04d}-{m:02d}",
            fiscal_year=fiscal_year,
            new_fiscal_year=(idx == 0),
            closed=False,
            date_locked=False,
        )
        db.add(period)
        created.append(period)

    db.flush()
    for p in created:
        db.refresh(p)
    return created


def list_periods(db: Session, *, fiscal_year: int | None = None) -> list[AccountingPeriod]:
    stmt = select(AccountingPeriod)
    if fiscal_year is not None:
        stmt = stmt.where(AccountingPeriod.fiscal_year == fiscal_year)
    stmt = stmt.order_by(AccountingPeriod.starting_date.asc())
    return list(db.execute(stmt).scalars().all())


def update_period(
    db: Session, period_id: int, payload: AccountingPeriodUpdate
) -> AccountingPeriod:
    """单月开关账与锁定控制（允许月度关账/反结账；若已被年结 date_locked 锁定，重开时须显式解锁）。"""
    period = db.get(AccountingPeriod, period_id)
    if period is None:
        raise NotFoundError(f"会计期间 ID {period_id} 不存在")

    data = payload.model_dump(exclude_unset=True)
    if (
        data.get("closed") is False
        and period.date_locked
        and data.get("date_locked") is not False
    ):
        raise ValidationError(
            f"会计期间 {period.name} 已被锁定（date_locked=true），如需重开请同时将 date_locked 设为 false"
        )

    if "date_locked" in data and data["date_locked"] is not None:
        period.date_locked = data["date_locked"]
    if "closed" in data and data["closed"] is not None:
        period.closed = data["closed"]

    db.flush()
    db.refresh(period)
    stage_event(
        db,
        DomainEvent(
            event_type=EventType.PERIOD_UPDATED,
            domain="gl",
            actor="system",
            summary=f"会计期间 {period.name} 已更新（closed={period.closed}, date_locked={period.date_locked}）",
            record_kind="accounting_period",
            record_id=str(period.id),
            route_hint="/gl/periods",
            payload={
                "period_id": period.id,
                "name": period.name,
                "closed": period.closed,
                "date_locked": period.date_locked,
            },
        ),
    )
    return period


def close_fiscal_year(db: Session, fiscal_year: int) -> list[AccountingPeriod]:
    """关闭整个财年（对应 BC Close Year）：校验更早财年已关、锁定该财年全部期间。"""
    periods = list_periods(db, fiscal_year=fiscal_year)
    if not periods:
        raise NotFoundError(f"未找到财年 {fiscal_year} 的会计期间")

    if all(p.closed for p in periods):
        raise ConflictError(f"财年 {fiscal_year} 已经关闭，无需重复关账")

    open_earlier = db.execute(
        select(AccountingPeriod)
        .where(
            AccountingPeriod.fiscal_year < fiscal_year,
            AccountingPeriod.closed.is_(False),
        )
        .limit(1)
    ).scalar_one_or_none()
    if open_earlier is not None:
        raise ValidationError(
            f"请先关闭更早的财年 {open_earlier.fiscal_year}（期间 {open_earlier.name} 仍未关闭）"
        )

    for p in periods:
        p.closed = True
        p.date_locked = True
    db.flush()
    for p in periods:
        db.refresh(p)
    stage_event(
        db,
        DomainEvent(
            event_type=EventType.FISCAL_YEAR_CLOSED,
            domain="gl",
            actor="system",
            summary=f"财年 {fiscal_year} 全部 {len(periods)} 个会计期间已关账锁定",
            record_kind="fiscal_year",
            record_id=str(fiscal_year),
            route_hint="/gl/periods",
            payload={"fiscal_year": fiscal_year, "period_count": len(periods)},
        ),
    )
    return periods


def close_income_statement(
    db: Session, payload: CloseIncomeStatementRequest
) -> CloseIncomeStatementOut:
    """
    年末损益结转（对应 BC Report 94 Close Income Statement）：
    - 校验目标财年已关闭；
    - 汇总该财年所有损益类科目（income_statement）的未结转净余额；
    - 单向调用 vouchers.create_voucher 生成 source_code='CLSINCOME'、is_closing_entry=True 的结转凭证；
    - 若 payload.auto_post=True，紧接着调用 posting.post_voucher 正式入总账。
    """
    periods = list_periods(db, fiscal_year=payload.fiscal_year)
    if not periods:
        raise NotFoundError(f"未找到财年 {payload.fiscal_year} 的会计期间")
    if not all(p.closed for p in periods):
        raise ValidationError(f"财年 {payload.fiscal_year} 尚未关闭，请先执行关账后再结转损益")

    re_account = db.get(GlAccount, payload.retained_earnings_account_id)
    if re_account is None:
        raise NotFoundError(f"未分配利润科目 ID {payload.retained_earnings_account_id} 不存在")
    if re_account.account_type != AccountType.POSTING.value or re_account.blocked:
        raise ValidationError(f"科目 {re_account.code} 不可用于损益结转（必须为启用的 Posting 科目）")
    if re_account.income_balance != IncomeBalance.BALANCE_SHEET.value:
        raise ValidationError(f"未分配利润科目 {re_account.code} 必须是资产负债表科目（balance_sheet）")

    year_start = periods[0].starting_date
    year_end = periods[-1].end_date

    # 查出该财年所有损益类科目的分录（包含历史结转分录，以便补结调整差额）
    pl_accounts = list(
        db.execute(
            select(GlAccount)
            .where(
                GlAccount.account_type == AccountType.POSTING.value,
                GlAccount.income_balance == IncomeBalance.INCOME_STATEMENT.value,
            )
            .order_by(GlAccount.code.asc())
        )
        .scalars()
        .all()
    )
    pl_ids = [a.id for a in pl_accounts]
    if not pl_ids:
        raise ValidationError("科目表中没有损益类科目可结转")

    rows = db.execute(
        select(GlEntry.account_id, GlEntry.amount).where(
            GlEntry.account_id.in_(pl_ids),
            GlEntry.posting_date >= year_start,
            GlEntry.posting_date <= year_end,
        )
    ).all()

    bal_by_account: dict[int, Decimal] = defaultdict(lambda: Decimal(0))
    for acct_id, amt in rows:
        bal_by_account[acct_id] += amt

    voucher_lines: list[JournalVoucherLineCreate] = []
    total_pl_balance = Decimal(0)
    closed_count = 0

    for acc in pl_accounts:
        bal = bal_by_account[acc.id]
        if bal == 0:
            continue
        # 原科目余额为 bal（收入通常为负、费用为正），反向记 -bal 将其清零
        voucher_lines.append(
            JournalVoucherLineCreate(
                account_id=acc.id,
                description=f"年末结转 {payload.fiscal_year}: {acc.code} {acc.name}",
                amount=-bal,
            )
        )
        total_pl_balance += bal
        closed_count += 1

    if closed_count == 0:
        raise ValidationError(f"财年 {payload.fiscal_year} 所有损益类科目余额均为 0，无需结转")

    # 差额记入未分配利润：若盈利（收入 > 费用，total_pl_balance < 0），未分配利润记贷方（负数）
    if total_pl_balance != 0:
        voucher_lines.append(
            JournalVoucherLineCreate(
                account_id=re_account.id,
                description=f"结转 {payload.fiscal_year} 年度净损益至未分配利润",
                amount=total_pl_balance,
            )
        )

    voucher = vouchers.create_voucher(
        db,
        JournalVoucherCreate(
            voucher_no=payload.voucher_no,
            posting_date=year_end,
            document_date=year_end,
            description=payload.description or f"{payload.fiscal_year} 年度损益结转",
            source_code="CLSINCOME",
            system_created=True,
            is_closing_entry=True,
            created_by=payload.user_id,
            lines=voucher_lines,
        ),
    )

    posted = None
    if payload.auto_post:
        posted = posting.post_voucher(
            db,
            voucher.id,
            user_id=payload.user_id,
            creation_date=year_end,
        )
        db.refresh(voucher)

    # 净利润按常规财务口径表示：盈利为正（-total_pl_balance）
    net_income = -total_pl_balance
    stage_event(
        db,
        DomainEvent(
            event_type=EventType.INCOME_STATEMENT_CLOSED,
            domain="gl",
            actor=payload.user_id,
            summary=f"财年 {payload.fiscal_year} 损益结转完成（结转科目 {closed_count} 个，净利润 {net_income}）",
            record_kind="journal_voucher",
            record_id=str(voucher.id),
            route_hint=f"/gl/vouchers/{voucher.id}",
            payload={
                "fiscal_year": payload.fiscal_year,
                "voucher_id": voucher.id,
                "net_income": str(net_income),
                "auto_post": payload.auto_post,
            },
        ),
    )
    return CloseIncomeStatementOut(
        fiscal_year=payload.fiscal_year,
        closing_date=year_end,
        net_income=net_income,
        closed_account_count=closed_count,
        voucher=JournalVoucherOut.model_validate(voucher),
        posted=posted,
    )
