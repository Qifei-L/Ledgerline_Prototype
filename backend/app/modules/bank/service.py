from __future__ import annotations

from datetime import date
from dataclasses import dataclass
from decimal import Decimal

from sqlalchemy import func, select
from sqlalchemy.orm import Session

from app.core.primitives import (
    AccountId,
    ConflictError,
    NotFoundError,
    ValidationError,
    normalize_code,
    normalize_currency_code,
)
from app.modules.bank.models import (
    BalAccountType,
    BankAccount,
    BankLedgerEntry,
    BankPostingGroup,
    PaymentMethod,
)
from app.modules.bank.schemas import (
    BankGlTieReportOut,
    BankGlTieRowOut,
    BankAccountCreate,
    BankAccountOut,
    BankAccountUpdate,
    BankPostingGroupOut,
    BankPostingGroupUpsert,
    PaymentMethodOut,
    PaymentMethodUpsert,
)
from app.modules.gl import get_account, get_gl_setup, get_trial_balance, register_account_delete_guard, register_direct_posting_guard, validate_account_for_posting


# --- 银行过账组 ---


def list_posting_groups(db: Session) -> list[BankPostingGroupOut]:
    rows = db.scalars(select(BankPostingGroup).order_by(BankPostingGroup.code)).all()
    return [BankPostingGroupOut.model_validate(r) for r in rows]


def get_posting_group(db: Session, code: str) -> BankPostingGroup:
    norm = normalize_code(code, field_name="posting_group_code")
    group = db.get(BankPostingGroup, norm)
    if group is None:
        raise NotFoundError(f"银行过账组 {norm} 不存在")
    return group


def _bank_direct_posting_guard(db: Session, account_id: int, account_code: str) -> str | None:
    """Rust account_guards.rs 守卫：禁止对已绑定银行过账组的控制科目重新开启 direct_posting。"""
    group = db.scalar(
        select(BankPostingGroup).where(BankPostingGroup.gl_account_id == account_id)
    )
    if group is not None:
        return (
            f"总账科目 {account_code} 已绑定银行过账组 {group.code}，属于银行控制科目，"
            "必须通过银行子账过账，禁止开启 direct_posting"
        )
    return None


def _bank_account_delete_guard(db: Session, account_id: int, account_code: str) -> str | None:
    group = db.scalar(
        select(BankPostingGroup).where(BankPostingGroup.gl_account_id == account_id)
    )
    if group is not None:
        return f"总账科目 {account_code} 已被银行过账组 {group.code} 引用，禁止删除"
    pm = db.scalar(
        select(PaymentMethod).where(
            PaymentMethod.bal_account_type == BalAccountType.GL_ACCOUNT.value,
            PaymentMethod.bal_account_id == account_id,
        )
    )
    if pm is not None:
        return f"总账科目 {account_code} 已被付款方式 {pm.code} 引用，禁止删除"
    return None


def register_bank_gl_guards() -> None:
    """应用启动时向 GL 注册银行控制科目守卫（IoC 反转，保持 6 层零循环依赖）。"""
    register_direct_posting_guard(_bank_direct_posting_guard)
    register_account_delete_guard(_bank_account_delete_guard)


@dataclass(frozen=True)
class BankAccountRef:
    """只读银行账户公开引用 DTO，防止上游模块直接拿到并篡改 BankAccount ORM 对象。"""

    id: int
    code: str
    name: str
    currency_code: str | None
    posting_group_code: str
    gl_account_id: int
    blocked: bool


def upsert_posting_group(db: Session, payload: BankPostingGroupUpsert) -> BankPostingGroupOut:
    code = normalize_code(payload.code, field_name="posting_group_code")
    gl_acc = get_account(db, AccountId(payload.gl_account_id))
    validate_account_for_posting(gl_acc, system_created=True)
    if gl_acc.income_balance != "balance_sheet" or (
        gl_acc.account_category is not None and gl_acc.account_category != "assets"
    ):
        raise ValidationError(
            f"银行过账组 {code} 必须绑定资产负债表资产类总账科目（当前科目 {gl_acc.code} 不符合）"
        )
    if gl_acc.direct_posting:
        raise ValidationError(
            f"银行过账组 {code} 绑定的控制科目 {gl_acc.code} 必须关闭 direct_posting（direct_posting=False）"
        )

    group = db.get(BankPostingGroup, code)
    if group is None:
        group = BankPostingGroup(
            code=code,
            name=payload.name.strip(),
            gl_account_id=gl_acc.id,
        )
        db.add(group)
    else:
        if group.gl_account_id != gl_acc.id:
            has_entries = (
                db.scalar(
                    select(func.count(BankLedgerEntry.entry_no))
                    .join(BankAccount, BankAccount.id == BankLedgerEntry.bank_account_id)
                    .where(BankAccount.posting_group_code == group.code)
                )
                or 0
            )
            if has_entries > 0:
                raise ConflictError(
                    f"银行过账组 {group.code} 下的银行账户已有 {has_entries} 条历史流水，禁止更换控制科目"
                )
        group.name = payload.name.strip()
        group.gl_account_id = gl_acc.id
    db.flush()
    return BankPostingGroupOut.model_validate(group)


