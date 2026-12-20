from __future__ import annotations

from dataclasses import dataclass
from datetime import date, datetime, timezone
from decimal import Decimal

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import (
    NotFoundError,
    RoundingPrecision,
    TransactionNo,
    ValidationError,
    split_debit_credit,
)
from app.core.state_machine import POSTABLE_DOCUMENT_SM, DocumentStatus
from app.infra.events import DomainEvent, EventType, stage_event
from app.modules.gl.models import (
    AccountType,
    AccountingPeriod,
    GlAccount,
    GlEntry,
    GlRegister,
    GlSequence,
    GlSetup,
    JournalVoucher,
    JournalVoucherLine,
)
from app.modules.gl.schemas import (
    GlEntryOut,
    GlRegisterOut,
    JournalVoucherOut,
    PostedVoucherOut,
    PostingPreviewOut,
    PreviewEntryOut,
)
from app.modules.gl.dimensions import validate_account_dimensions
from app.modules.gl.service import get_gl_setup
from app.modules.foundation import allocate_next_no, preview_next_no
from app.modules.gl.vouchers import (
    ensure_voucher_no_available,
    get_voucher,
    resolve_effective_no_series,
)


# ---------------------------------------------------------------------------
# 统一入账契约（供记账凭证、年末结转、汇兑重估、未来 AR/AP 模块统一调用）
# ---------------------------------------------------------------------------


@dataclass(frozen=True)
class PostingLineInput:
    """与具体单据解耦的标准过账行，任何业务模块只需构造该列表即可安全入总账。"""

    line_no: int
    account_id: int
    posting_date: date
    document_date: date
    document_no: str
    amount: Decimal
    description: str = ""
    correction: bool = False
    document_type: str | None = None
    external_document_no: str | None = None
    source_currency_code: str | None = None
    source_amount: Decimal | None = None
    acy_amount: Decimal | None = None
    dimension_set_id: int | None = None
    source_code: str | None = "GENJNL"
    reason_code: str | None = None
    batch_name: str | None = None
    system_created: bool = False
    is_closing_entry: bool = False


@dataclass(frozen=True)
class _PreparedEntry:
    line: PostingLineInput
    account: GlAccount
    debit: Decimal
    credit: Decimal
    acy_amount: Decimal
    acy_debit: Decimal
    acy_credit: Decimal


# ---------------------------------------------------------------------------
# 共享序号分配 & 日期/科目校验（供过账、冲销、结转共同复用）
# ---------------------------------------------------------------------------


def next_transaction_no(db: Session) -> TransactionNo:
    stmt = select(GlSequence).where(GlSequence.name == "transaction_no")
    if db.bind is not None and db.bind.dialect.name == "postgresql":
        stmt = stmt.with_for_update()
    seq = db.execute(stmt).scalar_one_or_none()
    if seq is None:
        seq = GlSequence(name="transaction_no", last_value=1)
        db.add(seq)
    else:
        seq.last_value += 1
    db.flush()
    return TransactionNo(seq.last_value)


def validate_posting_date(
    setup: GlSetup,
    posting_date: date,
    *,
    db: Session | None = None,
    is_closing_entry: bool = False,
) -> None:
    if setup.lock_date is not None and posting_date <= setup.lock_date:
        raise ValidationError(f"过账日期 {posting_date} 处于锁账日 {setup.lock_date} 之前或当天")
    if setup.allow_posting_from is not None and posting_date < setup.allow_posting_from:
        raise ValidationError(
            f"过账日期 {posting_date} 早于允许过账起始日 {setup.allow_posting_from}"
        )
    if setup.allow_posting_to is not None and posting_date > setup.allow_posting_to:
        raise ValidationError(
            f"过账日期 {posting_date} 晚于允许过账截止日 {setup.allow_posting_to}"
        )
    if db is not None and not is_closing_entry:
        closed_period = db.execute(
            select(AccountingPeriod).where(
                AccountingPeriod.starting_date <= posting_date,
                AccountingPeriod.end_date >= posting_date,
                AccountingPeriod.closed.is_(True),
            )
        ).scalar_one_or_none()
        if closed_period is not None:
            raise ValidationError(
                f"过账日期 {posting_date} 所在的会计期间 {closed_period.name} 已关闭，禁止写入普通分录"
            )


def validate_account_for_posting(account: GlAccount, *, system_created: bool) -> None:
    if account.account_type != AccountType.POSTING.value:
        raise ValidationError(
            f"科目 {account.code} 类型为 {account.account_type}，仅 Posting 科目允许过账"
        )
    if account.blocked:
        raise ValidationError(f"科目 {account.code} 已被禁用（Blocked）")
    if not account.direct_posting and not system_created:
        raise ValidationError(f"科目 {account.code} 禁止手工直接过账（direct_posting = false）")


