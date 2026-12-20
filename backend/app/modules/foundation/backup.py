"""全账套便携式备份与恢复引擎（SQLite / PostgreSQL 通用，Gzip + SHA-256 完整性校验）。"""

from __future__ import annotations

import base64
from datetime import date, datetime, timezone
from decimal import Decimal
import gzip
import hashlib
import json
import os
from pathlib import Path
import re
import secrets
from typing import Any

from pydantic import BaseModel, Field
from sqlalchemy import Date, DateTime, LargeBinary, Numeric, delete, select, text
from sqlalchemy.orm import Session

from app.core.primitives import NotFoundError, ValidationError
from app.infra.db import Base, ExactDecimal

_BACKUP_ID_RE = re.compile(r"^[A-Za-z0-9_.-]{3,96}$")


class BackupCreateIn(BaseModel):
    note: str = Field(default="", max_length=240)
    backup_id: str | None = Field(default=None, max_length=80)


class BackupRestoreIn(BaseModel):
    create_safety_backup: bool = Field(
        default=True, description="恢复前是否自动生成一份当前库的安全快照"
    )


class BackupMetaOut(BaseModel):
    backup_id: str
    created_at: str
    created_by: str
    note: str = ""
    db_dialect: str
    table_count: int
    row_count: int
    size_bytes: int
    payload_sha256: str


class BackupRestoreOut(BaseModel):
    restored_backup_id: str
    safety_backup_id: str | None = None
    table_count: int
    row_count: int
    payload_sha256: str


def _backup_dir() -> Path:
    raw = os.getenv("LEDGERLINE_BACKUP_DIR", "").strip()
    root = Path(raw) if raw else (Path.cwd() / "backups")
    root.mkdir(parents=True, exist_ok=True)
    return root


def _validate_backup_id(backup_id: str) -> str:
    clean = backup_id.strip()
    if not _BACKUP_ID_RE.match(clean) or ".." in clean:
        raise ValidationError(f"非法备份编号: {backup_id}")
    return clean


def _backup_path(backup_id: str) -> Path:
    clean = _validate_backup_id(backup_id)
    return _backup_dir() / f"{clean}.json.gz"


def _serialize_value(val: Any) -> Any:
    if val is None or isinstance(val, (bool, int, float, str)):
        return val
    if isinstance(val, Decimal):
        return format(val, "f")
    if isinstance(val, datetime):
        return val.isoformat()
    if isinstance(val, date):
        return val.isoformat()
    if isinstance(val, (bytes, bytearray, memoryview)):
        return {"__bytes_b64__": base64.b64encode(bytes(val)).decode("ascii")}
    return str(val)


def _deserialize_value(col_type: Any, val: Any) -> Any:
    if val is None:
        return None
    if isinstance(val, dict) and "__bytes_b64__" in val:
        return base64.b64decode(val["__bytes_b64__"])
    if isinstance(col_type, (ExactDecimal, Numeric)):
        return Decimal(str(val))
    if isinstance(col_type, DateTime):
        if isinstance(val, datetime):
            return val
        return datetime.fromisoformat(str(val))
    if isinstance(col_type, Date):
        if isinstance(val, date) and not isinstance(val, datetime):
            return val
        return date.fromisoformat(str(val)[:10])
    if isinstance(col_type, LargeBinary) and isinstance(val, str):
        return base64.b64decode(val)
    return val


