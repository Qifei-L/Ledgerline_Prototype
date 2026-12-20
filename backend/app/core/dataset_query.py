from __future__ import annotations

from collections.abc import Callable, Iterator
from dataclasses import dataclass
from datetime import date, datetime
from decimal import Decimal
import json
from typing import Any, Literal

from pydantic import BaseModel, Field
from sqlalchemy import asc, desc, func, select
from sqlalchemy.orm import Session
from sqlalchemy.sql import ColumnElement, Select

from app.core.primitives import ValidationError

_ZERO = Decimal("0.00")
_TWO = Decimal("0.01")
MAX_DATASET_PAGE_SIZE = 200


def _serialize_val(val: Any, data_type: str) -> Any:
    if val is None:
        return None
    if data_type == "decimal":
        return str(Decimal(str(val)).quantize(_TWO))
    if isinstance(val, (date, datetime)):
        return val.isoformat()
    if isinstance(val, Decimal):
        return str(val.quantize(_TWO))
    return val


def _coerce_filter_value(raw: Any, data_type: str) -> Any:
    if raw is None:
        return None
    if data_type == "date" and isinstance(raw, str):
        return date.fromisoformat(raw)
    if data_type == "decimal":
        return Decimal(str(raw))
    if data_type == "int":
        return int(raw)
    if data_type == "bool":
        if isinstance(raw, bool):
            return raw
        if isinstance(raw, str):
            return raw.strip().lower() in ("true", "1", "yes")
        return bool(raw)
    return str(raw)


class DatasetColumn(BaseModel):
    field: str
    label: str
    data_type: Literal["string", "date", "decimal", "int", "bool"] = "string"
    filterable: bool = True
    groupable: bool = False
    summable: bool = False
    align: Literal["left", "right", "center"] = "left"


class DatasetFilter(BaseModel):
    field: str
    op: Literal["eq", "neq", "in", "gte", "lte", "contains"] = "eq"
    value: Any


class DatasetQuery(BaseModel):
    from_date: date | None = None
    to_date: date | None = None
    filters: list[DatasetFilter] = Field(default_factory=list)
    group_by: list[str] = Field(default_factory=list)
    sort_by: str | None = None
    sort_dir: Literal["asc", "desc"] = "asc"
    page: int = Field(default=1, ge=1)
    page_size: int = Field(default=50, ge=1, le=MAX_DATASET_PAGE_SIZE)


@dataclass(frozen=True)
class DatasetPageResult:
    columns: list[DatasetColumn]
    items: list[dict[str, Any]]
    summary: dict[str, Any]
    total: int
    page: int
    page_size: int
    has_more: bool


def parse_filters_json(raw: str | None) -> list[DatasetFilter]:
    if not raw or not raw.strip():
        return []
    try:
        parsed = json.loads(raw)
    except json.JSONDecodeError as exc:
        raise ValidationError(f"filters 参数必须是合法 JSON: {exc}") from exc
    if isinstance(parsed, dict):
        return [DatasetFilter(field=k, op="eq", value=v) for k, v in parsed.items()]
    if isinstance(parsed, list):
        return [DatasetFilter.model_validate(item) for item in parsed]
    raise ValidationError("filters 必须是 JSON 对象或过滤条件数组")


def _apply_filters(
    stmt: Select[Any],
    *,
    col_exprs: dict[str, ColumnElement[Any]],
    col_meta: dict[str, DatasetColumn],
    date_field: str | None,
    query: DatasetQuery,
) -> Select[Any]:
    if query.from_date and query.to_date and query.from_date > query.to_date:
        raise ValidationError(f"起始日期 {query.from_date} 不能晚于截止日期 {query.to_date}")
    if date_field and date_field in col_exprs:
        if query.from_date is not None:
            stmt = stmt.where(col_exprs[date_field] >= query.from_date)
        if query.to_date is not None:
            stmt = stmt.where(col_exprs[date_field] <= query.to_date)

    for flt in query.filters:
        meta = col_meta.get(flt.field)
        if meta is None or not meta.filterable:
            raise ValidationError(f"字段 '{flt.field}' 不支持筛选")
        expr = col_exprs[flt.field]
        if flt.op == "in":
            vals = flt.value if isinstance(flt.value, list) else [flt.value]
            coerced = [_coerce_filter_value(v, meta.data_type) for v in vals]
            stmt = stmt.where(expr.in_(coerced))
        elif flt.op == "contains":
            stmt = stmt.where(expr.ilike(f"%{flt.value}%"))
        else:
            val = _coerce_filter_value(flt.value, meta.data_type)
            if flt.op == "eq":
                stmt = stmt.where(expr == val)
            elif flt.op == "neq":
                stmt = stmt.where(expr != val)
            elif flt.op == "gte":
                stmt = stmt.where(expr >= val)
            elif flt.op == "lte":
                stmt = stmt.where(expr <= val)
    return stmt


