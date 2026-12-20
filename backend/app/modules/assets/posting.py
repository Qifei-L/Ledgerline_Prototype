"""固定资产过账引擎：购置、批量折旧（SL/DB1/DDB）、减值/增值、处置损益、维修与总账 100% 勾稽。"""

from __future__ import annotations

from collections import defaultdict
from datetime import date
from decimal import Decimal, ROUND_HALF_UP

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, NotFoundError, ValidationError
from app.modules.assets.models import (
    DepreciationMethod,
    FaDepreciationBookSetup,
    FaLedgerEntry,
    FaPostingType,
    FaStatus,
)
from app.modules.assets.schemas import (
    FaAcquisitionPostIn,
    FaBookValueReportOut,
    FaBookValueRowOut,
    FaDepreciationRunIn,
    FaDepreciationRunOut,
    FaDisposalPostIn,
    FaGlTieRowOut,
    FaLedgerEntryOut,
    FaMaintenancePostIn,
    FaPostOut,
    FaWriteDownPostIn,
)
from app.modules.assets.service import (
    get_asset,
    get_depreciation_book,
    get_posting_group,
)
from app.modules.gl import (
    PostingLineInput,
    get_account,
    get_currency_rounding_precision,
    get_gl_setup,
    get_trial_balance,
    post_entries,
    resolve_dimension_set,
)


def _round_lcy(value: Decimal, step: Decimal) -> Decimal:
    sign = Decimal("-1") if value < 0 else Decimal("1")
    units = (abs(value) / step).quantize(Decimal("1"), rounding=ROUND_HALF_UP)
    res = (units * step) * sign
    return Decimal("0") if res == 0 else res


def _get_lcy_step(db: Session) -> Decimal:
    setup = get_gl_setup(db)
    return get_currency_rounding_precision(db, setup.lcy_code)


def _get_asset_book_setup(db: Session, fa_code: str, book_code: str) -> FaDepreciationBookSetup:
    row = db.execute(
        select(FaDepreciationBookSetup).where(
            FaDepreciationBookSetup.fa_code == fa_code,
            FaDepreciationBookSetup.depreciation_book_code == book_code,
        )
    ).scalars().first()
    if row is None:
        raise NotFoundError(f"固定资产 {fa_code} 尚未绑定折旧账簿 {book_code}")
    return row


def _recompute_book_value(setup: FaDepreciationBookSetup) -> Decimal:
    # accumulated_depreciation 和 write_down_amount 以负数记账（贷方/冲减）
    bv = (
        Decimal(setup.acquisition_cost)
        + Decimal(setup.accumulated_depreciation)
        + Decimal(setup.write_down_amount)
        + Decimal(setup.appreciation_amount)
    )
    setup.book_value = bv
    return bv


# ---------------------------------------------------------------------------
# 1. 固定资产购置（Acquisition）
# ---------------------------------------------------------------------------


def post_acquisition(
    db: Session,
    payload: FaAcquisitionPostIn,
    *,
    user_id: str,
    gl_buffer: list[PostingLineInput] | None = None,
) -> FaPostOut:
    asset = get_asset(db, payload.fa_code)
    if asset.status != FaStatus.ACTIVE.value:
        raise ConflictError(f"固定资产 {asset.code} 状态为 {asset.status}，禁止购置入账")

    book = get_depreciation_book(db, payload.depreciation_book_code)
    ab = _get_asset_book_setup(db, asset.code, book.code)
    pg = get_posting_group(db, asset.fa_posting_group_code)

    lcy_step = _get_lcy_step(db)
    amt = _round_lcy(Decimal(payload.amount), lcy_step)
    dim_set_id = resolve_dimension_set(db, payload.dimensions) if payload.dimensions else None
    doc_no = (payload.document_no or f"FA-ACQ-{payload.posting_date.strftime('%Y%m%d')}").strip()

    tx_no: int | None = None
    if book.gl_integration:
        if payload.offset_gl_account_id is None:
            raise ValidationError("集成总账的折旧账簿在购置入账时必须提供对方科目 offset_gl_account_id")
        get_account(db, payload.offset_gl_account_id)
        acq_gl_lines = [
            PostingLineInput(
                line_no=1,
                account_id=pg.acquisition_cost_account_id,
                posting_date=payload.posting_date,
                document_date=payload.posting_date,
                document_no=doc_no,
                amount=amt,
                description=payload.description or f"FA Acquisition {asset.code}",
                document_type="fa_acquisition",
                dimension_set_id=dim_set_id,
                source_code="FAJNL",
                system_created=True,
            ),
            PostingLineInput(
                line_no=2,
                account_id=payload.offset_gl_account_id,
                posting_date=payload.posting_date,
                document_date=payload.posting_date,
                document_no=doc_no,
                amount=-amt,
                description=payload.description or f"FA Acquisition Offset {asset.code}",
                document_type="fa_acquisition",
                dimension_set_id=dim_set_id,
                source_code="FAJNL",
                system_created=(gl_buffer is not None),
            ),
        ]
        if gl_buffer is not None:
            gl_buffer.extend(acq_gl_lines)
        else:
            tx_no_raw, _reg, _gl = post_entries(db, acq_gl_lines, user_id=user_id)
            tx_no = int(tx_no_raw)

    ab.acquisition_cost = Decimal(ab.acquisition_cost) + amt
    if ab.depreciation_starting_date is None:
        ab.depreciation_starting_date = payload.posting_date
    bv = _recompute_book_value(ab)

    entry = FaLedgerEntry(
        fa_code=asset.code,
        depreciation_book_code=book.code,
        posting_date=payload.posting_date,
        fa_posting_type=FaPostingType.ACQUISITION.value,
        document_no=doc_no,
        amount=amt,
        gl_transaction_no=tx_no,
        dimension_set_id=dim_set_id,
        description=payload.description.strip() or f"Acquisition {asset.code}",
        created_by=user_id,
    )
    db.add(entry)
    db.flush()
    db.refresh(entry)

    return FaPostOut(
        gl_transaction_no=tx_no,
        ledger_entries=[FaLedgerEntryOut.model_validate(entry)],
        book_value_after=bv,
    )


