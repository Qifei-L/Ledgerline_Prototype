from __future__ import annotations

from collections.abc import Iterator
from dataclasses import dataclass
from datetime import date
from decimal import Decimal
from typing import Literal

from sqlalchemy import and_, case, func, join, or_, select
from sqlalchemy.orm import Session

from app.core.primitives import AccountId, ValidationError
from app.modules.gl.dimensions import find_matching_dimension_set_ids
from app.modules.gl.models import AccountCategory, AccountType, GlAccount, GlEntry, IncomeBalance
from app.modules.gl.service import get_account

_ZERO = Decimal("0.00")
_TWO = Decimal("0.01")


def _q2(val: object) -> Decimal:
    if val is None:
        return _ZERO
    return Decimal(str(val)).quantize(_TWO)


def infer_account_category(account_code: str, income_balance: str, explicit_category: str | None) -> str:
    """当科目未显式填写 account_category 时，按损益/资产负债属性与编码前缀兜底归类。"""
    if explicit_category:
        return explicit_category
    code = (account_code or "").strip()
    if income_balance == IncomeBalance.INCOME_STATEMENT.value:
        if code.startswith("4"):
            return AccountCategory.INCOME.value
        if code.startswith("5"):
            return AccountCategory.COGS.value
        return AccountCategory.EXPENSE.value
    if code.startswith("1"):
        return AccountCategory.ASSETS.value
    if code.startswith("2"):
        return AccountCategory.LIABILITIES.value
    if code.startswith("3"):
        return AccountCategory.EQUITY.value
    return AccountCategory.ASSETS.value


@dataclass(frozen=True)
class AccountBalanceRow:
    account_id: int
    account_code: str
    account_name: str
    income_balance: str
    account_category: str
    opening_balance: Decimal
    period_debit: Decimal
    period_credit: Decimal
    closing_balance: Decimal

    @property
    def net_change(self) -> Decimal:
        return (self.period_debit - self.period_credit).quantize(_TWO)


@dataclass(frozen=True)
class AccountLedgerRowRaw:
    entry_no: int
    posting_date: date
    document_no: str | None
    description: str
    debit_amount: Decimal
    credit_amount: Decimal
    running_balance: Decimal
    source_currency_code: str | None
    source_amount: Decimal | None
    is_closing_entry: bool


@dataclass(frozen=True)
class AccountLedgerPageRaw:
    account_id: int
    account_code: str
    account_name: str
    opening_balance: Decimal
    page_opening_balance: Decimal
    period_debit: Decimal
    period_credit: Decimal
    closing_balance: Decimal
    total_count: int
    items: list[AccountLedgerRowRaw]
    has_more: bool
    next_cursor_date: date | None
    next_cursor_entry_no: int | None


