"""跨子账一般日记账（Composite General Journal）CRUD、批次管理与过账服务层。"""

from __future__ import annotations

from datetime import date
from decimal import Decimal
import html

from sqlalchemy import func, select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, NotFoundError, ValidationError
from app.modules.assets import resolve_fa_gl_account_id
from app.modules.bank import get_bank_account_by_code
from app.modules.gl import convert_amount, get_account, get_gl_setup, resolve_dimension_set
from app.modules.journals.models import (
    CompositeJournalHeader,
    CompositeJournalLine,
    JournalAccountType,
    JournalStatus,
)
from app.modules.journals.posting import (
    execute_composite_journal_posting,
    preview_composite_journal_posting,
    reverse_composite_journal_voucher,
)
from app.modules.journals.schemas import (
    BatchPostOut,
    CompositeJournalCopyIn,
    CompositeJournalCreate,
    CompositeJournalReverseIn,
    CompositeJournalLineCreate,
    CompositeJournalPostIn,
    CompositeJournalPostOut,
    CompositeJournalPreviewOut,
    CompositeJournalUpdate,
    PaymentBatchFromSuggestionIn,
    PaymentBatchFromSuggestionOut,
)
from app.modules.payables import SuggestVendorPaymentsIn, get_vendor_dto, suggest_vendor_payments
from app.modules.receivables import get_customer_dto


def _next_voucher_no(db: Session, ref_date: date) -> str:
    cnt = int(db.execute(select(func.count(CompositeJournalHeader.id))).scalar_one() or 0) + 1
    return f"CJ-{ref_date.strftime('%Y%m%d')}-{cnt:04d}"


def _build_lines(db: Session, lines_in: list[CompositeJournalLineCreate], *, posting_date: date) -> list[CompositeJournalLine]:
    out: list[CompositeJournalLine] = []
    for idx, ln in enumerate(lines_in):
        line_no = (idx + 1) * 10000
        gl_id: int | None = None
        sub_code: str | None = None

        if ln.account_type == JournalAccountType.GL_ACCOUNT:
            if ln.gl_account_id is None:
                raise ValidationError(f"行 #{line_no} 为总账行，必须指定 gl_account_id")
            get_account(db, ln.gl_account_id)
            gl_id = ln.gl_account_id
        elif ln.account_type == JournalAccountType.VENDOR:
            if not ln.subledger_code:
                raise ValidationError(f"行 #{line_no} 为供应商行，必须指定 subledger_code")
            sub_code = get_vendor_dto(db, ln.subledger_code).code
        elif ln.account_type == JournalAccountType.CUSTOMER:
            if not ln.subledger_code:
                raise ValidationError(f"行 #{line_no} 为客户行，必须指定 subledger_code")
            sub_code = get_customer_dto(db, ln.subledger_code).code
        elif ln.account_type == JournalAccountType.BANK_ACCOUNT:
            if not ln.subledger_code:
                raise ValidationError(f"行 #{line_no} 为银行账户行，必须指定 subledger_code")
            sub_code = get_bank_account_by_code(db, ln.subledger_code).code
        elif ln.account_type == JournalAccountType.FIXED_ASSET:
            if not ln.subledger_code:
                raise ValidationError(f"行 #{line_no} 为固定资产行，必须指定 subledger_code（资产编码）")
            fa_ptype = (ln.subledger_doc_type or "acquisition").strip().lower()
            _fa_gl_id, resolved_fa_code, resolved_book = resolve_fa_gl_account_id(
                db,
                ln.subledger_code,
                depreciation_book_code=ln.depreciation_book_code,
                fa_posting_type=fa_ptype,
            )
            sub_code = resolved_fa_code
            ln = ln.model_copy(update={"depreciation_book_code": resolved_book, "subledger_doc_type": fa_ptype})

        dim_id = int(resolve_dimension_set(db, ln.dimensions)) if ln.dimensions else None
        src_ccy = ln.source_currency_code.strip().upper() if ln.source_currency_code else None
        resolved_amt = ln.amount
        if resolved_amt is None:
            assert src_ccy is not None and ln.source_amount is not None
            setup = get_gl_setup(db)
            if src_ccy == setup.lcy_code:
                resolved_amt = Decimal(ln.source_amount)
            else:
                resolved_amt = convert_amount(
                    db,
                    Decimal(ln.source_amount),
                    src_ccy,
                    setup.lcy_code,
                    as_of_date=posting_date,
                    rate_type="M",
                    rounding_step=setup.amount_rounding_precision,
                )

        out.append(
            CompositeJournalLine(
                line_no=line_no,
                account_type=ln.account_type.value,
                gl_account_id=gl_id,
                subledger_code=sub_code,
                subledger_doc_type=ln.subledger_doc_type.strip().lower() if ln.subledger_doc_type else None,
                depreciation_book_code=ln.depreciation_book_code.strip().upper() if ln.depreciation_book_code else None,
                due_date=ln.due_date,
                applies_to_doc_no=ln.applies_to_doc_no.strip() if ln.applies_to_doc_no else None,
                description=ln.description.strip(),
                amount=resolved_amt,
                source_currency_code=src_ccy,
                source_amount=ln.source_amount,
                vat_bus_group_code=ln.vat_bus_group_code.strip().upper() if ln.vat_bus_group_code else None,
                vat_prod_group_code=ln.vat_prod_group_code.strip().upper() if ln.vat_prod_group_code else None,
                vat_direction=ln.vat_direction,
                prices_include_vat=ln.prices_include_vat,
                dimension_set_id=dim_id,
            )
        )
    return out