def delete_posting_group(db: Session, code: str) -> None:
    group = get_posting_group(db, code)
    in_use = db.scalar(
        select(func.count(BankAccount.id)).where(BankAccount.posting_group_code == group.code)
    ) or 0
    if in_use > 0:
        raise ConflictError(f"银行过账组 {group.code} 已被 {in_use} 个银行账户引用，无法删除")
    db.delete(group)
    db.flush()


def resolve_bank_gl_account_id(db: Session, bank_account_id: int) -> int:
    """公开契约：根据银行账户解析其过账组映射的总账控制科目 ID。"""
    bank = get_bank_account_model(db, bank_account_id)
    group = get_posting_group(db, bank.posting_group_code)
    return group.gl_account_id


# --- 银行账户 ---


def get_bank_account_model(db: Session, bank_account_id: int) -> BankAccount:
    bank = db.get(BankAccount, bank_account_id)
    if bank is None:
        raise NotFoundError(f"银行账户 {bank_account_id} 不存在")
    return bank


def get_bank_account_ref(db: Session, bank_account_id: int) -> BankAccountRef:
    """公开契约：返回只读银行账户引用 DTO（不暴露 ORM 对象）。"""
    bank = get_bank_account_model(db, bank_account_id)
    group = get_posting_group(db, bank.posting_group_code)
    return BankAccountRef(
        id=bank.id,
        code=bank.code,
        name=bank.name,
        currency_code=bank.currency_code,
        posting_group_code=bank.posting_group_code,
        gl_account_id=group.gl_account_id,
        blocked=bank.blocked,
    )


def get_bank_account_by_code(db: Session, code: str) -> BankAccountRef:
    norm = normalize_code(code, field_name="bank_account_code")
    bank = db.scalar(select(BankAccount).where(BankAccount.code == norm))
    if bank is None:
        raise NotFoundError(f"银行账户编码 {norm} 不存在")
    group = get_posting_group(db, bank.posting_group_code)
    return BankAccountRef(
        id=bank.id,
        code=bank.code,
        name=bank.name,
        currency_code=bank.currency_code,
        posting_group_code=bank.posting_group_code,
        gl_account_id=group.gl_account_id,
        blocked=bank.blocked,
    )


def _bank_balances(db: Session, bank_account_id: int) -> tuple[Decimal, Decimal]:
    entries = db.scalars(
        select(BankLedgerEntry).where(BankLedgerEntry.bank_account_id == bank_account_id)
    ).all()
    bal = sum((e.amount for e in entries), Decimal("0"))
    bal_lcy = sum((e.amount_lcy for e in entries), Decimal("0"))
    return bal, bal_lcy


def _to_bank_account_out(db: Session, bank: BankAccount) -> BankAccountOut:
    group = get_posting_group(db, bank.posting_group_code)
    bal, bal_lcy = _bank_balances(db, bank.id)
    return BankAccountOut(
        id=bank.id,
        code=bank.code,
        name=bank.name,
        bank_name=bank.bank_name,
        account_no=bank.account_no,
        swift_code=bank.swift_code,
        currency_code=bank.currency_code,
        posting_group_code=bank.posting_group_code,
        gl_account_id=group.gl_account_id,
        no_series_code=bank.no_series_code,
        blocked=bank.blocked,
        last_statement_no=bank.last_statement_no,
        last_statement_balance=bank.last_statement_balance,
        balance=bal,
        balance_lcy=bal_lcy,
        created_at=bank.created_at,
        updated_at=bank.updated_at,
    )


def create_bank_account(db: Session, payload: BankAccountCreate) -> BankAccountOut:
    code = normalize_code(payload.code, field_name="bank_account_code")
    if db.scalar(select(BankAccount).where(BankAccount.code == code)) is not None:
        raise ConflictError(f"银行账户编码 {code} 已存在")

    group = get_posting_group(db, payload.posting_group_code)
    ccy: str | None = None
    if payload.currency_code and payload.currency_code.strip():
        norm_ccy = normalize_currency_code(payload.currency_code)
        setup = get_gl_setup(db)
        ccy = None if norm_ccy == setup.lcy_code else norm_ccy

    no_series = (
        normalize_code(payload.no_series_code, field_name="no_series_code")
        if payload.no_series_code and payload.no_series_code.strip()
        else None
    )

    bank = BankAccount(
        code=code,
        name=payload.name.strip(),
        bank_name=payload.bank_name.strip(),
        account_no=payload.account_no.strip(),
        swift_code=payload.swift_code.strip().upper(),
        currency_code=ccy,
        posting_group_code=group.code,
        no_series_code=no_series,
        blocked=payload.blocked,
    )
    db.add(bank)
    db.flush()
    return _to_bank_account_out(db, bank)


