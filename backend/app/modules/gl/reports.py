from __future__ import annotations

from collections import defaultdict
from datetime import date
from decimal import Decimal
from typing import Literal

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import AccountId, ValidationError, normalize_code
from app.modules.gl.models import AccountCategory, AccountType, GlAccount, GlEntry, GlRegister, IncomeBalance
from app.modules.gl.schemas import (
    AccountLedgerLineOut,
    AccountLedgerOut,
    FindEntriesOut,
    GlEntryOut,
    GlRegisterOut,
    TrialBalanceOut,
    BalanceSheetOut,
    CashFlowRowOut,
    CashFlowStatementOut,
    FinancialStatementRowOut,
    IncomeStatementOut,
    TrialBalanceRowOut,
)
from app.modules.gl.dimensions import find_matching_dimension_set_ids
from app.modules.gl.service import get_account


def _validate_date_range(from_date: date, to_date: date) -> None:
    if from_date > to_date:
        raise ValidationError(f"起始日期 {from_date} 不能晚于截止日期 {to_date}")


def get_trial_balance(
    db: Session,
    *,
    from_date: date,
    to_date: date,
    include_zero: bool = False,
    exclude_closing_entries: bool = True,
    dimension_code: str | None = None,
    dimension_value_code: str | None = None,
    currency_view: Literal["lcy", "acy"] = "lcy",
) -> TrialBalanceOut:
    """
    试算平衡表（Trial Balance）：
    - opening_balance: posting_date < from_date 的累计净额
    - period_debit / period_credit: [from_date, to_date] 区间借贷发生额（红字冲销自动抵消，不虚增发生额）
    - closing_balance: opening_balance + (period_debit - period_credit)
    - currency_view: 'lcy'=本位币视角，'acy'=平行/系统币视角
    """
    _validate_date_range(from_date, to_date)

    accounts = list(
        db.execute(
            select(GlAccount)
            .where(GlAccount.account_type == AccountType.POSTING.value)
            .order_by(GlAccount.code.asc())
        )
        .scalars()
        .all()
    )

    # 读取截止 to_date 的所有分录并在 Python Decimal 中精确聚合（确保 SQLite / PG 零浮点误差）
    if (dimension_code is None) != (dimension_value_code is None):
        raise ValidationError("按维度筛选时必须同时提供 dimension_code 与 dimension_value_code")

    amount_col = GlEntry.acy_amount if currency_view == "acy" else GlEntry.amount
    debit_col = GlEntry.acy_debit_amount if currency_view == "acy" else GlEntry.debit_amount
    credit_col = GlEntry.acy_credit_amount if currency_view == "acy" else GlEntry.credit_amount

    entry_stmt = select(
        GlEntry.account_id,
        GlEntry.posting_date,
        amount_col,
        debit_col,
        credit_col,
        GlEntry.is_closing_entry,
    ).where(GlEntry.posting_date <= to_date)

    if dimension_code is not None and dimension_value_code is not None:
        dim_set_ids = find_matching_dimension_set_ids(db, dimension_code, dimension_value_code)
        if not dim_set_ids:
            entries = []
        else:
            entries = list(db.execute(entry_stmt.where(GlEntry.dimension_set_id.in_(dim_set_ids))).all())
    else:
        entries = list(db.execute(entry_stmt).all())

    opening_map: dict[int, Decimal] = defaultdict(lambda: Decimal(0))
    debit_map: dict[int, Decimal] = defaultdict(lambda: Decimal(0))
    credit_map: dict[int, Decimal] = defaultdict(lambda: Decimal(0))

    for account_id, posting_date, amount, debit_amount, credit_amount, is_closing in entries:
        if posting_date < from_date:
            opening_map[account_id] += amount
        elif not (exclude_closing_entries and is_closing):
            debit_map[account_id] += debit_amount
            credit_map[account_id] += credit_amount

    rows: list[TrialBalanceRowOut] = []
    total_opening = Decimal(0)
    total_debit = Decimal(0)
    total_credit = Decimal(0)
    total_closing = Decimal(0)

    for acc in accounts:
        opening = opening_map[acc.id]
        dr = debit_map[acc.id]
        cr = credit_map[acc.id]
        net = dr - cr
        closing = opening + net

        if not include_zero and opening == 0 and dr == 0 and cr == 0 and closing == 0:
            continue

        rows.append(
            TrialBalanceRowOut(
                account_id=acc.id,
                account_code=acc.code,
                account_name=acc.name,
                income_balance=acc.income_balance,
                opening_balance=opening,
                period_debit=dr,
                period_credit=cr,
                net_change=net,
                closing_balance=closing,
            )
        )
        total_opening += opening
        total_debit += dr
        total_credit += cr
        total_closing += closing

    total_net = total_debit - total_credit
    return TrialBalanceOut(
        from_date=from_date,
        to_date=to_date,
        currency_view=currency_view,
        total_opening=total_opening,
        total_period_debit=total_debit,
        total_period_credit=total_credit,
        total_net_change=total_net,
        total_closing=total_closing,
        is_balanced=(total_closing == 0 and total_debit == total_credit),
        rows=rows,
    )


