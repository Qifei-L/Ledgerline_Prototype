from __future__ import annotations

from sqlalchemy import or_, select
from sqlalchemy.orm import Session


from typing import Callable

DirectPostingGuard = Callable[[Session, int, str], str | None]
AccountDeleteGuard = Callable[[Session, int, str], str | None]
_direct_posting_guards: list[DirectPostingGuard] = []
_account_delete_guards: list[AccountDeleteGuard] = []


def register_direct_posting_guard(guard: DirectPostingGuard) -> None:
    """IoC 守卫钩子：由银行/应收/应付等子账模块在启动时注册，禁止对控制科目重新开启 direct_posting。"""
    if guard not in _direct_posting_guards:
        _direct_posting_guards.append(guard)


def register_account_delete_guard(guard: AccountDeleteGuard) -> None:
    """IoC 守卫钩子：由子账模块在启动时注册，禁止删除已被子账过账组或配置引用的总账科目。"""
    if guard not in _account_delete_guards:
        _account_delete_guards.append(guard)

from app.core.primitives import (
    AccountId,
    ConflictError,
    NotFoundError,
    ValidationError,
    normalize_code,
    normalize_currency_code,
)
from app.modules.gl.models import (
    AccountType,
    JournalVoucherLine,
    GlAccount,
    GlEntry,
    GlRegister,
    GlSetup,
    IncomeBalance,
)
from app.modules.gl.schemas import GlAccountCreate, GlAccountUpdate, GlSetupUpsert


# ---------------------------------------------------------------------------
# G/L Setup（单账套单行）
# ---------------------------------------------------------------------------


def get_gl_setup(db: Session) -> GlSetup:
    setup = db.get(GlSetup, 1)
    if setup is None:
        raise NotFoundError("尚未初始化总账设置（gl_setup）")
    return setup


def upsert_gl_setup(db: Session, payload: GlSetupUpsert) -> GlSetup:
    lcy = normalize_currency_code(payload.lcy_code, "lcy_code")
    acy = (
        normalize_currency_code(payload.additional_reporting_ccy, "additional_reporting_ccy")
        if payload.additional_reporting_ccy
        else None
    )

    if acy is not None and acy == lcy:
        raise ValidationError("附加报告币种（additional_reporting_ccy）不能与本位币相同")
    if acy is not None and payload.acy_rounding_precision is None:
        raise ValidationError("启用附加报告币种时必须指定 acy_rounding_precision")
    if (
        payload.allow_posting_from is not None
        and payload.allow_posting_to is not None
        and payload.allow_posting_from > payload.allow_posting_to
    ):
        raise ValidationError("allow_posting_from 不能晚于 allow_posting_to")

    setup = db.get(GlSetup, 1)
    if setup is None:
        setup = GlSetup(id=1, lcy_code=lcy)
        db.add(setup)
    else:
        has_any_entry = (
            db.execute(select(GlEntry.entry_no).limit(1)).scalar_one_or_none() is not None
        )
        if has_any_entry:
            if setup.lcy_code != lcy:
                raise ConflictError(
                    f"账簿已存在已过账分录，禁止将本位币从 {setup.lcy_code} 变更为 {lcy}"
                )
            if setup.additional_reporting_ccy is not None and setup.additional_reporting_ccy != acy:
                raise ConflictError(
                    f"账簿已存在已过账分录，禁止变更或关闭已启用的平行报告币 {setup.additional_reporting_ccy}"
                )

    setup.lcy_code = lcy
    setup.amount_rounding_precision = payload.amount_rounding_precision
    setup.additional_reporting_ccy = acy
    setup.acy_rounding_precision = payload.acy_rounding_precision if acy else None
    setup.allow_posting_from = payload.allow_posting_from
    setup.allow_posting_to = payload.allow_posting_to
    setup.lock_date = payload.lock_date
    setup.default_voucher_no_series = (
        normalize_code(payload.default_voucher_no_series, "default_voucher_no_series")
        if payload.default_voucher_no_series and payload.default_voucher_no_series.strip()
        else None
    )
    db.flush()
    db.refresh(setup)
    return setup


# ---------------------------------------------------------------------------
# G/L Account（科目表 CRUD）
# ---------------------------------------------------------------------------


def _normalize_optional_dim(raw: str | None, field_name: str) -> str | None:
    return normalize_code(raw, field_name) if raw and raw.strip() else None


def _ensure_code_unique(db: Session, code: str, exclude_id: int | None = None) -> None:
    stmt = select(GlAccount.id).where(GlAccount.code == code)
    if exclude_id is not None:
        stmt = stmt.where(GlAccount.id != exclude_id)
    if db.execute(stmt).scalar_one_or_none() is not None:
        raise ConflictError(f"科目编号 {code} 已存在")