# ---------------------------------------------------------------------------
# 核心过账引擎（纯领域管线，不依赖 JournalVoucher 表）
# ---------------------------------------------------------------------------


def _prepare_entries(db: Session, lines: list[PostingLineInput]) -> list[_PreparedEntry]:
    setup = get_gl_setup(db)
    active = [
        l for l in lines if l.amount != 0 or (l.acy_amount is not None and l.acy_amount != 0)
    ]
    if not active:
        raise ValidationError("没有可过账的非零金额行")

    lcy_prec = RoundingPrecision(setup.amount_rounding_precision)
    acy_prec = (
        RoundingPrecision(setup.acy_rounding_precision)
        if setup.acy_rounding_precision is not None
        else None
    )

    # 整张凭证均为平行/系统币计价且原币自身借贷平衡时，直取原币金额，彻底避免 LCY 来回折算尾差
    can_direct_copy_acy = (
        setup.additional_reporting_ccy is not None
        and all(
            l.acy_amount is None
            and l.source_currency_code is not None
            and l.source_currency_code.strip().upper() == setup.additional_reporting_ccy
            and l.source_amount is not None
            for l in active
        )
        and sum((l.source_amount for l in active if l.source_amount is not None), Decimal(0)) == 0
    )

    lcy_balance = Decimal(0)
    acy_balance = Decimal(0)
    all_acy_auto = setup.additional_reporting_ccy is not None
    prepared: list[_PreparedEntry] = []

    for line in active:
        validate_posting_date(setup, line.posting_date, db=db, is_closing_entry=line.is_closing_entry)
        account = db.get(GlAccount, line.account_id)
        if account is None:
            raise NotFoundError(f"科目 ID {line.account_id} 不存在")
        validate_account_for_posting(account, system_created=line.system_created)
        if not line.is_closing_entry:
            validate_account_dimensions(db, account, line.dimension_set_id)
            # Item 5a: 科目借贷方向锁（BC Table 15 Debit/Credit；冲销与年结豁免）
            if not line.correction and not line.system_created:
                if account.debit_credit == "debit" and line.amount < 0:
                    raise ValidationError(f"科目 {account.code} 仅允许借方过账，拒绝贷方金额 {line.amount}")
                if account.debit_credit == "credit" and line.amount > 0:
                    raise ValidationError(f"科目 {account.code} 仅允许贷方过账，拒绝借方金额 {line.amount}")
            # Item 5b: 科目单币种锁（Rust AccountCurrency::Only）
            if account.source_currency_code:
                if line.source_currency_code is not None and line.source_currency_code != account.source_currency_code:
                    raise ValidationError(
                        f"科目 {account.code} 绑定外币 {account.source_currency_code}，"
                        f"禁止过账 {line.source_currency_code} 分录"
                    )
                if (
                    not line.system_created
                    and account.source_currency_posting == "same_currency"
                    and line.source_currency_code != account.source_currency_code
                ):
                    raise ValidationError(
                        f"科目 {account.code} 要求同币种过账（{account.source_currency_code}），"
                        "请填写匹配的 source_currency_code 与 source_amount"
                    )

        if not lcy_prec.is_aligned(line.amount):
            raise ValidationError(
                f"第 {line.line_no} 行金额 {line.amount} 不符合本位币舍入精度 {lcy_prec.step}"
            )
        lcy_balance += line.amount

        if line.acy_amount is not None:
            acy = line.acy_amount
            all_acy_auto = False
        elif can_direct_copy_acy and line.source_amount is not None:
            acy = line.source_amount
        elif setup.additional_reporting_ccy is not None and line.amount != 0:
            from app.modules.gl.currencies import convert_amount

            acy = convert_amount(
                db,
                line.amount,
                setup.lcy_code,
                setup.additional_reporting_ccy,
                as_of_date=line.posting_date,
                rate_type="M",
                rounding_step=setup.acy_rounding_precision,
            )
        else:
            acy = Decimal(0)
        if acy_prec is not None and not acy_prec.is_aligned(acy):
            raise ValidationError(
                f"第 {line.line_no} 行附加币种金额 {acy} 不符合舍入精度 {acy_prec.step}"
            )
        acy_balance += acy

        debit, credit = split_debit_credit(line.amount, line.correction)
        acy_debit, acy_credit = split_debit_credit(acy, line.correction)
        prepared.append(
            _PreparedEntry(
                line=line,
                account=account,
                debit=debit,
                credit=credit,
                acy_amount=acy,
                acy_debit=acy_debit,
                acy_credit=acy_credit,
            )
        )

    # 若本位币已平衡且系统币全部由汇率自动折算，吸收微小舍入尾差（<= 行数 * 舍入步长）到最大金额行
    if (
        lcy_balance == 0
        and acy_balance != 0
        and all_acy_auto
        and acy_prec is not None
        and abs(acy_balance) <= acy_prec.step * Decimal(len(prepared))
    ):
        target_idx = max(range(len(prepared)), key=lambda i: abs(prepared[i].acy_amount))
        target = prepared[target_idx]
        adjusted_acy = target.acy_amount - acy_balance
        adj_acy_debit, adj_acy_credit = split_debit_credit(adjusted_acy, target.line.correction)
        prepared[target_idx] = _PreparedEntry(
            line=target.line,
            account=target.account,
            debit=target.debit,
            credit=target.credit,
            acy_amount=adjusted_acy,
            acy_debit=adj_acy_debit,
            acy_credit=adj_acy_credit,
        )
        acy_balance = Decimal(0)

    if lcy_balance != 0 or acy_balance != 0:
        raise ValidationError(f"借贷不平：本位币差额 = {lcy_balance}，附加币种差额 = {acy_balance}")

    return prepared