def list_bank_accounts(db: Session, *, include_blocked: bool = True) -> list[BankAccountOut]:
    stmt = select(BankAccount).order_by(BankAccount.code)
    if not include_blocked:
        stmt = stmt.where(BankAccount.blocked.is_(False))
    rows = db.scalars(stmt).all()
    return [_to_bank_account_out(db, r) for r in rows]


def get_bank_account(db: Session, bank_account_id: int) -> BankAccountOut:
    return _to_bank_account_out(db, get_bank_account_model(db, bank_account_id))


def update_bank_account(
    db: Session, bank_account_id: int, payload: BankAccountUpdate
) -> BankAccountOut:
    bank = get_bank_account_model(db, bank_account_id)
    if payload.name is not None:
        bank.name = payload.name.strip()
    if payload.bank_name is not None:
        bank.bank_name = payload.bank_name.strip()
    if payload.account_no is not None:
        bank.account_no = payload.account_no.strip()
    if payload.swift_code is not None:
        bank.swift_code = payload.swift_code.strip().upper()
    if payload.posting_group_code is not None:
        group = get_posting_group(db, payload.posting_group_code)
        if group.code != bank.posting_group_code:
            has_entries = (
                db.scalar(
                    select(func.count(BankLedgerEntry.entry_no)).where(
                        BankLedgerEntry.bank_account_id == bank.id
                    )
                )
                or 0
            )
            if has_entries > 0:
                raise ConflictError(
                    f"银行账户 {bank.code} 已有 {has_entries} 条历史流水，禁止变更过账组"
                )
            bank.posting_group_code = group.code
    if payload.no_series_code is not None:
        bank.no_series_code = (
            normalize_code(payload.no_series_code, field_name="no_series_code")
            if payload.no_series_code.strip()
            else None
        )
    if payload.blocked is not None:
        bank.blocked = payload.blocked
    db.flush()
    return _to_bank_account_out(db, bank)


def delete_bank_account(db: Session, bank_account_id: int) -> None:
    bank = get_bank_account_model(db, bank_account_id)
    has_entries = db.scalar(
        select(func.count(BankLedgerEntry.entry_no)).where(
            BankLedgerEntry.bank_account_id == bank.id
        )
    ) or 0
    if has_entries > 0:
        raise ConflictError(f"银行账户 {bank.code} 已有 {has_entries} 条明细流水，禁止删除（请停用 blocked=true）")
    db.delete(bank)
    db.flush()


# --- 付款方式（对齐 Rust ledger/bank/src/payment_method.rs::BalAccount::check） ---


def list_payment_methods(db: Session) -> list[PaymentMethodOut]:
    rows = db.scalars(select(PaymentMethod).order_by(PaymentMethod.code)).all()
    return [PaymentMethodOut.model_validate(r) for r in rows]


def upsert_payment_method(db: Session, payload: PaymentMethodUpsert) -> PaymentMethodOut:
    code = normalize_code(payload.code, field_name="payment_method_code")
    bal_type = payload.bal_account_type
    bal_id = payload.bal_account_id

    if bal_type == BalAccountType.NONE:
        bal_id = None
    elif bal_type == BalAccountType.GL_ACCOUNT:
        if bal_id is None:
            raise ValidationError("bal_account_type=gl_account 时必须指定 bal_account_id")
        gl_acc = get_account(db, AccountId(bal_id))
        validate_account_for_posting(gl_acc, system_created=False)
        # 禁止付款方式直接指向银行过账组的控制科目（必须改用 bal_account_type=bank_account）
        used_by_bank_group = db.scalar(
            select(BankPostingGroup.code).where(BankPostingGroup.gl_account_id == gl_acc.id)
        )
        if used_by_bank_group is not None:
            raise ValidationError(
                f"科目 {gl_acc.code} 是银行过账组 {used_by_bank_group} 的控制科目，请改用 bal_account_type='bank_account'"
            )
    elif bal_type == BalAccountType.BANK_ACCOUNT:
        if bal_id is None:
            raise ValidationError("bal_account_type=bank_account 时必须指定 bal_account_id")
        get_bank_account_model(db, bal_id)

    pm = db.get(PaymentMethod, code)
    if pm is None:
        pm = PaymentMethod(
            code=code,
            description=payload.description.strip(),
            bal_account_type=bal_type.value,
            bal_account_id=bal_id,
        )
        db.add(pm)
    else:
        pm.description = payload.description.strip()
        pm.bal_account_type = bal_type.value
        pm.bal_account_id = bal_id
    db.flush()
    return PaymentMethodOut.model_validate(pm)