# ---------------------------------------------------------------------------
# 2. 固定资产折旧批处理（SL / DB1 / DDB）
# ---------------------------------------------------------------------------


def _calc_depreciation_amount(
    ab: FaDepreciationBookSetup,
    *,
    months: int,
    lcy_step: Decimal,
) -> Decimal:
    bv = _recompute_book_value(ab)
    salvage = Decimal(ab.salvage_value)
    depreciable_remaining = bv - salvage
    if depreciable_remaining <= 0 or ab.no_of_depreciation_months <= 0:
        return Decimal("0")

    method = DepreciationMethod(ab.depreciation_method)
    if method == DepreciationMethod.MANUAL:
        return Decimal("0")

    if method == DepreciationMethod.STRAIGHT_LINE:
        base_cost = Decimal(ab.acquisition_cost) + Decimal(ab.appreciation_amount) + Decimal(ab.write_down_amount) - salvage
        if base_cost <= 0:
            return Decimal("0")
        raw = (base_cost * Decimal(months)) / Decimal(ab.no_of_depreciation_months)
    elif method == DepreciationMethod.DECLINING_BALANCE_1:
        annual_pct = Decimal(ab.declining_balance_pct) / Decimal("100")
        if annual_pct <= 0:
            return Decimal("0")
        raw = bv * annual_pct * Decimal(months) / Decimal("12")
    else:
        # DECLINING_BALANCE_2 (Double Declining Balance)
        years = Decimal(ab.no_of_depreciation_months) / Decimal("12")
        if years <= 0:
            return Decimal("0")
        ddb_annual_rate = Decimal("2") / years
        raw = bv * ddb_annual_rate * Decimal(months) / Decimal("12")

    depr = _round_lcy(raw, lcy_step)
    if depr > depreciable_remaining:
        depr = _round_lcy(depreciable_remaining, lcy_step)
    return depr if depr > 0 else Decimal("0")


