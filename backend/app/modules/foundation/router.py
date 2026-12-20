from __future__ import annotations

from datetime import date
from urllib.parse import quote

from fastapi import APIRouter, Depends, File, Form, Query, Response, UploadFile, status
from sqlalchemy.orm import Session

from app.infra.auth import Permission, require_permission
from app.infra.db import get_db
from app.modules.foundation import attachments, audit, company, notes, service, templates, uom
from app.modules.foundation.models import NoteKind, TemplateFormat
from app.modules.foundation.schemas import (
    ChangeLogEntryOut,
    CompanyInfoOut,
    CompanyInfoUpsert,
    DocumentAttachmentOut,
    DocumentNoteCreate,
    DocumentNoteOut,
    DocumentNoteUpdate,
    NoSeriesCreate,
    NoSeriesOut,
    NoSeriesPreviewOut,
    NoSeriesUpdate,
    ReasonCodeCreate,
    ReasonCodeOut,
    ReasonCodeUpdate,
    SourceCodeCreate,
    SourceCodeOut,
    ReportTemplateCloneRequest,
    ReportTemplateCreate,
    ReportTemplateOut,
    ReportTemplateUpdate,
    SourceCodeUpdate,
    TemplateDataContractOut,
    TemplateDraftPreviewRequest,
    UomCategoryCreate,
    UomCategoryOut,
    UomCategoryUpdate,
    UomConvertOut,
    UomConvertRequest,
    UomCreate,
    UomOut,
    UomSeedOut,
    UomUpdate,
)

router = APIRouter(prefix="/api/v1")


# --- 1. No. Series (统一编号管理：仅配置、安全删除与只读预览，不对外开放直接发号) ---


@router.post("/no-series", response_model=NoSeriesOut, status_code=status.HTTP_201_CREATED, tags=["No. Series"], dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))])
def create_no_series(payload: NoSeriesCreate, db: Session = Depends(get_db)) -> NoSeriesOut:
    return service.create_no_series(db, payload)


@router.get("/no-series", response_model=list[NoSeriesOut], tags=["No. Series"], dependencies=[Depends(require_permission(Permission.GL_READ))])
def list_no_series(
    doc_type: str | None = None,
    include_blocked: bool = True,
    db: Session = Depends(get_db),
) -> list[NoSeriesOut]:
    return service.list_no_series(db, doc_type=doc_type, include_blocked=include_blocked)


@router.get("/no-series/{code}", response_model=NoSeriesOut, tags=["No. Series"], dependencies=[Depends(require_permission(Permission.GL_READ))])
def get_no_series(code: str, db: Session = Depends(get_db)) -> NoSeriesOut:
    return service.get_no_series_detail(db, code)


@router.patch("/no-series/{code}", response_model=NoSeriesOut, tags=["No. Series"], dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))])
def update_no_series(
    code: str, payload: NoSeriesUpdate, db: Session = Depends(get_db)
) -> NoSeriesOut:
    return service.update_no_series(db, code, payload)


@router.delete("/no-series/{code}", status_code=status.HTTP_204_NO_CONTENT, tags=["No. Series"], dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))])
def delete_no_series(code: str, db: Session = Depends(get_db)) -> Response:
    service.delete_no_series(db, code)
    return Response(status_code=status.HTTP_204_NO_CONTENT)


@router.get("/no-series/{code}/preview", response_model=NoSeriesPreviewOut, tags=["No. Series"], dependencies=[Depends(require_permission(Permission.GL_READ))])
def preview_next_no(
    code: str, doc_date: date | None = None, db: Session = Depends(get_db)
) -> NoSeriesPreviewOut:
    effective = doc_date or date.today()
    num = service.preview_next_no(db, code, doc_date=effective)
    return NoSeriesPreviewOut(series_code=code.strip().upper(), doc_date=effective, number=num)


# --- 2. Company Information (公司主体资料) ---


@router.get("/company", response_model=CompanyInfoOut, tags=["Company"], dependencies=[Depends(require_permission(Permission.GL_READ))])
def get_company(db: Session = Depends(get_db)) -> CompanyInfoOut:
    return CompanyInfoOut.model_validate(company.get_company_info(db))


