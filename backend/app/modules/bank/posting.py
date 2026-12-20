from __future__ import annotations

from datetime import date
from decimal import Decimal

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, NotFoundError, ValidationError
from app.modules.bank.models import (
    BankAccount,
    BankDocumentType,
    BankLedgerEntry,
    StatementStatus,
)
from app.modules.bank.schemas import (
    BankLedgerEntryOut,
    BankPostedResultOut,
    BankReverseIn,
    BankTransactionPostIn,
    BankTransferPostIn,
)
from app.modules.bank.service import (
    get_bank_account_model,
    get_posting_group,
    resolve_bank_gl_account_id,
)
from app.modules.foundation import allocate_next_no
from app.modules.gl import (
    PostingLineInput,
    convert_amount,
    get_gl_setup,
    post_entries,
    reverse_transaction,
)


def _resolve_doc_no(db: Session, bank: BankAccount, explicit_no: str | None, posting_date: date) -> str:
    if explicit_no and explicit_no.strip():
        return explicit_no.strip()
    if bank.no_series_code:
        return allocate_next_no(db, bank.no_series_code, posting_date)
    raise ValidationError("请提供 document_no，或在银行账户上绑定默认编号序列 no_series_code")


def _to_lcy(db: Session, currency_code: str | None, amount: Decimal, posting_date: date) -> Decimal:
    if not currency_code:
        return amount
    setup = get_gl_setup(db)
    if currency_code == setup.lcy_code:
        return amount
    return convert_amount(
        db,
        amount,
        currency_code,
        setup.lcy_code,
        as_of_date=posting_date,
        rounding_step=setup.amount_rounding_precision,
    )


def record_subledger_entry(
    db: Session,
    *,
    bank_account_id: int,
    posting_date: date,
    document_type: str,
    document_no: str,
    description: str,
    amount: Decimal,
    amount_lcy: Decimal,
    gl_transaction_no: int,
    gl_entry_no: int,
) -> BankLedgerEntry:
    """
    公开契约：供上层模块（receivables / payables / payment_recon）在同事务调用 gl.post_entries 后，
    写入一一锚定的 BankLedgerEntry。
    """
    bank = get_bank_account_model(db, bank_account_id)
    if bank.blocked:
        raise ConflictError(f"银行账户 {bank.code} 已停用，禁止过账")

    entry = BankLedgerEntry(
        bank_account_id=bank.id,
        posting_date=posting_date,
        document_type=document_type,
        document_no=document_no,
        description=description,
        currency_code=bank.currency_code,
        amount=amount,
        amount_lcy=amount_lcy,
        remaining_amount=amount,
        open=True,
        statement_status=StatementStatus.OPEN.value,
        gl_transaction_no=gl_transaction_no,
        gl_entry_no=gl_entry_no,
    )
    db.add(entry)
    db.flush()
    return entry


def post_bank_transaction(
    db: Session, payload: BankTransactionPostIn, *, user_id: str
) -> BankPostedResultOut:
    """单笔银行收款/付款/手续费过账：原子写入 G/L Entry（经由过账组映射科目）与 BankLedgerEntry。"""
    if payload.amount == 0:
        raise ValidationError("银行交易金额不能为 0")

    bank = get_bank_account_model(db, payload.bank_account_id)
    if bank.blocked:
        raise ConflictError(f"银行账户 {bank.code} 已停用，禁止过账")

    group = get_posting_group(db, bank.posting_group_code)
    doc_date = payload.document_date or payload.posting_date
    doc_no = _resolve_doc_no(db, bank, payload.document_no, payload.posting_date)
    amount_lcy = _to_lcy(db, bank.currency_code, payload.amount, payload.posting_date)

    # 银行行（system_created=True 允许过账到禁止手工直记的控制科目）+ 对方科目行
    gl_lines = [
        PostingLineInput(
            line_no=1,
            account_id=group.gl_account_id,
            posting_date=payload.posting_date,
            document_date=doc_date,
            document_no=doc_no,
            amount=amount_lcy,
            description=payload.description or f"{bank.code} {payload.document_type.value}",
            document_type=payload.document_type.value,
            external_document_no=payload.external_document_no,
            source_currency_code=bank.currency_code,
            source_amount=payload.amount if bank.currency_code else None,
            dimension_set_id=payload.dimension_set_id,
            source_code=payload.source_code,
            system_created=True,
        ),
        PostingLineInput(
            line_no=2,
            account_id=payload.counterpart_gl_account_id,
            posting_date=payload.posting_date,
            document_date=doc_date,
            document_no=doc_no,
            amount=-amount_lcy,
            description=payload.description or f"{bank.code} {payload.document_type.value}",
            document_type=payload.document_type.value,
            external_document_no=payload.external_document_no,
            dimension_set_id=payload.dimension_set_id,
            source_code=payload.source_code,
            system_created=False,
        ),
    ]

    tx_no, _reg, gl_entries = post_entries(db, gl_lines, user_id=user_id)
    bank_entry = record_subledger_entry(
        db,
        bank_account_id=bank.id,
        posting_date=payload.posting_date,
        document_type=payload.document_type.value,
        document_no=doc_no,
        description=payload.description or f"{bank.code} {payload.document_type.value}",
        amount=payload.amount,
        amount_lcy=amount_lcy,
        gl_transaction_no=int(tx_no),
        gl_entry_no=gl_entries[0].entry_no,
    )
    return BankPostedResultOut(
        gl_transaction_no=int(tx_no),
        entries=[BankLedgerEntryOut.model_validate(bank_entry)],
    )