def list_vouchers(
    db: Session,
    *,
    batch_code: str | None = None,
    status: JournalStatus | None = None,
) -> list[CompositeJournalHeader]:
    stmt = select(CompositeJournalHeader).order_by(CompositeJournalHeader.id.desc())
    if batch_code:
        stmt = stmt.where(CompositeJournalHeader.batch_code == batch_code.strip().upper())
    if status:
        stmt = stmt.where(CompositeJournalHeader.status == status.value)
    return list(db.execute(stmt).scalars().all())


def get_voucher(db: Session, voucher_no: str) -> CompositeJournalHeader:
    row = (
        db.execute(
            select(CompositeJournalHeader).where(
                CompositeJournalHeader.voucher_no == voucher_no.strip().upper()
            )
        )
        .scalars()
        .first()
    )
    if row is None:
        raise NotFoundError(f"跨子账凭证不存在: {voucher_no}")
    return row


def create_voucher(
    db: Session,
    payload: CompositeJournalCreate,
    *,
    user_id: str,
) -> CompositeJournalHeader:
    vno = (payload.voucher_no or _next_voucher_no(db, payload.posting_date)).strip().upper()
    if db.execute(select(CompositeJournalHeader.id).where(CompositeJournalHeader.voucher_no == vno)).first():
        raise ConflictError(f"跨子账凭证号已存在: {vno}")

    if payload.auto_reverse_date and payload.auto_reverse_date <= payload.posting_date:
        raise ValidationError("自动冲回日期 auto_reverse_date 必须晚于过账日期")

    hdr = CompositeJournalHeader(
        voucher_no=vno,
        batch_code=payload.batch_code.strip().upper(),
        posting_date=payload.posting_date,
        document_date=payload.document_date or payload.posting_date,
        external_document_no=payload.external_document_no.strip(),
        description=payload.description.strip(),
        auto_reverse_date=payload.auto_reverse_date,
        auto_post_reversal=payload.auto_post_reversal,
        status=JournalStatus.DRAFT.value,
        created_by=user_id,
    )
    hdr.lines = _build_lines(db, payload.lines, posting_date=payload.posting_date)
    db.add(hdr)
    db.flush()
    db.refresh(hdr)
    return hdr


def update_voucher(
    db: Session,
    voucher_no: str,
    payload: CompositeJournalUpdate,
) -> CompositeJournalHeader:
    hdr = get_voucher(db, voucher_no)
    if hdr.status != JournalStatus.DRAFT.value:
        raise ConflictError(f"凭证 {hdr.voucher_no} 状态为 {hdr.status}，仅草稿允许修改")

    if payload.batch_code is not None:
        hdr.batch_code = payload.batch_code.strip().upper()
    if payload.posting_date is not None:
        hdr.posting_date = payload.posting_date
    if payload.document_date is not None:
        hdr.document_date = payload.document_date
    if payload.external_document_no is not None:
        hdr.external_document_no = payload.external_document_no.strip()
    if payload.description is not None:
        hdr.description = payload.description.strip()
    if payload.auto_reverse_date is not None:
        hdr.auto_reverse_date = payload.auto_reverse_date
    if payload.auto_post_reversal is not None:
        hdr.auto_post_reversal = payload.auto_post_reversal
    if payload.lines is not None:
        if len(payload.lines) < 2:
            raise ValidationError("明细行至少需要 2 行")
        hdr.lines.clear()
        db.flush()
        hdr.lines.extend(_build_lines(db, payload.lines, posting_date=hdr.posting_date))

    db.flush()
    db.refresh(hdr)
    return hdr


def void_voucher(db: Session, voucher_no: str) -> CompositeJournalHeader:
    hdr = get_voucher(db, voucher_no)
    if hdr.status != JournalStatus.DRAFT.value:
        raise ConflictError(f"凭证 {hdr.voucher_no} 状态为 {hdr.status}，仅草稿允许作废")
    hdr.status = JournalStatus.VOIDED.value
    db.flush()
    db.refresh(hdr)
    return hdr


