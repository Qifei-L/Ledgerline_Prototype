from __future__ import annotations

from collections import defaultdict
from datetime import date
from decimal import Decimal

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import (
    ConflictError,
    NotFoundError,
    RoundingPrecision,
    ValidationError,
    normalize_currency_code,
)
from app.modules.gl import posting, vouchers
from app.core.state_machine import DocumentStatus
from app.infra.events import DomainEvent, EventType, stage_event
from app.modules.gl.models import (
    AccountType,
    Currency,
    ExchangeRate,
    GlAccount,
    GlEntry,
    IncomeBalance,
    JournalVoucher,
    ValuationMethod,
)
from app.modules.gl.schemas import (
    CurrencyUpsert,
    ExchangeRateUpsert,
    FxRevaluationDetailOut,
    FxRevaluationOut,
    FxRevaluationRequest,
    JournalVoucherCreate,
    JournalVoucherLineCreate,
    JournalVoucherOut,
)
from app.modules.gl.service import get_gl_setup


# ---------------------------------------------------------------------------
# 币种主数据（Currency）与 SAP TCURR 风格汇率表（ExchangeRate）
# ---------------------------------------------------------------------------


def _validate_optional_fx_account(db: Session, account_id: int | None, label: str) -> None:
    if account_id is None:
        return
    acct = db.get(GlAccount, account_id)
    if acct is None:
        raise NotFoundError(f"{label} 科目 ID {account_id} 不存在")
    if acct.account_type != AccountType.POSTING.value or acct.blocked:
        raise ValidationError(f"{label} 科目 {acct.code} 必须为启用的 Posting 科目")


def upsert_currency(db: Session, payload: CurrencyUpsert) -> Currency:
    code = normalize_currency_code(payload.code, "code")
    RoundingPrecision(payload.rounding_precision)

    _validate_optional_fx_account(db, payload.unrealized_gain_account_id, "未实现汇兑收益")
    _validate_optional_fx_account(db, payload.unrealized_loss_account_id, "未实现汇兑损失")
    _validate_optional_fx_account(db, payload.realized_gain_account_id, "已实现汇兑收益")
    _validate_optional_fx_account(db, payload.realized_loss_account_id, "已实现汇兑损失")

    ccy = db.get(Currency, code)
    if ccy is None:
        ccy = Currency(
            code=code,
            name=payload.name.strip(),
            rounding_precision=payload.rounding_precision,
            unrealized_gain_account_id=payload.unrealized_gain_account_id,
            unrealized_loss_account_id=payload.unrealized_loss_account_id,
            realized_gain_account_id=payload.realized_gain_account_id,
            realized_loss_account_id=payload.realized_loss_account_id,
        )
        db.add(ccy)
    else:
        ccy.name = payload.name.strip()
        ccy.rounding_precision = payload.rounding_precision
        ccy.unrealized_gain_account_id = payload.unrealized_gain_account_id
        ccy.unrealized_loss_account_id = payload.unrealized_loss_account_id
        ccy.realized_gain_account_id = payload.realized_gain_account_id
        ccy.realized_loss_account_id = payload.realized_loss_account_id

    db.flush()
    db.refresh(ccy)
    return ccy


def list_currencies(db: Session) -> list[Currency]:
    return list(db.execute(select(Currency).order_by(Currency.code.asc())).scalars().all())


def get_currency(db: Session, code: str) -> Currency:
    norm = normalize_currency_code(code, "currency_code")
    ccy = db.get(Currency, norm)
    if ccy is None:
        raise NotFoundError(f"币种 {norm} 尚未配置")
    return ccy


def upsert_exchange_rate(db: Session, payload: ExchangeRateUpsert) -> ExchangeRate:
    from_ccy = normalize_currency_code(payload.from_currency, "from_currency")
    to_ccy = normalize_currency_code(payload.to_currency, "to_currency")
    if from_ccy == to_ccy:
        raise ValidationError("源币种与目标币种不能相同")

    get_currency(db, from_ccy)
    get_currency(db, to_ccy)

    rate_type = normalize_currency_code(payload.rate_type, "rate_type")
    if payload.rate <= 0:
        raise ValidationError("汇率必须大于 0")

    row = db.execute(
        select(ExchangeRate).where(
            ExchangeRate.from_currency == from_ccy,
            ExchangeRate.to_currency == to_ccy,
            ExchangeRate.rate_type == rate_type,
            ExchangeRate.effective_date == payload.effective_date,
        )
    ).scalar_one_or_none()
    if row is None:
        row = ExchangeRate(
            from_currency=from_ccy,
            to_currency=to_ccy,
            rate_type=rate_type,
            effective_date=payload.effective_date,
            rate=payload.rate,
            ratio_from=payload.ratio_from,
            ratio_to=payload.ratio_to,
        )
        db.add(row)
    else:
        row.rate = payload.rate
        row.ratio_from = payload.ratio_from
        row.ratio_to = payload.ratio_to

    db.flush()
    db.refresh(row)
    return row


