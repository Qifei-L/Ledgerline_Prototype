from __future__ import annotations

import ast
from datetime import date, timedelta
from decimal import Decimal
import json
from typing import Any, Literal

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import AccountId, ConflictError, NotFoundError, ValidationError, normalize_code
from app.modules.gl import (
    AccountBalanceRow,
    get_gl_setup,
    query_account_balances_sql,
    query_account_ledger_page_sql,
)
from app.modules.reporting.models import ReportDefinition
from app.modules.reporting.pagination import (
    DEFAULT_PAGE_SIZE,
    PageInfo,
    decode_ledger_cursor,
    encode_ledger_cursor,
    normalize_page_params,
    paginate_in_memory,
)
from app.modules.reporting.schemas import (
    AccountLedgerLineOut,
    AccountLedgerPagedOut,
    EvaluatedReportOut,
    EvaluatedReportRowOut,
    ReportColumnSpec,
    ReportDefinitionCloneRequest,
    ReportDefinitionCreate,
    ReportDefinitionOut,
    ReportDefinitionUpdate,
    ReportRowSpec,
    TrialBalancePagedOut,
    TrialBalanceRowOut,
)
from app.modules.reporting.seeds import ensure_system_report_definitions

_ZERO = Decimal("0.00")
_TWO = Decimal("0.01")


def _q2(val: Decimal) -> Decimal:
    return val.quantize(_TWO)


# --- 1. 两个极简底层查数底座：试算平衡表 + 科目明细账（全 SQL 下推 + 统一分页） ---


def get_trial_balance_paged(
    db: Session,
    *,
    from_date: date,
    to_date: date,
    include_zero: bool = False,
    exclude_closing_entries: bool = True,
    dimension_code: str | None = None,
    dimension_value_code: str | None = None,
    currency_view: Literal["lcy", "acy"] = "lcy",
    page: int = 1,
    page_size: int = DEFAULT_PAGE_SIZE,
) -> TrialBalancePagedOut:
    raw_rows = query_account_balances_sql(
        db,
        from_date=from_date,
        to_date=to_date,
        exclude_closing_entries=exclude_closing_entries,
        dimension_code=dimension_code,
        dimension_value_code=dimension_value_code,
        currency_view=currency_view,
    )
    filtered = [
        TrialBalanceRowOut(
            account_id=r.account_id,
            account_code=r.account_code,
            account_name=r.account_name,
            account_category=r.account_category,
            opening_balance=r.opening_balance,
            period_debit=r.period_debit,
            period_credit=r.period_credit,
            closing_balance=r.closing_balance,
        )
        for r in raw_rows
        if include_zero
        or not (
            r.opening_balance == _ZERO
            and r.period_debit == _ZERO
            and r.period_credit == _ZERO
            and r.closing_balance == _ZERO
        )
    ]

    total_opening = _q2(sum((r.opening_balance for r in filtered), _ZERO))
    total_debit = _q2(sum((r.period_debit for r in filtered), _ZERO))
    total_credit = _q2(sum((r.period_credit for r in filtered), _ZERO))
    total_closing = _q2(sum((r.closing_balance for r in filtered), _ZERO))

    items, page_info = paginate_in_memory(filtered, page=page, page_size=page_size)
    setup = get_gl_setup(db)
    ccy = setup.additional_reporting_ccy if currency_view == "acy" else setup.lcy_code

    return TrialBalancePagedOut(
        from_date=from_date,
        to_date=to_date,
        currency_view=currency_view,
        currency_code=ccy or setup.lcy_code,
        items=items,
        summary={
            "total_opening": str(total_opening),
            "total_period_debit": str(total_debit),
            "total_period_credit": str(total_credit),
            "total_closing": str(total_closing),
            "is_balanced": total_debit == total_credit and total_closing == _ZERO,
        },
        page_info=page_info,
    )


