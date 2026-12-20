from __future__ import annotations

from dataclasses import dataclass
from io import BytesIO
import csv
import io
import json
from typing import Any

from jinja2 import TemplateError
from jinja2.sandbox import SandboxedEnvironment
from openpyxl import Workbook
from openpyxl.styles import Alignment, Border, Font, PatternFill, Side
from openpyxl.utils import get_column_letter
from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, NotFoundError, ValidationError, normalize_code
from app.modules.foundation.company import get_company_info
from app.modules.foundation.models import NoteKind, ReportTemplate, TemplateFormat
from app.modules.foundation.notes import list_notes
from app.modules.foundation.schemas import (
    ReportTemplateCreate,
    ReportTemplateUpdate,
    TemplateDataContractOut,
)


@dataclass(frozen=True)
class DocTemplateContract:
    """业务模块向基础模板引擎注册的数据契约与参考模板（单向注册，零循环依赖）。"""

    doc_type: str
    label: str
    description: str
    variables_schema: dict[str, Any]
    sample_data: dict[str, Any]
    default_print_code: str
    default_print_name: str
    default_print_html: str
    default_print_orientation: str = "portrait"
    default_xlsx_code: str = ""
    default_xlsx_name: str = ""
    default_xlsx_spec: dict[str, Any] | None = None


_CONTRACTS: dict[str, DocTemplateContract] = {}

_SANDBOX_ENV = SandboxedEnvironment(autoescape=True)


def register_doc_contract(contract: DocTemplateContract) -> None:
    """供各业务模块在启动时单向注册单据字段契约与可选参考模板。"""
    key = contract.doc_type.strip().lower()
    _CONTRACTS[key] = contract


def list_doc_contracts(doc_type: str | None = None) -> list[TemplateDataContractOut]:
    items = list(_CONTRACTS.values())
    if doc_type is not None:
        key = doc_type.strip().lower()
        items = [c for c in items if c.doc_type == key]
    return [
        TemplateDataContractOut(
            doc_type=c.doc_type,
            label=c.label,
            description=c.description,
            variables_schema=c.variables_schema,
            sample_data=c.sample_data,
        )
        for c in sorted(items, key=lambda x: x.doc_type)
    ]


def get_doc_contract(doc_type: str) -> DocTemplateContract:
    key = doc_type.strip().lower()
    contract = _CONTRACTS.get(key)
    if contract is None:
        raise NotFoundError(f"单据类型 {key} 未注册模板数据契约")
    return contract


# --- Template Body Validation ---


def _validate_template_body(output_format: str, body: str) -> None:
    if not body or not body.strip():
        raise ValidationError("模板正文 template_body 不能为空")
    if output_format == TemplateFormat.PRINT.value:
        try:
            _SANDBOX_ENV.parse(body)
        except TemplateError as exc:
            raise ValidationError(f"打印模板 Jinja2 语法错误: {exc}") from exc
    elif output_format == TemplateFormat.XLSX.value:
        try:
            spec = json.loads(body)
        except json.JSONDecodeError as exc:
            raise ValidationError(f"Excel 模板必须是合法 JSON 格式: {exc}") from exc
        if not isinstance(spec, dict):
            raise ValidationError("Excel 模板顶层必须是 JSON 对象")
        cols = spec.get("columns")
        if not isinstance(cols, list) or not cols:
            raise ValidationError("Excel 模板必须包含非空的 columns 列配置数组")
        for idx, col in enumerate(cols):
            if not isinstance(col, dict) or not col.get("field") or not col.get("label"):
                raise ValidationError(f"Excel 模板第 {idx + 1} 列必须包含 field 和 label")


def _clear_other_defaults(
    db: Session, *, doc_type: str, output_format: str, exclude_code: str | None = None
) -> None:
    stmt = select(ReportTemplate).where(
        ReportTemplate.doc_type == doc_type,
        ReportTemplate.output_format == output_format,
        ReportTemplate.is_default.is_(True),
    )
    if exclude_code is not None:
        stmt = stmt.where(ReportTemplate.code != exclude_code)
    for row in db.execute(stmt).scalars().all():
        row.is_default = False


# --- CRUD (所有模板完全自由：可改、可删，无系统锁) ---