def _validate_account_settings(
    db: Session,
    *,
    code: str,
    account_type: str,
    income_balance: str,
    source_currency_code: str | None,
    source_currency_revaluation: bool,
) -> None:
    if account_type != AccountType.POSTING.value and source_currency_revaluation:
        raise ValidationError(f"非记账科目 {code}（{account_type}）禁止开启外币重估")
    if source_currency_revaluation:
        if income_balance != "balance_sheet":
            raise ValidationError(f"科目 {code} 为损益类科目，禁止开启资产负债表外币重估")
        if not source_currency_code:
            raise ValidationError(f"科目 {code} 开启外币重估前必须指定外币币种 source_currency_code")
        setup = db.get(GlSetup, 1)
        if setup is not None and source_currency_code == setup.lcy_code:
            raise ValidationError(f"科目 {code} 的源币种为本位币 {setup.lcy_code}，无需开启外币重估")


def create_account(db: Session, payload: GlAccountCreate) -> GlAccount:
    code = normalize_code(payload.code, "code")
    _ensure_code_unique(db, code)

    name = payload.name.strip()
    if not name:
        raise ValidationError("科目名称不能为空")

    direct_posting = (
        payload.direct_posting if payload.account_type == AccountType.POSTING else False
    )
    src_ccy = (
        normalize_currency_code(payload.source_currency_code, "source_currency_code")
        if payload.source_currency_code
        else None
    )

    _validate_account_settings(
        db,
        code=code,
        account_type=payload.account_type.value,
        income_balance=payload.income_balance.value,
        source_currency_code=src_ccy,
        source_currency_revaluation=payload.source_currency_revaluation,
    )

    account = GlAccount(
        code=code,
        name=name,
        search_name=name.upper(),
        account_type=payload.account_type.value,
        income_balance=payload.income_balance.value,
        account_category=payload.account_category.value if payload.account_category else None,
        debit_credit=payload.debit_credit.value,
        direct_posting=direct_posting,
        blocked=payload.blocked,
        reconciliation_account=payload.reconciliation_account,
        indentation=payload.indentation,
        source_currency_code=src_ccy,
        source_currency_posting=payload.source_currency_posting.value,
        source_currency_revaluation=payload.source_currency_revaluation,
        global_dim_1_code=_normalize_optional_dim(payload.global_dim_1_code, "global_dim_1_code"),
        global_dim_2_code=_normalize_optional_dim(payload.global_dim_2_code, "global_dim_2_code"),
    )
    db.add(account)
    db.flush()
    db.refresh(account)
    return account


def list_accounts(
    db: Session,
    *,
    q: str | None = None,
    account_type: AccountType | None = None,
    income_balance: IncomeBalance | None = None,
    blocked: bool | None = None,
) -> list[GlAccount]:
    stmt = select(GlAccount)
    if q and q.strip():
        kw = f"%{q.strip().upper()}%"
        stmt = stmt.where(or_(GlAccount.code.like(kw), GlAccount.search_name.like(kw)))
    if account_type is not None:
        stmt = stmt.where(GlAccount.account_type == account_type.value)
    if income_balance is not None:
        stmt = stmt.where(GlAccount.income_balance == income_balance.value)
    if blocked is not None:
        stmt = stmt.where(GlAccount.blocked == blocked)
    stmt = stmt.order_by(GlAccount.code.asc())
    return list(db.execute(stmt).scalars().all())


def get_account(db: Session, account_id: AccountId) -> GlAccount:
    account = db.get(GlAccount, int(account_id))
    if account is None:
        raise NotFoundError(f"科目 ID {account_id} 不存在")
    return account



def get_account_by_code(db: Session, code: str) -> GlAccount:
    """供子账过账组按科目编码查找总账科目（自动规范化编码）。"""
    norm = normalize_code(code, field_name="account_code")
    account = db.scalar(select(GlAccount).where(GlAccount.code == norm))
    if account is None:
        raise NotFoundError(f"科目编码 {norm} 不存在")
    return account

