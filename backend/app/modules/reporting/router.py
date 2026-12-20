from __future__ import annotations

from datetime import date
from typing import Any

from fastapi import APIRouter, Depends, Query, Response
from sqlalchemy.orm import Session

from app.infra.auth import Permission, require_permission
from app.infra.db import get_db
from app.modules.foundation import render_document
from app.modules.gl import get_account, get_gl_setup, iter_account_ledger_batches_sql, query_account_balances_sql
from app.core.dataset_query import DatasetQuery, parse_filters_json
from app.modules.reporting import cogs_split, datasets, engine
from app.modules.reporting.pagination import (
    DEFAULT_PAGE_SIZE,
    MAX_PAGE_SIZE,
    MAX_PDF_ROWS,
    assert_pdf_row_limit,
    build_streaming_xlsx_bytes,
    stream_csv_response,
)
from app.modules.reporting.schemas import (
    AccountLedgerPagedOut,
    EvaluatedReportOut,
    ReportDefinitionCloneRequest,
    ReportDefinitionCreate,
    ReportDefinitionOut,
    ReportDefinitionUpdate,
    TrialBalancePagedOut,
)

router = APIRouter(prefix="/api/v1/reports", tags=["Reporting (Read-Only L5)"])


# ==============================================================================
# 1. 两个极简硬编码底层查数底座（试算平衡表 + 科目明细账）：统一分页 + 流式导出
# ==============================================================================


@router.get(
    "/trial-balance",
    response_model=TrialBalancePagedOut,
    dependencies=[Depends(require_permission(Permission.REPORTS_READ))],
)
def get_trial_balance_endpoint(
    from_date: date,
    to_date: date,
    include_zero: bool = False,
    exclude_closing_entries: bool = True,
    dimension_code: str | None = None,
    dimension_value_code: str | None = None,
    currency_view: str = Query(default="lcy", pattern="^(lcy|acy)$"),
    page: int = Query(default=1, ge=1),
    page_size: int = Query(default=DEFAULT_PAGE_SIZE, ge=1, le=MAX_PAGE_SIZE),
    db: Session = Depends(get_db),
) -> TrialBalancePagedOut:
    return engine.get_trial_balance_paged(
        db,
        from_date=from_date,
        to_date=to_date,
        include_zero=include_zero,
        exclude_closing_entries=exclude_closing_entries,
        dimension_code=dimension_code,
        dimension_value_code=dimension_value_code,
        currency_view=currency_view,  # type: ignore[arg-type]
        page=page,
        page_size=page_size,
    )