@router.put("/company", response_model=CompanyInfoOut, tags=["Company"], dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))])
def upsert_company(payload: CompanyInfoUpsert, db: Session = Depends(get_db)) -> CompanyInfoOut:
    return CompanyInfoOut.model_validate(company.upsert_company_info(db, payload))


# --- 3. Notes & Comments (跨模块单据备注与内部便签) ---


@router.post("/notes", response_model=DocumentNoteOut, status_code=status.HTTP_201_CREATED, tags=["Notes & Comments"], dependencies=[Depends(require_permission(Permission.NOTES_WRITE))])
def create_note(payload: DocumentNoteCreate, db: Session = Depends(get_db)) -> DocumentNoteOut:
    return DocumentNoteOut.model_validate(notes.create_note(db, payload))


@router.get("/notes", response_model=list[DocumentNoteOut], tags=["Notes & Comments"], dependencies=[Depends(require_permission(Permission.GL_READ))])
def list_notes(
    entity_type: str | None = None,
    entity_id: str | None = None,
    kind: NoteKind | None = None,
    db: Session = Depends(get_db),
) -> list[DocumentNoteOut]:
    rows = notes.list_notes(db, entity_type=entity_type, entity_id=entity_id, kind=kind)
    return [DocumentNoteOut.model_validate(r) for r in rows]


@router.patch("/notes/{note_id}", response_model=DocumentNoteOut, tags=["Notes & Comments"], dependencies=[Depends(require_permission(Permission.NOTES_WRITE))])
def update_note(
    note_id: int, payload: DocumentNoteUpdate, db: Session = Depends(get_db)
) -> DocumentNoteOut:
    return DocumentNoteOut.model_validate(notes.update_note(db, note_id, payload))


@router.delete("/notes/{note_id}", status_code=status.HTTP_204_NO_CONTENT, tags=["Notes & Comments"], dependencies=[Depends(require_permission(Permission.NOTES_WRITE))])
def delete_note(note_id: int, db: Session = Depends(get_db)) -> Response:
    notes.delete_note(db, note_id)
    return Response(status_code=status.HTTP_204_NO_CONTENT)


# --- 4. Attachments (跨模块单据附件中心) ---


@router.post("/attachments",
    response_model=DocumentAttachmentOut,
    status_code=status.HTTP_201_CREATED,
    tags=["Attachments"],
 dependencies=[Depends(require_permission(Permission.ATTACHMENTS_WRITE))])
async def upload_attachment(
    entity_type: str = Form(...),
    entity_id: str = Form(...),
    description: str = Form(default=""),
    uploaded_by: str = Form(default="system"),
    file: UploadFile = File(...),
    db: Session = Depends(get_db),
) -> DocumentAttachmentOut:
    data = await file.read()
    row = attachments.upload_attachment(
        db,
        entity_type=entity_type,
        entity_id=entity_id,
        file_name=file.filename or "unnamed.bin",
        content_type=file.content_type or "application/octet-stream",
        data=data,
        description=description,
        uploaded_by=uploaded_by,
    )
    return DocumentAttachmentOut.model_validate(row)


@router.get("/attachments", response_model=list[DocumentAttachmentOut], tags=["Attachments"], dependencies=[Depends(require_permission(Permission.GL_READ))])
def list_attachments(
    entity_type: str | None = None,
    entity_id: str | None = None,
    db: Session = Depends(get_db),
) -> list[DocumentAttachmentOut]:
    rows = attachments.list_attachments(db, entity_type=entity_type, entity_id=entity_id)
    return [DocumentAttachmentOut.model_validate(r) for r in rows]


@router.get("/attachments/{attachment_id}", response_model=DocumentAttachmentOut, tags=["Attachments"], dependencies=[Depends(require_permission(Permission.GL_READ))])
def get_attachment(attachment_id: int, db: Session = Depends(get_db)) -> DocumentAttachmentOut:
    return DocumentAttachmentOut.model_validate(attachments.get_attachment(db, attachment_id))