def get_account_ledger(
    db: Session,
    account_id: AccountId,
    *,
    from_date: date,
    to_date: date,
    exclude_closing_entries: bool = False,
    dimension_code: str | None = None,
    dimension_value_code: str | None = None,
    currency_view: Literal["lcy", "acy"] = "lcy",
) -> AccountLedgerOut:
    """科目明细账（Account Ledger）：返回期初余额 + 区间内逐行分录与滚动余额，支持本位币/平行币切换。"""
    _validate_date_range(from_date, to_date)
    account = get_account(db, account_id)

    if (dimension_code is None) != (dimension_value_code is None):
        raise ValidationError("按维度筛选时必须同时提供 dimension_code 与 dimension_value_code")

    dim_set_ids: set[int] | None = None
    if dimension_code is not None and dimension_value_code is not None:
        dim_set_ids = find_matching_dimension_set_ids(db, dimension_code, dimension_value_code)

    amount_col = GlEntry.acy_amount if currency_view == "acy" else GlEntry.amount

    if dim_set_ids is not None and not dim_set_ids:
        opening = Decimal(0)
        period_entries = []
    else:
        prior_stmt = select(amount_col).where(
            GlEntry.account_id == account.id,
            GlEntry.posting_date < from_date,
        )
        if dim_set_ids is not None:
            prior_stmt = prior_stmt.where(GlEntry.dimension_set_id.in_(dim_set_ids))
        opening = sum(db.execute(prior_stmt).scalars().all(), Decimal(0))

        stmt = select(GlEntry).where(
            GlEntry.account_id == account.id,
            GlEntry.posting_date >= from_date,
            GlEntry.posting_date <= to_date,
        )
        if exclude_closing_entries:
            stmt = stmt.where(GlEntry.is_closing_entry.is_(False))
        if dim_set_ids is not None:
            stmt = stmt.where(GlEntry.dimension_set_id.in_(dim_set_ids))
        period_entries = list(
            db.execute(stmt.order_by(GlEntry.posting_date.asc(), GlEntry.entry_no.asc()))
            .scalars()
            .all()
        )

    running = opening
    period_debit = Decimal(0)
    period_credit = Decimal(0)
    lines: list[AccountLedgerLineOut] = []

    for e in period_entries:
        e_amount = e.acy_amount if currency_view == "acy" else e.amount
        e_debit = e.acy_debit_amount if currency_view == "acy" else e.debit_amount
        e_credit = e.acy_credit_amount if currency_view == "acy" else e.credit_amount

        running += e_amount
        period_debit += e_debit
        period_credit += e_credit
        lines.append(
            AccountLedgerLineOut(
                entry_no=e.entry_no,
                transaction_no=e.transaction_no,
                posting_date=e.posting_date,
                document_no=e.document_no,
                description=e.description,
                amount=e_amount,
                debit_amount=e_debit,
                credit_amount=e_credit,
                correction=e.correction,
                reversed=e.reversed,
                source_currency_code=e.source_currency_code,
                source_amount=e.source_amount,
                is_closing_entry=e.is_closing_entry,
                running_balance=running,
            )
        )

    return AccountLedgerOut(
        account_id=account.id,
        account_code=account.code,
        account_name=account.name,
        from_date=from_date,
        to_date=to_date,
        currency_view=currency_view,
        opening_balance=opening,
        period_debit=period_debit,
        period_credit=period_credit,
        closing_balance=running,
        lines=lines,
    )