@router.get(
    "/trial-balance/export",
    dependencies=[Depends(require_permission(Permission.REPORTS_READ))],
)
def export_trial_balance_endpoint(
    from_date: date,
    to_date: date,
    include_zero: bool = False,
    exclude_closing_entries: bool = True,
    dimension_code: str | None = None,
    dimension_value_code: str | None = None,
    currency_view: str = Query(default="lcy", pattern="^(lcy|acy)$"),
    format: str = Query(default="xlsx", pattern="^(html|pdf|xlsx|csv)$"),
    template_code: str | None = None,
    db: Session = Depends(get_db),
) -> Response:
    raw_rows = query_account_balances_sql(
        db,
        from_date=from_date,
        to_date=to_date,
        exclude_closing_entries=exclude_closing_entries,
        dimension_code=dimension_code,
        dimension_value_code=dimension_value_code,
        currency_view=currency_view,  # type: ignore[arg-type]
    )
    rows = [
        r
        for r in raw_rows
        if include_zero
        or not (
            r.opening_balance == 0
            and r.period_debit == 0
            and r.period_credit == 0
            and r.closing_balance == 0
        )
    ]
    setup = get_gl_setup(db)
    ccy = setup.additional_reporting_ccy if currency_view == "acy" else setup.lcy_code

    if format == "csv":
        return stream_csv_response(
            headers=["科目代码", "科目名称", "大类", "期初余额", "本期借方", "本期贷方", "期末余额"],
            row_iter=(
                [
                    r.account_code,
                    r.account_name,
                    r.account_category,
                    str(r.opening_balance),
                    str(r.period_debit),
                    str(r.period_credit),
                    str(r.closing_balance),
                ]
                for r in rows
            ),
            filename=f"trial_balance_{from_date}_{to_date}.csv",
        )

    if format in ("html", "pdf"):
        assert_pdf_row_limit(len(rows))

    doc_data = {
        "from_date": from_date.isoformat(),
        "to_date": to_date.isoformat(),
        "currency_view": currency_view,
        "currency_code": ccy or setup.lcy_code,
        "rows": [
            {
                "account_code": r.account_code,
                "account_name": r.account_name,
                "opening_balance": str(r.opening_balance),
                "period_debit": str(r.period_debit),
                "period_credit": str(r.period_credit),
                "closing_balance": str(r.closing_balance),
            }
            for r in rows
        ],
    }
    raw, media_type, ext = render_document(
        db, doc_type="trial_balance", target=format, data=doc_data, template_code=template_code
    )
    fname = f"trial_balance_{from_date}_{to_date}.{ext}"
    headers = {} if ext == "html" else {"Content-Disposition": f'attachment; filename="{fname}"'}
    return Response(content=raw, media_type=media_type, headers=headers)


@router.get(
    "/account-ledger/{account_id}",
    response_model=AccountLedgerPagedOut,
    dependencies=[Depends(require_permission(Permission.REPORTS_READ))],
)
def get_account_ledger_endpoint(
    account_id: int,
    from_date: date,
    to_date: date,
    currency_view: str = Query(default="lcy", pattern="^(lcy|acy)$"),
    page: int = Query(default=1, ge=1),
    page_size: int = Query(default=DEFAULT_PAGE_SIZE, ge=1, le=MAX_PAGE_SIZE),
    cursor: str | None = None,
    db: Session = Depends(get_db),
) -> AccountLedgerPagedOut:
    return engine.get_account_ledger_paged(
        db,
        account_id=account_id,
        from_date=from_date,
        to_date=to_date,
        currency_view=currency_view,  # type: ignore[arg-type]
        page=page,
        page_size=page_size,
        cursor=cursor,
    )