def post_bank_transfer(
    db: Session, payload: BankTransferPostIn, *, user_id: str
) -> BankPostedResultOut:
    """银行间资金划拨：单笔 G/L Transaction 同时贷记转出银行、借记转入银行并生成两条子账明细。"""
    if payload.from_bank_account_id == payload.to_bank_account_id:
        raise ValidationError("转出与转入不能为同一个银行账户")

    src = get_bank_account_model(db, payload.from_bank_account_id)
    dst = get_bank_account_model(db, payload.to_bank_account_id)
    if src.blocked or dst.blocked:
        raise ConflictError("转出或转入银行账户已停用，禁止划拨")

    src_group = get_posting_group(db, src.posting_group_code)
    dst_group = get_posting_group(db, dst.posting_group_code)

    doc_date = payload.document_date or payload.posting_date
    doc_no = _resolve_doc_no(db, src, payload.document_no, payload.posting_date)

    from_amount = payload.amount
    to_amount = payload.to_amount if payload.to_amount is not None else from_amount
    if src.currency_code == dst.currency_code and to_amount != from_amount:
        raise ValidationError("同币种银行划拨时，转入金额必须等于转出金额")

    amount_lcy = _to_lcy(db, src.currency_code, from_amount, payload.posting_date)
    desc = payload.description or f"Transfer {src.code} -> {dst.code}"

    gl_lines = [
        PostingLineInput(
            line_no=1,
            account_id=src_group.gl_account_id,
            posting_date=payload.posting_date,
            document_date=doc_date,
            document_no=doc_no,
            amount=-amount_lcy,
            description=desc,
            document_type=BankDocumentType.TRANSFER.value,
            source_currency_code=src.currency_code,
            source_amount=-from_amount if src.currency_code else None,
            source_code="BANK",
            system_created=True,
        ),
        PostingLineInput(
            line_no=2,
            account_id=dst_group.gl_account_id,
            posting_date=payload.posting_date,
            document_date=doc_date,
            document_no=doc_no,
            amount=amount_lcy,
            description=desc,
            document_type=BankDocumentType.TRANSFER.value,
            source_currency_code=dst.currency_code,
            source_amount=to_amount if dst.currency_code else None,
            source_code="BANK",
            system_created=True,
        ),
    ]

    tx_no, _reg, gl_entries = post_entries(db, gl_lines, user_id=user_id)
    out_entry = record_subledger_entry(
        db,
        bank_account_id=src.id,
        posting_date=payload.posting_date,
        document_type=BankDocumentType.TRANSFER.value,
        document_no=doc_no,
        description=desc,
        amount=-from_amount,
        amount_lcy=-amount_lcy,
        gl_transaction_no=int(tx_no),
        gl_entry_no=gl_entries[0].entry_no,
    )
    in_entry = record_subledger_entry(
        db,
        bank_account_id=dst.id,
        posting_date=payload.posting_date,
        document_type=BankDocumentType.TRANSFER.value,
        document_no=doc_no,
        description=desc,
        amount=to_amount,
        amount_lcy=amount_lcy,
        gl_transaction_no=int(tx_no),
        gl_entry_no=gl_entries[1].entry_no,
    )
    return BankPostedResultOut(
        gl_transaction_no=int(tx_no),
        entries=[
            BankLedgerEntryOut.model_validate(out_entry),
            BankLedgerEntryOut.model_validate(in_entry),
        ],
    )


