from __future__ import annotations

import hashlib
import os
from pathlib import Path
import re
import tempfile
import uuid

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import NotFoundError, ValidationError
from app.modules.foundation.models import DocumentAttachment

MAX_ATTACHMENT_BYTES = 10 * 1024 * 1024  # 单文件上限 10 MB
_SAFE_NAME_RE = re.compile(r"[^A-Za-z0-9._\-\u4e00-\u9fff]+")


def get_storage_root() -> Path:
    configured = os.getenv("LEDGERLINE_STORAGE_DIR")
    if configured:
        root = Path(configured)
    else:
        root = Path(tempfile.gettempdir()) / "ledgerline_attachments"
    root.mkdir(parents=True, exist_ok=True)
    return root


def _sanitize_filename(name: str) -> str:
    base = Path(name or "unnamed.bin").name
    cleaned = _SAFE_NAME_RE.sub("_", base).strip("._")
    return cleaned[:200] or "unnamed.bin"


def upload_attachment(
    db: Session,
    *,
    entity_type: str,
    entity_id: str,
    file_name: str,
    content_type: str,
    data: bytes,
    description: str = "",
    uploaded_by: str = "system",
) -> DocumentAttachment:
    norm_type = entity_type.strip().lower()
    norm_id = entity_id.strip()
    if not norm_type or not norm_id:
        raise ValidationError("entity_type 和 entity_id 不能为空")
    if not data:
        raise ValidationError("不允许上传空文件")
    if len(data) > MAX_ATTACHMENT_BYTES:
        raise ValidationError(f"附件大小超过上限（最大 {MAX_ATTACHMENT_BYTES // (1024 * 1024)} MB）")

    safe_name = _sanitize_filename(file_name)
    digest = hashlib.sha256(data).hexdigest()
    storage_key = f"{norm_type}/{uuid.uuid4().hex}_{safe_name}"

    full_path = get_storage_root() / storage_key
    full_path.parent.mkdir(parents=True, exist_ok=True)
    full_path.write_bytes(data)

    row = DocumentAttachment(
        entity_type=norm_type,
        entity_id=norm_id,
        file_name=safe_name,
        content_type=(content_type or "application/octet-stream")[:120],
        size_bytes=len(data),
        sha256=digest,
        storage_key=storage_key,
        description=description.strip()[:200],
        uploaded_by=uploaded_by.strip() or "system",
    )
    db.add(row)
    db.flush()
    db.refresh(row)
    return row


def list_attachments(
    db: Session, *, entity_type: str | None = None, entity_id: str | None = None
) -> list[DocumentAttachment]:
    stmt = select(DocumentAttachment)
    if entity_type is not None:
        stmt = stmt.where(DocumentAttachment.entity_type == entity_type.strip().lower())
    if entity_id is not None:
        stmt = stmt.where(DocumentAttachment.entity_id == entity_id.strip())
    stmt = stmt.order_by(DocumentAttachment.created_at.desc(), DocumentAttachment.id.desc())
    return list(db.execute(stmt).scalars().all())


def get_attachment(db: Session, attachment_id: int) -> DocumentAttachment:
    row = db.get(DocumentAttachment, attachment_id)
    if row is None:
        raise NotFoundError(f"附件 {attachment_id} 不存在")
    return row


def read_attachment_bytes(db: Session, attachment_id: int) -> tuple[DocumentAttachment, bytes]:
    row = get_attachment(db, attachment_id)
    full_path = (get_storage_root() / row.storage_key).resolve()
    root = get_storage_root().resolve()
    if root not in full_path.parents or not full_path.is_file():
        raise NotFoundError(f"附件 {attachment_id} 的底层文件已丢失")
    return row, full_path.read_bytes()


def delete_attachment(db: Session, attachment_id: int) -> None:
    row = get_attachment(db, attachment_id)
    full_path = (get_storage_root() / row.storage_key).resolve()
    root = get_storage_root().resolve()
    db.delete(row)
    db.flush()
    if root in full_path.parents and full_path.is_file():
        full_path.unlink(missing_ok=True)