@router.get(
    "/account-ledger/{account_id}/export",
    dependencies=[Depends(require_permission(Permission.REPORTS_READ))],
)
def export_account_ledger_endpoint(
    account_id: int,
    from_date: date,
    to_date: date,
    currency_view: str = Query(default="lcy", pattern="^(lcy|acy)$"),
    format: str = Query(default="xlsx", pattern="^(html|pdf|xlsx|csv)$"),
    template_code: str | None = None,
    max_pdf_rows: int = Query(default=MAX_PDF_ROWS, ge=1, le=20000),
    db: Session = Depends(get_db),
) -> Response:
    acc = get_account(db, account_id)
    setup = get_gl_setup(db)
    ccy = setup.additional_reporting_ccy if currency_view == "acy" else setup.lcy_code

    if format == "csv":
        return stream_csv_response(
            headers=["分录号", "过账日期", "凭证号", "摘要", "借方", "贷方", "滚动余额", "原币", "原币金额"],
            row_iter=(
                [
                    it.entry_no,
                    it.posting_date.isoformat(),
                    it.document_no or "",
                    it.description,
                    str(it.debit_amount),
                    str(it.credit_amount),
                    str(it.running_balance),
                    it.source_currency_code or "",
                    "" if it.source_amount is None else str(it.source_amount),
                ]
                for it in iter_account_ledger_batches_sql(
                    db,
                    account_id=account_id,
                    from_date=from_date,
                    to_date=to_date,
                    currency_view=currency_view,  # type: ignore[arg-type]
                )
            ),
            filename=f"account_ledger_{acc.code}_{from_date}_{to_date}.csv",
        )

    if format == "xlsx" and not template_code:
        raw_xlsx = build_streaming_xlsx_bytes(
            sheet_name=f"Ledger {acc.code}",
            title=f"科目明细账 {acc.code} {acc.name} ({from_date} ~ {to_date} / {ccy})",
            headers=["分录号", "过账日期", "凭证号", "摘要", "借方", "贷方", "滚动余额"],
            row_iter=(
                [
                    it.entry_no,
                    it.posting_date.isoformat(),
                    it.document_no or "",
                    it.description,
                    float(it.debit_amount),
                    float(it.credit_amount),
                    float(it.running_balance),
                ]
                for it in iter_account_ledger_batches_sql(
                    db,
                    account_id=account_id,
                    from_date=from_date,
                    to_date=to_date,
                    currency_view=currency_view,  # type: ignore[arg-type]
                )
            ),
        )
        return Response(
            content=raw_xlsx,
            media_type="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            headers={
                "Content-Disposition": f'attachment; filename="account_ledger_{acc.code}_{from_date}_{to_date}.xlsx"'
            },
        )

    # HTML / PDF 打印：先检查全量条数并触发熔断保护
    first_page = engine.get_account_ledger_paged(
        db,
        account_id=account_id,
        from_date=from_date,
        to_date=to_date,
        currency_view=currency_view,  # type: ignore[arg-type]
        page=1,
        page_size=1,
    )
    assert_pdf_row_limit(first_page.page_info.total, max_rows=max_pdf_rows)

    all_entries = [
        {
            "posting_date": it.posting_date.isoformat(),
            "document_no": it.document_no or "",
            "description": it.description,
            "source_currency_code": it.source_currency_code,
            "source_amount": "" if it.source_amount is None else str(it.source_amount),
            "debit_amount": str(it.debit_amount),
            "credit_amount": str(it.credit_amount),
            "running_balance": str(it.running_balance),
        }
        for it in iter_account_ledger_batches_sql(
            db,
            account_id=account_id,
            from_date=from_date,
            to_date=to_date,
            currency_view=currency_view,  # type: ignore[arg-type]
        )
    ]
    doc_data = {
        "account_code": acc.code,
        "account_name": acc.name,
        "period_range": f"{from_date} ~ {to_date}",
        "currency_code": ccy or setup.lcy_code,
        "opening_balance": first_page.summary["opening_balance"],
        "period_debit": first_page.summary["period_debit"],
        "period_credit": first_page.summary["period_credit"],
        "closing_balance": first_page.summary["closing_balance"],
        "entries": all_entries,
    }
    raw, media_type, ext = render_document(
        db, doc_type="account_ledger", target=format, data=doc_data, template_code=template_code
    )
    fname = f"account_ledger_{acc.code}_{from_date}_{to_date}.{ext}"
    headers = {} if ext == "html" else {"Content-Disposition": f'attachment; filename="{fname}"'}
    return Response(content=raw, media_type=media_type, headers=headers)


# ==============================================================================
# 2. 预定义 & 可自定义报表定义管理（STD-BS / STD-IS / STD-CF + 任意自定义报表）
# ==============================================================================


@router.get(
    "/definitions",
    response_model=list[ReportDefinitionOut],
    dependencies=[Depends(require_permission(Permission.REPORTS_READ))],
)
def list_definitions_endpoint(
    category: str | None = None, db: Session = Depends(get_db)
) -> list[ReportDefinitionOut]:
    return engine.list_report_definitions(db, category=category)


@router.get(
    "/definitions/{code}",
    response_model=ReportDefinitionOut,
    dependencies=[Depends(require_permission(Permission.REPORTS_READ))],
)
def get_definition_endpoint(code: str, db: Session = Depends(get_db)) -> ReportDefinitionOut:
    return engine.get_report_definition(db, code)