def create_template(db: Session, payload: ReportTemplateCreate) -> ReportTemplate:
    code = normalize_code(payload.code, "code")
    if db.get(ReportTemplate, code) is not None:
        raise ConflictError(f"模板编码 {code} 已存在")

    doc_type = payload.doc_type.strip().lower()
    if not doc_type:
        raise ValidationError("doc_type 不能为空")

    fmt = payload.output_format.value
    _validate_template_body(fmt, payload.template_body)

    if payload.is_default:
        _clear_other_defaults(db, doc_type=doc_type, output_format=fmt)

    row = ReportTemplate(
        code=code,
        name=payload.name.strip(),
        doc_type=doc_type,
        output_format=fmt,
        is_default=payload.is_default,
        page_size=payload.page_size.strip(),
        orientation=payload.orientation.value,
        template_body=payload.template_body,
        blocked=payload.blocked,
    )
    db.add(row)
    db.flush()
    db.refresh(row)
    return row


def list_templates(
    db: Session,
    *,
    doc_type: str | None = None,
    output_format: TemplateFormat | None = None,
    include_blocked: bool = True,
) -> list[ReportTemplate]:
    stmt = select(ReportTemplate)
    if doc_type is not None:
        stmt = stmt.where(ReportTemplate.doc_type == doc_type.strip().lower())
    if output_format is not None:
        stmt = stmt.where(ReportTemplate.output_format == output_format.value)
    if not include_blocked:
        stmt = stmt.where(ReportTemplate.blocked.is_(False))
    stmt = stmt.order_by(
        ReportTemplate.doc_type.asc(),
        ReportTemplate.output_format.asc(),
        ReportTemplate.is_default.desc(),
        ReportTemplate.code.asc(),
    )
    return list(db.execute(stmt).scalars().all())


def get_template(db: Session, code: str) -> ReportTemplate:
    norm = normalize_code(code, "template_code")
    row = db.get(ReportTemplate, norm)
    if row is None:
        raise NotFoundError(f"模板 {norm} 不存在")
    return row


def update_template(db: Session, code: str, payload: ReportTemplateUpdate) -> ReportTemplate:
    row = get_template(db, code)
    data = payload.model_dump(exclude_unset=True)
    if "name" in data and data["name"] is not None:
        row.name = data["name"].strip()
    if "page_size" in data and data["page_size"] is not None:
        row.page_size = data["page_size"].strip()
    if "orientation" in data and data["orientation"] is not None:
        row.orientation = data["orientation"].value
    if "template_body" in data and data["template_body"] is not None:
        _validate_template_body(row.output_format, data["template_body"])
        row.template_body = data["template_body"]
    if "blocked" in data and data["blocked"] is not None:
        row.blocked = data["blocked"]
    if "is_default" in data and data["is_default"] is not None:
        if data["is_default"]:
            _clear_other_defaults(
                db, doc_type=row.doc_type, output_format=row.output_format, exclude_code=row.code
            )
        row.is_default = data["is_default"]
    db.flush()
    db.refresh(row)
    return row


def delete_template(db: Session, code: str) -> None:
    """所有模板均可直接删除（无系统锁）；删光后对应单据将无法打印/导出直到重新配置。"""
    row = get_template(db, code)
    db.delete(row)
    db.flush()


def clone_template(
    db: Session, source_code: str, *, new_code: str, new_name: str | None = None
) -> ReportTemplate:
    src = get_template(db, source_code)
    norm_new = normalize_code(new_code, "new_code")
    if db.get(ReportTemplate, norm_new) is not None:
        raise ConflictError(f"目标模板编码 {norm_new} 已存在")
    clone = ReportTemplate(
        code=norm_new,
        name=(new_name or f"{src.name} (副本)").strip(),
        doc_type=src.doc_type,
        output_format=src.output_format,
        is_default=False,
        page_size=src.page_size,
        orientation=src.orientation,
        template_body=src.template_body,
        blocked=False,
    )
    db.add(clone)
    db.flush()
    db.refresh(clone)
    return clone