def delete_payment_method(db: Session, code: str) -> None:
    norm = normalize_code(code, field_name="payment_method_code")
    pm = db.get(PaymentMethod, norm)
    if pm is None:
        raise NotFoundError(f"付款方式 {norm} 不存在")
    db.delete(pm)
    db.flush()


# --- 银行明细账查询 ---


def list_bank_entries(
    db: Session,
    *,
    bank_account_id: int | None = None,
    open_only: bool = False,
    from_date: date | None = None,
    to_date: date | None = None,
) -> list[BankLedgerEntry]:
    stmt = select(BankLedgerEntry).order_by(BankLedgerEntry.posting_date, BankLedgerEntry.entry_no)
    if bank_account_id is not None:
        stmt = stmt.where(BankLedgerEntry.bank_account_id == bank_account_id)
    if open_only:
        stmt = stmt.where(BankLedgerEntry.open.is_(True))
    if from_date is not None:
        stmt = stmt.where(BankLedgerEntry.posting_date >= from_date)
    if to_date is not None:
        stmt = stmt.where(BankLedgerEntry.posting_date <= to_date)
    return list(db.scalars(stmt).all())


def get_bank_gl_tie_report(db: Session, *, as_of_date: date | None = None) -> BankGlTieReportOut:
    """银行子账与总账控制科目勾稽报表（按银行过账组绑定的控制科目汇总比对）。"""
    cutoff = as_of_date or date.today()
    groups = list(db.scalars(select(BankPostingGroup).order_by(BankPostingGroup.code)).all())
    accounts = list(db.scalars(select(BankAccount).order_by(BankAccount.code)).all())

    group_by_code = {g.code: g for g in groups}
    gl_to_groups: dict[int, list[str]] = {}
    gl_to_bank_ids: dict[int, list[int]] = {}
    gl_to_bank_codes: dict[int, list[str]] = {}

    for g in groups:
        gl_to_groups.setdefault(int(g.gl_account_id), []).append(g.code)
        gl_to_bank_ids.setdefault(int(g.gl_account_id), [])
        gl_to_bank_codes.setdefault(int(g.gl_account_id), [])

    for b in accounts:
        g = group_by_code.get(b.posting_group_code)
        if g is None:
            continue
        gl_id = int(g.gl_account_id)
        gl_to_bank_ids.setdefault(gl_id, []).append(int(b.id))
        gl_to_bank_codes.setdefault(gl_id, []).append(b.code)

    tb = get_trial_balance(db, from_date=date(1900, 1, 1), to_date=cutoff)
    gl_bal_by_id = {int(r.account_id): Decimal(r.closing_balance) for r in tb.rows}

    rows: list[BankGlTieRowOut] = []
    tot_sub = Decimal("0")
    tot_gl = Decimal("0")

    for gl_id in sorted(gl_to_groups.keys()):
        bank_ids = gl_to_bank_ids.get(gl_id, [])
        if bank_ids:
            sub_val = Decimal(
                db.scalar(
                    select(func.coalesce(func.sum(BankLedgerEntry.amount_lcy), 0)).where(
                        BankLedgerEntry.bank_account_id.in_(bank_ids),
                        BankLedgerEntry.posting_date <= cutoff,
                    )
                )
                or 0
            )
        else:
            sub_val = Decimal("0")
        gl_val = gl_bal_by_id.get(gl_id, Decimal("0"))
        diff = sub_val - gl_val
        tot_sub += sub_val
        tot_gl += gl_val
        rows.append(
            BankGlTieRowOut(
                gl_account_id=gl_id,
                posting_group_codes=sorted(set(gl_to_groups[gl_id])),
                bank_account_codes=sorted(gl_to_bank_codes.get(gl_id, [])),
                subledger_balance_lcy=sub_val,
                gl_balance_lcy=gl_val,
                difference_lcy=diff,
                tied=(diff == Decimal("0")),
            )
        )

    tot_diff = tot_sub - tot_gl
    return BankGlTieReportOut(
        as_of_date=cutoff,
        rows=rows,
        total_subledger_lcy=tot_sub,
        total_gl_lcy=tot_gl,
        total_difference_lcy=tot_diff,
        all_tied=(all(r.tied for r in rows) and tot_diff == Decimal("0")),
    )