def query_account_balances_sql(
    db: Session,
    *,
    from_date: date,
    to_date: date,
    exclude_closing_entries: bool = True,
    dimension_code: str | None = None,
    dimension_value_code: str | None = None,
    currency_view: Literal["lcy", "acy"] = "lcy",
) -> list[AccountBalanceRow]:
    """
    纯 SQL GROUP BY 科目余额聚合底座（零全表拉入 Python 内存）：
    - opening_balance: posting_date < from_date 累计净额
    - period_debit / period_credit: [from_date, to_date] 区间借贷发生额
    - closing_balance: opening_balance + period_debit - period_credit
    """
    if from_date > to_date:
        raise ValidationError(f"起始日期 {from_date} 不能晚于截止日期 {to_date}")
    if (dimension_code is None) != (dimension_value_code is None):
        raise ValidationError("按维度筛选时必须同时提供 dimension_code 与 dimension_value_code")

    accounts = list(
        db.execute(
            select(GlAccount)
            .where(GlAccount.account_type == AccountType.POSTING.value)
            .order_by(GlAccount.code.asc())
        )
        .scalars()
        .all()
    )
    if not accounts:
        return []

    dim_set_ids: set[int] | None = None
    if dimension_code is not None and dimension_value_code is not None:
        dim_set_ids = find_matching_dimension_set_ids(db, dimension_code, dimension_value_code)
        if not dim_set_ids:
            return [
                AccountBalanceRow(
                    account_id=acc.id,
                    account_code=acc.code,
                    account_name=acc.name,
                    income_balance=acc.income_balance,
                    account_category=infer_account_category(
                        acc.code, acc.income_balance, acc.account_category
                    ),
                    opening_balance=_ZERO,
                    period_debit=_ZERO,
                    period_credit=_ZERO,
                    closing_balance=_ZERO,
                )
                for acc in accounts
            ]

    amount_col = GlEntry.acy_amount if currency_view == "acy" else GlEntry.amount
    debit_col = GlEntry.acy_debit_amount if currency_view == "acy" else GlEntry.debit_amount
    credit_col = GlEntry.acy_credit_amount if currency_view == "acy" else GlEntry.credit_amount

    # 损益结转分录排除规则：当 exclude_closing_entries=True 时，区间内结转分录不计入本期发生额
    in_period = GlEntry.posting_date >= from_date
    if exclude_closing_entries:
        in_period_cond = and_(in_period, GlEntry.is_closing_entry.is_(False))
    else:
        in_period_cond = in_period

    stmt = (
        select(
            GlEntry.account_id,
            func.coalesce(
                func.sum(case((GlEntry.posting_date < from_date, amount_col), else_=0)), 0
            ).label("opening_net"),
            func.coalesce(func.sum(case((in_period_cond, debit_col), else_=0)), 0).label(
                "period_debit"
            ),
            func.coalesce(func.sum(case((in_period_cond, credit_col), else_=0)), 0).label(
                "period_credit"
            ),
        )
        .where(GlEntry.posting_date <= to_date)
        .group_by(GlEntry.account_id)
    )
    if dim_set_ids is not None:
        stmt = stmt.where(GlEntry.dimension_set_id.in_(dim_set_ids))

    agg_map: dict[int, tuple[Decimal, Decimal, Decimal]] = {}
    for acc_id, op_net, p_dr, p_cr in db.execute(stmt).all():
        agg_map[int(acc_id)] = (_q2(op_net), _q2(p_dr), _q2(p_cr))

    result: list[AccountBalanceRow] = []
    for acc in accounts:
        op, p_dr, p_cr = agg_map.get(acc.id, (_ZERO, _ZERO, _ZERO))
        cl = (op + p_dr - p_cr).quantize(_TWO)
        result.append(
            AccountBalanceRow(
                account_id=acc.id,
                account_code=acc.code,
                account_name=acc.name,
                income_balance=acc.income_balance,
                account_category=infer_account_category(
                    acc.code, acc.income_balance, acc.account_category
                ),
                opening_balance=op,
                period_debit=p_dr,
                period_credit=p_cr,
                closing_balance=cl,
            )
        )
    return result


