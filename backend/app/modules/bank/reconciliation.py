from __future__ import annotations

from datetime import datetime, timezone
from decimal import Decimal

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import AccountId, ConflictError, NotFoundError, ValidationError
from app.modules.bank.models import (
    BankDocumentType,
    BankLedgerEntry,
    BankReconciliation,
    BankReconciliationLine,
    ReconciliationStatus,
    StatementStatus,
)
from app.modules.bank.posting import post_bank_transaction
from app.modules.bank.schemas import (
    BankReconciliationCreate,
    BankReconciliationOut,
    BankReconLineOut,
    BankReconMatchIn,
    BankReconTestReportOut,
    BankTransactionPostIn,
)
from app.modules.bank.service import get_bank_account_model
from app.modules.gl import get_account, validate_account_for_posting


def _to_recon_out(recon: BankReconciliation) -> BankReconciliationOut:
    lines_total = sum((ln.statement_amount for ln in recon.lines), Decimal("0"))
    expected_ending = recon.balance_last_statement + lines_total
    diff = recon.statement_ending_balance - expected_ending
    return BankReconciliationOut(
        id=recon.id,
        bank_account_id=recon.bank_account_id,
        statement_no=recon.statement_no,
        statement_date=recon.statement_date,
        balance_last_statement=recon.balance_last_statement,
        statement_ending_balance=recon.statement_ending_balance,
        statement_lines_total=lines_total,
        difference=diff,
        status=recon.status,
        posted_at=recon.posted_at,
        created_at=recon.created_at,
        lines=[BankReconLineOut.model_validate(ln) for ln in recon.lines],
    )


def _get_recon_model(db: Session, recon_id: int) -> BankReconciliation:
    recon = db.get(BankReconciliation, recon_id)
    if recon is None:
        raise NotFoundError(f"银行对账单 {recon_id} 不存在")
    return recon


def create_reconciliation(
    db: Session, payload: BankReconciliationCreate
) -> BankReconciliationOut:
    bank = get_bank_account_model(db, payload.bank_account_id)
    stmt_no = payload.statement_no.strip()
    dup = db.scalar(
        select(BankReconciliation).where(
            BankReconciliation.bank_account_id == bank.id,
            BankReconciliation.statement_no == stmt_no,
        )
    )
    if dup is not None:
        raise ConflictError(f"银行账户 {bank.code} 的对账单号 {stmt_no} 已存在")

    last_bal = (
        payload.balance_last_statement
        if payload.balance_last_statement is not None
        else bank.last_statement_balance
    )
    recon = BankReconciliation(
        bank_account_id=bank.id,
        statement_no=stmt_no,
        statement_date=payload.statement_date,
        balance_last_statement=last_bal,
        statement_ending_balance=payload.statement_ending_balance,
        status=ReconciliationStatus.OPEN.value,
    )
    for idx, ln in enumerate(payload.lines, start=1):
        recon.lines.append(
            BankReconciliationLine(
                line_no=idx,
                transaction_date=ln.transaction_date,
                description=ln.description.strip(),
                statement_amount=ln.statement_amount,
                adjustment_gl_account_id=ln.adjustment_gl_account_id,
                adjustment_description=ln.adjustment_description.strip(),
            )
        )
    db.add(recon)
    db.flush()
    return _to_recon_out(recon)


def list_reconciliations(
    db: Session, *, bank_account_id: int | None = None
) -> list[BankReconciliationOut]:
    stmt = select(BankReconciliation).order_by(
        BankReconciliation.statement_date.desc(), BankReconciliation.id.desc()
    )
    if bank_account_id is not None:
        stmt = stmt.where(BankReconciliation.bank_account_id == bank_account_id)
    rows = db.scalars(stmt).all()
    return [_to_recon_out(r) for r in rows]


def get_reconciliation(db: Session, recon_id: int) -> BankReconciliationOut:
    return _to_recon_out(_get_recon_model(db, recon_id))


