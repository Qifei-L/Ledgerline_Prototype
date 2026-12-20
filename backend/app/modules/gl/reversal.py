from __future__ import annotations

from datetime import date

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, NotFoundError, ValidationError, split_debit_credit
from app.core.state_machine import POSTABLE_DOCUMENT_SM, DocumentStatus
from app.infra.events import DomainEvent, EventType, stage_event
from app.modules.gl.models import GlAccount, GlEntry, GlRegister, JournalVoucher
from app.modules.gl.posting import (
    next_transaction_no,
    validate_account_for_posting,
    validate_posting_date,
)
from app.modules.gl.schemas import (
    GlEntryOut,
    GlRegisterOut,
    JournalVoucherOut,
    PostedVoucherOut,
)
from app.modules.gl.service import get_gl_setup
from app.modules.gl.vouchers import get_voucher


def reverse_transaction(
    db: Session,
    transaction_no: int,
    *,
    reversal_date: date,
    use_correction: bool,
    user_id: str,
    reason_code: str | None = None,
    allow_subledger: bool = False,
) -> PostedVoucherOut:
    """
    按 BC 规则冲销整笔 Transaction，并联动更新来源凭证头状态为 reversed：
    - use_correction=True：红字冲销（Storno，借/贷发生额记负，抵消原发生额）
    - use_correction=False：普通反向冲销（借贷互换）
    """
    setup = get_gl_setup(db)
    validate_posting_date(setup, reversal_date, db=db)

    stmt = (
        select(GlEntry)
        .where(GlEntry.transaction_no == transaction_no)
        .order_by(GlEntry.entry_no.asc())
    )
    if db.bind is not None and db.bind.dialect.name == "postgresql":
        stmt = stmt.with_for_update()

    originals = list(db.execute(stmt).scalars().all())
    if not originals:
        raise NotFoundError(f"未找到事务号为 {transaction_no} 的总账分录")

    if not allow_subledger:
        _gl_native_sources = {None, "", "GENJNL", "CLSINCOME", "FXREVAL"}
        subledger_sources = sorted({e.source_code for e in originals if e.source_code not in _gl_native_sources})
        if subledger_sources:
            raise ConflictError(
                f"交易号 {transaction_no} 来源于子账模块 ({', '.join(subledger_sources)})，禁止从总账侧裸冲销，请从来源子账发起冲销"
            )

    for orig in originals:
        if orig.reversed_entry_no is not None:
            raise ConflictError(
                f"分录 {orig.entry_no}（事务 {transaction_no}）本身是冲销分录，禁止二次冲销"
            )
        if orig.reversed or orig.reversed_by_entry_no is not None:
            raise ConflictError(f"分录 {orig.entry_no}（事务 {transaction_no}）已经冲销，禁止重复冲销")
        if reversal_date < orig.posting_date:
            raise ValidationError(
                f"冲销日期 {reversal_date} 不能早于原分录过账日期 {orig.posting_date}"
            )
        account = db.get(GlAccount, orig.account_id)
        if account is None:
            raise NotFoundError(f"科目 ID {orig.account_id} 不存在")
        validate_account_for_posting(account, system_created=True)

    # 若该事务源自记账凭证头，通过状态机校验并流转 posted -> reversed
    source_voucher = db.execute(
        select(JournalVoucher).where(JournalVoucher.posted_transaction_no == transaction_no)
    ).scalar_one_or_none()
    if source_voucher is not None:
        POSTABLE_DOCUMENT_SM.require_transition(
            DocumentStatus(source_voucher.status),
            DocumentStatus.REVERSED,
            entity_label=f"记账凭证 {source_voucher.voucher_no}",
        )

    rev_tx_no = next_transaction_no(db)
    new_entries: list[GlEntry] = []

    for orig in originals:
        rev_amount = -orig.amount
        rev_acy = -orig.acy_amount
        rev_source = -orig.source_amount if orig.source_amount is not None else None
        debit, credit = split_debit_credit(rev_amount, use_correction)
        acy_debit, acy_credit = split_debit_credit(rev_acy, use_correction)

        rev_entry = GlEntry(
            transaction_no=int(rev_tx_no),
            account_id=orig.account_id,
            posting_date=reversal_date,
            document_date=reversal_date,
            document_type=orig.document_type,
            document_no=orig.document_no,
            external_document_no=orig.external_document_no,
            description=f"Reversal of entry {orig.entry_no}",
            amount=rev_amount,
            debit_amount=debit,
            credit_amount=credit,
            correction=use_correction,
            source_currency_code=orig.source_currency_code,
            source_amount=rev_source,
            acy_amount=rev_acy,
            acy_debit_amount=acy_debit,
            acy_credit_amount=acy_credit,
            dimension_set_id=orig.dimension_set_id,
            source_code=orig.source_code,
            reason_code=reason_code or orig.reason_code,
            journal_batch_name=orig.journal_batch_name,
            system_created_entry=True,
            user_id=user_id,
            reversed=True,
            reversed_entry_no=orig.entry_no,
        )
        db.add(rev_entry)
        db.flush()

        orig.reversed = True
        orig.reversed_by_entry_no = rev_entry.entry_no
        new_entries.append(rev_entry)

    reg = GlRegister(
        from_entry_no=new_entries[0].entry_no,
        to_entry_no=new_entries[-1].entry_no,
        creation_date=reversal_date,
        source_code=originals[0].source_code,
        journal_batch_name=originals[0].journal_batch_name,
        user_id=user_id,
        reversed=True,
    )
    db.add(reg)
    db.flush()

    if source_voucher is not None:
        source_voucher.status = DocumentStatus.REVERSED.value
        db.flush()
        db.refresh(source_voucher)

    for e in new_entries:
        db.refresh(e)
    db.refresh(reg)

    stage_event(
        db,
        DomainEvent(
            event_type=EventType.DOCUMENT_REVERSED,
            domain="gl",
            actor=user_id,
            summary=f"总账事务 #{transaction_no} 已冲销（冲销事务号 #{int(rev_tx_no)}，红字={use_correction}）",
            record_kind="journal_voucher" if source_voucher else "gl_transaction",
            record_id=str(source_voucher.id) if source_voucher else str(transaction_no),
            route_hint=f"/gl/vouchers/{source_voucher.id}" if source_voucher else f"/gl/entries?transaction_no={int(rev_tx_no)}",
            payload={
                "original_transaction_no": transaction_no,
                "reversal_transaction_no": int(rev_tx_no),
                "use_correction": use_correction,
                "voucher_id": source_voucher.id if source_voucher else None,
            },
        ),
    )

    return PostedVoucherOut(
        transaction_no=int(rev_tx_no),
        voucher=JournalVoucherOut.model_validate(source_voucher) if source_voucher else None,
        gl_register=GlRegisterOut.model_validate(reg),
        entries=[GlEntryOut.model_validate(e) for e in new_entries],
    )