def preview_entries(db: Session, lines: list[PostingLineInput]) -> list[PreviewEntryOut]:
    """通用过账预览：运行全量校验与借贷试算，零数据库写入。"""
    prepared = _prepare_entries(db, lines)
    return [
        PreviewEntryOut(
            account_id=p.account.id,
            account_code=p.account.code,
            account_name=p.account.name,
            posting_date=p.line.posting_date,
            document_no=p.line.document_no,
            description=p.line.description,
            amount=p.line.amount,
            debit_amount=p.debit,
            credit_amount=p.credit,
            correction=p.line.correction,
            acy_amount=p.acy_amount,
            acy_debit_amount=p.acy_debit,
            acy_credit_amount=p.acy_credit,
        )
        for p in prepared
    ]


def post_entries(
    db: Session,
    lines: list[PostingLineInput],
    *,
    user_id: str,
    creation_date: date | None = None,
) -> tuple[TransactionNo, GlRegister, list[GlEntry]]:
    """
    封装后的统一总账入账引擎（对应 BC Gen. Jnl.-Post Line）：
    在当前数据库事务内原子生成 G/L Entry + G/L Register，返回 (transaction_no, register, entries)。
    """
    prepared = _prepare_entries(db, lines)
    tx_no = next_transaction_no(db)
    created_entries: list[GlEntry] = []

    for p in prepared:
        entry = GlEntry(
            transaction_no=int(tx_no),
            account_id=p.account.id,
            posting_date=p.line.posting_date,
            document_date=p.line.document_date,
            document_type=p.line.document_type,
            document_no=p.line.document_no,
            external_document_no=p.line.external_document_no,
            description=p.line.description,
            amount=p.line.amount,
            debit_amount=p.debit,
            credit_amount=p.credit,
            correction=p.line.correction,
            source_currency_code=p.line.source_currency_code,
            source_amount=p.line.source_amount,
            acy_amount=p.acy_amount,
            acy_debit_amount=p.acy_debit,
            acy_credit_amount=p.acy_credit,
            dimension_set_id=p.line.dimension_set_id,
            source_code=p.line.source_code,
            reason_code=p.line.reason_code,
            journal_batch_name=p.line.batch_name,
            system_created_entry=p.line.system_created,
            is_closing_entry=p.line.is_closing_entry,
            user_id=user_id,
            reversed=False,
        )
        db.add(entry)
        db.flush()
        created_entries.append(entry)

    reg = GlRegister(
        from_entry_no=created_entries[0].entry_no,
        to_entry_no=created_entries[-1].entry_no,
        creation_date=creation_date or date.today(),
        source_code=created_entries[0].source_code,
        journal_batch_name=created_entries[0].journal_batch_name,
        user_id=user_id,
        reversed=False,
    )
    db.add(reg)
    db.flush()

    for e in created_entries:
        db.refresh(e)
    db.refresh(reg)

    return tx_no, reg, created_entries


# ---------------------------------------------------------------------------
# 记账凭证适配层（将 JournalVoucher 转换为 PostingLineInput 并驱动状态机）
# ---------------------------------------------------------------------------