def find_entries(
    db: Session,
    *,
    document_no: str,
    posting_date: date | None = None,
) -> FindEntriesOut:
    """单据追踪（对应 BC Navigate / Find Entries）：按单据号反查关联分录与过账登记。"""
    doc_no = normalize_code(document_no, "document_no")
    stmt = select(GlEntry).where(GlEntry.document_no == doc_no)
    if posting_date is not None:
        stmt = stmt.where(GlEntry.posting_date == posting_date)
    stmt = stmt.order_by(GlEntry.entry_no.asc())

    entries = list(db.execute(stmt).scalars().all())
    entry_nos = [e.entry_no for e in entries]

    registers: list[GlRegister] = []
    if entry_nos:
        all_regs = list(
            db.execute(select(GlRegister).order_by(GlRegister.register_no.asc())).scalars().all()
        )
        registers = [
            r
            for r in all_regs
            if any(r.from_entry_no <= eno <= r.to_entry_no for eno in entry_nos)
        ]

    return FindEntriesOut(
        document_no=doc_no,
        posting_date=posting_date,
        entry_count=len(entries),
        entries=[GlEntryOut.model_validate(e) for e in entries],
        registers=[GlRegisterOut.model_validate(r) for r in registers],
    )



def _effective_category(acc: GlAccount) -> str:
    if acc.account_category:
        return acc.account_category
    code = (acc.code or "").strip()
    if acc.income_balance == IncomeBalance.INCOME_STATEMENT.value:
        if code.startswith("4"):
            return AccountCategory.INCOME.value
        if code.startswith("5"):
            return AccountCategory.COST_OF_GOODS_SOLD.value
        return AccountCategory.EXPENSE.value
    if code.startswith("2"):
        return AccountCategory.LIABILITIES.value
    if code.startswith("3"):
        return AccountCategory.EQUITY.value
    return AccountCategory.ASSETS.value

def _query_filtered_entries(
    db: Session,
    *,
    to_date: date,
    currency_view: Literal["lcy", "acy"] = "lcy",
    dimension_code: str | None = None,
    dimension_value_code: str | None = None,
) -> list[tuple[int, date, Decimal, Decimal, Decimal, bool]]:
    if (dimension_code is None) != (dimension_value_code is None):
        raise ValidationError("按维度筛选时必须同时提供 dimension_code 与 dimension_value_code")

    amount_col = GlEntry.acy_amount if currency_view == "acy" else GlEntry.amount
    debit_col = GlEntry.acy_debit_amount if currency_view == "acy" else GlEntry.debit_amount
    credit_col = GlEntry.acy_credit_amount if currency_view == "acy" else GlEntry.credit_amount

    stmt = select(
        GlEntry.account_id,
        GlEntry.posting_date,
        amount_col,
        debit_col,
        credit_col,
        GlEntry.is_closing_entry,
    ).where(GlEntry.posting_date <= to_date)

    if dimension_code is not None and dimension_value_code is not None:
        dim_set_ids = find_matching_dimension_set_ids(db, dimension_code, dimension_value_code)
        if not dim_set_ids:
            return []
        stmt = stmt.where(GlEntry.dimension_set_id.in_(dim_set_ids))

    return list(db.execute(stmt).all())