def run_depreciation(
    db: Session,
    payload: FaDepreciationRunIn,
    *,
    user_id: str,
) -> FaDepreciationRunOut:
    book = get_depreciation_book(db, payload.depreciation_book_code)
    lcy_step = _get_lcy_step(db)
    dim_set_id = resolve_dimension_set(db, payload.dimensions) if payload.dimensions else None
    doc_no = (payload.document_no or f"FA-DEPR-{payload.posting_date.strftime('%Y%m%d')}").strip()

    stmt = select(FaDepreciationBookSetup).where(
        FaDepreciationBookSetup.depreciation_book_code == book.code,
        FaDepreciationBookSetup.disposal_date.is_(None),
    )
    if payload.fa_codes:
        codes = [c.strip().upper() for c in payload.fa_codes]
        stmt = stmt.where(FaDepreciationBookSetup.fa_code.in_(codes))
    setups = list(db.execute(stmt.order_by(FaDepreciationBookSetup.fa_code)).scalars().all())

    gl_lines: list[PostingLineInput] = []
    entries: list[FaLedgerEntry] = []
    total_depr = Decimal("0")
    pending_records: list[tuple[FaDepreciationBookSetup, Decimal]] = []

    for ab in setups:
        asset = get_asset(db, ab.fa_code)
        if asset.status != FaStatus.ACTIVE.value:
            continue
        if ab.depreciation_starting_date and payload.posting_date < ab.depreciation_starting_date:
            continue
        if ab.last_depreciation_date and payload.posting_date <= ab.last_depreciation_date:
            continue
        depr = _calc_depreciation_amount(ab, months=payload.months, lcy_step=lcy_step)
        if depr <= 0:
            continue
        pending_records.append((ab, depr))
        total_depr += depr

        if book.gl_integration:
            pg = get_posting_group(db, asset.fa_posting_group_code)
            gl_lines.append(
                PostingLineInput(
                    line_no=len(gl_lines) + 1,
                    account_id=pg.depreciation_expense_account_id,
                    posting_date=payload.posting_date,
                    document_date=payload.posting_date,
                    document_no=doc_no,
                    amount=depr,
                    description=f"Depreciation {asset.code} ({book.code})",
                    document_type="fa_depreciation",
                    dimension_set_id=dim_set_id,
                    source_code="FAJNL",
                    system_created=True,
                )
            )
            gl_lines.append(
                PostingLineInput(
                    line_no=len(gl_lines) + 1,
                    account_id=pg.accumulated_depreciation_account_id,
                    posting_date=payload.posting_date,
                    document_date=payload.posting_date,
                    document_no=doc_no,
                    amount=-depr,
                    description=f"Accum Depr {asset.code} ({book.code})",
                    document_type="fa_depreciation",
                    dimension_set_id=dim_set_id,
                    source_code="FAJNL",
                    system_created=True,
                )
            )

    tx_no: int | None = None
    if gl_lines:
        tx_no_raw, _reg, _gl = post_entries(db, gl_lines, user_id=user_id)
        tx_no = int(tx_no_raw)

    for ab, depr in pending_records:
        ab.accumulated_depreciation = Decimal(ab.accumulated_depreciation) - depr
        ab.last_depreciation_date = payload.posting_date
        _recompute_book_value(ab)
        entry = FaLedgerEntry(
            fa_code=ab.fa_code,
            depreciation_book_code=book.code,
            posting_date=payload.posting_date,
            fa_posting_type=FaPostingType.DEPRECIATION.value,
            document_no=doc_no,
            amount=-depr,
            gl_transaction_no=tx_no,
            dimension_set_id=dim_set_id,
            description=payload.description.strip(),
            created_by=user_id,
        )
        db.add(entry)
        entries.append(entry)

    db.flush()
    for e in entries:
        db.refresh(e)

    return FaDepreciationRunOut(
        posting_date=payload.posting_date,
        depreciation_book_code=book.code,
        assets_depreciated=len(entries),
        total_depreciation_lcy=total_depr,
        gl_transaction_no=tx_no,
        ledger_entries=[FaLedgerEntryOut.model_validate(e) for e in entries],
    )


# ---------------------------------------------------------------------------
# 3. 资产减值（Write-Down）与增值（Appreciation）
# ---------------------------------------------------------------------------