def get_account_ledger_paged(
    db: Session,
    *,
    account_id: AccountId,
    from_date: date,
    to_date: date,
    currency_view: Literal["lcy", "acy"] = "lcy",
    page: int = 1,
    page_size: int = DEFAULT_PAGE_SIZE,
    cursor: str | None = None,
) -> AccountLedgerPagedOut:
    p, ps = normalize_page_params(page, page_size)
    c_date, c_entry = decode_ledger_cursor(cursor)

    raw = query_account_ledger_page_sql(
        db,
        account_id=account_id,
        from_date=from_date,
        to_date=to_date,
        currency_view=currency_view,
        page=p,
        page_size=ps,
        cursor_date=c_date,
        cursor_entry_no=c_entry,
    )
    next_cursor = (
        encode_ledger_cursor(raw.next_cursor_date, raw.next_cursor_entry_no)
        if raw.has_more and raw.next_cursor_date and raw.next_cursor_entry_no is not None
        else None
    )
    setup = get_gl_setup(db)
    ccy = setup.additional_reporting_ccy if currency_view == "acy" else setup.lcy_code

    return AccountLedgerPagedOut(
        account_id=raw.account_id,
        account_code=raw.account_code,
        account_name=raw.account_name,
        from_date=from_date,
        to_date=to_date,
        currency_view=currency_view,
        currency_code=ccy or setup.lcy_code,
        opening_balance=raw.opening_balance,
        page_opening_balance=raw.page_opening_balance,
        items=[
            AccountLedgerLineOut(
                entry_no=it.entry_no,
                posting_date=it.posting_date,
                document_no=it.document_no,
                description=it.description,
                debit_amount=it.debit_amount,
                credit_amount=it.credit_amount,
                running_balance=it.running_balance,
                source_currency_code=it.source_currency_code,
                source_amount=it.source_amount,
                is_closing_entry=it.is_closing_entry,
            )
            for it in raw.items
        ],
        summary={
            "opening_balance": str(raw.opening_balance),
            "period_debit": str(raw.period_debit),
            "period_credit": str(raw.period_credit),
            "closing_balance": str(raw.closing_balance),
        },
        page_info=PageInfo(
            page=p,
            page_size=ps,
            total=raw.total_count,
            has_more=raw.has_more,
            next_cursor=next_cursor,
        ),
    )


# --- 2. 预定义与自定义报表定义 CRUD + Clone ---


def _to_def_out(defn: ReportDefinition) -> ReportDefinitionOut:
    rows = [ReportRowSpec.model_validate(r) for r in json.loads(defn.rows_json or "[]")]
    cols = [ReportColumnSpec.model_validate(c) for c in json.loads(defn.columns_json or "[]")]
    return ReportDefinitionOut(
        id=defn.id,
        code=defn.code,
        name=defn.name,
        description=defn.description,
        category=defn.category,
        is_system=defn.is_system,
        rows=rows,
        columns=cols,
        created_at=defn.created_at,
        updated_at=defn.updated_at,
    )


def list_report_definitions(db: Session, *, category: str | None = None) -> list[ReportDefinitionOut]:
    ensure_system_report_definitions(db)
    stmt = select(ReportDefinition).order_by(ReportDefinition.is_system.desc(), ReportDefinition.code.asc())
    if category:
        stmt = stmt.where(ReportDefinition.category == category)
    return [_to_def_out(r) for r in db.execute(stmt).scalars().all()]


def get_report_definition(db: Session, code: str) -> ReportDefinitionOut:
    ensure_system_report_definitions(db)
    norm = normalize_code(code)
    defn = db.execute(select(ReportDefinition).where(ReportDefinition.code == norm)).scalar_one_or_none()
    if defn is None:
        raise NotFoundError(f"报表定义 {norm} 不存在")
    return _to_def_out(defn)