def _voucher_to_posting_lines(
    db: Session, voucher: JournalVoucher, *, effective_doc_no: str
) -> list[PostingLineInput]:
    raw_lines = list(
        db.execute(
            select(JournalVoucherLine)
            .where(JournalVoucherLine.voucher_id == voucher.id)
            .order_by(JournalVoucherLine.line_no.asc())
        )
        .scalars()
        .all()
    )
    return [
        PostingLineInput(
            line_no=l.line_no,
            account_id=l.account_id,
            posting_date=voucher.posting_date,
            document_date=voucher.document_date,
            document_no=effective_doc_no,
            amount=l.amount,
            description=l.description or voucher.description,
            correction=l.correction,
            document_type=voucher.document_type,
            external_document_no=voucher.external_document_no,
            source_currency_code=l.source_currency_code,
            source_amount=l.source_amount,
            acy_amount=l.acy_amount,
            dimension_set_id=l.dimension_set_id,
            source_code=voucher.source_code,
            reason_code=voucher.reason_code,
            batch_name=effective_doc_no,
            system_created=voucher.system_created,
            is_closing_entry=voucher.is_closing_entry,
        )
        for l in raw_lines
    ]


def _preview_voucher_no(db: Session, voucher: JournalVoucher) -> str:
    if voucher.voucher_no is not None:
        return voucher.voucher_no
    series_code = resolve_effective_no_series(db, voucher.no_series_code)
    if series_code is not None:
        return preview_next_no(db, series_code, doc_date=voucher.posting_date)
    return f"JV-{voucher.id:06d}"


def _assign_voucher_no_on_post(db: Session, voucher: JournalVoucher) -> str:
    series_code = resolve_effective_no_series(db, voucher.no_series_code)
    if voucher.voucher_no is not None:
        ensure_voucher_no_available(
            db, voucher.voucher_no, series_code=series_code, exclude_voucher_id=voucher.id
        )
        return voucher.voucher_no
    if series_code is not None:
        assigned = allocate_next_no(db, series_code, doc_date=voucher.posting_date)
    else:
        assigned = f"JV-{voucher.id:06d}"
    ensure_voucher_no_available(
        db, assigned, series_code=series_code, exclude_voucher_id=voucher.id
    )
    voucher.voucher_no = assigned
    db.flush()
    return assigned


def preview_voucher(db: Session, voucher_id: int) -> PostingPreviewOut:
    voucher = get_voucher(db, voucher_id)
    label = voucher.voucher_no or f"#{voucher.id}"
    POSTABLE_DOCUMENT_SM.require_transition(
        DocumentStatus(voucher.status),
        DocumentStatus.POSTED,
        entity_label=f"记账凭证 {label}",
    )
    preview_no = _preview_voucher_no(db, voucher)
    entries = preview_entries(db, _voucher_to_posting_lines(db, voucher, effective_doc_no=preview_no))
    return PostingPreviewOut(
        voucher_id=voucher.id,
        voucher_no=preview_no,
        total_debit=sum((e.debit_amount for e in entries), Decimal(0)),
        total_credit=sum((e.credit_amount for e in entries), Decimal(0)),
        entries=entries,
    )


def post_voucher(
    db: Session,
    voucher_id: int,
    *,
    user_id: str,
    creation_date: date | None = None,
) -> PostedVoucherOut:
    voucher = get_voucher(db, voucher_id)
    label = voucher.voucher_no or f"#{voucher.id}"
    POSTABLE_DOCUMENT_SM.require_transition(
        DocumentStatus(voucher.status),
        DocumentStatus.POSTED,
        entity_label=f"记账凭证 {label}",
    )

    official_no = _assign_voucher_no_on_post(db, voucher)

    tx_no, reg, created_entries = post_entries(
        db,
        _voucher_to_posting_lines(db, voucher, effective_doc_no=official_no),
        user_id=user_id,
        creation_date=creation_date,
    )

    voucher.status = DocumentStatus.POSTED.value
    voucher.posted_transaction_no = int(tx_no)
    voucher.posted_register_no = reg.register_no
    voucher.posted_by = user_id
    voucher.posted_at = datetime.now(timezone.utc)
    db.flush()
    db.refresh(voucher)

    stage_event(
        db,
        DomainEvent(
            event_type=EventType.DOCUMENT_POSTED,
            domain="gl",
            actor=user_id,
            summary=f"记账凭证 {voucher.voucher_no} 已过账（事务号 #{int(tx_no)}，共 {len(created_entries)} 行分录）",
            record_kind="journal_voucher",
            record_id=str(voucher.id),
            route_hint=f"/gl/vouchers/{voucher.id}",
            payload={
                "voucher_id": voucher.id,
                "voucher_no": voucher.voucher_no,
                "transaction_no": int(tx_no),
                "register_no": reg.register_no,
                "entry_count": len(created_entries),
            },
        ),
    )

    return PostedVoucherOut(
        transaction_no=int(tx_no),
        voucher=JournalVoucherOut.model_validate(voucher),
        gl_register=GlRegisterOut.model_validate(reg),
        entries=[GlEntryOut.model_validate(e) for e in created_entries],
    )