def post_write_down(
    db: Session,
    payload: FaWriteDownPostIn,
    *,
    user_id: str,
) -> FaPostOut:
    asset = get_asset(db, payload.fa_code)
    if asset.status != FaStatus.ACTIVE.value:
        raise ConflictError(f"固定资产 {asset.code} 状态为 {asset.status}，不可减值/增值")

    book = get_depreciation_book(db, payload.depreciation_book_code)
    ab = _get_asset_book_setup(db, asset.code, book.code)
    pg = get_posting_group(db, asset.fa_posting_group_code)

    lcy_step = _get_lcy_step(db)
    amt = _round_lcy(Decimal(payload.amount), lcy_step)
    dim_set_id = resolve_dimension_set(db, payload.dimensions) if payload.dimensions else None
    doc_no = (payload.document_no or f"FA-WD-{payload.posting_date.strftime('%Y%m%d')}").strip()

    tx_no: int | None = None
    if payload.is_appreciation:
        if book.gl_integration:
            if pg.appreciation_account_id is None:
                raise ValidationError(f"过账组 {pg.code} 未配置重估增值科目 appreciation_account_id")
            tx_no_raw, _reg, _gl = post_entries(
                db,
                [
                    PostingLineInput(
                        line_no=1,
                        account_id=pg.acquisition_cost_account_id,
                        posting_date=payload.posting_date,
                        document_date=payload.posting_date,
                        document_no=doc_no,
                        amount=amt,
                        description=payload.description or f"FA Appreciation {asset.code}",
                        document_type="fa_appreciation",
                        dimension_set_id=dim_set_id,
                        source_code="FAJNL",
                        system_created=True,
                    ),
                    PostingLineInput(
                        line_no=2,
                        account_id=pg.appreciation_account_id,
                        posting_date=payload.posting_date,
                        document_date=payload.posting_date,
                        document_no=doc_no,
                        amount=-amt,
                        description=payload.description or f"FA Appreciation Reserve {asset.code}",
                        document_type="fa_appreciation",
                        dimension_set_id=dim_set_id,
                        source_code="FAJNL",
                        system_created=True,
                    ),
                ],
                user_id=user_id,
            )
            tx_no = int(tx_no_raw)
        ab.appreciation_amount = Decimal(ab.appreciation_amount) + amt
        signed_amt = amt
        ptype = FaPostingType.APPRECIATION.value
    else:
        if amt > _recompute_book_value(ab):
            raise ValidationError(f"减值金额 {amt} 超过资产当前账面净值 {ab.book_value}")
        if book.gl_integration:
            wd_exp = pg.write_down_expense_account_id or pg.depreciation_expense_account_id
            wd_contra = pg.write_down_account_id or pg.accumulated_depreciation_account_id
            tx_no_raw, _reg, _gl = post_entries(
                db,
                [
                    PostingLineInput(
                        line_no=1,
                        account_id=wd_exp,
                        posting_date=payload.posting_date,
                        document_date=payload.posting_date,
                        document_no=doc_no,
                        amount=amt,
                        description=payload.description or f"FA Write-Down Expense {asset.code}",
                        document_type="fa_write_down",
                        dimension_set_id=dim_set_id,
                        source_code="FAJNL",
                        system_created=True,
                    ),
                    PostingLineInput(
                        line_no=2,
                        account_id=wd_contra,
                        posting_date=payload.posting_date,
                        document_date=payload.posting_date,
                        document_no=doc_no,
                        amount=-amt,
                        description=payload.description or f"FA Write-Down {asset.code}",
                        document_type="fa_write_down",
                        dimension_set_id=dim_set_id,
                        source_code="FAJNL",
                        system_created=True,
                    ),
                ],
                user_id=user_id,
            )
            tx_no = int(tx_no_raw)
        ab.write_down_amount = Decimal(ab.write_down_amount) - amt
        signed_amt = -amt
        ptype = FaPostingType.WRITE_DOWN.value

    bv = _recompute_book_value(ab)
    entry = FaLedgerEntry(
        fa_code=asset.code,
        depreciation_book_code=book.code,
        posting_date=payload.posting_date,
        fa_posting_type=ptype,
        document_no=doc_no,
        amount=signed_amt,
        gl_transaction_no=tx_no,
        dimension_set_id=dim_set_id,
        description=payload.description.strip() or f"{ptype} {asset.code}",
        created_by=user_id,
    )
    db.add(entry)
    db.flush()
    db.refresh(entry)

    return FaPostOut(
        gl_transaction_no=tx_no,
        ledger_entries=[FaLedgerEntryOut.model_validate(entry)],
        book_value_after=bv,
    )


# ---------------------------------------------------------------------------
# 4. 固定资产处置（出售/报废：自动全额冲销原值与累计折旧并确认处置利得/损失）
# ---------------------------------------------------------------------------