def seed_default_templates(db: Session, *, doc_type: str | None = None) -> list[ReportTemplate]:
    """可选一键导入/恢复缺失的参考模板（不会覆盖用户已修改的同名模板）。"""
    created: list[ReportTemplate] = []
    targets = list(_CONTRACTS.values())
    if doc_type is not None:
        key = doc_type.strip().lower()
        targets = [c for c in targets if c.doc_type == key]

    for c in targets:
        if c.default_print_code and db.get(ReportTemplate, c.default_print_code) is None:
            has_default = (
                db.execute(
                    select(ReportTemplate.code).where(
                        ReportTemplate.doc_type == c.doc_type,
                        ReportTemplate.output_format == TemplateFormat.PRINT.value,
                        ReportTemplate.is_default.is_(True),
                    )
                ).first()
                is not None
            )
            row = ReportTemplate(
                code=c.default_print_code,
                name=c.default_print_name,
                doc_type=c.doc_type,
                output_format=TemplateFormat.PRINT.value,
                is_default=not has_default,
                page_size="A4",
                orientation=c.default_print_orientation,
                template_body=c.default_print_html,
                blocked=False,
            )
            db.add(row)
            created.append(row)

        if c.default_xlsx_code and c.default_xlsx_spec and db.get(ReportTemplate, c.default_xlsx_code) is None:
            has_default = (
                db.execute(
                    select(ReportTemplate.code).where(
                        ReportTemplate.doc_type == c.doc_type,
                        ReportTemplate.output_format == TemplateFormat.XLSX.value,
                        ReportTemplate.is_default.is_(True),
                    )
                ).first()
                is not None
            )
            row = ReportTemplate(
                code=c.default_xlsx_code,
                name=c.default_xlsx_name,
                doc_type=c.doc_type,
                output_format=TemplateFormat.XLSX.value,
                is_default=not has_default,
                page_size="A4",
                orientation="landscape",
                template_body=json.dumps(c.default_xlsx_spec, ensure_ascii=False, indent=2),
                blocked=False,
            )
            db.add(row)
            created.append(row)

    db.flush()
    for r in created:
        db.refresh(r)
    return created


# --- Dual Render Engines (Sandboxed HTML/PDF + Declarative Excel JSON) ---


def _company_dict(db: Session) -> dict[str, Any]:
    info = get_company_info(db)
    return {
        "legal_name": info.legal_name,
        "display_name": info.display_name or info.legal_name,
        "tax_id": info.tax_id,
        "registration_no": info.registration_no,
        "address": info.address,
        "city": info.city,
        "country_code": info.country_code,
        "phone": info.phone,
        "email": info.email,
        "website": info.website,
        "bank_name": info.bank_name,
        "bank_account_no": info.bank_account_no,
        "iban_or_swift": info.iban_or_swift,
    }


def _page_css(page_size: str, orientation: str) -> str:
    if page_size == "240x140":
        size_rule = "240mm 140mm"
    else:
        size_rule = f"{page_size} {orientation}"
    return f"<style>@page {{ size: {size_rule}; margin: 12mm; }}</style>"


def _render_print_html(
    *,
    template_body: str,
    page_size: str,
    orientation: str,
    company_data: dict[str, Any],
    doc_data: dict[str, Any],
    comments: list[dict[str, Any]],
) -> str:
    try:
        tpl = _SANDBOX_ENV.from_string(template_body)
        rendered = tpl.render(company=company_data, doc=doc_data, comments=comments)
    except TemplateError as exc:
        raise ValidationError(f"打印模板渲染失败: {exc}") from exc

    page_style = _page_css(page_size, orientation)
    if "</head>" in rendered.lower():
        idx = rendered.lower().index("</head>")
        return rendered[:idx] + page_style + rendered[idx:]
    return page_style + rendered


def _html_to_pdf_bytes(html_str: str) -> bytes:
    from weasyprint import HTML

    return bytes(HTML(string=html_str).write_pdf())


def _extract_nested(obj: Any, path: str) -> Any:
    curr = obj
    for part in path.split("."):
        if isinstance(curr, dict):
            curr = curr.get(part)
        else:
            return None
    return curr


def _coerce_excel_value(val: Any, number_format: str | None) -> Any:
    if val is None:
        return None
    if number_format and isinstance(val, str):
        try:
            return float(val)
        except ValueError:
            return val
    return val