@router.post(
    "/definitions",
    response_model=ReportDefinitionOut,
    dependencies=[Depends(require_permission(Permission.TEMPLATE_WRITE))],
)
def create_definition_endpoint(
    payload: ReportDefinitionCreate, db: Session = Depends(get_db)
) -> ReportDefinitionOut:
    return engine.create_report_definition(db, payload)


@router.put(
    "/definitions/{code}",
    response_model=ReportDefinitionOut,
    dependencies=[Depends(require_permission(Permission.TEMPLATE_WRITE))],
)
def update_definition_endpoint(
    code: str, payload: ReportDefinitionUpdate, db: Session = Depends(get_db)
) -> ReportDefinitionOut:
    return engine.update_report_definition(db, code, payload)


@router.post(
    "/definitions/{code}/clone",
    response_model=ReportDefinitionOut,
    dependencies=[Depends(require_permission(Permission.TEMPLATE_WRITE))],
)
def clone_definition_endpoint(
    code: str, payload: ReportDefinitionCloneRequest, db: Session = Depends(get_db)
) -> ReportDefinitionOut:
    return engine.clone_report_definition(db, code, payload)


@router.delete(
    "/definitions/{code}",
    dependencies=[Depends(require_permission(Permission.TEMPLATE_WRITE))],
)
def delete_definition_endpoint(code: str, db: Session = Depends(get_db)) -> dict[str, str]:
    engine.delete_report_definition(db, code)
    return {"status": "deleted", "code": code}


# ==============================================================================
# 3. 统一运行与四格式导出任意预定义/自定义报表（STD-BS / STD-IS / STD-CF / Custom）
# ==============================================================================


@router.get(
    "/run/{code}",
    response_model=EvaluatedReportOut,
    dependencies=[Depends(require_permission(Permission.REPORTS_READ))],
)
def run_report_endpoint(
    code: str,
    from_date: date | None = None,
    to_date: date | None = None,
    as_of_date: date | None = None,
    include_zero: bool = False,
    exclude_closing_entries: bool = True,
    dimension_code: str | None = None,
    dimension_value_code: str | None = None,
    currency_view: str = Query(default="lcy", pattern="^(lcy|acy)$"),
    page: int = Query(default=1, ge=1),
    page_size: int = Query(default=200, ge=1, le=MAX_PAGE_SIZE),
    db: Session = Depends(get_db),
) -> EvaluatedReportOut:
    eff_to = to_date or as_of_date or date.today()
    eff_from = from_date or date(eff_to.year, 1, 1)
    return engine.evaluate_report_definition(
        db,
        code=code,
        from_date=eff_from,
        to_date=eff_to,
        currency_view=currency_view,  # type: ignore[arg-type]
        include_zero=include_zero,
        exclude_closing_entries=exclude_closing_entries,
        dimension_code=dimension_code,
        dimension_value_code=dimension_value_code,
        page=page,
        page_size=page_size,
    )