def post_disposal(
    db: Session,
    payload: FaDisposalPostIn,
    *,
    user_id: str,
    gl_buffer: list[PostingLineInput] | None = None,
) -> FaPostOut:
    asset = get_asset(db, payload.fa_code)
    if asset.status == FaStatus.DISPOSED.value:
        raise ConflictError(f"固定资产 {asset.code} 已处置，禁止重复处置")

    book = get_depreciation_book(db, payload.depreciation_book_code)
    ab = _get_asset_book_setup(db, asset.code, book.code)
    if ab.disposal_date is not None:
        raise ConflictError(f"固定资产 {asset.code} 在账簿 {book.code} 中已处置")

    pg = get_posting_group(db, asset.fa_posting_group_code)
    lcy_step = _get_lcy_step(db)
    proceeds = _round_lcy(Decimal(payload.proceeds_amount), lcy_step)
    dim_set_id = resolve_dimension_set(db, payload.dimensions) if payload.dimensions else None
    doc_no = (payload.document_no or f"FA-DISP-{payload.posting_date.strftime('%Y%m%d')}").strip()

    orig_cost = Decimal(ab.acquisition_cost) + Decimal(ab.appreciation_amount)
    acc_depr = Decimal(ab.accumulated_depreciation)  # <= 0
    write_down = Decimal(ab.write_down_amount)  # <= 0
    net_book_value = _recompute_book_value(ab)
    gain_loss = proceeds - net_book_value  # > 0 利得(贷方), < 0 损失(借方)

    tx_no: int | None = None
    if book.gl_integration:
        gl_lines: list[PostingLineInput] = []
        if proceeds > 0:
            if payload.proceeds_gl_account_id is None:
                raise ValidationError("有处置收入时必须提供收款/应收科目 proceeds_gl_account_id")
            get_account(db, payload.proceeds_gl_account_id)
            gl_lines.append(
                PostingLineInput(
                    line_no=len(gl_lines) + 1,
                    account_id=payload.proceeds_gl_account_id,
                    posting_date=payload.posting_date,
                    document_date=payload.posting_date,
                    document_no=doc_no,
                    amount=proceeds,
                    description=f"FA Disposal Proceeds {asset.code}",
                    document_type="fa_disposal",
                    dimension_set_id=dim_set_id,
                    source_code="FAJNL",
                    system_created=(gl_buffer is not None),
                )
            )
        if acc_depr != 0:
            gl_lines.append(
                PostingLineInput(
                    line_no=len(gl_lines) + 1,
                    account_id=pg.accumulated_depreciation_account_id,
                    posting_date=payload.posting_date,
                    document_date=payload.posting_date,
                    document_no=doc_no,
                    amount=-acc_depr,  # 借方冲销累计折旧
                    description=f"Reverse Accum Depr {asset.code}",
                    document_type="fa_disposal",
                    dimension_set_id=dim_set_id,
                    source_code="FAJNL",
                    system_created=True,
                )
            )
        if write_down != 0:
            wd_contra = pg.write_down_account_id or pg.accumulated_depreciation_account_id
            gl_lines.append(
                PostingLineInput(
                    line_no=len(gl_lines) + 1,
                    account_id=wd_contra,
                    posting_date=payload.posting_date,
                    document_date=payload.posting_date,
                    document_no=doc_no,
                    amount=-write_down,
                    description=f"Reverse Write-Down {asset.code}",
                    document_type="fa_disposal",
                    dimension_set_id=dim_set_id,
                    source_code="FAJNL",
                    system_created=True,
                )
            )
        if orig_cost != 0:
            gl_lines.append(
                PostingLineInput(
                    line_no=len(gl_lines) + 1,
                    account_id=pg.acquisition_cost_account_id,
                    posting_date=payload.posting_date,
                    document_date=payload.posting_date,
                    document_no=doc_no,
                    amount=-orig_cost,  # 贷方冲销原值
                    description=f"Reverse Acquisition Cost {asset.code}",
                    document_type="fa_disposal",
                    dimension_set_id=dim_set_id,
                    source_code="FAJNL",
                    system_created=True,
                )
            )
        if gain_loss > 0:
            gl_lines.append(
                PostingLineInput(
                    line_no=len(gl_lines) + 1,
                    account_id=pg.disposal_gain_account_id,
                    posting_date=payload.posting_date,
                    document_date=payload.posting_date,
                    document_no=doc_no,
                    amount=-gain_loss,  # 贷方：利得
                    description=f"FA Disposal Gain {asset.code}",
                    document_type="fa_disposal",
                    dimension_set_id=dim_set_id,
                    source_code="FAJNL",
                    system_created=True,
                )
            )
        elif gain_loss < 0:
            gl_lines.append(
                PostingLineInput(
                    line_no=len(gl_lines) + 1,
                    account_id=pg.disposal_loss_account_id,
                    posting_date=payload.posting_date,
                    document_date=payload.posting_date,
                    document_no=doc_no,
                    amount=abs(gain_loss),  # 借方：损失
                    description=f"FA Disposal Loss {asset.code}",
                    document_type="fa_disposal",
                    dimension_set_id=dim_set_id,
                    source_code="FAJNL",
                    system_created=True,
                )
            )
        if gl_lines:
            if gl_buffer is not None:
                gl_buffer.extend(gl_lines)
            else:
                tx_no_raw, _reg, _gl = post_entries(db, gl_lines, user_id=user_id)
                tx_no = int(tx_no_raw)

    ab.acquisition_cost = Decimal("0")
    ab.accumulated_depreciation = Decimal("0")
    ab.write_down_amount = Decimal("0")
    ab.appreciation_amount = Decimal("0")
    ab.book_value = Decimal("0")
    ab.disposal_date = payload.posting_date
    if book.is_default or book.gl_integration:
        asset.status = FaStatus.DISPOSED.value

    entry = FaLedgerEntry(
        fa_code=asset.code,
        depreciation_book_code=book.code,
        posting_date=payload.posting_date,
        fa_posting_type=FaPostingType.DISPOSAL.value,
        document_no=doc_no,
        amount=-proceeds if proceeds > 0 else Decimal("0"),
        gl_transaction_no=tx_no,
        dimension_set_id=dim_set_id,
        description=payload.description.strip() or f"Disposal {asset.code} (NBV={net_book_value}, G/L={gain_loss})",
        created_by=user_id,
    )
    db.add(entry)
    db.flush()
    db.refresh(entry)

    return FaPostOut(
        gl_transaction_no=tx_no,
        ledger_entries=[FaLedgerEntryOut.model_validate(entry)],
        book_value_after=Decimal("0"),
        disposal_gain_loss=gain_loss,
    )