def match_reconciliation_line(
    db: Session, recon_id: int, payload: BankReconMatchIn
) -> BankReconciliationOut:
    recon = _get_recon_model(db, recon_id)
    if recon.status != ReconciliationStatus.OPEN.value:
        raise ConflictError("已过账的对账单禁止修改匹配关系")

    line = next((ln for ln in recon.lines if ln.id == payload.line_id), None)
    if line is None:
        raise NotFoundError(f"对账单行 {payload.line_id} 不存在")

    if payload.entry_no is not None and payload.adjustment_gl_account_id is not None:
        raise ValidationError("同一对账单行不能同时指定匹配流水与银行侧调整科目")

    if payload.adjustment_gl_account_id is not None:
        adj_acc = get_account(db, AccountId(payload.adjustment_gl_account_id))
        validate_account_for_posting(adj_acc, system_created=False)
        line.matched_entry_no = None
        line.adjustment_gl_account_id = adj_acc.id
        if payload.adjustment_description is not None:
            line.adjustment_description = payload.adjustment_description.strip()
        db.flush()
        return _to_recon_out(recon)

    if payload.entry_no is None:
        line.matched_entry_no = None
        line.adjustment_gl_account_id = None
        line.adjustment_description = ""
        db.flush()
        return _to_recon_out(recon)

    entry = db.get(BankLedgerEntry, payload.entry_no)
    if entry is None or entry.bank_account_id != recon.bank_account_id:
        raise NotFoundError(f"银行明细流水 {payload.entry_no} 不属于当前银行账户")
    if entry.reversed or not entry.open or entry.statement_status == StatementStatus.CLOSED.value:
        raise ConflictError(f"银行明细流水 {payload.entry_no} 已关闭、已冲销或已对账")
    if entry.posting_date > recon.statement_date:
        raise ValidationError(
            f"流水过账日期 {entry.posting_date} 晚于对账单截止日期 {recon.statement_date}"
        )
    if entry.amount != line.statement_amount:
        raise ValidationError(
            f"流水金额 {entry.amount} 与对账单行金额 {line.statement_amount} 不一致"
        )
    already_used = any(
        other.id != line.id and other.matched_entry_no == entry.entry_no
        for other in recon.lines
    )
    if already_used:
        raise ConflictError(f"银行明细流水 {entry.entry_no} 已被本对账单其他行匹配")

    line.matched_entry_no = entry.entry_no
    line.adjustment_gl_account_id = None
    db.flush()
    return _to_recon_out(recon)


def auto_match_reconciliation(
    db: Session, recon_id: int, *, max_day_diff: int = 5
) -> BankReconciliationOut:
    """按精确金额 + 交易日期临近度自动勾兑未匹配对账单行（自动跳过已设调整科目的行及未来日期/已冲销流水）。"""
    recon = _get_recon_model(db, recon_id)
    if recon.status != ReconciliationStatus.OPEN.value:
        raise ConflictError("已过账的对账单禁止自动匹配")

    used_entries = {ln.matched_entry_no for ln in recon.lines if ln.matched_entry_no is not None}
    open_entries = list(
        db.scalars(
            select(BankLedgerEntry)
            .where(
                BankLedgerEntry.bank_account_id == recon.bank_account_id,
                BankLedgerEntry.open.is_(True),
                BankLedgerEntry.reversed.is_(False),
                BankLedgerEntry.posting_date <= recon.statement_date,
            )
            .order_by(BankLedgerEntry.posting_date, BankLedgerEntry.entry_no)
        ).all()
    )

    for ln in recon.lines:
        if ln.matched_entry_no is not None or ln.adjustment_gl_account_id is not None:
            continue
        candidates = [
            e
            for e in open_entries
            if e.entry_no not in used_entries
            and e.amount == ln.statement_amount
            and abs((e.posting_date - ln.transaction_date).days) <= max_day_diff
        ]
        if candidates:
            candidates.sort(key=lambda e: (abs((e.posting_date - ln.transaction_date).days), e.entry_no))
            best = candidates[0]
            ln.matched_entry_no = best.entry_no
            used_entries.add(best.entry_no)

    db.flush()
    return _to_recon_out(recon)