def create_report_definition(db: Session, payload: ReportDefinitionCreate) -> ReportDefinitionOut:
    ensure_system_report_definitions(db)
    norm = normalize_code(payload.code)
    exists = db.execute(select(ReportDefinition.id).where(ReportDefinition.code == norm)).scalar_one_or_none()
    if exists is not None:
        raise ConflictError(f"报表编码 {norm} 已存在")
    cols = payload.columns or [ReportColumnSpec(col_no="C1", label="本期金额", period_type="current")]
    defn = ReportDefinition(
        code=norm,
        name=payload.name.strip(),
        description=payload.description.strip(),
        category=payload.category,
        is_system=False,
        rows_json=json.dumps([r.model_dump(mode="json") for r in payload.rows], ensure_ascii=False),
        columns_json=json.dumps([c.model_dump(mode="json") for c in cols], ensure_ascii=False),
    )
    db.add(defn)
    db.flush()
    return _to_def_out(defn)


def update_report_definition(
    db: Session, code: str, payload: ReportDefinitionUpdate
) -> ReportDefinitionOut:
    ensure_system_report_definitions(db)
    norm = normalize_code(code)
    defn = db.execute(select(ReportDefinition).where(ReportDefinition.code == norm)).scalar_one_or_none()
    if defn is None:
        raise NotFoundError(f"报表定义 {norm} 不存在")
    if defn.is_system:
        raise ValidationError(
            f"系统预定义报表 {norm} 不可直接覆盖，请调用 POST /api/v1/reports/definitions/{norm}/clone 克隆后修改"
        )
    if payload.name is not None:
        defn.name = payload.name.strip()
    if payload.description is not None:
        defn.description = payload.description.strip()
    if payload.category is not None:
        defn.category = payload.category
    if payload.rows is not None:
        defn.rows_json = json.dumps([r.model_dump(mode="json") for r in payload.rows], ensure_ascii=False)
    if payload.columns is not None:
        defn.columns_json = json.dumps([c.model_dump(mode="json") for c in payload.columns], ensure_ascii=False)
    db.flush()
    return _to_def_out(defn)


def clone_report_definition(
    db: Session, source_code: str, payload: ReportDefinitionCloneRequest
) -> ReportDefinitionOut:
    ensure_system_report_definitions(db)
    src_norm = normalize_code(source_code)
    src = db.execute(select(ReportDefinition).where(ReportDefinition.code == src_norm)).scalar_one_or_none()
    if src is None:
        raise NotFoundError(f"源报表定义 {src_norm} 不存在")
    new_norm = normalize_code(payload.new_code)
    exists = db.execute(select(ReportDefinition.id).where(ReportDefinition.code == new_norm)).scalar_one_or_none()
    if exists is not None:
        raise ConflictError(f"报表编码 {new_norm} 已存在")

    cloned = ReportDefinition(
        code=new_norm,
        name=payload.new_name.strip(),
        description=(payload.description if payload.description is not None else src.description),
        category=src.category,
        is_system=False,
        rows_json=src.rows_json,
        columns_json=src.columns_json,
    )
    db.add(cloned)
    db.flush()
    return _to_def_out(cloned)


def delete_report_definition(db: Session, code: str) -> None:
    ensure_system_report_definitions(db)
    norm = normalize_code(code)
    defn = db.execute(select(ReportDefinition).where(ReportDefinition.code == norm)).scalar_one_or_none()
    if defn is None:
        raise NotFoundError(f"报表定义 {norm} 不存在")
    if defn.is_system:
        raise ValidationError(f"系统预定义报表 {norm} 受保护，禁止删除")
    db.delete(defn)
    db.flush()


# --- 3. 通用行列报表求值引擎（安全 AST 公式 + 多列期间/维度对比 + 统一分页） ---