def query_account_ledger_page_sql(
    db: Session,
    *,
    account_id: AccountId,
    from_date: date,
    to_date: date,
    currency_view: Literal["lcy", "acy"] = "lcy",
    page: int = 1,
    page_size: int = 50,
    cursor_date: date | None = None,
    cursor_entry_no: int | None = None,
) -> AccountLedgerPageRaw:
    """
    带滚动余额的科目明细账分页底座（支持 Offset 页码与 Keyset 游标双模式）：
    1. 1 条 SQL 聚合算出全区间 total_count / opening_balance / period_debit / period_credit；
    2. 仅拉取当前页的 page_size + 1 条分录；
    3. 当处于非首页（cursor 或 page > 1）时，用 1 条 SQL 算出当前页第一条之前的累计净额，
       确保任意页的滚动余额 100% 精准，且不把全表拉进 Python 内存。
    """
    if from_date > to_date:
        raise ValidationError(f"起始日期 {from_date} 不能晚于截止日期 {to_date}")
    acc = get_account(db, account_id)

    amount_col = GlEntry.acy_amount if currency_view == "acy" else GlEntry.amount
    debit_col = GlEntry.acy_debit_amount if currency_view == "acy" else GlEntry.debit_amount
    credit_col = GlEntry.acy_credit_amount if currency_view == "acy" else GlEntry.credit_amount

    # 1. 全量汇总（期初 + 本期总借/总贷/总条数）
    opening_raw = db.execute(
        select(func.coalesce(func.sum(amount_col), 0)).where(
            GlEntry.account_id == account_id,
            GlEntry.posting_date < from_date,
        )
    ).scalar_one()
    opening_balance = _q2(opening_raw)

    total_count, p_dr_raw, p_cr_raw = db.execute(
        select(
            func.count(GlEntry.entry_no),
            func.coalesce(func.sum(debit_col), 0),
            func.coalesce(func.sum(credit_col), 0),
        ).where(
            GlEntry.account_id == account_id,
            GlEntry.posting_date >= from_date,
            GlEntry.posting_date <= to_date,
        )
    ).one()
    total_count = int(total_count or 0)
    period_debit = _q2(p_dr_raw)
    period_credit = _q2(p_cr_raw)
    closing_balance = (opening_balance + period_debit - period_credit).quantize(_TWO)

    # 2. 拉取当前页的 page_size + 1 条记录
    page_stmt = (
        select(
            GlEntry.entry_no,
            GlEntry.posting_date,
            GlEntry.document_no,
            GlEntry.description,
            debit_col,
            credit_col,
            amount_col,
            GlEntry.source_currency_code,
            GlEntry.source_amount,
            GlEntry.is_closing_entry,
        )
        .where(
            GlEntry.account_id == account_id,
            GlEntry.posting_date >= from_date,
            GlEntry.posting_date <= to_date,
        )
        .order_by(GlEntry.posting_date.asc(), GlEntry.entry_no.asc())
    )

    if cursor_date is not None and cursor_entry_no is not None:
        page_stmt = page_stmt.where(
            or_(
                GlEntry.posting_date > cursor_date,
                and_(GlEntry.posting_date == cursor_date, GlEntry.entry_no > cursor_entry_no),
            )
        ).limit(page_size + 1)
    else:
        offset = max(page - 1, 0) * page_size
        page_stmt = page_stmt.offset(offset).limit(page_size + 1)

    rows = db.execute(page_stmt).all()
    has_more = len(rows) > page_size
    page_rows = rows[:page_size]

    # 3. 计算本页第一条之前的精确累计余额（page_opening_balance）
    page_opening_balance = opening_balance
    if page_rows:
        first_date = page_rows[0][1]
        first_entry_no = int(page_rows[0][0])
        if (cursor_date is not None) or page > 1:
            prior_in_period = db.execute(
                select(func.coalesce(func.sum(amount_col), 0)).where(
                    GlEntry.account_id == account_id,
                    GlEntry.posting_date >= from_date,
                    or_(
                        GlEntry.posting_date < first_date,
                        and_(
                            GlEntry.posting_date == first_date,
                            GlEntry.entry_no < first_entry_no,
                        ),
                    ),
                )
            ).scalar_one()
            page_opening_balance = (opening_balance + _q2(prior_in_period)).quantize(_TWO)

    running = page_opening_balance
    items: list[AccountLedgerRowRaw] = []
    for (
        entry_no,
        p_date,
        doc_no,
        desc,
        dr,
        cr,
        amt,
        src_ccy,
        src_amt,
        is_closing,
    ) in page_rows:
        running = (running + _q2(amt)).quantize(_TWO)
        items.append(
            AccountLedgerRowRaw(
                entry_no=int(entry_no),
                posting_date=p_date,
                document_no=doc_no,
                description=desc,
                debit_amount=_q2(dr),
                credit_amount=_q2(cr),
                running_balance=running,
                source_currency_code=src_ccy,
                source_amount=_q2(src_amt) if src_amt is not None else None,
                is_closing_entry=bool(is_closing),
            )
        )

    next_c_date = items[-1].posting_date if has_more and items else None
    next_c_entry = items[-1].entry_no if has_more and items else None

    return AccountLedgerPageRaw(
        account_id=acc.id,
        account_code=acc.code,
        account_name=acc.name,
        opening_balance=opening_balance,
        page_opening_balance=page_opening_balance,
        period_debit=period_debit,
        period_credit=period_credit,
        closing_balance=closing_balance,
        total_count=total_count,
        items=items,
        has_more=has_more,
        next_cursor_date=next_c_date,
        next_cursor_entry_no=next_c_entry,
    )