def reverse_voucher(
    db: Session,
    voucher_id: int,
    *,
    reversal_date: date,
    use_correction: bool,
    user_id: str,
    reason_code: str | None = None,
) -> PostedVoucherOut:
    """按凭证 ID 快捷冲销：校验凭证状态为 posted 后自动定位 posted_transaction_no 执行冲销。"""
    voucher = get_voucher(db, voucher_id)
    POSTABLE_DOCUMENT_SM.require_transition(
        DocumentStatus(voucher.status),
        DocumentStatus.REVERSED,
        entity_label=f"记账凭证 {voucher.voucher_no}",
    )
    if voucher.posted_transaction_no is None:
        raise ConflictError(f"记账凭证 {voucher.voucher_no} 缺少已过账事务号，无法冲销")
    return reverse_transaction(
        db,
        voucher.posted_transaction_no,
        reversal_date=reversal_date,
        use_correction=use_correction,
        user_id=user_id,
        reason_code=reason_code,
    )


def mark_transaction_reversed(
    db: Session,
    *,
    original_tx_no: int,
    reversal_tx_no: int,
) -> None:
    """由上层编排模块（如 journals）在冲销总账事务落账后调用，统一维护 gl_entry / gl_register 唯一冲销状态源。"""
    originals = list(
        db.execute(
            select(GlEntry)
            .where(GlEntry.transaction_no == original_tx_no)
            .order_by(GlEntry.entry_no.asc())
        )
        .scalars()
        .all()
    )
    if not originals:
        raise NotFoundError(f"未找到原总账事务号: {original_tx_no}")

    for orig in originals:
        if orig.reversed_entry_no is not None:
            raise ConflictError(f"总账事务 {original_tx_no} 本身是冲销分录，禁止二次冲销")
        if orig.reversed or orig.reversed_by_entry_no is not None:
            raise ConflictError(f"总账事务 {original_tx_no} 已被冲销，禁止重复冲销")

    reversals = list(
        db.execute(
            select(GlEntry)
            .where(GlEntry.transaction_no == reversal_tx_no)
            .order_by(GlEntry.entry_no.asc())
        )
        .scalars()
        .all()
    )
    for idx, orig in enumerate(originals):
        orig.reversed = True
        if idx < len(reversals):
            rev = reversals[idx]
            orig.reversed_by_entry_no = rev.entry_no
            rev.reversed_entry_no = orig.entry_no

    first_eno = originals[0].entry_no
    last_eno = originals[-1].entry_no
    reg = db.execute(
        select(GlRegister).where(
            GlRegister.from_entry_no == first_eno,
            GlRegister.to_entry_no == last_eno,
        )
    ).scalar_one_or_none()
    if reg is not None:
        reg.reversed = True
    db.flush()