# ---------------------------------------------------------------------------
# 5. 资产维修保养费用（Maintenance）
# ---------------------------------------------------------------------------


def post_maintenance(
    db: Session,
    payload: FaMaintenancePostIn,
    *,
    user_id: str,
) -> FaPostOut:
    asset = get_asset(db, payload.fa_code)
    book = get_depreciation_book(db, payload.depreciation_book_code)
    pg = get_posting_group(db, asset.fa_posting_group_code)
    get_account(db, payload.offset_gl_account_id)

    lcy_step = _get_lcy_step(db)
    amt = _round_lcy(Decimal(payload.amount), lcy_step)
    dim_set_id = resolve_dimension_set(db, payload.dimensions) if payload.dimensions else None
    doc_no = (payload.document_no or f"FA-MNT-{payload.posting_date.strftime('%Y%m%d')}").strip()

    tx_no: int | None = None
    if book.gl_integration:
        maint_acct = pg.maintenance_expense_account_id or pg.depreciation_expense_account_id
        tx_no_raw, _reg, _gl = post_entries(
            db,
            [
                PostingLineInput(
                    line_no=1,
                    account_id=maint_acct,
                    posting_date=payload.posting_date,
                    document_date=payload.posting_date,
                    document_no=doc_no,
                    amount=amt,
                    description=payload.description or f"FA Maintenance {asset.code}",
                    document_type="fa_maintenance",
                    dimension_set_id=dim_set_id,
                    source_code="FAJNL",
                    system_created=True,
                ),
                PostingLineInput(
                    line_no=2,
                    account_id=payload.offset_gl_account_id,
                    posting_date=payload.posting_date,
                    document_date=payload.posting_date,
                    document_no=doc_no,
                    amount=-amt,
                    description=payload.description or f"FA Maintenance Offset {asset.code}",
                    document_type="fa_maintenance",
                    dimension_set_id=dim_set_id,
                    source_code="FAJNL",
                    system_created=False,
                ),
            ],
            user_id=user_id,
        )
        tx_no = int(tx_no_raw)

    entry = FaLedgerEntry(
        fa_code=asset.code,
        depreciation_book_code=book.code,
        posting_date=payload.posting_date,
        fa_posting_type=FaPostingType.MAINTENANCE.value,
        document_no=doc_no,
        amount=amt,
        gl_transaction_no=tx_no,
        dimension_set_id=dim_set_id,
        description=payload.description.strip() or f"Maintenance {asset.code}",
        created_by=user_id,
    )
    db.add(entry)
    db.flush()
    db.refresh(entry)
    return FaPostOut(gl_transaction_no=tx_no, ledger_entries=[FaLedgerEntryOut.model_validate(entry)])


# ---------------------------------------------------------------------------
# 6. 查询与净值汇总表 + 总账控制科目 100% 勾稽检查
# ---------------------------------------------------------------------------


def list_ledger_entries(
    db: Session,
    *,
    fa_code: str | None = None,
    depreciation_book_code: str | None = None,
) -> list[FaLedgerEntry]:
    stmt = select(FaLedgerEntry).order_by(FaLedgerEntry.entry_no)
    if fa_code:
        stmt = stmt.where(FaLedgerEntry.fa_code == fa_code.strip().upper())
    if depreciation_book_code:
        stmt = stmt.where(FaLedgerEntry.depreciation_book_code == depreciation_book_code.strip().upper())
    return list(db.execute(stmt).scalars().all())