def execute_sql_dataset(
    db: Session,
    *,
    base_from: Any,
    columns: list[DatasetColumn],
    col_exprs: dict[str, ColumnElement[Any]],
    query: DatasetQuery,
    date_field: str | None = "posting_date",
    default_sort_field: str | None = None,
) -> DatasetPageResult:
    """
    通用 SQL 下推只读数据集执行器（零 ORM 泄漏，供各模块 read_store.py 复用）：
    - 自动处理白名单筛选、可选动态 GROUP BY + SUM、全量口径 summary、排序与分页。
    """
    col_meta = {c.field: c for c in columns}

    if query.group_by:
        # 动态分组聚合模式：输出分组字段 + 所有 summable 指标的 SUM + row_count
        group_exprs: list[ColumnElement[Any]] = []
        out_cols: list[DatasetColumn] = []
        select_exprs: list[Any] = []
        active_expr_map: dict[str, Any] = {}

        for gf in query.group_by:
            meta = col_meta.get(gf)
            if meta is None or not meta.groupable:
                raise ValidationError(f"字段 '{gf}' 不支持分组聚合 (group_by)")
            expr = col_exprs[gf]
            group_exprs.append(expr)
            out_cols.append(meta)
            select_exprs.append(expr.label(gf))
            active_expr_map[gf] = expr

        count_col = DatasetColumn(
            field="row_count", label="笔数", data_type="int", filterable=False, align="right"
        )
        out_cols.append(count_col)
        cnt_expr = func.count().label("row_count")
        select_exprs.append(cnt_expr)
        active_expr_map["row_count"] = cnt_expr

        summable_cols = [c for c in columns if c.summable]
        for sc in summable_cols:
            out_cols.append(sc)
            sum_expr = func.coalesce(func.sum(col_exprs[sc.field]), 0).label(sc.field)
            select_exprs.append(sum_expr)
            active_expr_map[sc.field] = sum_expr

        grouped_stmt = select(*select_exprs).select_from(base_from)
        grouped_stmt = _apply_filters(
            grouped_stmt,
            col_exprs=col_exprs,
            col_meta=col_meta,
            date_field=date_field,
            query=query,
        )
        grouped_stmt = grouped_stmt.group_by(*group_exprs)

        subq = grouped_stmt.subquery()
        total = int(db.execute(select(func.count()).select_from(subq)).scalar_one() or 0)

        # 全量 summary（跨所有分组）
        summary: dict[str, Any] = {"group_count": total}
        sum_agg_exprs = [func.coalesce(func.sum(subq.c.row_count), 0)] + [
            func.coalesce(func.sum(subq.c[sc.field]), 0) for sc in summable_cols
        ]
        sum_row = db.execute(select(*sum_agg_exprs).select_from(subq)).one()
        summary["total_rows"] = int(sum_row[0] or 0)
        for idx, sc in enumerate(summable_cols, start=1):
            summary[sc.field] = _serialize_val(sum_row[idx], sc.data_type)

        sort_field = query.sort_by or query.group_by[0]
        if sort_field not in subq.c:
            raise ValidationError(f"分组模式下不支持按 '{sort_field}' 排序")
        order_fn = desc if query.sort_dir == "desc" else asc
        page_stmt = (
            select(subq)
            .order_by(order_fn(subq.c[sort_field]))
            .offset((query.page - 1) * query.page_size)
            .limit(query.page_size + 1)
        )
        rows = db.execute(page_stmt).mappings().all()
        has_more = len(rows) > query.page_size
        items = [
            {c.field: _serialize_val(r[c.field], c.data_type) for c in out_cols}
            for r in rows[: query.page_size]
        ]
        return DatasetPageResult(
            columns=out_cols,
            items=items,
            summary=summary,
            total=total,
            page=query.page,
            page_size=query.page_size,
            has_more=has_more,
        )

    # 明细分页模式
    base_stmt = select(*[col_exprs[c.field].label(c.field) for c in columns]).select_from(base_from)
    base_stmt = _apply_filters(
        base_stmt,
        col_exprs=col_exprs,
        col_meta=col_meta,
        date_field=date_field,
        query=query,
    )
    subq = base_stmt.subquery()
    summable_cols = [c for c in columns if c.summable]

    agg_exprs = [func.count()] + [
        func.coalesce(func.sum(subq.c[sc.field]), 0) for sc in summable_cols
    ]
    agg_row = db.execute(select(*agg_exprs).select_from(subq)).one()
    total = int(agg_row[0] or 0)
    summary = {"total_rows": total}
    for idx, sc in enumerate(summable_cols, start=1):
        summary[sc.field] = _serialize_val(agg_row[idx], sc.data_type)

    sort_field = query.sort_by or default_sort_field or columns[0].field
    if sort_field not in subq.c:
        raise ValidationError(f"不支持按字段 '{sort_field}' 排序")
    order_fn = desc if query.sort_dir == "desc" else asc
    page_stmt = (
        select(subq)
        .order_by(order_fn(subq.c[sort_field]))
        .offset((query.page - 1) * query.page_size)
        .limit(query.page_size + 1)
    )
    rows = db.execute(page_stmt).mappings().all()
    has_more = len(rows) > query.page_size
    items = [
        {c.field: _serialize_val(r[c.field], c.data_type) for c in columns}
        for r in rows[: query.page_size]
    ]
    return DatasetPageResult(
        columns=columns,
        items=items,
        summary=summary,
        total=total,
        page=query.page,
        page_size=query.page_size,
        has_more=has_more,
    )


def iter_sql_dataset_batches(
    query_fn: Callable[[Session, DatasetQuery], DatasetPageResult],
    db: Session,
    query: DatasetQuery,
    *,
    batch_size: int = MAX_DATASET_PAGE_SIZE,
) -> Iterator[dict[str, Any]]:
    """通用分批流式迭代器（供所有注册数据集的 CSV / Excel 流式导出复用）。"""
    page_num = 1
    while True:
        batch_q = query.model_copy(update={"page": page_num, "page_size": batch_size})
        res = query_fn(db, batch_q)
        yield from res.items
        if not res.has_more:
            break
        page_num += 1