def _render_xlsx_bytes(
    *,
    template_body: str,
    company_data: dict[str, Any],
    doc_data: dict[str, Any],
) -> bytes:
    _validate_template_body(TemplateFormat.XLSX.value, template_body)
    spec: dict[str, Any] = json.loads(template_body)

    wb = Workbook()
    ws = wb.active
    ws.title = str(spec.get("sheet_name", "Export"))[:31]

    columns: list[dict[str, Any]] = spec["columns"]
    col_count = len(columns)
    cur_row = 1

    # 1. 公司抬头与报表标题
    if spec.get("show_company_header", True) and company_data.get("display_name"):
        ws.cell(row=cur_row, column=1, value=company_data["display_name"]).font = Font(
            bold=True, size=13
        )
        if col_count > 1:
            ws.merge_cells(start_row=cur_row, start_column=1, end_row=cur_row, end_column=col_count)
        cur_row += 1

    title_tpl = str(spec.get("title", "")).strip()
    if title_tpl:
        title_text = _SANDBOX_ENV.from_string(title_tpl).render(company=company_data, doc=doc_data)
        ws.cell(row=cur_row, column=1, value=title_text).font = Font(bold=True, size=12)
        if col_count > 1:
            ws.merge_cells(start_row=cur_row, start_column=1, end_row=cur_row, end_column=col_count)
        cur_row += 1

    # 2. 表头元信息行（如单号、过账日期、期间）
    header_fields = spec.get("header_fields") or []
    for hf in header_fields:
        lbl = str(hf.get("label", ""))
        val = _extract_nested(doc_data, str(hf.get("field", "")))
        ws.cell(row=cur_row, column=1, value=lbl).font = Font(bold=True, size=10)
        ws.cell(row=cur_row, column=2, value="" if val is None else str(val)).font = Font(size=10)
        cur_row += 1

    if cur_row > 1:
        cur_row += 1  # 空一行再起数据表

    # 3. 数据表头
    header_row = cur_row
    header_fill = PatternFill(start_color="1F4E78", end_color="1F4E78", fill_type="solid")
    header_font = Font(bold=True, color="FFFFFF", size=10)
    thin = Side(border_style="thin", color="D9D9D9")
    border = Border(left=thin, right=thin, top=thin, bottom=thin)

    for col_idx, col in enumerate(columns, start=1):
        cell = ws.cell(row=header_row, column=col_idx, value=str(col["label"]))
        cell.font = header_font
        cell.fill = header_fill
        cell.alignment = Alignment(horizontal=col.get("align", "left"), vertical="center")
        cell.border = border
        width = col.get("width", 16)
        ws.column_dimensions[get_column_letter(col_idx)].width = float(width)

    if spec.get("freeze_panes", True):
        ws.freeze_panes = f"A{header_row + 1}"

    # 4. 明细行
    rows_field = str(spec.get("rows_field", "rows"))
    rows_data = _extract_nested(doc_data, rows_field)
    if not isinstance(rows_data, list):
        rows_data = []

    data_start_row = header_row + 1
    cur_row = data_start_row
    for item in rows_data:
        for col_idx, col in enumerate(columns, start=1):
            raw_val = _extract_nested(item, str(col["field"]))
            num_fmt = col.get("number_format")
            val = _coerce_excel_value(raw_val, num_fmt)
            cell = ws.cell(row=cur_row, column=col_idx, value=val)
            cell.border = border
            cell.alignment = Alignment(horizontal=col.get("align", "left"), vertical="center")
            if num_fmt:
                cell.number_format = str(num_fmt)
        cur_row += 1

    # 5. 合计行（真 Excel SUM 公式）
    if spec.get("show_totals", True) and rows_data and any(c.get("sum") for c in columns):
        total_row = cur_row
        total_fill = PatternFill(start_color="F2F4F8", end_color="F2F4F8", fill_type="solid")
        total_font = Font(bold=True, size=10)
        for col_idx, col in enumerate(columns, start=1):
            cell = ws.cell(row=total_row, column=col_idx)
            cell.fill = total_fill
            cell.font = total_font
            cell.border = border
            if col_idx == 1 and not col.get("sum"):
                cell.value = str(spec.get("total_label", "合计"))
            elif col.get("sum"):
                col_letter = get_column_letter(col_idx)
                cell.value = f"=SUM({col_letter}{data_start_row}:{col_letter}{total_row - 1})"
                cell.alignment = Alignment(horizontal=col.get("align", "right"), vertical="center")
                if col.get("number_format"):
                    cell.number_format = str(col["number_format"])

    buf = BytesIO()
    wb.save(buf)
    return buf.getvalue()


def _resolve_active_template(
    db: Session, *, doc_type: str, output_format: TemplateFormat, template_code: str | None
) -> ReportTemplate:
    norm_type = doc_type.strip().lower()
    if template_code is not None:
        tpl = get_template(db, template_code)
        if tpl.doc_type != norm_type:
            raise ValidationError(
                f"模板 {tpl.code} 归属单据类型 {tpl.doc_type}，不能用于 {norm_type}"
            )
        if tpl.output_format != output_format.value:
            raise ValidationError(
                f"模板 {tpl.code} 为 {tpl.output_format} 格式，不能用于 {output_format.value} 输出"
            )
        if tpl.blocked:
            raise ValidationError(f"模板 {tpl.code} 已被停用，无法打印或导出")
        return tpl

    tpl = db.execute(
        select(ReportTemplate)
        .where(
            ReportTemplate.doc_type == norm_type,
            ReportTemplate.output_format == output_format.value,
            ReportTemplate.is_default.is_(True),
            ReportTemplate.blocked.is_(False),
        )
        .limit(1)
    ).scalar_one_or_none()

    if tpl is None and norm_type in _CONTRACTS:
        any_exists = db.execute(
            select(ReportTemplate.code).where(ReportTemplate.doc_type == norm_type).limit(1)
        ).scalar_one_or_none()
        if any_exists is None:
            seed_default_templates(db, doc_type=norm_type)
            tpl = db.execute(
                select(ReportTemplate)
                .where(
                    ReportTemplate.doc_type == norm_type,
                    ReportTemplate.output_format == output_format.value,
                    ReportTemplate.is_default.is_(True),
                    ReportTemplate.blocked.is_(False),
                )
                .limit(1)
            ).scalar_one_or_none()

    if tpl is None:
        raise ValidationError(
            f"单据类型 {norm_type} 未配置可用的 {output_format.value} 默认模板，请先在模板管理中新增或启用模板"
        )
    return tpl


