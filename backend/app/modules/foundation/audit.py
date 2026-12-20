from __future__ import annotations

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, NotFoundError, ValidationError, normalize_code
from app.infra.events import DomainEvent, EventType, event_bus
from app.modules.foundation.models import ChangeLogEntry, ReasonCode, SourceCode
from app.modules.foundation.schemas import (
    ReasonCodeCreate,
    ReasonCodeUpdate,
    SourceCodeCreate,
    SourceCodeUpdate,
)

_DEFAULT_SOURCE_CODES: tuple[tuple[str, str], ...] = (
    ("GENJNL", "总账记账凭证"),
    ("REVERSAL", "凭证红冲/冲销"),
    ("CLSINCOME", "期末损益结转"),
    ("FXREVAL", "期末外币重估"),
)

_DEFAULT_REASON_CODES: tuple[tuple[str, str], ...] = (
    ("CORRECTION", "会计差错更正"),
    ("AUDIT_ADJ", "审计调整"),
    ("ACCRUAL", "期末计提与摊销"),
)

_change_log_listeners_registered = False


# --- Audit Codes (Source Code & Reason Code) ---


def seed_default_audit_codes(db: Session) -> None:
    """幂等初始化常用 BC 审计来源代码与原因代码。"""
    for code, desc in _DEFAULT_SOURCE_CODES:
        if db.get(SourceCode, code) is None:
            db.add(SourceCode(code=code, description=desc, is_system=True))
    for code, desc in _DEFAULT_REASON_CODES:
        if db.get(ReasonCode, code) is None:
            db.add(ReasonCode(code=code, description=desc, blocked=False))
    db.flush()


def create_source_code(db: Session, payload: SourceCodeCreate) -> SourceCode:
    code = normalize_code(payload.code, "code")
    if db.get(SourceCode, code) is not None:
        raise ConflictError(f"来源代码 {code} 已存在")
    row = SourceCode(code=code, description=payload.description.strip(), is_system=False)
    db.add(row)
    db.flush()
    db.refresh(row)
    return row


def list_source_codes(db: Session) -> list[SourceCode]:
    return list(db.execute(select(SourceCode).order_by(SourceCode.code.asc())).scalars().all())


def update_source_code(db: Session, code: str, payload: SourceCodeUpdate) -> SourceCode:
    norm = normalize_code(code, "code")
    row = db.get(SourceCode, norm)
    if row is None:
        raise NotFoundError(f"来源代码 {norm} 不存在")
    row.description = payload.description.strip()
    db.flush()
    db.refresh(row)
    return row


def delete_source_code(db: Session, code: str) -> None:
    norm = normalize_code(code, "code")
    row = db.get(SourceCode, norm)
    if row is None:
        raise NotFoundError(f"来源代码 {norm} 不存在")
    if row.is_system:
        raise ConflictError(f"系统内置来源代码 {norm} 禁止删除")
    db.delete(row)
    db.flush()


def validate_source_code(db: Session, code: str) -> str:
    norm = normalize_code(code, "source_code")
    if db.get(SourceCode, norm) is None:
        raise ValidationError(f"来源代码 {norm} 未在审计代码字典中定义")
    return norm


def create_reason_code(db: Session, payload: ReasonCodeCreate) -> ReasonCode:
    code = normalize_code(payload.code, "code")
    if db.get(ReasonCode, code) is not None:
        raise ConflictError(f"原因代码 {code} 已存在")
    row = ReasonCode(
        code=code,
        description=payload.description.strip(),
        blocked=payload.blocked,
    )
    db.add(row)
    db.flush()
    db.refresh(row)
    return row


def list_reason_codes(db: Session, *, include_blocked: bool = True) -> list[ReasonCode]:
    stmt = select(ReasonCode).order_by(ReasonCode.code.asc())
    if not include_blocked:
        stmt = stmt.where(ReasonCode.blocked.is_(False))
    return list(db.execute(stmt).scalars().all())