def preview_voucher(
    db: Session,
    voucher_no: str,
    payload: CompositeJournalPostIn,
) -> CompositeJournalPreviewOut:
    hdr = get_voucher(db, voucher_no)
    return preview_composite_journal_posting(db, hdr, payload)


def post_voucher(
    db: Session,
    voucher_no: str,
    payload: CompositeJournalPostIn,
    *,
    user_id: str,
) -> CompositeJournalPostOut:
    hdr = get_voucher(db, voucher_no)
    return execute_composite_journal_posting(db, hdr, payload, user_id=user_id)


def post_batch(
    db: Session,
    batch_code: str,
    payload: CompositeJournalPostIn,
    *,
    user_id: str,
) -> BatchPostOut:
    bcode = batch_code.strip().upper()
    drafts = list(
        db.execute(
            select(CompositeJournalHeader)
            .where(
                CompositeJournalHeader.batch_code == bcode,
                CompositeJournalHeader.status == JournalStatus.DRAFT.value,
            )
            .order_by(CompositeJournalHeader.posting_date.asc(), CompositeJournalHeader.id.asc())
        )
        .scalars()
        .all()
    )
    if not drafts:
        raise ValidationError(f"批次 {bcode} 中没有待过账的草稿凭证")

    results: list[CompositeJournalPostOut] = []
    for hdr in drafts:
        results.append(execute_composite_journal_posting(db, hdr, payload, user_id=user_id))

    return BatchPostOut(batch_code=bcode, posted_count=len(results), results=results)


def copy_voucher(
    db: Session,
    voucher_no: str,
    payload: CompositeJournalCopyIn,
    *,
    user_id: str,
) -> CompositeJournalHeader:
    src = get_voucher(db, voucher_no)
    pdate = payload.posting_date or src.posting_date
    new_vno = (payload.voucher_no or _next_voucher_no(db, pdate)).strip().upper()
    if db.execute(select(CompositeJournalHeader.id).where(CompositeJournalHeader.voucher_no == new_vno)).first():
        raise ConflictError(f"跨子账凭证号已存在: {new_vno}")

    hdr = CompositeJournalHeader(
        voucher_no=new_vno,
        batch_code=(payload.batch_code or src.batch_code).strip().upper(),
        posting_date=pdate,
        document_date=pdate,
        external_document_no="",
        description=(payload.description if payload.description is not None else f"Copied from {src.voucher_no}").strip(),
        status=JournalStatus.DRAFT.value,
        created_by=user_id,
    )
    for ln in src.lines:
        hdr.lines.append(
            CompositeJournalLine(
                line_no=ln.line_no,
                account_type=ln.account_type,
                gl_account_id=ln.gl_account_id,
                subledger_code=ln.subledger_code,
                subledger_doc_type=ln.subledger_doc_type,
                depreciation_book_code=ln.depreciation_book_code,
                due_date=ln.due_date,
                applies_to_doc_no=None,
                description=ln.description,
                amount=ln.amount,
                source_currency_code=ln.source_currency_code,
                source_amount=ln.source_amount,
                vat_bus_group_code=ln.vat_bus_group_code,
                vat_prod_group_code=ln.vat_prod_group_code,
                vat_direction=ln.vat_direction,
                prices_include_vat=ln.prices_include_vat,
                dimension_set_id=ln.dimension_set_id,
            )
        )
    db.add(hdr)
    db.flush()
    db.refresh(hdr)
    return hdr


def reverse_voucher(
    db: Session,
    voucher_no: str,
    payload: CompositeJournalReverseIn,
    *,
    user_id: str,
) -> CompositeJournalPostOut:
    hdr = get_voucher(db, voucher_no)
    return reverse_composite_journal_voucher(db, hdr, payload, user_id=user_id)