def get_balance_sheet(
    db: Session,
    *,
    as_of_date: date,
    include_zero: bool = False,
    dimension_code: str | None = None,
    dimension_value_code: str | None = None,
    currency_view: Literal["lcy", "acy"] = "lcy",
) -> BalanceSheetOut:
    """资产负债表（Balance Sheet）：自动汇总未结转当期损益至权益，确保 资产 == 负债 + 权益。"""
    accounts = list(
        db.execute(
            select(GlAccount)
            .where(GlAccount.account_type == AccountType.POSTING.value)
            .order_by(GlAccount.code.asc())
        )
        .scalars()
        .all()
    )
    entries = _query_filtered_entries(
        db,
        to_date=as_of_date,
        currency_view=currency_view,
        dimension_code=dimension_code,
        dimension_value_code=dimension_value_code,
    )
    bal_map: dict[int, Decimal] = defaultdict(lambda: Decimal("0"))
    for account_id, _pdate, amount, _dr, _cr, _is_closing in entries:
        bal_map[account_id] += amount

    assets_rows: list[FinancialStatementRowOut] = []
    liab_rows: list[FinancialStatementRowOut] = []
    equity_rows: list[FinancialStatementRowOut] = []
    current_net_income = Decimal("0")

    for acc in accounts:
        bal = bal_map[acc.id]
        if acc.income_balance == IncomeBalance.INCOME_STATEMENT.value:
            # 损益类贷方为正收益（amount = debit - credit），故未结转净损益 = -bal
            current_net_income += -bal
            continue
        if not include_zero and bal == 0:
            continue
        if _effective_category(acc) == AccountCategory.ASSETS.value:
            assets_rows.append(
                FinancialStatementRowOut(
                    section="资产 (Assets)",
                    account_id=acc.id,
                    account_code=acc.code,
                    account_name=acc.name,
                    amount=bal,
                )
            )
        elif _effective_category(acc) == AccountCategory.LIABILITIES.value:
            liab_rows.append(
                FinancialStatementRowOut(
                    section="负债 (Liabilities)",
                    account_id=acc.id,
                    account_code=acc.code,
                    account_name=acc.name,
                    amount=-bal,
                )
            )
        else:
            equity_rows.append(
                FinancialStatementRowOut(
                    section="所有者权益 (Equity)",
                    account_id=acc.id,
                    account_code=acc.code,
                    account_name=acc.name,
                    amount=-bal,
                )
            )

    if current_net_income != 0 or include_zero:
        equity_rows.append(
            FinancialStatementRowOut(
                section="所有者权益 (Equity)",
                account_id=None,
                account_code="",
                account_name="当期未结转净利润 (Current Period Net Income)",
                amount=current_net_income,
            )
        )

    total_assets = sum((r.amount for r in assets_rows), Decimal("0"))
    total_liabilities = sum((r.amount for r in liab_rows), Decimal("0"))
    total_equity = sum((r.amount for r in equity_rows), Decimal("0"))
    total_l_e = total_liabilities + total_equity
    diff = total_assets - total_l_e

    flat_rows = [*assets_rows, *liab_rows, *equity_rows]
    return BalanceSheetOut(
        as_of_date=as_of_date,
        currency_view=currency_view,
        assets=assets_rows,
        liabilities=liab_rows,
        equity=equity_rows,
        current_net_income=current_net_income,
        total_assets=total_assets,
        total_liabilities=total_liabilities,
        total_equity=total_equity,
        total_liabilities_and_equity=total_l_e,
        difference=diff,
        is_balanced=(diff == 0),
        rows=flat_rows,
    )