def update_account(db: Session, account_id: AccountId, payload: GlAccountUpdate) -> GlAccount:
    account = get_account(db, account_id)
    data = payload.model_dump(exclude_unset=True)

    has_entry = (
        db.execute(select(GlEntry.entry_no).where(GlEntry.account_id == account.id).limit(1))
        .scalar_one_or_none()
        is not None
    )
    if has_entry:
        if "account_type" in data and data["account_type"] is not None and data["account_type"].value != account.account_type:
            raise ConflictError(f"科目 {account.code} 已有已过账分录，禁止变更科目类型（account_type）")
        if "income_balance" in data and data["income_balance"] is not None and data["income_balance"].value != account.income_balance:
            raise ConflictError(f"科目 {account.code} 已有已过账分录，禁止变更资产负债/损益属性（income_balance）")
        if "source_currency_code" in data:
            new_ccy = (
                normalize_currency_code(data["source_currency_code"], "source_currency_code")
                if data["source_currency_code"]
                else None
            )
            if new_ccy != account.source_currency_code:
                raise ConflictError(f"科目 {account.code} 已有已过账分录，禁止变更外币绑定（source_currency_code）")

    if "code" in data and data["code"] is not None:
        new_code = normalize_code(data["code"], "code")
        _ensure_code_unique(db, new_code, exclude_id=account.id)
        account.code = new_code

    if "name" in data and data["name"] is not None:
        new_name = data["name"].strip()
        if not new_name:
            raise ValidationError("科目名称不能为空")
        account.name = new_name
        account.search_name = new_name.upper()

    if "account_type" in data and data["account_type"] is not None:
        account.account_type = data["account_type"].value
    if "income_balance" in data and data["income_balance"] is not None:
        account.income_balance = data["income_balance"].value
    if "account_category" in data:
        cat = data["account_category"]
        account.account_category = cat.value if cat is not None else None
    if "debit_credit" in data and data["debit_credit"] is not None:
        account.debit_credit = data["debit_credit"].value
    if "direct_posting" in data and data["direct_posting"] is not None:
        if data["direct_posting"] is True:
            for guard in _direct_posting_guards:
                reason = guard(db, account.id, account.code)
                if reason:
                    raise ConflictError(reason)
        account.direct_posting = data["direct_posting"]
    if "blocked" in data and data["blocked"] is not None:
        account.blocked = data["blocked"]
    if "reconciliation_account" in data and data["reconciliation_account"] is not None:
        account.reconciliation_account = data["reconciliation_account"]
    if "indentation" in data and data["indentation"] is not None:
        account.indentation = data["indentation"]
    if "source_currency_code" in data:
        raw_ccy = data["source_currency_code"]
        account.source_currency_code = (
            normalize_currency_code(raw_ccy, "source_currency_code") if raw_ccy else None
        )
    if "source_currency_posting" in data and data["source_currency_posting"] is not None:
        account.source_currency_posting = data["source_currency_posting"].value
    if "source_currency_revaluation" in data and data["source_currency_revaluation"] is not None:
        account.source_currency_revaluation = data["source_currency_revaluation"]
    if "global_dim_1_code" in data:
        account.global_dim_1_code = _normalize_optional_dim(
            data["global_dim_1_code"], "global_dim_1_code"
        )
    if "global_dim_2_code" in data:
        account.global_dim_2_code = _normalize_optional_dim(
            data["global_dim_2_code"], "global_dim_2_code"
        )

    if account.account_type != AccountType.POSTING.value:
        account.direct_posting = False

    _validate_account_settings(
        db,
        code=account.code,
        account_type=account.account_type,
        income_balance=account.income_balance,
        source_currency_code=account.source_currency_code,
        source_currency_revaluation=account.source_currency_revaluation,
    )

    db.flush()
    db.refresh(account)
    return account


def delete_account(db: Session, account_id: AccountId) -> None:
    account = get_account(db, account_id)
    has_entry = db.execute(
        select(GlEntry.entry_no).where(GlEntry.account_id == account.id).limit(1)
    ).scalar_one_or_none()
    if has_entry is not None:
        raise ConflictError(f"科目 {account.code} 已有已过账分录，禁止删除（可改为禁用 blocked）")

    has_draft = db.execute(
        select(JournalVoucherLine.id).where(JournalVoucherLine.account_id == account.id).limit(1)
    ).scalar_one_or_none()
    if has_draft is not None:
        raise ConflictError(f"科目 {account.code} 正在被记账凭证引用，禁止删除")

    for guard in _account_delete_guards:
        reason = guard(db, account.id, account.code)
        if reason:
            raise ConflictError(reason)

    db.delete(account)
    db.flush()


def list_entries(
    db: Session,
    *,
    account_id: int | None = None,
    transaction_no: int | None = None,
    document_no: str | None = None,
) -> list[GlEntry]:
    stmt = select(GlEntry)
    if account_id is not None:
        stmt = stmt.where(GlEntry.account_id == account_id)
    if transaction_no is not None:
        stmt = stmt.where(GlEntry.transaction_no == transaction_no)
    if document_no:
        stmt = stmt.where(GlEntry.document_no == document_no.strip().upper())
    stmt = stmt.order_by(GlEntry.entry_no.asc())
    return list(db.execute(stmt).scalars().all())


def list_registers(db: Session) -> list[GlRegister]:
    return list(
        db.execute(select(GlRegister).order_by(GlRegister.register_no.asc())).scalars().all()
    )