def _eval_formula(expr: str, env: dict[str, Decimal]) -> Decimal:
    """安全算术公式求值器（仅允许加减乘除、括号、常量与已定义行号，零 eval() 风险）。"""
    try:
        tree = ast.parse(expr.strip(), mode="eval")
    except SyntaxError as exc:
        raise ValidationError(f"报表行公式语法错误 '{expr}': {exc}") from exc

    def _visit(node: ast.AST) -> Decimal:
        if isinstance(node, ast.Expression):
            return _visit(node.body)
        if isinstance(node, ast.Constant) and isinstance(node.value, (int, float)):
            return Decimal(str(node.value))
        if isinstance(node, ast.Name):
            return env.get(node.id, _ZERO)
        if isinstance(node, ast.UnaryOp):
            v = _visit(node.operand)
            if isinstance(node.op, ast.UAdd):
                return v
            if isinstance(node.op, ast.USub):
                return -v
            raise ValidationError(f"不支持的一元运算符: {type(node.op).__name__}")
        if isinstance(node, ast.BinOp):
            left = _visit(node.left)
            right = _visit(node.right)
            if isinstance(node.op, ast.Add):
                return left + right
            if isinstance(node.op, ast.Sub):
                return left - right
            if isinstance(node.op, ast.Mult):
                return left * right
            if isinstance(node.op, ast.Div):
                if right == _ZERO:
                    return _ZERO
                return left / right
            raise ValidationError(f"不支持的二元运算符: {type(node.op).__name__}")
        raise ValidationError(f"报表公式包含非法表达式节点: {type(node).__name__}")

    return _q2(_visit(tree))


def _match_account(acc: AccountBalanceRow, spec: ReportRowSpec) -> bool:
    if spec.categories and acc.account_category not in spec.categories:
        return False
    if spec.code_from and acc.account_code < spec.code_from:
        return False
    if spec.code_to and acc.account_code > spec.code_to:
        return False
    if spec.code_prefixes and not any(acc.account_code.startswith(p) for p in spec.code_prefixes):
        return False
    if spec.exclude_prefixes and any(acc.account_code.startswith(p) for p in spec.exclude_prefixes):
        return False
    return True


def _pick_metric(acc: AccountBalanceRow, calc_mode: str, sign: int) -> Decimal:
    if calc_mode == "balance":
        raw = acc.closing_balance
    elif calc_mode == "opening":
        raw = acc.opening_balance
    elif calc_mode == "net_change":
        raw = acc.net_change
    elif calc_mode == "debit":
        raw = acc.period_debit
    elif calc_mode == "credit":
        raw = acc.period_credit
    else:
        raw = acc.closing_balance
    return _q2(raw * Decimal(sign))


def _column_date_window(
    col: ReportColumnSpec, from_date: date, to_date: date
) -> tuple[date, date]:
    if col.period_type == "ytd":
        return date(to_date.year, 1, 1), to_date
    if col.period_type == "prior_period":
        span_days = (to_date - from_date).days + 1
        prior_to = from_date - timedelta(days=1)
        prior_from = prior_to - timedelta(days=span_days - 1)
        return prior_from, prior_to
    return from_date, to_date