@router.get("/attachments/{attachment_id}/download", tags=["Attachments"], dependencies=[Depends(require_permission(Permission.GL_READ))])
def download_attachment(attachment_id: int, db: Session = Depends(get_db)) -> Response:
    row, data = attachments.read_attachment_bytes(db, attachment_id)
    encoded_name = quote(row.file_name)
    return Response(
        content=data,
        media_type=row.content_type,
        headers={
            "Content-Disposition": f"attachment; filename*=UTF-8''{encoded_name}",
            "X-Content-SHA256": row.sha256,
        },
    )


@router.delete("/attachments/{attachment_id}", status_code=status.HTTP_204_NO_CONTENT, tags=["Attachments"], dependencies=[Depends(require_permission(Permission.ATTACHMENTS_WRITE))])
def delete_attachment(attachment_id: int, db: Session = Depends(get_db)) -> Response:
    attachments.delete_attachment(db, attachment_id)
    return Response(status_code=status.HTTP_204_NO_CONTENT)


# --- 5. Audit Codes (来源代码与原因代码字典) ---


@router.post("/audit-codes/sources",
    response_model=SourceCodeOut,
    status_code=status.HTTP_201_CREATED,
    tags=["Audit Codes"],
 dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))])
def create_source_code(payload: SourceCodeCreate, db: Session = Depends(get_db)) -> SourceCodeOut:
    return SourceCodeOut.model_validate(audit.create_source_code(db, payload))


@router.get("/audit-codes/sources", response_model=list[SourceCodeOut], tags=["Audit Codes"], dependencies=[Depends(require_permission(Permission.GL_READ))])
def list_source_codes(db: Session = Depends(get_db)) -> list[SourceCodeOut]:
    return [SourceCodeOut.model_validate(r) for r in audit.list_source_codes(db)]


@router.patch("/audit-codes/sources/{code}", response_model=SourceCodeOut, tags=["Audit Codes"], dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))])
def update_source_code(
    code: str, payload: SourceCodeUpdate, db: Session = Depends(get_db)
) -> SourceCodeOut:
    return SourceCodeOut.model_validate(audit.update_source_code(db, code, payload))


@router.delete("/audit-codes/sources/{code}", status_code=status.HTTP_204_NO_CONTENT, tags=["Audit Codes"], dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))])
def delete_source_code(code: str, db: Session = Depends(get_db)) -> Response:
    audit.delete_source_code(db, code)
    return Response(status_code=status.HTTP_204_NO_CONTENT)


@router.post("/audit-codes/reasons",
    response_model=ReasonCodeOut,
    status_code=status.HTTP_201_CREATED,
    tags=["Audit Codes"],
 dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))])
def create_reason_code(payload: ReasonCodeCreate, db: Session = Depends(get_db)) -> ReasonCodeOut:
    return ReasonCodeOut.model_validate(audit.create_reason_code(db, payload))


@router.get("/audit-codes/reasons", response_model=list[ReasonCodeOut], tags=["Audit Codes"], dependencies=[Depends(require_permission(Permission.GL_READ))])
def list_reason_codes(
    include_blocked: bool = True, db: Session = Depends(get_db)
) -> list[ReasonCodeOut]:
    rows = audit.list_reason_codes(db, include_blocked=include_blocked)
    return [ReasonCodeOut.model_validate(r) for r in rows]


@router.patch("/audit-codes/reasons/{code}", response_model=ReasonCodeOut, tags=["Audit Codes"], dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))])
def update_reason_code(
    code: str, payload: ReasonCodeUpdate, db: Session = Depends(get_db)
) -> ReasonCodeOut:
    return ReasonCodeOut.model_validate(audit.update_reason_code(db, code, payload))


@router.delete("/audit-codes/reasons/{code}", status_code=status.HTTP_204_NO_CONTENT, tags=["Audit Codes"], dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))])
def delete_reason_code(code: str, db: Session = Depends(get_db)) -> Response:
    audit.delete_reason_code(db, code)
    return Response(status_code=status.HTTP_204_NO_CONTENT)