def get_book_value_report(
    db: Session,
    *,
    as_of_date: date,
    depreciation_book_code: str | None = None,
) -> FaBookValueReportOut:
    book = get_depreciation_book(db, depreciation_book_code)
    setups = list(
        db.execute(
            select(FaDepreciationBookSetup)
            .where(FaDepreciationBookSetup.depreciation_book_code == book.code)
            .order_by(FaDepreciationBookSetup.fa_code)
        )
        .scalars()
        .all()
    )

    rows: list[FaBookValueRowOut] = []
    tot_acq = Decimal("0")
    tot_depr = Decimal("0")
    tot_bv = Decimal("0")
    sub_acq_by_acct: dict[int, Decimal] = defaultdict(lambda: Decimal("0"))
    sub_depr_by_acct: dict[int, Decimal] = defaultdict(lambda: Decimal("0"))

    for ab in setups:
        asset = get_asset(db, ab.fa_code)
        pg = get_posting_group(db, asset.fa_posting_group_code)
        acq = Decimal(ab.acquisition_cost)
        depr = Decimal(ab.accumulated_depreciation)
        wd = Decimal(ab.write_down_amount)
        appr = Decimal(ab.appreciation_amount)
        bv = _recompute_book_value(ab)

        sub_acq_by_acct[pg.acquisition_cost_account_id] += acq + appr
        sub_depr_by_acct[pg.accumulated_depreciation_account_id] += depr + (
            wd if pg.write_down_account_id is None else Decimal("0")
        )

        rows.append(
            FaBookValueRowOut(
                fa_code=asset.code,
                fa_name=asset.name,
                fa_posting_group_code=asset.fa_posting_group_code,
                status=FaStatus(asset.status),
                acquisition_cost=acq,
                accumulated_depreciation=depr,
                write_down_amount=wd,
                appreciation_amount=appr,
                book_value=bv,
            )
        )
        tot_acq += acq
        tot_depr += depr
        tot_bv += bv

    gl_tie: list[FaGlTieRowOut] = []
    if book.gl_integration and (sub_acq_by_acct or sub_depr_by_acct):
        tb = get_trial_balance(db, from_date=date(1900, 1, 1), to_date=as_of_date)
        gl_bal_by_id = {r.account_id: Decimal(r.closing_balance) for r in tb.rows}
        for acct_id, sub_val in sorted(sub_acq_by_acct.items()):
            gl_val = gl_bal_by_id.get(acct_id, Decimal("0"))
            diff = sub_val - gl_val
            gl_tie.append(
                FaGlTieRowOut(
                    account_role="acquisition_cost",
                    gl_account_id=acct_id,
                    subledger_balance_lcy=sub_val,
                    gl_balance_lcy=gl_val,
                    difference_lcy=diff,
                    tied=(diff == 0),
                )
            )
        for acct_id, sub_val in sorted(sub_depr_by_acct.items()):
            gl_val = gl_bal_by_id.get(acct_id, Decimal("0"))
            diff = sub_val - gl_val
            gl_tie.append(
                FaGlTieRowOut(
                    account_role="accumulated_depreciation",
                    gl_account_id=acct_id,
                    subledger_balance_lcy=sub_val,
                    gl_balance_lcy=gl_val,
                    difference_lcy=diff,
                    tied=(diff == 0),
                )
            )

    return FaBookValueReportOut(
        as_of_date=as_of_date,
        depreciation_book_code=book.code,
        total_acquisition_cost=tot_acq,
        total_accumulated_depreciation=tot_depr,
        total_book_value=tot_bv,
        rows=rows,
        gl_tie=gl_tie,
    )


def bind_fa_gl_transaction(
    db: Session,
    *,
    fa_entry_nos: list[int],
    gl_transaction_no: int,
) -> None:
    """当固定资产分录通过主单据 GL Buffer 统一过账时，将唯一总账事务号回写至 FA Ledger Entry。"""
    if fa_entry_nos:
        entries = db.execute(select(FaLedgerEntry).where(FaLedgerEntry.entry_no.in_(fa_entry_nos))).scalars().all()
        for e in entries:
            e.gl_transaction_no = int(gl_transaction_no)
    db.flush()


def resolve_fa_gl_account_id(
    db: Session,
    fa_code: str,
    *,
    depreciation_book_code: str | None = None,
    fa_posting_type: str = FaPostingType.ACQUISITION.value,
) -> tuple[int, str, str]:
    """跨模块契约：校验固定资产与折旧账簿状态，并解析对应总账控制科目（供 L5 journals 编排层调用）。"""
    asset = get_asset(db, fa_code)
    if asset.status != FaStatus.ACTIVE.value:
        raise ConflictError(f"固定资产 {asset.code} 状态为 {asset.status}，禁止日记账过账")
    book = get_depreciation_book(db, depreciation_book_code)
    if not book.gl_integration:
        raise ValidationError(f"折旧账簿 {book.code} 未开启总账集成，不能用于复合总账凭证")
    _get_asset_book_setup(db, asset.code, book.code)
    pg = get_posting_group(db, asset.fa_posting_group_code)

    ptype = (fa_posting_type or FaPostingType.ACQUISITION.value).strip().lower()
    if ptype == FaPostingType.ACQUISITION.value:
        gl_id = pg.acquisition_cost_account_id
    elif ptype == FaPostingType.WRITE_DOWN.value:
        gl_id = pg.write_down_account_id or pg.acquisition_cost_account_id
    elif ptype == FaPostingType.APPRECIATION.value:
        gl_id = pg.appreciation_account_id or pg.acquisition_cost_account_id
    elif ptype == FaPostingType.MAINTENANCE.value:
        if pg.maintenance_expense_account_id is None:
            raise ValidationError(f"固定资产过账组 {pg.code} 未配置维修费用科目 maintenance_expense_account_id")
        gl_id = pg.maintenance_expense_account_id
    else:
        raise ValidationError(
            f"复合凭证固定资产行不支持的过账类型: {ptype}（支持 acquisition/write_down/appreciation/maintenance）"
        )
    return int(gl_id), asset.code, book.code