def _canonical_tables_sha256(tables_data: dict[str, list[dict[str, Any]]]) -> str:
    raw = json.dumps(tables_data, sort_keys=True, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
    return hashlib.sha256(raw).hexdigest()


def create_backup(
    db: Session,
    *,
    created_by: str,
    note: str = "",
    backup_id: str | None = None,
) -> BackupMetaOut:
    """导出当前数据库所有元数据表为带 SHA-256 校验的 Gzip JSON 快照。"""
    db.flush()
    now = datetime.now(timezone.utc)
    if backup_id:
        bid = _validate_backup_id(backup_id)
    else:
        bid = f"bkp-{now.strftime('%Y%m%dT%H%M%SZ')}-{secrets.token_hex(3)}"

    tables_data: dict[str, list[dict[str, Any]]] = {}
    total_rows = 0
    for table in Base.metadata.sorted_tables:
        rows = db.execute(select(table)).mappings().all()
        serialized = [
            {col: _serialize_value(row[col]) for col in table.columns.keys()}
            for row in rows
        ]
        tables_data[table.name] = serialized
        total_rows += len(serialized)

    sha256 = _canonical_tables_sha256(tables_data)
    dialect_name = db.bind.dialect.name if db.bind is not None else "unknown"
    envelope: dict[str, Any] = {
        "format_version": 1,
        "backup_id": bid,
        "created_at": now.isoformat(),
        "created_by": created_by,
        "note": note.strip(),
        "db_dialect": dialect_name,
        "table_count": len(tables_data),
        "row_count": total_rows,
        "payload_sha256": sha256,
        "tables": tables_data,
    }
    raw_bytes = gzip.compress(
        json.dumps(envelope, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
    )
    path = _backup_path(bid)
    path.write_bytes(raw_bytes)

    return BackupMetaOut(
        backup_id=bid,
        created_at=envelope["created_at"],
        created_by=created_by,
        note=envelope["note"],
        db_dialect=dialect_name,
        table_count=len(tables_data),
        row_count=total_rows,
        size_bytes=len(raw_bytes),
        payload_sha256=sha256,
    )


def _load_envelope_from_bytes(raw_bytes: bytes) -> dict[str, Any]:
    try:
        if raw_bytes[:2] == b"\x1f\x8b":
            decoded = gzip.decompress(raw_bytes).decode("utf-8")
        else:
            decoded = raw_bytes.decode("utf-8")
        env = json.loads(decoded)
    except Exception as exc:
        raise ValidationError("备份文件格式损坏，无法解压或解析 JSON") from exc

    if not isinstance(env, dict) or env.get("format_version") != 1 or not isinstance(env.get("tables"), dict):
        raise ValidationError("不支持的备份文件格式或缺少 tables 数据")

    expected_sha = str(env.get("payload_sha256") or "")
    actual_sha = _canonical_tables_sha256(env["tables"])
    if not expected_sha or expected_sha != actual_sha:
        raise ValidationError("备份文件 SHA-256 完整性校验失败，已中止恢复以保护当前账套数据")
    return env


def list_backups() -> list[BackupMetaOut]:
    items: list[BackupMetaOut] = []
    for path in sorted(_backup_dir().glob("*.json.gz"), key=lambda p: p.stat().st_mtime, reverse=True):
        try:
            raw = path.read_bytes()
            env = json.loads(gzip.decompress(raw).decode("utf-8"))
            items.append(
                BackupMetaOut(
                    backup_id=str(env.get("backup_id") or path.name.removesuffix(".json.gz")),
                    created_at=str(env.get("created_at") or ""),
                    created_by=str(env.get("created_by") or ""),
                    note=str(env.get("note") or ""),
                    db_dialect=str(env.get("db_dialect") or "unknown"),
                    table_count=int(env.get("table_count") or len(env.get("tables", {}))),
                    row_count=int(env.get("row_count") or 0),
                    size_bytes=len(raw),
                    payload_sha256=str(env.get("payload_sha256") or ""),
                )
            )
        except Exception:
            continue
    return items


def read_backup_bytes(backup_id: str) -> tuple[str, bytes]:
    path = _backup_path(backup_id)
    if not path.exists():
        raise NotFoundError(f"备份 {backup_id} 不存在")
    return path.name, path.read_bytes()


def delete_backup(backup_id: str) -> None:
    path = _backup_path(backup_id)
    if not path.exists():
        raise NotFoundError(f"备份 {backup_id} 不存在")
    path.unlink()


def restore_from_bytes(
    db: Session,
    raw_bytes: bytes,
    *,
    actor: str,
    create_safety_backup: bool = True,
) -> BackupRestoreOut:
    """校验 SHA-256 并原子恢复全库数据（恢复前默认生成安全快照）。"""
    env = _load_envelope_from_bytes(raw_bytes)
    tables_data: dict[str, list[dict[str, Any]]] = env["tables"]

    safety_id: str | None = None
    if create_safety_backup:
        safety_meta = create_backup(
            db,
            created_by=actor,
            note=f"Auto safety snapshot before restoring {env.get('backup_id', 'upload')}",
        )
        safety_id = safety_meta.backup_id

    dialect_name = db.bind.dialect.name if db.bind is not None else "sqlite"
    sorted_tables = list(Base.metadata.sorted_tables)
    restored_rows = 0

    if dialect_name == "sqlite":
        db.execute(text("PRAGMA foreign_keys=OFF"))

    try:
        # 1. 按拓扑逆序清空表
        for table in reversed(sorted_tables):
            db.execute(delete(table))

        # 2. 按拓扑正序精确恢复各表数据
        for table in sorted_tables:
            raw_rows = tables_data.get(table.name) or []
            if not raw_rows:
                continue
            valid_cols = set(table.columns.keys())
            cleaned_rows: list[dict[str, Any]] = []
            for r in raw_rows:
                row_dict = {
                    col: _deserialize_value(table.columns[col].type, val)
                    for col, val in r.items()
                    if col in valid_cols
                }
                cleaned_rows.append(row_dict)
            if cleaned_rows:
                db.execute(table.insert(), cleaned_rows)
                restored_rows += len(cleaned_rows)

        db.flush()

        # 3. 外键完整性自检 & PostgreSQL 自增序列同步
        if dialect_name == "sqlite":
            db.execute(text("PRAGMA foreign_keys=ON"))
            fk_issues = db.execute(text("PRAGMA foreign_key_check")).fetchall()
            if fk_issues:
                raise ValidationError(f"恢复后外键完整性检查未通过（{len(fk_issues)} 处异常），已自动回滚")
        elif dialect_name == "postgresql":
            for table in sorted_tables:
                for col in table.primary_key.columns:
                    if col.autoincrement and col.type.python_type is int:
                        db.execute(
                            text(
                                "SELECT setval(pg_get_serial_sequence(:t, :c), "
                                "COALESCE((SELECT MAX(" + col.name + ") FROM " + table.name + "), 1), true)"
                            ),
                            {"t": table.name, "c": col.name},
                        )
    except Exception:
        if dialect_name == "sqlite":
            db.execute(text("PRAGMA foreign_keys=ON"))
        raise

    return BackupRestoreOut(
        restored_backup_id=str(env.get("backup_id") or "uploaded"),
        safety_backup_id=safety_id,
        table_count=len(sorted_tables),
        row_count=restored_rows,
        payload_sha256=str(env["payload_sha256"]),
    )


def restore_backup(
    db: Session,
    backup_id: str,
    *,
    actor: str,
    create_safety_backup: bool = True,
) -> BackupRestoreOut:
    _fname, raw = read_backup_bytes(backup_id)
    return restore_from_bytes(
        db,
        raw,
        actor=actor,
        create_safety_backup=create_safety_backup,
    )