def list_exchange_rates(
    db: Session,
    *,
    from_currency: str | None = None,
    to_currency: str | None = None,
    rate_type: str | None = None,
) -> list[ExchangeRate]:
    stmt = select(ExchangeRate)
    if from_currency:
        stmt = stmt.where(
            ExchangeRate.from_currency == normalize_currency_code(from_currency, "from_currency")
        )
    if to_currency:
        stmt = stmt.where(
            ExchangeRate.to_currency == normalize_currency_code(to_currency, "to_currency")
        )
    if rate_type:
        stmt = stmt.where(
            ExchangeRate.rate_type == normalize_currency_code(rate_type, "rate_type")
        )
    stmt = stmt.order_by(ExchangeRate.effective_date.desc(), ExchangeRate.id.desc())
    return list(db.execute(stmt).scalars().all())


def _lookup_rate(
    db: Session,
    from_ccy: str,
    to_ccy: str,
    *,
    as_of_date: date,
    rate_type: str,
) -> ExchangeRate | None:
    return db.execute(
        select(ExchangeRate)
        .where(
            ExchangeRate.from_currency == from_ccy,
            ExchangeRate.to_currency == to_ccy,
            ExchangeRate.rate_type == rate_type,
            ExchangeRate.effective_date <= as_of_date,
        )
        .order_by(ExchangeRate.effective_date.desc())
        .limit(1)
    ).scalar_one_or_none()


def convert_amount(
    db: Session,
    amount: Decimal,
    from_currency: str,
    to_currency: str,
    *,
    as_of_date: date,
    rate_type: str = "M",
    rounding_step: Decimal | None = None,
) -> Decimal:
    """
    SAP TCURR 风格多币种精确换算（支持正向与自动反向汇率，以及 100:1 等大面额比率）：
    - 正向：converted = amount * rate * ratio_to / ratio_from
    - 反向：converted = amount * ratio_from / (rate * ratio_to)
    """
    from_ccy = normalize_currency_code(from_currency, "from_currency")
    to_ccy = normalize_currency_code(to_currency, "to_currency")
    norm_type = normalize_currency_code(rate_type, "rate_type")

    step = rounding_step
    if step is None:
        target_obj = db.get(Currency, to_ccy)
        step = target_obj.rounding_precision if target_obj is not None else Decimal("0.01")
    prec = RoundingPrecision(step)

    if amount == 0 or from_ccy == to_ccy:
        return prec.round(amount)

    direct = _lookup_rate(db, from_ccy, to_ccy, as_of_date=as_of_date, rate_type=norm_type)
    if direct is not None:
        raw = (amount * direct.rate * Decimal(direct.ratio_to)) / Decimal(direct.ratio_from)
        return prec.round(raw)

    inverse = _lookup_rate(db, to_ccy, from_ccy, as_of_date=as_of_date, rate_type=norm_type)
    if inverse is not None:
        raw = (amount * Decimal(inverse.ratio_from)) / (inverse.rate * Decimal(inverse.ratio_to))
        return prec.round(raw)

    raise NotFoundError(
        f"未找到截至 {as_of_date} 的 {from_ccy}->{to_ccy}（类型 {norm_type}）有效汇率"
    )


# ---------------------------------------------------------------------------
# SAP FAGL_FCV 风格期末外币重估（支持估值调整科目、估值原则与次月 1 日自动冲回）
# ---------------------------------------------------------------------------