def reverse_bank_entry(
    db: Session, entry_no: int, payload: BankReverseIn, *, user_id: str
) -> BankPostedResultOut:
    """
    冲销银行明细流水（对齐 BC Codeunit 179 & Rust flows/bank_reverse.rs）：
    - 联动查出同一 gl_transaction_no 下的全部银行子账流水（如跨币种银行互转的转出/转入双边）；
    - 只要任一边已完成对账勾兑或已被冲销，整笔拒绝冲销；
    - 原子冲销总账 G/L Transaction 并为每一边追加对应的反向 BankLedgerEntry。
    """
    orig = db.get(BankLedgerEntry, entry_no)
    if orig is None:
        raise NotFoundError(f"银行明细流水 {entry_no} 不存在")

    siblings = list(
        db.scalars(
            select(BankLedgerEntry)
            .where(BankLedgerEntry.gl_transaction_no == orig.gl_transaction_no)
            .order_by(BankLedgerEntry.entry_no)
        ).all()
    )
    for sib in siblings:
        if sib.reversed:
            raise ConflictError(f"银行明细流水 {sib.entry_no} 已被冲销")
        if sib.statement_status == StatementStatus.CLOSED.value or not sib.open:
            raise ConflictError(
                f"银行明细流水 {sib.entry_no}（同事务 #{orig.gl_transaction_no}）已完成对账勾兑，禁止冲销"
            )

    rev_gl = reverse_transaction(
        db,
        orig.gl_transaction_no,
        reversal_date=payload.reversal_date,
        use_correction=payload.use_correction,
        user_id=user_id,
        reason_code=payload.reason_code,
        allow_subledger=True,
    )
    gl_by_account = {e.account_id: e.entry_no for e in rev_gl.entries}
    fallback_gl_entry = rev_gl.entries[0].entry_no if rev_gl.entries else orig.gl_entry_no

    created: list[BankLedgerEntry] = []
    for sib in siblings:
        bank_gl_id = resolve_bank_gl_account_id(db, sib.bank_account_id)
        rev_gl_entry_no = gl_by_account.get(bank_gl_id, fallback_gl_entry)
        rev_entry = BankLedgerEntry(
            bank_account_id=sib.bank_account_id,
            posting_date=payload.reversal_date,
            document_type=BankDocumentType.REVERSAL.value,
            document_no=sib.document_no,
            description=f"Reversal of #{sib.entry_no}: {sib.description}",
            currency_code=sib.currency_code,
            amount=-sib.amount,
            amount_lcy=-sib.amount_lcy,
            remaining_amount=Decimal("0"),
            open=False,
            statement_status=StatementStatus.CLOSED.value,
            gl_transaction_no=rev_gl.transaction_no,
            gl_entry_no=rev_gl_entry_no,
            reversed=True,
        )
        db.add(rev_entry)
        db.flush()

        sib.reversed = True
        sib.reversed_by_entry_no = rev_entry.entry_no
        sib.open = False
        sib.remaining_amount = Decimal("0")
        sib.statement_status = StatementStatus.CLOSED.value
        created.append(rev_entry)

    db.flush()
    return BankPostedResultOut(
        gl_transaction_no=rev_gl.transaction_no,
        entries=[BankLedgerEntryOut.model_validate(e) for e in created],
    )


def assert_bank_tx_reversible(db: Session, original_tx_no: int) -> None:
    """跨模块冲销前置守卫：校验该总账事务对应的银行子账流水均未对账且未被冲销。"""
    entries = list(
        db.execute(
            select(BankLedgerEntry).where(BankLedgerEntry.gl_transaction_no == original_tx_no)
        )
        .scalars()
        .all()
    )
    for e in entries:
        if e.reversed:
            raise ConflictError(f"银行流水 #{e.entry_no} 已冲销，禁止重复冲销")
        if e.statement_status == StatementStatus.CLOSED.value or not e.open:
            raise ConflictError(f"银行流水 #{e.entry_no} 已完成银行对账（已结清），禁止冲销")