@router.get(
    "/run/{code}/export",
    dependencies=[Depends(require_permission(Permission.REPORTS_READ))],
)
def export_report_endpoint(
    code: str,
    from_date: date | None = None,
    to_date: date | None = None,
    as_of_date: date | None = None,
    include_zero: bool = False,
    exclude_closing_entries: bool = True,
    dimension_code: str | None = None,
    dimension_value_code: str | None = None,
    currency_view: str = Query(default="lcy", pattern="^(lcy|acy)$"),
    format: str = Query(default="pdf", pattern="^(html|pdf|xlsx|csv)$"),
    template_code: str | None = None,
    db: Session = Depends(get_db),
) -> Response:
    eff_to = to_date or as_of_date or date.today()
    eff_from = from_date or date(eff_to.year, 1, 1)
    res = engine.evaluate_report_definition(
        db,
        code=code,
        from_date=eff_from,
        to_date=eff_to,
        currency_view=currency_view,  # type: ignore[arg-type]
        include_zero=include_zero,
        exclude_closing_entries=exclude_closing_entries,
        dimension_code=dimension_code,
        dimension_value_code=dimension_value_code,
        page=1,
        page_size=MAX_PAGE_SIZE,
    )
    # 若多列导出，CSV/XLSX 动态输出所有配置列
    if format == "csv":
        col_headers = ["行号", "科目代码", "项目名称"] + [c.label for c in res.columns]
        return stream_csv_response(
            headers=col_headers,
            row_iter=(
                [r.row_no, r.account_code, r.label]
                + [("" if r.row_type == "heading" else str(r.values.get(c.col_no, ""))) for c in res.columns]
                for r in res.items
            ),
            filename=f"{res.code.lower()}_{eff_from}_{eff_to}.csv",
        )

    if format == "xlsx" and not template_code:
        col_headers = ["行号", "科目代码", "项目名称"] + [c.label for c in res.columns]
        raw_xlsx = build_streaming_xlsx_bytes(
            sheet_name=res.code,
            title=f"{res.name} ({eff_from} ~ {eff_to} / {res.currency_code})",
            headers=col_headers,
            row_iter=(
                [r.row_no, r.account_code, r.label]
                + [("" if r.row_type == "heading" else float(r.values.get(c.col_no, 0))) for c in res.columns]
                for r in res.items
            ),
        )
        return Response(
            content=raw_xlsx,
            media_type="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            headers={
                "Content-Disposition": f'attachment; filename="{res.code.lower()}_{eff_from}_{eff_to}.xlsx"'
            },
        )

    assert_pdf_row_limit(res.page_info.total)
    doc_data: dict[str, Any] = {
        "code": res.code,
        "name": res.name,
        "from_date": eff_from.isoformat(),
        "to_date": eff_to.isoformat(),
        "currency_code": res.currency_code,
        "columns": [c.model_dump(mode="json") for c in res.columns],
        "rows": [r.model_dump(mode="json") for r in res.items],
    }
    raw, media_type, ext = render_document(
        db, doc_type="financial_report", target=format, data=doc_data, template_code=template_code
    )
    fname = f"{res.code.lower()}_{eff_from}_{eff_to}.{ext}"
    headers = {} if ext == "html" else {"Content-Disposition": f'attachment; filename="{fname}"'}
    return Response(content=raw, media_type=media_type, headers=headers)


# ==============================================================================
# 4. 跨模块只读数据集统一底座（任何 L2–L4 模块只需 20 行注册即获筛选/分组/分页/导出）
# ==============================================================================


@router.get(
    "/datasets",
    response_model=list[datasets.DatasetSchemaOut],
    dependencies=[Depends(require_permission(Permission.REPORTS_READ))],
)
def list_datasets_endpoint() -> list[datasets.DatasetSchemaOut]:
    return datasets.list_datasets()