# --- 6. Change Log (只读审计变更日志：严禁对外写入/修改/删除) ---


@router.get("/change-log", response_model=list[ChangeLogEntryOut], tags=["Change Log"], dependencies=[Depends(require_permission(Permission.AUDIT_READ))])
def list_change_logs(
    entity_type: str | None = None,
    entity_id: str | None = None,
    action: str | None = None,
    actor: str | None = None,
    limit: int = Query(default=100, ge=1, le=500),
    db: Session = Depends(get_db),
) -> list[ChangeLogEntryOut]:
    rows = audit.list_change_logs(
        db,
        entity_type=entity_type,
        entity_id=entity_id,
        action=action,
        actor=actor,
        limit=limit,
    )
    return [ChangeLogEntryOut.model_validate(r) for r in rows]


# --- 7. Print & Excel Templates (全自由可改可删 + AI 数据契约 + 草稿实时预览) ---


@router.get("/templates/data-contracts", response_model=list[TemplateDataContractOut], tags=["Templates"], dependencies=[Depends(require_permission(Permission.TEMPLATE_READ))])
def list_template_data_contracts(doc_type: str | None = None) -> list[TemplateDataContractOut]:
    return templates.list_doc_contracts(doc_type=doc_type)


@router.post("/templates/seed-defaults", response_model=list[ReportTemplateOut], tags=["Templates"], dependencies=[Depends(require_permission(Permission.TEMPLATE_WRITE))])
def seed_default_templates(
    doc_type: str | None = None, db: Session = Depends(get_db)
) -> list[ReportTemplateOut]:
    rows = templates.seed_default_templates(db, doc_type=doc_type)
    return [ReportTemplateOut.model_validate(r) for r in rows]


@router.post("/templates/preview-draft", tags=["Templates"], dependencies=[Depends(require_permission(Permission.TEMPLATE_READ))])
def preview_template_draft(
    payload: TemplateDraftPreviewRequest, db: Session = Depends(get_db)
) -> Response:
    raw, media_type, ext = templates.preview_draft(
        db,
        doc_type=payload.doc_type,
        target=payload.target,
        template_body=payload.template_body,
        page_size=payload.page_size,
        orientation=payload.orientation.value,
        sample_data=payload.sample_data,
    )
    headers = {}
    if ext != "html":
        headers["Content-Disposition"] = f'attachment; filename="draft_preview.{ext}"'
    return Response(content=raw, media_type=media_type, headers=headers)


@router.post("/templates", response_model=ReportTemplateOut, status_code=status.HTTP_201_CREATED, tags=["Templates"], dependencies=[Depends(require_permission(Permission.TEMPLATE_WRITE))])
def create_template(
    payload: ReportTemplateCreate, db: Session = Depends(get_db)
) -> ReportTemplateOut:
    return ReportTemplateOut.model_validate(templates.create_template(db, payload))


@router.get("/templates", response_model=list[ReportTemplateOut], tags=["Templates"], dependencies=[Depends(require_permission(Permission.TEMPLATE_READ))])
def list_templates(
    doc_type: str | None = None,
    output_format: TemplateFormat | None = None,
    include_blocked: bool = True,
    db: Session = Depends(get_db),
) -> list[ReportTemplateOut]:
    rows = templates.list_templates(
        db, doc_type=doc_type, output_format=output_format, include_blocked=include_blocked
    )
    return [ReportTemplateOut.model_validate(r) for r in rows]


@router.get("/templates/{code}", response_model=ReportTemplateOut, tags=["Templates"], dependencies=[Depends(require_permission(Permission.TEMPLATE_READ))])
def get_template(code: str, db: Session = Depends(get_db)) -> ReportTemplateOut:
    return ReportTemplateOut.model_validate(templates.get_template(db, code))


@router.patch("/templates/{code}", response_model=ReportTemplateOut, tags=["Templates"], dependencies=[Depends(require_permission(Permission.TEMPLATE_WRITE))])
def update_template(
    code: str, payload: ReportTemplateUpdate, db: Session = Depends(get_db)
) -> ReportTemplateOut:
    return ReportTemplateOut.model_validate(templates.update_template(db, code, payload))


