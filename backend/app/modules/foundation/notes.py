from __future__ import annotations

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import NotFoundError, ValidationError
from app.modules.foundation.models import DocumentNote, NoteKind
from app.modules.foundation.schemas import DocumentNoteCreate, DocumentNoteUpdate


def _norm_entity_type(entity_type: str) -> str:
    cleaned = entity_type.strip().lower()
    if not cleaned:
        raise ValidationError("entity_type 不能为空")
    return cleaned


def _norm_entity_id(entity_id: str) -> str:
    cleaned = entity_id.strip()
    if not cleaned:
        raise ValidationError("entity_id 不能为空")
    return cleaned


def create_note(db: Session, payload: DocumentNoteCreate) -> DocumentNote:
    content = payload.content.strip()
    if not content:
        raise ValidationError("备注/便签内容不能为空")
    note = DocumentNote(
        entity_type=_norm_entity_type(payload.entity_type),
        entity_id=_norm_entity_id(payload.entity_id),
        kind=payload.kind.value,
        content=content,
        is_pinned=payload.is_pinned,
        author=payload.author.strip() or "system",
    )
    db.add(note)
    db.flush()
    db.refresh(note)
    return note


def list_notes(
    db: Session,
    *,
    entity_type: str | None = None,
    entity_id: str | None = None,
    kind: NoteKind | None = None,
) -> list[DocumentNote]:
    stmt = select(DocumentNote)
    if entity_type is not None:
        stmt = stmt.where(DocumentNote.entity_type == _norm_entity_type(entity_type))
    if entity_id is not None:
        stmt = stmt.where(DocumentNote.entity_id == _norm_entity_id(entity_id))
    if kind is not None:
        stmt = stmt.where(DocumentNote.kind == kind.value)
    stmt = stmt.order_by(DocumentNote.is_pinned.desc(), DocumentNote.created_at.desc(), DocumentNote.id.desc())
    return list(db.execute(stmt).scalars().all())


def get_note(db: Session, note_id: int) -> DocumentNote:
    note = db.get(DocumentNote, note_id)
    if note is None:
        raise NotFoundError(f"备注/便签 {note_id} 不存在")
    return note


def update_note(db: Session, note_id: int, payload: DocumentNoteUpdate) -> DocumentNote:
    note = get_note(db, note_id)
    data = payload.model_dump(exclude_unset=True)
    if "content" in data and data["content"] is not None:
        cleaned = data["content"].strip()
        if not cleaned:
            raise ValidationError("备注/便签内容不能为空")
        note.content = cleaned
    if "kind" in data and data["kind"] is not None:
        note.kind = data["kind"].value
    if "is_pinned" in data and data["is_pinned"] is not None:
        note.is_pinned = data["is_pinned"]
    db.flush()
    db.refresh(note)
    return note


def delete_note(db: Session, note_id: int) -> None:
    note = get_note(db, note_id)
    db.delete(note)
    db.flush()