def render_document(
    db: Session,
    *,
    doc_type: str,
    target: str,
    data: dict[str, Any],
    entity_id: str | None = None,
    template_code: str | None = None,
) -> tuple[bytes, str, str]:
    """
    公开渲染契约：供各业务模块把纯数据字典渲染为可打印 HTML / PDF / Excel。
    返回 (content_bytes, media_type, file_extension)。
    """
    norm_target = target.strip().lower()
    if norm_target not in ("html", "pdf", "xlsx", "csv"):
        raise ValidationError("format 仅支持 html、pdf、xlsx、csv")

    output_format = TemplateFormat.XLSX if norm_target in ("xlsx", "csv") else TemplateFormat.PRINT
    tpl = _resolve_active_template(
        db, doc_type=doc_type, output_format=output_format, template_code=template_code
    )
    company_data = _company_dict(db)

    if norm_target == "xlsx":
        raw = _render_xlsx_bytes(
            template_body=tpl.template_body,
            company_data=company_data,
            doc_data=data,
        )
        return (
            raw,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "xlsx",
        )

    if norm_target == "csv":
        spec = json.loads(tpl.template_body)
        rows_key = str(spec.get("rows_field") or spec.get("rows_key") or "rows")
        columns = spec.get("columns") or []
        buf = io.StringIO()
        writer = csv.writer(buf)
        writer.writerow([str(c.get("label") or c.get("header") or c.get("field") or "") for c in columns])
        for row in data.get(rows_key) or []:
            writer.writerow([
                "" if row.get(str(c.get("field") or "")) is None else str(row.get(str(c.get("field") or "")))
                for c in columns
            ])
        return ("\ufeff" + buf.getvalue()).encode("utf-8"), "text/csv; charset=utf-8", "csv"

    comments: list[dict[str, Any]] = []
    if entity_id is not None:
        rows = list_notes(
            db, entity_type=doc_type, entity_id=str(entity_id), kind=NoteKind.COMMENT
        )
        comments = [
            {"author": r.author, "content": r.content, "created_at": r.created_at.isoformat()}
            for r in rows
        ]

    html_str = _render_print_html(
        template_body=tpl.template_body,
        page_size=tpl.page_size,
        orientation=tpl.orientation,
        company_data=company_data,
        doc_data=data,
        comments=comments,
    )
    if norm_target == "html":
        return html_str.encode("utf-8"), "text/html; charset=utf-8", "html"
    return _html_to_pdf_bytes(html_str), "application/pdf", "pdf"


def preview_draft(
    db: Session,
    *,
    doc_type: str,
    target: str,
    template_body: str,
    page_size: str = "A4",
    orientation: str = "portrait",
    sample_data: dict[str, Any] | None = None,
) -> tuple[bytes, str, str]:
    """面向 AI 生成与前端编辑器的草稿预览：不落库直接校验并渲染。"""
    norm_target = target.strip().lower()
    if norm_target not in ("html", "pdf", "xlsx"):
        raise ValidationError("target 仅支持 html、pdf、xlsx")

    data = sample_data if sample_data is not None else get_doc_contract(doc_type).sample_data
    company_data = _company_dict(db)

    if norm_target == "xlsx":
        raw = _render_xlsx_bytes(
            template_body=template_body, company_data=company_data, doc_data=data
        )
        return (
            raw,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "xlsx",
        )

    _validate_template_body(TemplateFormat.PRINT.value, template_body)
    html_str = _render_print_html(
        template_body=template_body,
        page_size=page_size,
        orientation=orientation,
        company_data=company_data,
        doc_data=data,
        comments=[],
    )
    if norm_target == "html":
        return html_str.encode("utf-8"), "text/html; charset=utf-8", "html"
    return _html_to_pdf_bytes(html_str), "application/pdf", "pdf"
