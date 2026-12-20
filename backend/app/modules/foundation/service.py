from __future__ import annotations

from datetime import date

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, NotFoundError, ValidationError, normalize_code
from app.modules.foundation.models import NoSeries, NoSeriesState, ResetPolicy
from app.modules.foundation.schemas import (
    NoSeriesCreate,
    NoSeriesOut,
    NoSeriesStateOut,
    NoSeriesUpdate,
)


def _normalize_doc_type(doc_type: str | None) -> str | None:
    if doc_type is None:
        return None
    cleaned = doc_type.strip().lower()
    return cleaned or None


def _bucket_key(reset_policy: str, doc_date: date) -> str:
    if reset_policy == ResetPolicy.YEARLY.value:
        return f"{doc_date.year:04d}"
    if reset_policy == ResetPolicy.MONTHLY.value:
        return f"{doc_date.year:04d}-{doc_date.month:02d}"
    return "GLOBAL"


def _format_number(series: NoSeries, seq: int, doc_date: date) -> str:
    rendered_prefix = (
        series.prefix.replace("{YYYY}", f"{doc_date.year:04d}")
        .replace("{YY}", f"{doc_date.year % 100:02d}")
        .replace("{MM}", f"{doc_date.month:02d}")
    )
    return f"{rendered_prefix}{seq:0{series.padding}d}".upper()


def _to_out(db: Session, series: NoSeries) -> NoSeriesOut:
    states = list(
        db.execute(
            select(NoSeriesState)
            .where(NoSeriesState.series_code == series.code)
            .order_by(NoSeriesState.bucket_key.asc())
        )
        .scalars()
        .all()
    )
    return NoSeriesOut(
        code=series.code,
        description=series.description,
        doc_type=series.doc_type,
        prefix=series.prefix,
        padding=series.padding,
        starting_no=series.starting_no,
        increment_by=series.increment_by,
        reset_policy=ResetPolicy(series.reset_policy),
        allow_manual_nos=series.allow_manual_nos,
        date_order=series.date_order,
        allow_reuse_on_reversal=series.allow_reuse_on_reversal,
        blocked=series.blocked,
        states=[NoSeriesStateOut.model_validate(s) for s in states],
        created_at=series.created_at,
        updated_at=series.updated_at,
    )


def create_no_series(db: Session, payload: NoSeriesCreate) -> NoSeriesOut:
    code = normalize_code(payload.code, "code")
    if db.get(NoSeries, code) is not None:
        raise ConflictError(f"编号系列 {code} 已存在")

    series = NoSeries(
        code=code,
        description=payload.description.strip(),
        doc_type=_normalize_doc_type(payload.doc_type),
        prefix=payload.prefix.strip(),
        padding=payload.padding,
        starting_no=payload.starting_no,
        increment_by=payload.increment_by,
        reset_policy=payload.reset_policy.value,
        allow_manual_nos=payload.allow_manual_nos,
        date_order=payload.date_order,
        allow_reuse_on_reversal=payload.allow_reuse_on_reversal,
        blocked=payload.blocked,
    )
    db.add(series)
    db.flush()
    db.refresh(series)
    return _to_out(db, series)


def list_no_series(
    db: Session, *, doc_type: str | None = None, include_blocked: bool = True
) -> list[NoSeriesOut]:
    stmt = select(NoSeries).order_by(NoSeries.code.asc())
    norm_doc_type = _normalize_doc_type(doc_type)
    if norm_doc_type is not None:
        stmt = stmt.where((NoSeries.doc_type == norm_doc_type) | (NoSeries.doc_type.is_(None)))
    if not include_blocked:
        stmt = stmt.where(NoSeries.blocked.is_(False))
    rows = list(db.execute(stmt).scalars().all())
    return [_to_out(db, s) for s in rows]


def get_no_series(db: Session, code: str) -> NoSeries:
    norm = normalize_code(code, "no_series_code")
    series = db.get(NoSeries, norm)
    if series is None:
        raise NotFoundError(f"编号系列 {norm} 不存在")
    return series


def get_no_series_detail(db: Session, code: str) -> NoSeriesOut:
    return _to_out(db, get_no_series(db, code))