def render_voucher_export_html(db: Session, voucher_no: str) -> str:
    hdr = get_voucher(db, voucher_no)
    rows_html = []
    tot_dr = Decimal("0")
    tot_cr = Decimal("0")
    for ln in hdr.lines:
        amt = Decimal(ln.amount)
        dr = amt if amt > 0 else Decimal("0")
        cr = -amt if amt < 0 else Decimal("0")
        tot_dr += dr
        tot_cr += cr
        target_label = f"{ln.account_type}: {ln.subledger_code or ln.gl_account_id}"
        fx_info = f" ({ln.source_currency_code} {ln.source_amount})" if ln.source_currency_code else ""
        rows_html.append(
            f"<tr><td>{ln.line_no}</td><td>{html.escape(target_label)}</td>"
            f"<td>{html.escape(ln.description + fx_info)}</td>"
            f"<td style='text-align:right'>{dr:.2f}</td>"
            f"<td style='text-align:right'>{cr:.2f}</td></tr>"
        )
    return (
        "<!DOCTYPE html><html lang='zh-CN'><head><meta charset='utf-8'/>"
        f"<title>记账凭证 {html.escape(hdr.voucher_no)}</title>"
        "<style>body{font-family:sans-serif;font-size:13px;color:#1f2937;padding:20px;}"
        "table{width:100%;border-collapse:collapse;margin-top:12px;}"
        "th,td{border:1px solid #374151;padding:6px 8px;}th{background:#f3f4f6;text-align:left;}</style></head><body>"
        f"<h2>记账凭证 · {html.escape(hdr.voucher_no)}</h2>"
        f"<p><strong>批次：</strong>{html.escape(hdr.batch_code)} | "
        f"<strong>过账日期：</strong>{hdr.posting_date} | "
        f"<strong>状态：</strong>{html.escape(hdr.status)} | "
        f"<strong>总账事务号：</strong>{hdr.gl_transaction_no or '-'}</p>"
        f"<p><strong>摘要：</strong>{html.escape(hdr.description)}</p>"
        "<table><thead><tr><th>行号</th><th>科目 / 子账</th><th>摘要</th><th>借方</th><th>贷方</th></tr></thead>"
        f"<tbody>{''.join(rows_html)}"
        f"<tr><td colspan='3'><strong>合计</strong></td>"
        f"<td style='text-align:right'><strong>{tot_dr:.2f}</strong></td>"
        f"<td style='text-align:right'><strong>{tot_cr:.2f}</strong></td></tr>"
        "</tbody></table></body></html>"
    )


def create_payment_batch_from_suggestion(
    db: Session,
    payload: PaymentBatchFromSuggestionIn,
    *,
    user_id: str,
) -> PaymentBatchFromSuggestionOut:
    """L5 编排：调用 payables.suggest_vendor_payments 生成付款建议，并在 journals 中批量生成
    `vendor` + `bank_account` 复合付款凭证（支持草稿复核或一键过账，彻底替代 AP 越权直付银行）。
    """
    bref = get_bank_account_by_code(db, payload.bank_account_code)
    suggestion = suggest_vendor_payments(
        db,
        SuggestVendorPaymentsIn(
            last_payment_date=payload.last_payment_date,
            vendor_code=payload.vendor_code,
            max_total_lcy=payload.max_total_lcy,
            net_vendor_credits=payload.net_vendor_credits,
        ),
    )
    if not suggestion.vendors:
        raise ValidationError("按当前付款建议条件未找到待付的供应商开放发票")

    bcode = payload.batch_code.strip().upper()
    voucher_nos: list[str] = []
    post_results: list[CompositeJournalPostOut] = []
    total_paid = Decimal("0")

    for v_sug in suggestion.vendors:
        v_lines: list[CompositeJournalLineCreate] = []
        v_total = Decimal("0")
        for item in v_sug.lines:
            amt = Decimal(item.suggested_pay_lcy)
            if amt <= 0:
                continue
            v_total += amt
            v_lines.append(
                CompositeJournalLineCreate(
                    account_type=JournalAccountType.VENDOR,
                    subledger_code=v_sug.vendor_code,
                    subledger_doc_type="payment",
                    applies_to_doc_no=item.document_no,
                    description=f"Vendor Payment {v_sug.vendor_code} ({item.document_no})",
                    amount=amt,
                )
            )
        if v_total <= 0 or not v_lines:
            continue
        v_lines.append(
            CompositeJournalLineCreate(
                account_type=JournalAccountType.BANK_ACCOUNT,
                subledger_code=bref.code,
                description=f"Bank Disbursement {bref.code} -> {v_sug.vendor_code}",
                amount=-v_total,
            )
        )
        desc = f"Vendor Payment {v_sug.vendor_code} ({len(v_lines) - 1} inv)"
        hdr = create_voucher(
            db,
            CompositeJournalCreate(
                batch_code=bcode,
                posting_date=payload.posting_date,
                document_date=payload.posting_date,
                external_document_no=v_sug.lines[0].document_no if len(v_sug.lines) == 1 else "",
                description=desc,
                lines=v_lines,
            ),
            user_id=user_id,
        )
        voucher_nos.append(hdr.voucher_no)
        total_paid += v_total
        if payload.auto_post:
            post_results.append(
                execute_composite_journal_posting(
                    db,
                    hdr,
                    CompositeJournalPostIn(posting_date=payload.posting_date),
                    user_id=user_id,
                )
            )

    return PaymentBatchFromSuggestionOut(
        batch_code=bcode,
        bank_account_code=bref.code,
        voucher_count=len(voucher_nos),
        total_payment_lcy=total_paid,
        voucher_nos=voucher_nos,
        auto_posted=payload.auto_post,
        posted_count=len(post_results),
        post_results=post_results,
    )