def update_reason_code(db: Session, code: str, payload: ReasonCodeUpdate) -> ReasonCode:
    norm = normalize_code(code, "code")
    row = db.get(ReasonCode, norm)
    if row is None:
        raise NotFoundError(f"原因代码 {norm} 不存在")
    data = payload.model_dump(exclude_unset=True)
    if "description" in data and data["description"] is not None:
        row.description = data["description"].strip()
    if "blocked" in data and data["blocked"] is not None:
        row.blocked = data["blocked"]
    db.flush()
    db.refresh(row)
    return row


def delete_reason_code(db: Session, code: str) -> None:
    norm = normalize_code(code, "code")
    row = db.get(ReasonCode, norm)
    if row is None:
        raise NotFoundError(f"原因代码 {norm} 不存在")
    db.delete(row)
    db.flush()


def validate_reason_code(db: Session, code: str) -> str:
    norm = normalize_code(code, "reason_code")
    row = db.get(ReasonCode, norm)
    if row is None:
        raise ValidationError(f"原因代码 {norm} 未在审计代码字典中定义")
    if row.blocked:
        raise ValidationError(f"原因代码 {norm} 已被停用")
    return norm


# --- Change Log (只追加不可变审计变更日志) ---


def record_change(
    db: Session,
    *,
    actor: str,
    domain: str,
    entity_type: str,
    entity_id: str,
    action: str,
    summary: str = "",
    field_name: str | None = None,
    old_value: str | None = None,
    new_value: str | None = None,
    event_id: str | None = None,
) -> ChangeLogEntry:
    """内部公开契约：在同一数据库事务内追加一条不可变审计日志（不对外暴露 HTTP 写入）。"""
    entry = ChangeLogEntry(
        actor=actor.strip() or "system",
        domain=domain.strip().lower() or "foundation",
        entity_type=entity_type.strip().lower(),
        entity_id=str(entity_id).strip(),
        action=action.strip().lower(),
        field_name=field_name,
        old_value=old_value,
        new_value=new_value,
        summary=summary.strip()[:300],
        event_id=event_id,
    )
    db.add(entry)
    db.flush()
    return entry


def list_change_logs(
    db: Session,
    *,
    entity_type: str | None = None,
    entity_id: str | None = None,
    action: str | None = None,
    actor: str | None = None,
    limit: int = 100,
) -> list[ChangeLogEntry]:
    stmt = select(ChangeLogEntry)
    if entity_type is not None:
        stmt = stmt.where(ChangeLogEntry.entity_type == entity_type.strip().lower())
    if entity_id is not None:
        stmt = stmt.where(ChangeLogEntry.entity_id == entity_id.strip())
    if action is not None:
        stmt = stmt.where(ChangeLogEntry.action == action.strip().lower())
    if actor is not None:
        stmt = stmt.where(ChangeLogEntry.actor == actor.strip())
    stmt = stmt.order_by(ChangeLogEntry.occurred_at.desc(), ChangeLogEntry.id.desc()).limit(limit)
    return list(db.execute(stmt).scalars().all())


def _on_domain_event_record_change_log(db: Session, ev: DomainEvent) -> None:
    """事务内监听所有业务领域事件，自动落盘不可变 Change Log（随业务事务原子提交或回滚）。"""
    if ev.event_type == EventType.NOTIFICATION_CREATED:
        return
    record_change(
        db,
        actor=ev.actor or "system",
        domain=ev.domain,
        entity_type=ev.record_kind or ev.domain,
        entity_id=str(ev.record_id) if ev.record_id is not None else "-",
        action=ev.event_type.value,
        summary=ev.summary,
        event_id=ev.event_id,
    )


def register_change_log_listeners() -> None:
    global _change_log_listeners_registered
    if _change_log_listeners_registered:
        return
    event_bus.subscribe_in_tx(_on_domain_event_record_change_log)
    _change_log_listeners_registered = True