def iter_account_ledger_batches_sql(
    db: Session,
    *,
    account_id: AccountId,
    from_date: date,
    to_date: date,
    currency_view: Literal["lcy", "acy"] = "lcy",
    batch_size: int = 2000,
) -> Iterator[AccountLedgerRowRaw]:
    """基于 Keyset 游标的流式分批拉取迭代器（供 CSV / Excel 大数据量导出，内存恒定）。"""
    cursor_date: date | None = None
    cursor_entry_no: int | None = None
    while True:
        page_res = query_account_ledger_page_sql(
            db,
            account_id=account_id,
            from_date=from_date,
            to_date=to_date,
            currency_view=currency_view,
            page=1,
            page_size=batch_size,
            cursor_date=cursor_date,
            cursor_entry_no=cursor_entry_no,
        )
        yield from page_res.items
        if not page_res.has_more:
            break
        cursor_date = page_res.next_cursor_date
        cursor_entry_no = page_res.next_cursor_entry_no


from app.core.dataset_query import (
    DatasetColumn,
    DatasetPageResult,
    DatasetQuery,
    execute_sql_dataset,
)

GL_ENTRIES_COLUMNS: list[DatasetColumn] = [
    DatasetColumn(field="entry_no", label="分录号", data_type="int", align="right"),
    DatasetColumn(field="posting_date", label="过账日期", data_type="date", groupable=True),
    DatasetColumn(field="account_code", label="科目代码", data_type="string", groupable=True),
    DatasetColumn(field="account_name", label="科目名称", data_type="string", groupable=True),
    DatasetColumn(field="document_no", label="凭证号", data_type="string", groupable=True),
    DatasetColumn(field="description", label="摘要", data_type="string"),
    DatasetColumn(field="debit_amount", label="借方", data_type="decimal", summable=True, align="right"),
    DatasetColumn(field="credit_amount", label="贷方", data_type="decimal", summable=True, align="right"),
    DatasetColumn(field="amount", label="净额", data_type="decimal", summable=True, align="right"),
    DatasetColumn(field="source_currency_code", label="原币", data_type="string", groupable=True),
    DatasetColumn(field="is_closing_entry", label="结转分录", data_type="bool", groupable=True),
]


def query_gl_entries_dataset(db: Session, query: DatasetQuery) -> DatasetPageResult:
    """总账序时账只读数据集适配（零 ORM 泄漏）。"""
    base_from = join(GlEntry, GlAccount, GlEntry.account_id == GlAccount.id)
    col_exprs = {
        "entry_no": GlEntry.entry_no,
        "posting_date": GlEntry.posting_date,
        "account_code": GlAccount.code,
        "account_name": GlAccount.name,
        "document_no": GlEntry.document_no,
        "description": GlEntry.description,
        "debit_amount": GlEntry.debit_amount,
        "credit_amount": GlEntry.credit_amount,
        "amount": GlEntry.amount,
        "source_currency_code": GlEntry.source_currency_code,
        "is_closing_entry": GlEntry.is_closing_entry,
    }
    return execute_sql_dataset(
        db,
        base_from=base_from,
        columns=GL_ENTRIES_COLUMNS,
        col_exprs=col_exprs,
        query=query,
        date_field="posting_date",
        default_sort_field="entry_no",
    )