@router.get(
    "/datasets/{dataset_code}",
    dependencies=[Depends(require_permission(Permission.REPORTS_READ))],
)
def query_dataset_endpoint(
    dataset_code: str,
    from_date: date | None = None,
    to_date: date | None = None,
    filters: str | None = Query(default=None, description='JSON 筛选条件，如 {"open": true}'),
    group_by: str | None = Query(default=None, description="逗号分隔的分组字段，如 customer_code,currency_code"),
    sort_by: str | None = None,
    sort_dir: str = Query(default="asc", pattern="^(asc|desc)$"),
    page: int = Query(default=1, ge=1),
    page_size: int = Query(default=DEFAULT_PAGE_SIZE, ge=1, le=MAX_PAGE_SIZE),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    q = DatasetQuery(
        from_date=from_date,
        to_date=to_date,
        filters=parse_filters_json(filters),
        group_by=[g.strip() for g in group_by.split(",") if g.strip()] if group_by else [],
        sort_by=sort_by,
        sort_dir=sort_dir,  # type: ignore[arg-type]
        page=page,
        page_size=page_size,
    )
    spec, res = datasets.run_dataset_query(db, dataset_code, q)
    return {
        "dataset_code": spec.code,
        "name": spec.name,
        "module": spec.module,
        "columns": [c.model_dump(mode="json") for c in res.columns],
        "items": res.items,
        "summary": res.summary,
        "page_info": {
            "page": res.page,
            "page_size": res.page_size,
            "total": res.total,
            "has_more": res.has_more,
            "next_cursor": None,
        },
    }


@router.get(
    "/datasets/{dataset_code}/export",
    dependencies=[Depends(require_permission(Permission.REPORTS_READ))],
)
def export_dataset_endpoint(
    dataset_code: str,
    from_date: date | None = None,
    to_date: date | None = None,
    filters: str | None = None,
    group_by: str | None = None,
    sort_by: str | None = None,
    sort_dir: str = Query(default="asc", pattern="^(asc|desc)$"),
    format: str = Query(default="xlsx", pattern="^(html|pdf|xlsx|csv)$"),
    max_pdf_rows: int = Query(default=MAX_PDF_ROWS, ge=1, le=20000),
    db: Session = Depends(get_db),
) -> Response:
    q = DatasetQuery(
        from_date=from_date,
        to_date=to_date,
        filters=parse_filters_json(filters),
        group_by=[g.strip() for g in group_by.split(",") if g.strip()] if group_by else [],
        sort_by=sort_by,
        sort_dir=sort_dir,  # type: ignore[arg-type]
        page=1,
        page_size=MAX_PAGE_SIZE,
    )
    spec, active_cols, row_iter = datasets.iter_dataset_export_rows(db, dataset_code, q)

    if format == "csv":
        return stream_csv_response(
            headers=[c.label for c in active_cols],
            row_iter=([r.get(c.field) for c in active_cols] for r in row_iter),
            filename=f"{spec.code}.csv",
        )

    if format == "xlsx":
        raw_xlsx = build_streaming_xlsx_bytes(
            sheet_name=spec.code,
            title=spec.name,
            headers=[c.label for c in active_cols],
            row_iter=(
                [
                    (float(r[c.field]) if c.data_type == "decimal" and r.get(c.field) not in (None, "") else r.get(c.field))
                    for c in active_cols
                ]
                for r in row_iter
            ),
        )
        return Response(
            content=raw_xlsx,
            media_type="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            headers={"Content-Disposition": f'attachment; filename="{spec.code}.xlsx"'},
        )

    # HTML / PDF 打印：先查全量行数做熔断保护
    _, head = datasets.run_dataset_query(db, dataset_code, q.model_copy(update={"page": 1, "page_size": 1}))
    assert_pdf_row_limit(head.total, max_rows=max_pdf_rows)
    all_rows = list(row_iter)
    doc_data = {
        "code": spec.code,
        "name": spec.name,
        "total": head.total,
        "columns": [c.model_dump(mode="json") for c in active_cols],
        "rows": all_rows,
    }
    raw, media_type, ext = render_document(
        db, doc_type="dataset_table", target=format, data=doc_data
    )
    fname = f"{spec.code}.{ext}"
    headers = {} if ext == "html" else {"Content-Disposition": f'attachment; filename="{fname}"'}
    return Response(content=raw, media_type=media_type, headers=headers)


# ==============================================================================
# 5. COGS Split 销售成本拆分与总账核对报表（对齐 Rust flows::cogs_split）
# ==============================================================================


@router.get(
    "/cogs-split",
    response_model=cogs_split.CogsSplitReportOut,
    dependencies=[Depends(require_permission(Permission.REPORTS_READ))],
)
def get_cogs_split_endpoint(
    from_date: date,
    to_date: date,
    group_by: str = Query(default="detail", pattern="^(detail|item|location|month)$"),
    item_code: str | None = None,
    location_code: str | None = None,
    include_expected: bool = True,
    page: int = Query(default=1, ge=1),
    page_size: int = Query(default=DEFAULT_PAGE_SIZE, ge=1, le=MAX_PAGE_SIZE),
    db: Session = Depends(get_db),
) -> cogs_split.CogsSplitReportOut:
    return cogs_split.get_cogs_split_report(
        db,
        from_date=from_date,
        to_date=to_date,
        group_by=group_by,  # type: ignore[arg-type]
        item_code=item_code,
        location_code=location_code,
        include_expected=include_expected,
        page=page,
        page_size=page_size,
    )


@router.get(
    "/cogs-split/export",
    dependencies=[Depends(require_permission(Permission.REPORTS_READ))],
)
def export_cogs_split_endpoint(
    from_date: date,
    to_date: date,
    group_by: str = Query(default="detail", pattern="^(detail|item|location|month)$"),
    item_code: str | None = None,
    location_code: str | None = None,
    include_expected: bool = True,
    format: str = Query(default="xlsx", pattern="^(html|pdf|xlsx|csv)$"),
    max_pdf_rows: int = Query(default=MAX_PDF_ROWS, ge=1, le=20000),
    db: Session = Depends(get_db),
) -> Response:
    rpt = cogs_split.get_cogs_split_report(
        db,
        from_date=from_date,
        to_date=to_date,
        group_by=group_by,  # type: ignore[arg-type]
        item_code=item_code,
        location_code=location_code,
        include_expected=include_expected,
        page=1,
        page_size=MAX_PAGE_SIZE,
    )
    headers = [
        "分组键",
        "物料代码",
        "物料名称",
        "仓库",
        "数量",
        "单位成本",
        "直接成本",
        "暂估成本",
        "到岸费用分摊",
        "重估/调整",
        "总销售成本",
        "已入总账成本",
    ]
    rows_out = [
        [
            r.group_key,
            r.item_code or "",
            r.item_name or "",
            r.location_code or "",
            str(r.quantity),
            "" if r.unit_cost is None else str(r.unit_cost),
            str(r.actual_direct_cogs),
            str(r.expected_cogs),
            str(r.landed_cost_cogs),
            str(r.adjustment_cogs),
            str(r.total_cogs),
            str(r.posted_to_gl_cogs),
        ]
        for r in rpt.items
    ]

    if format == "csv":
        return stream_csv_response(
            headers=headers,
            row_iter=rows_out,
            filename=f"cogs_split_{group_by}_{from_date}_{to_date}.csv",
        )
    if format == "xlsx":
        raw_xlsx = build_streaming_xlsx_bytes(
            sheet_name=f"COGS Split ({group_by})",
            title=f"销售成本拆分报表 ({from_date} ~ {to_date} / {rpt.currency_code})",
            headers=headers,
            row_iter=rows_out,
        )
        return Response(
            content=raw_xlsx,
            media_type="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            headers={
                "Content-Disposition": f'attachment; filename="cogs_split_{group_by}_{from_date}_{to_date}.xlsx"'
            },
        )

    assert_pdf_row_limit(rpt.page_info.total, max_rows=max_pdf_rows)
    cols = [{"field": f"c{i}", "label": h, "align": "right" if i >= 4 else "left"} for i, h in enumerate(headers)]
    doc_rows = [{f"c{i}": val for i, val in enumerate(row)} for row in rows_out]
    doc_data = {
        "code": f"COGS-SPLIT-{group_by.upper()}",
        "name": f"销售成本拆分与总账核对 ({from_date} ~ {to_date})",
        "total": rpt.page_info.total,
        "columns": cols,
        "rows": doc_rows,
    }
    raw, media_type, ext = render_document(db, doc_type="dataset_table", target=format, data=doc_data)
    fname = f"cogs_split_{group_by}_{from_date}_{to_date}.{ext}"
    resp_headers = {} if ext == "html" else {"Content-Disposition": f'attachment; filename="{fname}"'}
    return Response(content=raw, media_type=media_type, headers=resp_headers)