def get_income_statement(
    db: Session,
    *,
    from_date: date,
    to_date: date,
    include_zero: bool = False,
    exclude_closing_entries: bool = True,
    dimension_code: str | None = None,
    dimension_value_code: str | None = None,
    currency_view: Literal["lcy", "acy"] = "lcy",
) -> IncomeStatementOut:
    """利润表（Income Statement / P&L）：支持按维度生成部门/项目损益表。"""
    _validate_date_range(from_date, to_date)
    accounts = list(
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
    entries = _query_filtered_entries(
        db,
        to_date=to_date,
        currency_view=currency_view,
        dimension_code=dimension_code,
        dimension_value_code=dimension_value_code,
    )
    period_net: dict[int, Decimal] = defaultdict(lambda: Decimal("0"))
    for account_id, pdate, amount, _dr, _cr, is_closing in entries:
        if pdate < from_date:
            continue
        if exclude_closing_entries and is_closing:
            continue
        period_net[account_id] += amount

    income_rows: list[FinancialStatementRowOut] = []
    cogs_rows: list[FinancialStatementRowOut] = []
    exp_rows: list[FinancialStatementRowOut] = []

    for acc in accounts:
        net = period_net[acc.id]
        if not include_zero and net == 0:
            continue
        if _effective_category(acc) == AccountCategory.INCOME.value:
            income_rows.append(
                FinancialStatementRowOut(
                    section="营业收入 (Income)",
                    account_id=acc.id,
                    account_code=acc.code,
                    account_name=acc.name,
                    amount=-net,
                )
            )
        elif _effective_category(acc) == AccountCategory.COST_OF_GOODS_SOLD.value:
            cogs_rows.append(
                FinancialStatementRowOut(
                    section="主营业务成本 (COGS)",
                    account_id=acc.id,
                    account_code=acc.code,
                    account_name=acc.name,
                    amount=net,
                )
            )
        else:
            exp_rows.append(
                FinancialStatementRowOut(
                    section="期间费用 (Expenses)",
                    account_id=acc.id,
                    account_code=acc.code,
                    account_name=acc.name,
                    amount=net,
                )
            )

    total_income = sum((r.amount for r in income_rows), Decimal("0"))
    total_cogs = sum((r.amount for r in cogs_rows), Decimal("0"))
    gross_profit = total_income - total_cogs
    total_expenses = sum((r.amount for r in exp_rows), Decimal("0"))
    net_income = gross_profit - total_expenses

    flat_rows = [*income_rows, *cogs_rows, *exp_rows]
    return IncomeStatementOut(
        from_date=from_date,
        to_date=to_date,
        currency_view=currency_view,
        income=income_rows,
        cost_of_goods_sold=cogs_rows,
        expenses=exp_rows,
        total_income=total_income,
        total_cogs=total_cogs,
        gross_profit=gross_profit,
        total_expenses=total_expenses,
        net_income=net_income,
        rows=flat_rows,
    )


def get_cash_flow_statement(
    db: Session,
    *,
    from_date: date,
    to_date: date,
    cash_account_prefix: str = "10",
    currency_view: Literal["lcy", "acy"] = "lcy",
) -> CashFlowStatementOut:
    """现金流量表（间接法 Indirect Method）：严格勾稽 期初现金 + 现金净变动 == 期末现金。"""
    _validate_date_range(from_date, to_date)
    prefix = cash_account_prefix.strip() or "10"

    accounts = list(
        db.execute(
            select(GlAccount)
            .where(GlAccount.account_type == AccountType.POSTING.value)
            .order_by(GlAccount.code.asc())
        )
        .scalars()
        .all()
    )
    entries = _query_filtered_entries(db, to_date=to_date, currency_view=currency_view)

    open_map: dict[int, Decimal] = defaultdict(lambda: Decimal("0"))
    period_map: dict[int, Decimal] = defaultdict(lambda: Decimal("0"))
    for account_id, pdate, amount, _dr, _cr, _is_closing in entries:
        if pdate < from_date:
            open_map[account_id] += amount
        else:
            period_map[account_id] += amount

    opening_cash = Decimal("0")
    closing_cash = Decimal("0")
    net_income = Decimal("0")

    operating: list[CashFlowRowOut] = []
    investing: list[CashFlowRowOut] = []
    financing: list[CashFlowRowOut] = []

    for acc in accounts:
        if acc.income_balance == IncomeBalance.INCOME_STATEMENT.value:
            net_income += -period_map[acc.id]
            continue

        if _effective_category(acc) == AccountCategory.ASSETS.value and acc.code.startswith(prefix):
            opening_cash += open_map[acc.id]
            closing_cash += open_map[acc.id] + period_map[acc.id]
            continue

        delta = period_map[acc.id]
        if delta == 0:
            continue

        # 间接法现金影响：借方余额增加（delta > 0）对应现金流出（-delta），贷方余额增加（delta < 0）对应现金流入（-delta）
        cash_effect = -delta
        if _effective_category(acc) == AccountCategory.ASSETS.value and acc.code[:2] in ("15", "16", "17", "18"):
            investing.append(
                CashFlowRowOut(
                    section="投资活动现金流 (Investing)",
                    label=f"{acc.name} 变动",
                    account_code=acc.code,
                    amount=cash_effect,
                )
            )
        elif _effective_category(acc) == AccountCategory.EQUITY.value or (
            _effective_category(acc) == AccountCategory.LIABILITIES.value and acc.code[:2] in ("25", "26", "27", "28", "29")
        ):
            financing.append(
                CashFlowRowOut(
                    section="筹资活动现金流 (Financing)",
                    label=f"{acc.name} 变动",
                    account_code=acc.code,
                    amount=cash_effect,
                )
            )
        else:
            operating.append(
                CashFlowRowOut(
                    section="经营活动现金流 (Operating)",
                    label=f"{acc.name} 变动",
                    account_code=acc.code,
                    amount=cash_effect,
                )
            )

    operating.insert(
        0,
        CashFlowRowOut(
            section="经营活动现金流 (Operating)",
            label="当期净利润 (Net Income)",
            account_code="",
            amount=net_income,
        ),
    )

    op_total = sum((r.amount for r in operating), Decimal("0"))
    inv_total = sum((r.amount for r in investing), Decimal("0"))
    fin_total = sum((r.amount for r in financing), Decimal("0"))
    net_change = op_total + inv_total + fin_total
    diff = (opening_cash + net_change) - closing_cash

    return CashFlowStatementOut(
        from_date=from_date,
        to_date=to_date,
        currency_view=currency_view,
        cash_account_prefix=prefix,
        operating_activities=operating,
        investing_activities=investing,
        financing_activities=financing,
        operating_total=op_total,
        investing_total=inv_total,
        financing_total=fin_total,
        net_cash_change=net_change,
        opening_cash=opening_cash,
        closing_cash=closing_cash,
        difference=diff,
        is_reconciled=(diff == 0),
        rows=[*operating, *investing, *financing],
    )