def update_no_series(db: Session, code: str, payload: NoSeriesUpdate) -> NoSeriesOut:
    series = get_no_series(db, code)
    data = payload.model_dump(exclude_unset=True)
    if "description" in data and data["description"] is not None:
        series.description = data["description"].strip()
    if "doc_type" in data:
        series.doc_type = _normalize_doc_type(data["doc_type"])
    if "prefix" in data and data["prefix"] is not None:
        series.prefix = data["prefix"].strip()
    if "padding" in data and data["padding"] is not None:
        series.padding = data["padding"]
    if "increment_by" in data and data["increment_by"] is not None:
        series.increment_by = data["increment_by"]
    if "allow_manual_nos" in data and data["allow_manual_nos"] is not None:
        series.allow_manual_nos = data["allow_manual_nos"]
    if "date_order" in data and data["date_order"] is not None:
        series.date_order = data["date_order"]
    if "allow_reuse_on_reversal" in data and data["allow_reuse_on_reversal"] is not None:
        series.allow_reuse_on_reversal = data["allow_reuse_on_reversal"]
    if "blocked" in data and data["blocked"] is not None:
        series.blocked = data["blocked"]

    db.flush()
    db.refresh(series)
    return _to_out(db, series)


def delete_no_series(db: Session, code: str) -> None:
    """仅允许删除从未发过号的编号系列；已发过号的只能停用（blocked=true）。"""
    series = get_no_series(db, code)
    has_state = (
        db.execute(
            select(NoSeriesState.bucket_key)
            .where(NoSeriesState.series_code == series.code)
            .limit(1)
        ).first()
        is not None
    )
    if has_state:
        raise ConflictError(
            f"编号系列 {series.code} 已发出过正式单号，禁止删除；请改为设置 blocked=true 停用"
        )
    db.delete(series)
    db.flush()


def preview_next_no(db: Session, code: str, *, doc_date: date | None = None) -> str:
    """只读预览下一个将被分配的编号，不消耗序号。"""
    series = get_no_series(db, code)
    if series.blocked:
        raise ValidationError(f"编号系列 {series.code} 已被禁用")
    effective_date = doc_date or date.today()
    bucket = _bucket_key(series.reset_policy, effective_date)
    state = db.get(NoSeriesState, (series.code, bucket))
    next_seq = series.starting_no if state is None else state.last_no_used + series.increment_by
    return _format_number(series, next_seq, effective_date)


def allocate_next_no(db: Session, code: str, *, doc_date: date | None = None) -> str:
    """
    仅供后端领域服务在过账事务内调用的原子发号函数（不对外暴露 HTTP 接口）：
    - 支持 PostgreSQL 行级锁防并发重号；
    - 若开启 date_order=True，强制单据日期不得早于同分桶上次发号日期（防倒签）。
    """
    series = get_no_series(db, code)
    if series.blocked:
        raise ValidationError(f"编号系列 {series.code} 已被禁用")
    effective_date = doc_date or date.today()
    bucket = _bucket_key(series.reset_policy, effective_date)

    stmt = select(NoSeriesState).where(
        NoSeriesState.series_code == series.code,
        NoSeriesState.bucket_key == bucket,
    )
    if db.bind is not None and db.bind.dialect.name == "postgresql":
        stmt = stmt.with_for_update()
    state = db.execute(stmt).scalar_one_or_none()

    if state is None:
        next_seq = series.starting_no
        state = NoSeriesState(
            series_code=series.code,
            bucket_key=bucket,
            last_no_used=next_seq,
            last_date_used=effective_date,
        )
        db.add(state)
    else:
        if (
            series.date_order
            and state.last_date_used is not None
            and effective_date < state.last_date_used
        ):
            raise ValidationError(
                f"编号系列 {series.code} 启用了按日期顺序发号，单据日期 {effective_date} 不能早于上次发号日期 {state.last_date_used}"
            )
        next_seq = state.last_no_used + series.increment_by
        state.last_no_used = next_seq
        if state.last_date_used is None or effective_date > state.last_date_used:
            state.last_date_used = effective_date

    db.flush()
    return _format_number(series, next_seq, effective_date)


def validate_manual_no(db: Session, code: str, manual_no: str) -> str:
    """当单据绑定了编号系列但用户手工传号时，校验 allow_manual_nos 开关。"""
    series = get_no_series(db, code)
    if series.blocked:
        raise ValidationError(f"编号系列 {series.code} 已被禁用")
    if not series.allow_manual_nos:
        raise ValidationError(f"编号系列 {series.code} 禁止手工填写单号（allow_manual_nos=false），请留空自动发号")
    return normalize_code(manual_no, "voucher_no")


def is_reuse_on_reversal_allowed(db: Session, code: str) -> bool:
    """查询编号系列是否允许红冲/作废后的业务单号被新单据重用。"""
    series = get_no_series(db, code)
    return bool(series.allow_reuse_on_reversal)