def evaluate_report_definition(
    db: Session,
    *,
    code: str,
    from_date: date,
    to_date: date,
    currency_view: Literal["lcy", "acy"] = "lcy",
    include_zero: bool = False,
    exclude_closing_entries: bool = True,
    dimension_code: str | None = None,
    dimension_value_code: str | None = None,
    page: int = 1,
    page_size: int = 200,
) -> EvaluatedReportOut:
    """运行任意预定义或自定义报表定义（统一 SQL 聚合底座 + 安全公式 + 统一分页）。"""
    defn = get_report_definition(db, code)
    columns = defn.columns or [ReportColumnSpec(col_no="C1", label="本期金额", period_type="current")]

    # 1. 按需为每个数据列做 1 次 SQL GROUP BY 聚合（复用缓存，相同窗口+维度不重复查库）
    col_balances: dict[str, list[AccountBalanceRow]] = {}
    cache: dict[tuple[date, date, str | None, str | None], list[AccountBalanceRow]] = {}
    for col in columns:
        if col.period_type in ("variance", "variance_pct"):
            continue
        c_from, c_to = _column_date_window(col, from_date, to_date)
        eff_dim_code = col.dimension_code or dimension_code
        eff_dim_val = col.dimension_value_code or dimension_value_code
        cache_key = (c_from, c_to, eff_dim_code, eff_dim_val)
        if cache_key not in cache:
            cache[cache_key] = query_account_balances_sql(
                db,
                from_date=c_from,
                to_date=c_to,
                exclude_closing_entries=exclude_closing_entries,
                dimension_code=eff_dim_code,
                dimension_value_code=eff_dim_val,
                currency_view=currency_view,
            )
        col_balances[col.col_no] = cache[cache_key]

    # 2. 逐行求值（每列独立维护 row_no -> Decimal 环境供公式行引用）
    row_envs: dict[str, dict[str, Decimal]] = {c.col_no: {} for c in columns}
    evaluated_rows: list[EvaluatedReportRowOut] = []
    primary_col_no = columns[0].col_no

    for spec in defn.rows:
        if spec.row_type == "heading":
            evaluated_rows.append(
                EvaluatedReportRowOut(
                    row_no=spec.row_no,
                    label=spec.label,
                    row_type="heading",
                    bold=True,
                    value_format=spec.value_format,
                    values={},
                    primary_amount=_ZERO,
                )
            )
            continue

        if spec.row_type == "accounts":
            # 收集跨所有数据列匹配到的科目（保持科目代码排序）
            matched_acc_meta: dict[str, str] = {}
            per_acc_col_vals: dict[str, dict[str, Decimal]] = {}
            row_totals: dict[str, Decimal] = {}

            for col in columns:
                if col.period_type in ("variance", "variance_pct"):
                    continue
                col_sum = _ZERO
                for acc in col_balances[col.col_no]:
                    if not _match_account(acc, spec):
                        continue
                    val = _pick_metric(acc, spec.calc_mode, spec.sign)
                    col_sum = _q2(col_sum + val)
                    matched_acc_meta[acc.account_code] = acc.account_name
                    per_acc_col_vals.setdefault(acc.account_code, {})[col.col_no] = val
                row_totals[col.col_no] = col_sum

            # 补算 variance / variance_pct 派生列
            for col in columns:
                if col.period_type == "variance":
                    b = row_totals.get(col.base_col or "", _ZERO)
                    cmp_v = row_totals.get(col.compare_col or "", _ZERO)
                    row_totals[col.col_no] = _q2(b - cmp_v)
                    for acode, cdict in per_acc_col_vals.items():
                        cdict[col.col_no] = _q2(
                            cdict.get(col.base_col or "", _ZERO)
                            - cdict.get(col.compare_col or "", _ZERO)
                        )
                elif col.period_type == "variance_pct":
                    b = row_totals.get(col.base_col or "", _ZERO)
                    cmp_v = row_totals.get(col.compare_col or "", _ZERO)
                    row_totals[col.col_no] = _q2(((b - cmp_v) / cmp_v * Decimal("100")) if cmp_v != _ZERO else _ZERO)
                    for acode, cdict in per_acc_col_vals.items():
                        bv = cdict.get(col.base_col or "", _ZERO)
                        cv = cdict.get(col.compare_col or "", _ZERO)
                        cdict[col.col_no] = _q2(((bv - cv) / cv * Decimal("100")) if cv != _ZERO else _ZERO)

            for cno, val in row_totals.items():
                row_envs[cno][spec.row_no] = val

            # 若开启明细展开，先输出各非零科目子行
            if spec.expand_accounts:
                for acode in sorted(matched_acc_meta.keys()):
                    cvals = {c.col_no: per_acc_col_vals.get(acode, {}).get(c.col_no, _ZERO) for c in columns}
                    if not include_zero and all(v == _ZERO for v in cvals.values()):
                        continue
                    evaluated_rows.append(
                        EvaluatedReportRowOut(
                            row_no=f"{spec.row_no}.{acode}",
                            label=matched_acc_meta[acode],
                            row_type="account_detail",
                            account_code=acode,
                            indent=1,
                            bold=False,
                            value_format=spec.value_format,
                            values=cvals,
                            primary_amount=cvals.get(primary_col_no, _ZERO),
                        )
                    )

            evaluated_rows.append(
                EvaluatedReportRowOut(
                    row_no=spec.row_no,
                    label=spec.label,
                    row_type="subtotal" if spec.expand_accounts else "accounts",
                    indent=0,
                    bold=spec.bold,
                    value_format=spec.value_format,
                    values=row_totals,
                    primary_amount=row_totals.get(primary_col_no, _ZERO),
                )
            )
            continue

        if spec.row_type == "net_income":
            row_totals = {}
            for col in columns:
                if col.period_type in ("variance", "variance_pct"):
                    continue
                # 损益类科目（income_statement）净贷方余额即为净利润（取负号：贷方为负 -> 盈利为正）
                ni = _ZERO
                for acc in col_balances[col.col_no]:
                    if acc.income_balance != "income_statement":
                        continue
                    metric = acc.closing_balance if spec.calc_mode == "balance" else acc.net_change
                    ni = _q2(ni - metric)
                row_totals[col.col_no] = _q2(ni * Decimal(spec.sign))
            for col in columns:
                if col.period_type == "variance":
                    row_totals[col.col_no] = _q2(
                        row_totals.get(col.base_col or "", _ZERO)
                        - row_totals.get(col.compare_col or "", _ZERO)
                    )
                elif col.period_type == "variance_pct":
                    b = row_totals.get(col.base_col or "", _ZERO)
                    cv = row_totals.get(col.compare_col or "", _ZERO)
                    row_totals[col.col_no] = _q2(((b - cv) / cv * Decimal("100")) if cv != _ZERO else _ZERO)
            for cno, val in row_totals.items():
                row_envs[cno][spec.row_no] = val
            evaluated_rows.append(
                EvaluatedReportRowOut(
                    row_no=spec.row_no,
                    label=spec.label,
                    row_type="net_income",
                    bold=spec.bold,
                    value_format=spec.value_format,
                    values=row_totals,
                    primary_amount=row_totals.get(primary_col_no, _ZERO),
                )
            )
            continue

        if spec.row_type == "formula":
            if not spec.formula:
                raise ValidationError(f"公式行 {spec.row_no} 缺少 formula 表达式")
            row_totals = {}
            for col in columns:
                if col.period_type in ("variance", "variance_pct"):
                    continue
                row_totals[col.col_no] = _eval_formula(spec.formula, row_envs[col.col_no])
            for col in columns:
                if col.period_type == "variance":
                    row_totals[col.col_no] = _q2(
                        row_totals.get(col.base_col or "", _ZERO)
                        - row_totals.get(col.compare_col or "", _ZERO)
                    )
                elif col.period_type == "variance_pct":
                    b = row_totals.get(col.base_col or "", _ZERO)
                    cv = row_totals.get(col.compare_col or "", _ZERO)
                    row_totals[col.col_no] = _q2(((b - cv) / cv * Decimal("100")) if cv != _ZERO else _ZERO)
            for cno, val in row_totals.items():
                row_envs[cno][spec.row_no] = val
            evaluated_rows.append(
                EvaluatedReportRowOut(
                    row_no=spec.row_no,
                    label=spec.label,
                    row_type="formula",
                    bold=spec.bold,
                    value_format=spec.value_format,
                    values=row_totals,
                    primary_amount=row_totals.get(primary_col_no, _ZERO),
                )
            )

    # 3. 构建全量汇总摘要（供前端表头展示与自动化勾稽断言）
    primary_env = row_envs[primary_col_no]
    summary: dict[str, Any] = {k: str(v) for k, v in primary_env.items()}
    if "DIFF" in primary_env:
        summary["is_balanced"] = primary_env["DIFF"] == _ZERO
    if "RECON_DIFF" in primary_env:
        summary["is_reconciled"] = primary_env["RECON_DIFF"] == _ZERO

    items, page_info = paginate_in_memory(evaluated_rows, page=page, page_size=page_size)
    setup = get_gl_setup(db)
    ccy = setup.additional_reporting_ccy if currency_view == "acy" else setup.lcy_code

    return EvaluatedReportOut(
        code=defn.code,
        name=defn.name,
        category=defn.category,
        from_date=from_date,
        to_date=to_date,
        currency_view=currency_view,
        currency_code=ccy or setup.lcy_code,
        columns=columns,
        items=items,
        summary=summary,
        page_info=page_info,
    )