@router.delete("/templates/{code}", status_code=status.HTTP_204_NO_CONTENT, tags=["Templates"], dependencies=[Depends(require_permission(Permission.TEMPLATE_WRITE))])
def delete_template(code: str, db: Session = Depends(get_db)) -> Response:
    templates.delete_template(db, code)
    return Response(status_code=status.HTTP_204_NO_CONTENT)


@router.post("/templates/{code}/clone", response_model=ReportTemplateOut, status_code=status.HTTP_201_CREATED, tags=["Templates"], dependencies=[Depends(require_permission(Permission.TEMPLATE_WRITE))])
def clone_template(
    code: str, payload: ReportTemplateCloneRequest, db: Session = Depends(get_db)
) -> ReportTemplateOut:
    return ReportTemplateOut.model_validate(
        templates.clone_template(db, code, new_code=payload.new_code, new_name=payload.new_name)
    )


# --- 6. Units of Measure (全局计量单位与换算) ---


@router.post(
    "/uoms/seed",
    response_model=UomSeedOut,
    tags=["Units of Measure"],
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def seed_uoms_endpoint(db: Session = Depends(get_db)) -> UomSeedOut:
    return uom.seed_default_uoms(db)


@router.post(
    "/uoms/convert",
    response_model=UomConvertOut,
    tags=["Units of Measure"],
    dependencies=[Depends(require_permission(Permission.GL_READ))],
)
def convert_uom_endpoint(
    payload: UomConvertRequest,
    db: Session = Depends(get_db),
) -> UomConvertOut:
    return uom.convert_uom_qty(
        db,
        qty=payload.qty,
        from_uom_code=payload.from_uom_code,
        to_uom_code=payload.to_uom_code,
        round_result=payload.round_result,
    )


@router.get(
    "/uom-categories",
    response_model=list[UomCategoryOut],
    tags=["Units of Measure"],
    dependencies=[Depends(require_permission(Permission.GL_READ))],
)
def list_uom_categories_endpoint(db: Session = Depends(get_db)) -> list[UomCategoryOut]:
    return [UomCategoryOut.model_validate(r) for r in uom.list_categories(db)]


@router.post(
    "/uom-categories",
    response_model=UomCategoryOut,
    status_code=status.HTTP_201_CREATED,
    tags=["Units of Measure"],
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def create_uom_category_endpoint(
    payload: UomCategoryCreate,
    db: Session = Depends(get_db),
) -> UomCategoryOut:
    return UomCategoryOut.model_validate(uom.create_category(db, payload))


@router.patch(
    "/uom-categories/{code}",
    response_model=UomCategoryOut,
    tags=["Units of Measure"],
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def update_uom_category_endpoint(
    code: str,
    payload: UomCategoryUpdate,
    db: Session = Depends(get_db),
) -> UomCategoryOut:
    return UomCategoryOut.model_validate(uom.update_category(db, code, payload))


@router.delete(
    "/uom-categories/{code}",
    status_code=status.HTTP_204_NO_CONTENT,
    tags=["Units of Measure"],
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def delete_uom_category_endpoint(code: str, db: Session = Depends(get_db)) -> Response:
    uom.delete_category(db, code)
    return Response(status_code=status.HTTP_204_NO_CONTENT)


@router.get(
    "/uoms",
    response_model=list[UomOut],
    tags=["Units of Measure"],
    dependencies=[Depends(require_permission(Permission.GL_READ))],
)
def list_uoms_endpoint(
    category_code: str | None = Query(default=None),
    active_only: bool = Query(default=False),
    q: str | None = Query(default=None),
    db: Session = Depends(get_db),
) -> list[UomOut]:
    return [
        UomOut.model_validate(r)
        for r in uom.list_uoms(db, category_code=category_code, active_only=active_only, q=q)
    ]


@router.get(
    "/uoms/{code}",
    response_model=UomOut,
    tags=["Units of Measure"],
    dependencies=[Depends(require_permission(Permission.GL_READ))],
)
def get_uom_endpoint(code: str, db: Session = Depends(get_db)) -> UomOut:
    return UomOut.model_validate(uom.get_uom(db, code))


@router.post(
    "/uoms",
    response_model=UomOut,
    status_code=status.HTTP_201_CREATED,
    tags=["Units of Measure"],
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def create_uom_endpoint(
    payload: UomCreate,
    db: Session = Depends(get_db),
) -> UomOut:
    return UomOut.model_validate(uom.create_uom(db, payload))


@router.patch(
    "/uoms/{code}",
    response_model=UomOut,
    tags=["Units of Measure"],
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def update_uom_endpoint(
    code: str,
    payload: UomUpdate,
    db: Session = Depends(get_db),
) -> UomOut:
    return UomOut.model_validate(uom.update_uom(db, code, payload))


@router.delete(
    "/uoms/{code}",
    status_code=status.HTTP_204_NO_CONTENT,
    tags=["Units of Measure"],
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def delete_uom_endpoint(code: str, db: Session = Depends(get_db)) -> Response:
    uom.delete_uom(db, code)
    return Response(status_code=status.HTTP_204_NO_CONTENT)


# --- 8. 全账套备份与恢复（Gzip + SHA-256 便携式快照） ---

from fastapi import Request

from app.modules.foundation import backup as backup_svc
from app.modules.foundation.backup import (
    BackupCreateIn,
    BackupMetaOut,
    BackupRestoreIn,
    BackupRestoreOut,
)


@router.get("/backups", response_model=list[BackupMetaOut])
def list_backups_endpoint(
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_SETTINGS)),
) -> list[BackupMetaOut]:
    return backup_svc.list_backups()


@router.post("/backups", response_model=BackupMetaOut, status_code=status.HTTP_201_CREATED)
def create_backup_endpoint(
    payload: BackupCreateIn | None = None,
    user: CurrentUser = Depends(require_permission(Permission.BOOK_SETTINGS)),
    db: Session = Depends(get_db),
) -> BackupMetaOut:
    req = payload or BackupCreateIn()
    return backup_svc.create_backup(
        db,
        created_by=user.effective_actor(),
        note=req.note,
        backup_id=req.backup_id,
    )


@router.get("/backups/{backup_id}/download")
def download_backup_endpoint(
    backup_id: str,
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_SETTINGS)),
) -> Response:
    filename, raw = backup_svc.read_backup_bytes(backup_id)
    return Response(
        content=raw,
        media_type="application/gzip",
        headers={"Content-Disposition": f'attachment; filename="{filename}"'},
    )


@router.post("/backups/{backup_id}/restore", response_model=BackupRestoreOut)
def restore_backup_endpoint(
    backup_id: str,
    payload: BackupRestoreIn | None = None,
    user: CurrentUser = Depends(require_permission(Permission.BOOK_SETTINGS)),
    db: Session = Depends(get_db),
) -> BackupRestoreOut:
    req = payload or BackupRestoreIn()
    return backup_svc.restore_backup(
        db,
        backup_id,
        actor=user.effective_actor(),
        create_safety_backup=req.create_safety_backup,
    )


@router.post("/backups/restore-upload", response_model=BackupRestoreOut)
async def restore_uploaded_backup_endpoint(
    request: Request,
    create_safety_backup: bool = Query(default=True),
    user: CurrentUser = Depends(require_permission(Permission.BOOK_SETTINGS)),
    db: Session = Depends(get_db),
) -> BackupRestoreOut:
    raw = await request.body()
    return backup_svc.restore_from_bytes(
        db,
        raw,
        actor=user.effective_actor(),
        create_safety_backup=create_safety_backup,
    )


@router.delete("/backups/{backup_id}", status_code=status.HTTP_204_NO_CONTENT)
def delete_backup_endpoint(
    backup_id: str,
    _user: CurrentUser = Depends(require_permission(Permission.BOOK_SETTINGS)),
) -> Response:
    backup_svc.delete_backup(backup_id)
    return Response(status_code=status.HTTP_204_NO_CONTENT)