def record_fa_subledger_entry(
    db: Session,
    *,
    fa_code: str,
    depreciation_book_code: str | None,
    posting_date: date,
    fa_posting_type: str,
    document_no: str,
    signed_amount_lcy: Decimal,
    gl_transaction_no: int,
    dimension_set_id: int | None,
    description: str,
    user_id: str,
) -> FaLedgerEntryOut:
    """跨模块契约：由 L5 编排层（如 journals）在总账过账完成后同步写入固定资产子账台账。"""
    asset = get_asset(db, fa_code)
    if asset.status != FaStatus.ACTIVE.value:
        raise ConflictError(f"固定资产 {asset.code} 状态为 {asset.status}，禁止写入台账")
    book = get_depreciation_book(db, depreciation_book_code)
    ab = _get_asset_book_setup(db, asset.code, book.code)

    lcy_step = _get_lcy_step(db)
    amt = _round_lcy(Decimal(signed_amount_lcy), lcy_step)
    ptype = (fa_posting_type or FaPostingType.ACQUISITION.value).strip().lower()

    if ptype == FaPostingType.ACQUISITION.value:
        ab.acquisition_cost = Decimal(ab.acquisition_cost) + amt
        if ab.depreciation_starting_date is None and amt > 0:
            ab.depreciation_starting_date = posting_date
    elif ptype == FaPostingType.WRITE_DOWN.value:
        ab.write_down_amount = Decimal(ab.write_down_amount) + amt
    elif ptype == FaPostingType.APPRECIATION.value:
        ab.appreciation_amount = Decimal(ab.appreciation_amount) + amt
    elif ptype == FaPostingType.MAINTENANCE.value:
        pass
    else:
        raise ValidationError(f"不支持的固定资产子账过账类型: {ptype}")

    _recompute_book_value(ab)

    entry = FaLedgerEntry(
        fa_code=asset.code,
        depreciation_book_code=book.code,
        posting_date=posting_date,
        fa_posting_type=ptype,
        document_no=document_no.strip(),
        amount=amt,
        gl_transaction_no=gl_transaction_no,
        dimension_set_id=dimension_set_id,
        description=description.strip() or f"FA {ptype} {asset.code}",
        created_by=user_id,
    )
    db.add(entry)
    db.flush()
    db.refresh(entry)
    return FaLedgerEntryOut.model_validate(entry)


def assert_fa_tx_reversible(db: Session, original_tx_no: int) -> None:
    """跨模块冲销前置守卫：固定资产已处置，或购置后已存在折旧/处置台账时，禁止冲销原购置凭证。"""
    entries = list(
        db.execute(
            select(FaLedgerEntry).where(FaLedgerEntry.gl_transaction_no == original_tx_no)
        )
        .scalars()
        .all()
    )
    for e in entries:
        asset = get_asset(db, e.fa_code)
        if asset.status == FaStatus.DISPOSED.value:
            raise ConflictError(f"固定资产 {asset.code} 已处置，禁止冲销历史台账分录 #{e.entry_no}")
        if e.fa_posting_type == FaPostingType.ACQUISITION.value:
            has_subsequent = db.execute(
                select(FaLedgerEntry.entry_no).where(
                    FaLedgerEntry.fa_code == e.fa_code,
                    FaLedgerEntry.depreciation_book_code == e.depreciation_book_code,
                    FaLedgerEntry.fa_posting_type.in_(
                        [FaPostingType.DEPRECIATION.value, FaPostingType.DISPOSAL.value]
                    ),
                )
            ).first()
            if has_subsequent is not None:
                raise ConflictError(
                    f"固定资产 {e.fa_code}（账簿 {e.depreciation_book_code}）已存在折旧或处置记录，禁止冲销购置凭证"
                )
