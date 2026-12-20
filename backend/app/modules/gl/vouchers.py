from __future__ import annotations

from datetime import date

from sqlalchemy import delete, func, select
from sqlalchemy.orm import Session

from app.core.primitives import (
    ConflictError,
    NotFoundError,
    ValidationError,
    normalize_code,
    normalize_currency_code,
)
from app.core.state_machine import POSTABLE_DOCUMENT_SM, DocumentStatus
from app.modules.gl.dimensions import resolve_dimension_set
from app.modules.foundation import is_reuse_on_reversal_allowed, validate_manual_no
from app.modules.gl.models import GlAccount, GlSetup, JournalVoucher, JournalVoucherLine
from app.modules.gl.schemas import (
    JournalVoucherCreate,
    JournalVoucherLineCreate,
    JournalVoucherLineUpdate,
    JournalVoucherUpdate,
)


def _next_line_no(db: Session, voucher_id: int) -> int:
    current_max = db.execute(
        select(func.max(JournalVoucherLine.line_no)).where(
            JournalVoucherLine.voucher_id == voucher_id
        )
    ).scalar_one_or_none()
    return 10000 if current_max is None else ((current_max // 10000) + 1) * 10000


def _build_line(
    db: Session,
    voucher_id: int,
    payload: JournalVoucherLineCreate,
    *,
    posting_date: date | None = None,
) -> JournalVoucherLine:
    if db.get(GlAccount, payload.account_id) is None:
        raise NotFoundError(f"科目 ID {payload.account_id} 不存在")

    line_no = payload.line_no if payload.line_no is not None else _next_line_no(db, voucher_id)
    dup_line = db.execute(
        select(JournalVoucherLine.id).where(
            JournalVoucherLine.voucher_id == voucher_id,
            JournalVoucherLine.line_no == line_no,
        )
    ).scalar_one_or_none()
    if dup_line is not None:
        raise ConflictError(f"凭证 {voucher_id} 中行号 {line_no} 已存在")

    src_ccy = (
        normalize_currency_code(payload.source_currency_code, "source_currency_code")
        if payload.source_currency_code
        else None
    )

    resolved_amount = payload.amount
    if resolved_amount is None:
        if not src_ccy or payload.source_amount is None:
            raise ValidationError("未填写本位币 amount 时，必须同时提供 source_currency_code 与 source_amount")
        from app.modules.gl.currencies import convert_amount
        from app.modules.gl.service import get_gl_setup

        setup = get_gl_setup(db)
        eff_date = posting_date
        if eff_date is None:
            v_hdr = db.get(JournalVoucher, voucher_id)
            eff_date = v_hdr.posting_date if v_hdr is not None else date.today()
        if src_ccy == setup.lcy_code:
            resolved_amount = payload.source_amount
        else:
            resolved_amount = convert_amount(
                db,
                payload.source_amount,
                src_ccy,
                setup.lcy_code,
                as_of_date=eff_date,
                rate_type="M",
                rounding_step=setup.amount_rounding_precision,
            )

    return JournalVoucherLine(
        voucher_id=voucher_id,
        line_no=line_no,
        account_id=payload.account_id,
        description=payload.description.strip(),
        amount=resolved_amount,
        correction=payload.correction,
        source_currency_code=src_ccy,
        source_amount=payload.source_amount,
        acy_amount=payload.acy_amount,
        dimension_set_id=(
            int(resolve_dimension_set(db, payload.dimensions))
            if payload.dimensions
            else payload.dimension_set_id
        ),
    )


def resolve_effective_no_series(db: Session, voucher_series: str | None) -> str | None:
    if voucher_series and voucher_series.strip():
        return normalize_code(voucher_series, "no_series_code")
    setup = db.get(GlSetup, 1)
    return setup.default_voucher_no_series if setup is not None else None


def ensure_voucher_no_available(
    db: Session,
    voucher_no: str,
    *,
    series_code: str | None,
    exclude_voucher_id: int | None = None,
) -> None:
    """
    校验业务凭证号可用性：
    - 任何活跃凭证（draft / posted）占用该号 -> 始终 409 拒绝；
    - 仅被已冲销/已作废凭证占用时：
      - 若未配置编号系列，或编号系列开启了 allow_reuse_on_reversal=True -> 允许重用；
      - 否则 -> 409 拒绝。
    """
    stmt = select(JournalVoucher.id, JournalVoucher.status).where(
        JournalVoucher.voucher_no == voucher_no
    )
    if exclude_voucher_id is not None:
        stmt = stmt.where(JournalVoucher.id != exclude_voucher_id)
    rows = db.execute(stmt).all()
    if not rows:
        return

    active_statuses = {DocumentStatus.DRAFT.value, DocumentStatus.POSTED.value}
    if any(st in active_statuses for _, st in rows):
        raise ConflictError(f"凭证号 {voucher_no} 已被有效凭证占用")

    if series_code is not None and not is_reuse_on_reversal_allowed(db, series_code):
        raise ConflictError(
            f"凭证号 {voucher_no} 已被已冲销/作废凭证使用，且编号系列 {series_code} 未开启红冲重用（allow_reuse_on_reversal=false）"
        )


def create_voucher(db: Session, payload: JournalVoucherCreate) -> JournalVoucher:
    explicit_series = (
        normalize_code(payload.no_series_code, "no_series_code")
        if payload.no_series_code and payload.no_series_code.strip()
        else None
    )
    effective_series = resolve_effective_no_series(db, explicit_series)

    voucher_no: str | None = None
    if payload.voucher_no is not None:
        if effective_series is not None and not payload.system_created:
            voucher_no = validate_manual_no(db, effective_series, payload.voucher_no)
        else:
            voucher_no = normalize_code(payload.voucher_no, "voucher_no")
        ensure_voucher_no_available(db, voucher_no, series_code=effective_series)

    # 草稿阶段不消耗 No. Series 正式序号：留空时由系统 id 标识，过账（post_voucher）时才原子发正式号
    voucher = JournalVoucher(
        voucher_no=voucher_no,
        no_series_code=explicit_series,
        posting_date=payload.posting_date,
        document_date=payload.document_date or payload.posting_date,
        document_type=payload.document_type,
        external_document_no=payload.external_document_no,
        description=payload.description.strip(),
        source_code=payload.source_code,
        reason_code=payload.reason_code,
        system_created=payload.system_created,
        is_closing_entry=payload.is_closing_entry,
        status=DocumentStatus.DRAFT.value,
        created_by=payload.created_by,
    )
    db.add(voucher)
    db.flush()

    for line_in in payload.lines:
        line = _build_line(db, voucher.id, line_in)
        db.add(line)
        db.flush()

    db.refresh(voucher)
    return voucher


def get_voucher(db: Session, voucher_id: int) -> JournalVoucher:
    voucher = db.get(JournalVoucher, voucher_id)
    if voucher is None:
        raise NotFoundError(f"记账凭证 {voucher_id} 不存在")
    return voucher


def list_vouchers(
    db: Session,
    *,
    status: DocumentStatus | None = None,
    from_date: date | None = None,
    to_date: date | None = None,
) -> list[JournalVoucher]:
    stmt = select(JournalVoucher)
    if status is not None:
        stmt = stmt.where(JournalVoucher.status == status.value)
    if from_date is not None:
        stmt = stmt.where(JournalVoucher.posting_date >= from_date)
    if to_date is not None:
        stmt = stmt.where(JournalVoucher.posting_date <= to_date)
    stmt = stmt.order_by(JournalVoucher.posting_date.desc(), JournalVoucher.id.desc())
    return list(db.execute(stmt).scalars().all())


def update_voucher(
    db: Session, voucher_id: int, payload: JournalVoucherUpdate
) -> JournalVoucher:
    voucher = get_voucher(db, voucher_id)
    POSTABLE_DOCUMENT_SM.require_editable(
        DocumentStatus(voucher.status), entity_label=f"记账凭证 {voucher.voucher_no}"
    )

    data = payload.model_dump(exclude_unset=True)
    if "no_series_code" in data:
        raw_s = data["no_series_code"]
        voucher.no_series_code = (
            normalize_code(raw_s, "no_series_code") if raw_s and raw_s.strip() else None
        )
    if "voucher_no" in data:
        raw_no = data["voucher_no"]
        if raw_no is None:
            voucher.voucher_no = None
        else:
            effective_series = resolve_effective_no_series(db, voucher.no_series_code)
            norm_no = (
                validate_manual_no(db, effective_series, raw_no)
                if effective_series is not None and not voucher.system_created
                else normalize_code(raw_no, "voucher_no")
            )
            ensure_voucher_no_available(
                db, norm_no, series_code=effective_series, exclude_voucher_id=voucher.id
            )
            voucher.voucher_no = norm_no
    if "posting_date" in data and data["posting_date"] is not None:
        voucher.posting_date = data["posting_date"]
    if "document_date" in data and data["document_date"] is not None:
        voucher.document_date = data["document_date"]
    if "document_type" in data:
        voucher.document_type = data["document_type"]
    if "external_document_no" in data:
        voucher.external_document_no = data["external_document_no"]
    if "description" in data and data["description"] is not None:
        voucher.description = data["description"].strip()
    if "reason_code" in data:
        voucher.reason_code = data["reason_code"]

    if "lines" in data and payload.lines is not None:
        db.execute(
            delete(JournalVoucherLine).where(JournalVoucherLine.voucher_id == voucher.id)
        )
        db.flush()
        for line_in in payload.lines:
            line = _build_line(db, voucher.id, line_in)
            db.add(line)
            db.flush()
        db.expire(voucher, ["lines"])

    db.flush()
    db.refresh(voucher)
    return voucher


def add_voucher_line(
    db: Session, voucher_id: int, payload: JournalVoucherLineCreate
) -> JournalVoucherLine:
    voucher = get_voucher(db, voucher_id)
    POSTABLE_DOCUMENT_SM.require_editable(
        DocumentStatus(voucher.status), entity_label=f"记账凭证 {voucher.voucher_no}"
    )
    line = _build_line(db, voucher.id, payload)
    db.add(line)
    db.flush()
    db.refresh(line)
    return line


def update_voucher_line(
    db: Session, voucher_id: int, line_id: int, payload: JournalVoucherLineUpdate
) -> JournalVoucherLine:
    voucher = get_voucher(db, voucher_id)
    POSTABLE_DOCUMENT_SM.require_editable(
        DocumentStatus(voucher.status), entity_label=f"记账凭证 {voucher.voucher_no}"
    )
    line = db.execute(
        select(JournalVoucherLine).where(
            JournalVoucherLine.id == line_id,
            JournalVoucherLine.voucher_id == voucher_id,
        )
    ).scalar_one_or_none()
    if line is None:
        raise NotFoundError(f"凭证明细行 {line_id} 不存在")

    data = payload.model_dump(exclude_unset=True)
    if "line_no" in data and data["line_no"] is not None and data["line_no"] != line.line_no:
        dup_line = db.execute(
            select(JournalVoucherLine.id).where(
                JournalVoucherLine.voucher_id == voucher_id,
                JournalVoucherLine.line_no == data["line_no"],
                JournalVoucherLine.id != line.id,
            )
        ).scalar_one_or_none()
        if dup_line is not None:
            raise ConflictError(f"凭证 {voucher_id} 中行号 {data['line_no']} 已存在")
        line.line_no = data["line_no"]

    if "account_id" in data and data["account_id"] is not None:
        if db.get(GlAccount, data["account_id"]) is None:
            raise NotFoundError(f"科目 ID {data['account_id']} 不存在")
        line.account_id = data["account_id"]

    if "description" in data and data["description"] is not None:
        line.description = data["description"].strip()
    if "amount" in data and data["amount"] is not None:
        line.amount = data["amount"]
    if "correction" in data and data["correction"] is not None:
        line.correction = data["correction"]

    if "source_currency_code" in data:
        raw_ccy = data["source_currency_code"]
        line.source_currency_code = (
            normalize_currency_code(raw_ccy, "source_currency_code") if raw_ccy else None
        )
    if "source_amount" in data:
        line.source_amount = data["source_amount"]
    if "acy_amount" in data:
        line.acy_amount = data["acy_amount"]

    if "dimensions" in data:
        dims = data["dimensions"]
        if dims:
            line.dimension_set_id = int(resolve_dimension_set(db, dims))
        elif "dimension_set_id" in data:
            line.dimension_set_id = data["dimension_set_id"]
        else:
            line.dimension_set_id = None
    elif "dimension_set_id" in data:
        line.dimension_set_id = data["dimension_set_id"]

    db.flush()
    db.refresh(line)
    return line


def delete_voucher_line(db: Session, voucher_id: int, line_id: int) -> None:
    voucher = get_voucher(db, voucher_id)
    POSTABLE_DOCUMENT_SM.require_editable(
        DocumentStatus(voucher.status), entity_label=f"记账凭证 {voucher.voucher_no}"
    )
    line = db.execute(
        select(JournalVoucherLine).where(
            JournalVoucherLine.id == line_id,
            JournalVoucherLine.voucher_id == voucher_id,
        )
    ).scalar_one_or_none()
    if line is None:
        raise NotFoundError(f"凭证明细行 {line_id} 不存在")
    db.delete(line)
    db.flush()


def void_voucher(db: Session, voucher_id: int) -> JournalVoucher:
    voucher = get_voucher(db, voucher_id)
    POSTABLE_DOCUMENT_SM.require_transition(
        DocumentStatus(voucher.status),
        DocumentStatus.VOIDED,
        entity_label=f"记账凭证 {voucher.voucher_no}",
    )
    voucher.status = DocumentStatus.VOIDED.value
    db.flush()
    db.refresh(voucher)
    return voucher


def check_voucher(db: Session, voucher_id: int) -> dict:
    """
    BC Codeunit 11 Gen. Jnl.-Check Line（SetLogErrorMode）：
    一次性收集凭证的全部校验错误（不遇错即停），供前端/AI 在过账前批量展示。
    """
    from decimal import Decimal
    from app.core.primitives import RoundingPrecision
    from app.modules.gl.dimensions import validate_account_dimensions
    from app.modules.gl.posting import validate_account_for_posting, validate_posting_date
    from app.modules.gl.service import get_gl_setup

    voucher = get_voucher(db, voucher_id)
    errors: list[str] = []

    if voucher.status != DocumentStatus.DRAFT.value:
        errors.append(f"凭证当前状态为 {voucher.status}，仅草稿（draft）凭证可过账")

    setup = None
    try:
        setup = get_gl_setup(db)
    except Exception as exc:
        errors.append(str(exc))

    if setup is not None:
        try:
            validate_posting_date(setup, voucher.posting_date, db=db, is_closing_entry=False)
        except Exception as exc:
            errors.append(str(exc))

    lines = list(voucher.lines)
    active = [ln for ln in lines if ln.amount != 0 or (ln.acy_amount is not None and ln.acy_amount != 0)]
    if not active:
        errors.append("凭证没有可过账的非零金额行")

    lcy_prec = RoundingPrecision(setup.amount_rounding_precision) if setup is not None else None
    total_debit = Decimal("0")
    total_credit = Decimal("0")
    lcy_balance = Decimal("0")

    for ln in active:
        lcy_balance += ln.amount
        if ln.amount > 0:
            total_debit += ln.amount
        elif ln.amount < 0:
            total_credit += -ln.amount

        account = db.get(GlAccount, ln.account_id)
        if account is None:
            errors.append(f"第 {ln.line_no} 行：科目 ID {ln.account_id} 不存在")
            continue

        try:
            validate_account_for_posting(account, system_created=False)
        except Exception as exc:
            errors.append(f"第 {ln.line_no} 行：{exc}")

        try:
            validate_account_dimensions(db, account, ln.dimension_set_id)
        except Exception as exc:
            errors.append(f"第 {ln.line_no} 行：{exc}")

        if not ln.correction:
            if account.debit_credit == "debit" and ln.amount < 0:
                errors.append(f"第 {ln.line_no} 行：科目 {account.code} 仅允许借方过账")
            elif account.debit_credit == "credit" and ln.amount > 0:
                errors.append(f"第 {ln.line_no} 行：科目 {account.code} 仅允许贷方过账")

        if account.source_currency_code:
            if ln.source_currency_code is not None and ln.source_currency_code != account.source_currency_code:
                errors.append(
                    f"第 {ln.line_no} 行：科目 {account.code} 绑定外币 {account.source_currency_code}，"
                    f"不允许 {ln.source_currency_code}"
                )
            elif account.source_currency_posting == "same_currency" and ln.source_currency_code != account.source_currency_code:
                errors.append(
                    f"第 {ln.line_no} 行：科目 {account.code} 要求同币种过账（{account.source_currency_code}）"
                )

        if lcy_prec is not None and not lcy_prec.is_aligned(ln.amount):
            errors.append(f"第 {ln.line_no} 行：金额 {ln.amount} 不符合本位币舍入精度 {lcy_prec.step}")

    if active and lcy_balance != Decimal("0"):
        errors.append(f"借贷不平：本位币差额 = {lcy_balance}")

    return {
        "voucher_id": voucher.id,
        "voucher_no": voucher.voucher_no,
        "status": voucher.status,
        "is_valid": len(errors) == 0,
        "line_count": len(lines),
        "total_debit": total_debit,
        "total_credit": total_credit,
        "lcy_difference": lcy_balance,
        "errors": errors,
    }


def copy_voucher(
    db: Session,
    voucher_id: int,
    *,
    posting_date: date | None = None,
    document_date: date | None = None,
    description: str | None = None,
    reverse_signs: bool = False,
    no_series_code: str | None = None,
) -> JournalVoucher:
    """BC Copy G/L Register to Journal：将任意凭证（草稿/已过账/已冲销）复制为全新草稿凭证。"""
    src = get_voucher(db, voucher_id)
    sign = -1 if reverse_signs else 1
    new_lines = [
        JournalVoucherLineCreate(
            line_no=ln.line_no,
            account_id=ln.account_id,
            description=ln.description,
            amount=ln.amount * sign,
            correction=ln.correction,
            source_currency_code=ln.source_currency_code,
            source_amount=(ln.source_amount * sign) if ln.source_amount is not None else None,
            acy_amount=(ln.acy_amount * sign) if ln.acy_amount is not None else None,
            dimension_set_id=ln.dimension_set_id,
        )
        for ln in src.lines
    ]
    payload = JournalVoucherCreate(
        no_series_code=no_series_code if no_series_code is not None else src.no_series_code,
        posting_date=posting_date or src.posting_date,
        document_date=document_date or posting_date or src.document_date,
        description=(
            description
            if description is not None
            else (f"Copy of {src.voucher_no or f'#{src.id}'}: {src.description}"[:100])
        ),
        source_code=src.source_code,
        reason_code=src.reason_code,
        lines=new_lines,
    )
    return create_voucher(db, payload)