def test_reconciliation(db: Session, recon_id: int) -> BankReconTestReportOut:
    """
    BC Codeunit 373 / Rust test_reconciliation_draft 对账过账前只读体检报告：
    汇总余额链条、期末差额、每行勾兑或银行侧调整项合法性，不写入任何数据。
    """
    recon = _get_recon_model(db, recon_id)
    bank = get_bank_account_model(db, recon.bank_account_id)
    errors: list[str] = []

    if recon.status != ReconciliationStatus.OPEN.value:
        errors.append("该银行对账单已过账")

    if recon.status == ReconciliationStatus.OPEN.value and recon.balance_last_statement != bank.last_statement_balance:
        errors.append(
            f"期初余额 {recon.balance_last_statement} 与银行账户末次已过账对账余额 "
            f"{bank.last_statement_balance} 不一致（存在断期风险）"
        )

    lines_total = sum((ln.statement_amount for ln in recon.lines), Decimal("0"))
    calc_ending = recon.balance_last_statement + lines_total
    diff = recon.statement_ending_balance - calc_ending
    if diff != Decimal("0"):
        errors.append(
            f"对账单期末余额不平：期初 {recon.balance_last_statement} + 明细合计 {lines_total} "
            f"= {calc_ending}，与填报期末余额 {recon.statement_ending_balance} 差额 {diff}"
        )

    seen_entry_nos: set[int] = set()
    matched_count = 0
    adjustment_count = 0
    unmatched_count = 0

    for ln in recon.lines:
        if ln.matched_entry_no is not None and ln.adjustment_gl_account_id is not None:
            errors.append(f"第 {ln.line_no} 行同时存在匹配流水与调整科目")
            continue

        if ln.matched_entry_no is not None:
            matched_count += 1
            if ln.matched_entry_no in seen_entry_nos:
                errors.append(f"第 {ln.line_no} 行重复匹配了银行流水 {ln.matched_entry_no}")
                continue
            seen_entry_nos.add(ln.matched_entry_no)
            entry = db.get(BankLedgerEntry, ln.matched_entry_no)
            if entry is None or entry.bank_account_id != recon.bank_account_id:
                errors.append(f"第 {ln.line_no} 行匹配的流水 {ln.matched_entry_no} 不存在或不属于当前账户")
                continue
            if recon.status == ReconciliationStatus.OPEN.value and (entry.reversed or not entry.open):
                errors.append(f"第 {ln.line_no} 行匹配的流水 {ln.matched_entry_no} 已关闭或已冲销")
            if entry.posting_date > recon.statement_date:
                errors.append(
                    f"第 {ln.line_no} 行匹配流水日期 {entry.posting_date} 晚于对账截止日 {recon.statement_date}"
                )
            if entry.amount != ln.statement_amount:
                errors.append(
                    f"第 {ln.line_no} 行金额 {ln.statement_amount} 与匹配流水 {entry.entry_no} 金额 {entry.amount} 不一致"
                )
        elif ln.adjustment_gl_account_id is not None:
            adjustment_count += 1
            if ln.statement_amount == Decimal("0"):
                errors.append(f"第 {ln.line_no} 行调整金额不能为 0")
            try:
                adj_acc = get_account(db, AccountId(ln.adjustment_gl_account_id))
                validate_account_for_posting(adj_acc, system_created=False)
            except Exception as exc:
                errors.append(f"第 {ln.line_no} 行调整科目无效：{exc}")
        else:
            unmatched_count += 1
            errors.append(f"第 {ln.line_no} 行尚未匹配银行流水，也未指定银行侧调整科目")

    return BankReconTestReportOut(
        reconciliation_id=recon.id,
        statement_no=recon.statement_no,
        statement_date=recon.statement_date,
        is_ready_to_post=len(errors) == 0,
        opening_balance=recon.balance_last_statement,
        bank_last_statement_balance=bank.last_statement_balance,
        statement_ending_balance=recon.statement_ending_balance,
        calculated_ending_balance=calc_ending,
        difference=diff,
        total_lines=len(recon.lines),
        matched_count=matched_count,
        adjustment_count=adjustment_count,
        unmatched_count=unmatched_count,
        errors=errors,
    )


def post_reconciliation(
    db: Session, recon_id: int, *, user_id: str = "system"
) -> BankReconciliationOut:
    """
    过账银行对账单（对齐 BC Codeunit 370 & Rust worksheet/posting.rs）：
    1. 先执行只读体检 test_reconciliation，任何异常整笔拒绝；
    2. 对配置了 adjustment_gl_account_id 的银行侧未入账行（手续费/利息等）在同一事务内原子过账到银行子账 + GL；
    3. 原子关闭全部已匹配 BankLedgerEntry（写入 statement_no & statement_line_no）并更新 bank_account 末次余额。
    """
    recon = _get_recon_model(db, recon_id)
    if recon.status != ReconciliationStatus.OPEN.value:
        raise ConflictError("该银行对账单已过账")

    report = test_reconciliation(db, recon_id)
    if not report.is_ready_to_post:
        raise ValidationError("对账单未通过过账前体检：" + "；".join(report.errors))

    # 在同一 DB 事务中原子过账银行侧调整项（银行手续费、利息等）
    for ln in recon.lines:
        if ln.matched_entry_no is None and ln.adjustment_gl_account_id is not None:
            doc_no = f"REC-{recon.statement_no}-L{ln.line_no}"[:40]
            desc = ln.adjustment_description or ln.description or f"Bank Recon Adj {recon.statement_no}"
            posted = post_bank_transaction(
                db,
                BankTransactionPostIn(
                    bank_account_id=recon.bank_account_id,
                    posting_date=ln.transaction_date,
                    document_type=BankDocumentType.ADJUSTMENT,
                    document_no=doc_no,
                    amount=ln.statement_amount,
                    counterpart_gl_account_id=ln.adjustment_gl_account_id,
                    description=desc,
                ),
                user_id=user_id,
            )
            ln.matched_entry_no = posted.entries[0].entry_no

    for ln in recon.lines:
        entry = db.get(BankLedgerEntry, ln.matched_entry_no)
        assert entry is not None
        entry.open = False
        entry.remaining_amount = Decimal("0")
        entry.statement_status = StatementStatus.CLOSED.value
        entry.statement_no = recon.statement_no
        entry.statement_line_no = ln.line_no

    bank = get_bank_account_model(db, recon.bank_account_id)
    bank.last_statement_no = recon.statement_no
    bank.last_statement_balance = recon.statement_ending_balance

    recon.status = ReconciliationStatus.POSTED.value
    recon.posted_at = datetime.now(timezone.utc)
    db.flush()
    return _to_recon_out(recon)