def run_fx_revaluation(db: Session, payload: FxRevaluationRequest) -> FxRevaluationOut:
    """
    SAP FAGL_FCV 期末汇兑损益重估：
    - 扫描所有开启 source_currency_revaluation=True 的资产负债表科目；
    - 按 (科目, 原币) 汇总截至 valuation_date 的原币余额与账面本位币余额；
    - 用指定 rate_type（默认 CLOSING）重算应有本位币并计算未实现汇兑差额；
    - 差额 > 0 恒为未实现汇兑收益，差额 < 0 恒为未实现汇兑损失（资产/负债统一）；
    - 单向调用 vouchers.create_voucher 生成重估凭证，若传入 reversal_date 则同步生成次月 1 日自动冲回凭证。
    """
    setup = get_gl_setup(db)
    if payload.reversal_date is not None and payload.reversal_date <= payload.valuation_date:
        raise ValidationError("次期自动冲回日期（reversal_date）必须晚于期末重估日期（valuation_date）")

    if payload.adjustment_account_id is not None:
        dup_reval = db.execute(
            select(JournalVoucher.voucher_no).where(
                JournalVoucher.source_code == "FXREVAL",
                JournalVoucher.posting_date == payload.valuation_date,
                JournalVoucher.status == DocumentStatus.POSTED.value,
            )
        ).scalar_one_or_none()
        if dup_reval is not None:
            raise ConflictError(
                f"重估日期 {payload.valuation_date} 已存在已过账的汇兑重估凭证 {dup_reval}，禁止重复重估"
            )

    if payload.adjustment_account_id is not None:
        adj_acct = db.get(GlAccount, payload.adjustment_account_id)
        if adj_acct is None:
            raise NotFoundError(f"估值调整科目 ID {payload.adjustment_account_id} 不存在")
        if adj_acct.account_type != AccountType.POSTING.value or adj_acct.blocked:
            raise ValidationError(f"估值调整科目 {adj_acct.code} 必须为启用的 Posting 科目")
        if adj_acct.income_balance != IncomeBalance.BALANCE_SHEET.value:
            raise ValidationError(f"估值调整科目 {adj_acct.code} 必须为资产负债表科目")

    reval_accounts = list(
        db.execute(
            select(GlAccount)
            .where(
                GlAccount.account_type == AccountType.POSTING.value,
                GlAccount.income_balance == IncomeBalance.BALANCE_SHEET.value,
                GlAccount.source_currency_revaluation.is_(True),
            )
            .order_by(GlAccount.code.asc())
        )
        .scalars()
        .all()
    )
    if not reval_accounts:
        raise ValidationError("没有开启外币重估（source_currency_revaluation=True）的资产负债表科目")

    acct_by_id = {a.id: a for a in reval_accounts}
    rows = db.execute(
        select(
            GlEntry.account_id,
            GlEntry.source_currency_code,
            GlEntry.source_amount,
            GlEntry.amount,
        ).where(
            GlEntry.account_id.in_(list(acct_by_id.keys())),
            GlEntry.posting_date <= payload.valuation_date,
            GlEntry.source_currency_code.is_not(None),
            GlEntry.source_currency_code != setup.lcy_code,
        )
    ).all()

    foreign_bal: dict[tuple[int, str], Decimal] = defaultdict(lambda: Decimal(0))
    book_lcy_bal: dict[tuple[int, str], Decimal] = defaultdict(lambda: Decimal(0))

    for acct_id, src_ccy, src_amt, lcy_amt in rows:
        if src_ccy is None:
            continue
        foreign_bal[(acct_id, src_ccy)] += src_amt if src_amt is not None else Decimal(0)
        book_lcy_bal[(acct_id, src_ccy)] += lcy_amt

    details: list[FxRevaluationDetailOut] = []
    reval_lines: list[JournalVoucherLineCreate] = []
    rev_lines: list[JournalVoucherLineCreate] = []
    total_gain = Decimal(0)
    total_loss = Decimal(0)

    for (acct_id, src_ccy) in sorted(foreign_bal.keys()):
        f_bal = foreign_bal[(acct_id, src_ccy)]
        b_lcy = book_lcy_bal[(acct_id, src_ccy)]
        if f_bal == 0 and b_lcy == 0:
            continue

        target_lcy = (
            Decimal(0)
            if f_bal == 0
            else convert_amount(
                db,
                f_bal,
                src_ccy,
                setup.lcy_code,
                as_of_date=payload.valuation_date,
                rate_type=payload.rate_type,
                rounding_step=setup.amount_rounding_precision,
            )
        )
        diff = target_lcy - b_lcy
        if diff == 0:
            continue

        # 谨慎性原则（lowest_value）：只确认未实现汇兑损失（diff < 0），跳过未实现收益（diff > 0）
        if payload.valuation_method == ValuationMethod.LOWEST_VALUE and diff > 0:
            continue

        ccy_cfg = get_currency(db, src_ccy)
        acct = acct_by_id[acct_id]
        bs_target_id = payload.adjustment_account_id or acct.id

        if diff > 0:
            pnl_acct_id = ccy_cfg.unrealized_gain_account_id
            if pnl_acct_id is None:
                raise ValidationError(f"币种 {src_ccy} 未配置未实现汇兑收益科目（unrealized_gain_account_id）")
            total_gain += diff
            desc = f"期末汇兑重估收益 {acct.code} ({src_ccy})"
        else:
            pnl_acct_id = ccy_cfg.unrealized_loss_account_id
            if pnl_acct_id is None:
                raise ValidationError(f"币种 {src_ccy} 未配置未实现汇兑损失科目（unrealized_loss_account_id）")
            total_loss += -diff
            desc = f"期末汇兑重估损失 {acct.code} ({src_ccy})"

        # 资产负债表调整行（原币金额记 0，不改变原币余额）
        reval_lines.append(
            JournalVoucherLineCreate(
                account_id=bs_target_id,
                description=desc,
                amount=diff,
                source_currency_code=src_ccy,
                source_amount=Decimal(0),
            )
        )
        # 未实现汇兑损益行
        reval_lines.append(
            JournalVoucherLineCreate(
                account_id=pnl_acct_id,
                description=desc,
                amount=-diff,
                source_currency_code=src_ccy,
                source_amount=Decimal(0),
            )
        )

        # 次期自动冲回行（若开启 reversal_date）
        if payload.reversal_date is not None:
            rev_desc = f"次期冲回：{desc}"
            rev_lines.append(
                JournalVoucherLineCreate(
                    account_id=bs_target_id,
                    description=rev_desc,
                    amount=-diff,
                    correction=payload.use_correction_for_reversal,
                    source_currency_code=src_ccy,
                    source_amount=Decimal(0),
                )
            )
            rev_lines.append(
                JournalVoucherLineCreate(
                    account_id=pnl_acct_id,
                    description=rev_desc,
                    amount=diff,
                    correction=payload.use_correction_for_reversal,
                    source_currency_code=src_ccy,
                    source_amount=Decimal(0),
                )
            )

        details.append(
            FxRevaluationDetailOut(
                account_id=acct.id,
                account_code=acct.code,
                account_name=acct.name,
                source_currency_code=src_ccy,
                foreign_balance=f_bal,
                book_lcy_balance=b_lcy,
                revalued_lcy_balance=target_lcy,
                adjustment_amount=diff,
            )
        )

    if not reval_lines:
        raise ValidationError("期末重估无需要调整的汇兑差额")

    reval_voucher = vouchers.create_voucher(
        db,
        JournalVoucherCreate(
            voucher_no=payload.voucher_no,
            posting_date=payload.valuation_date,
            document_date=payload.valuation_date,
            description=payload.description or f"期末外币重估 ({payload.valuation_date})",
            source_code="FXREVAL",
            system_created=True,
            created_by=payload.user_id,
            lines=reval_lines,
        ),
    )

    reversal_voucher = None
    if payload.reversal_date is not None:
        reversal_voucher = vouchers.create_voucher(
            db,
            JournalVoucherCreate(
                voucher_no=f"{payload.voucher_no}-REV",
                posting_date=payload.reversal_date,
                document_date=payload.reversal_date,
                description=f"次期自动冲回：期末外币重估 ({payload.valuation_date})",
                source_code="FXREVAL",
                system_created=True,
                created_by=payload.user_id,
                lines=rev_lines,
            ),
        )

    posted_reval = None
    posted_rev = None
    if payload.auto_post:
        posted_reval = posting.post_voucher(
            db,
            reval_voucher.id,
            user_id=payload.user_id,
            creation_date=payload.valuation_date,
        )
        db.refresh(reval_voucher)
        if reversal_voucher is not None:
            posted_rev = posting.post_voucher(
                db,
                reversal_voucher.id,
                user_id=payload.user_id,
                creation_date=payload.reversal_date,
            )
            db.refresh(reversal_voucher)

    stage_event(
        db,
        DomainEvent(
            event_type=EventType.FX_REVALUED,
            domain="gl",
            actor=payload.user_id,
            summary=f"期末外币重估（{payload.valuation_date}）完成：未实现收益 {total_gain}，未实现损失 {total_loss}",
            record_kind="journal_voucher",
            record_id=str(reval_voucher.id),
            route_hint=f"/gl/vouchers/{reval_voucher.id}",
            payload={
                "valuation_date": str(payload.valuation_date),
                "voucher_id": reval_voucher.id,
                "total_gain": str(total_gain),
                "total_loss": str(total_loss),
                "auto_post": payload.auto_post,
            },
        ),
    )

    return FxRevaluationOut(
        valuation_date=payload.valuation_date,
        reversal_date=payload.reversal_date,
        rate_type=normalize_currency_code(payload.rate_type, "rate_type"),
        valuation_method=payload.valuation_method,
        total_unrealized_gain=total_gain,
        total_unrealized_loss=total_loss,
        net_fx_impact=total_gain - total_loss,
        details=details,
        valuation_voucher=JournalVoucherOut.model_validate(reval_voucher),
        reversal_voucher=(
            JournalVoucherOut.model_validate(reversal_voucher)
            if reversal_voucher is not None
            else None
        ),
        posted_valuation=posted_reval,
        posted_reversal=posted_rev,
    )


def get_currency_rounding_precision(db: Session, code: str) -> Decimal:
    """公开无 ORM 泄漏的币种舍入精度查询，供子账模块按原币种精确计税/舍入。"""
    ccy = get_currency(db, code)
    return Decimal(ccy.rounding_precision)
