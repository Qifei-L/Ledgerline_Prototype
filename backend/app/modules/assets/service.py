"""固定资产主数据服务与 GL 受控科目守卫。"""

from __future__ import annotations

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, NotFoundError, ValidationError, normalize_code
from app.modules.assets.models import (
    DepreciationBook,
    FaClass,
    FaDepreciationBookSetup,
    FaPostingGroup,
    FaSubclass,
    FixedAsset,
)
from app.modules.assets.schemas import (
    DepreciationBookUpsert,
    FaClassUpsert,
    FaDeprBookAssignIn,
    FaDeprBookOut,
    FaPostingGroupUpsert,
    FaSubclassUpsert,
    FixedAssetCreate,
    FixedAssetOut,
    FixedAssetUpdate,
)
from app.modules.gl import (
    get_account,
    register_account_delete_guard,
    register_direct_posting_guard,
)


def _check_gl_acct(db: Session, acct_id: int | None) -> None:
    if acct_id is not None:
        get_account(db, acct_id)


# ---------------------------------------------------------------------------
# Classes / Subclasses / Posting Groups / Depreciation Books
# ---------------------------------------------------------------------------


def list_classes(db: Session) -> list[FaClass]:
    return list(db.execute(select(FaClass).order_by(FaClass.code)).scalars().all())


def upsert_class(db: Session, payload: FaClassUpsert) -> FaClass:
    code = normalize_code(payload.code, "fa_class_code")
    row = db.get(FaClass, code)
    if row is None:
        row = FaClass(code=code, name=payload.name.strip())
        db.add(row)
    else:
        row.name = payload.name.strip()
    db.flush()
    db.refresh(row)
    return row


def list_posting_groups(db: Session) -> list[FaPostingGroup]:
    return list(db.execute(select(FaPostingGroup).order_by(FaPostingGroup.code)).scalars().all())


def get_posting_group(db: Session, code: str) -> FaPostingGroup:
    row = db.get(FaPostingGroup, normalize_code(code, "fa_posting_group_code"))
    if row is None:
        raise NotFoundError(f"固定资产过账组不存在: {code}")
    return row


def upsert_posting_group(db: Session, payload: FaPostingGroupUpsert) -> FaPostingGroup:
    code = normalize_code(payload.code, "fa_posting_group_code")
    for aid in (
        payload.acquisition_cost_account_id,
        payload.accumulated_depreciation_account_id,
        payload.depreciation_expense_account_id,
        payload.disposal_gain_account_id,
        payload.disposal_loss_account_id,
        payload.write_down_account_id,
        payload.write_down_expense_account_id,
        payload.appreciation_account_id,
        payload.maintenance_expense_account_id,
    ):
        _check_gl_acct(db, aid)

    row = db.get(FaPostingGroup, code)
    if row is None:
        row = FaPostingGroup(
            code=code,
            name=payload.name.strip(),
            acquisition_cost_account_id=payload.acquisition_cost_account_id,
            accumulated_depreciation_account_id=payload.accumulated_depreciation_account_id,
            depreciation_expense_account_id=payload.depreciation_expense_account_id,
            disposal_gain_account_id=payload.disposal_gain_account_id,
            disposal_loss_account_id=payload.disposal_loss_account_id,
            write_down_account_id=payload.write_down_account_id,
            write_down_expense_account_id=payload.write_down_expense_account_id,
            appreciation_account_id=payload.appreciation_account_id,
            maintenance_expense_account_id=payload.maintenance_expense_account_id,
        )
        db.add(row)
    else:
        row.name = payload.name.strip()
        row.acquisition_cost_account_id = payload.acquisition_cost_account_id
        row.accumulated_depreciation_account_id = payload.accumulated_depreciation_account_id
        row.depreciation_expense_account_id = payload.depreciation_expense_account_id
        row.disposal_gain_account_id = payload.disposal_gain_account_id
        row.disposal_loss_account_id = payload.disposal_loss_account_id
        row.write_down_account_id = payload.write_down_account_id
        row.write_down_expense_account_id = payload.write_down_expense_account_id
        row.appreciation_account_id = payload.appreciation_account_id
        row.maintenance_expense_account_id = payload.maintenance_expense_account_id
    db.flush()
    db.refresh(row)
    return row


def list_subclasses(db: Session) -> list[FaSubclass]:
    return list(db.execute(select(FaSubclass).order_by(FaSubclass.code)).scalars().all())


def upsert_subclass(db: Session, payload: FaSubclassUpsert) -> FaSubclass:
    code = normalize_code(payload.code, "fa_subclass_code")
    cls_code = normalize_code(payload.fa_class_code, "fa_class_code") if payload.fa_class_code else None
    if cls_code and db.get(FaClass, cls_code) is None:
        raise NotFoundError(f"固定资产大类不存在: {cls_code}")
    pg_code = (
        normalize_code(payload.default_fa_posting_group_code, "fa_posting_group_code")
        if payload.default_fa_posting_group_code
        else None
    )
    if pg_code:
        get_posting_group(db, pg_code)

    row = db.get(FaSubclass, code)
    if row is None:
        row = FaSubclass(
            code=code,
            name=payload.name.strip(),
            fa_class_code=cls_code,
            default_fa_posting_group_code=pg_code,
        )
        db.add(row)
    else:
        row.name = payload.name.strip()
        row.fa_class_code = cls_code
        row.default_fa_posting_group_code = pg_code
    db.flush()
    db.refresh(row)
    return row


def list_depreciation_books(db: Session) -> list[DepreciationBook]:
    return list(db.execute(select(DepreciationBook).order_by(DepreciationBook.code)).scalars().all())


def get_depreciation_book(db: Session, code: str | None = None) -> DepreciationBook:
    if code:
        row = db.get(DepreciationBook, normalize_code(code, "depreciation_book_code"))
        if row is None:
            raise NotFoundError(f"折旧账簿不存在: {code}")
        return row
    row = db.execute(select(DepreciationBook).where(DepreciationBook.is_default.is_(True))).scalars().first()
    if row is None:
        row = db.execute(select(DepreciationBook).order_by(DepreciationBook.code)).scalars().first()
    if row is None:
        raise NotFoundError("尚未配置任何折旧账簿")
    return row


def upsert_depreciation_book(db: Session, payload: DepreciationBookUpsert) -> DepreciationBook:
    code = normalize_code(payload.code, "depreciation_book_code")
    if payload.is_default:
        for existing in db.execute(select(DepreciationBook).where(DepreciationBook.is_default.is_(True))).scalars().all():
            if existing.code != code:
                existing.is_default = False
    row = db.get(DepreciationBook, code)
    if row is None:
        row = DepreciationBook(
            code=code,
            name=payload.name.strip(),
            gl_integration=payload.gl_integration,
            is_default=payload.is_default,
        )
        db.add(row)
    else:
        row.name = payload.name.strip()
        row.gl_integration = payload.gl_integration
        row.is_default = payload.is_default
    db.flush()
    db.refresh(row)
    return row


# ---------------------------------------------------------------------------
# Fixed Asset CRUD & Book Assignment
# ---------------------------------------------------------------------------


def get_asset(db: Session, code: str) -> FixedAsset:
    row = db.get(FixedAsset, normalize_code(code, "fa_code"))
    if row is None:
        raise NotFoundError(f"固定资产卡片不存在: {code}")
    return row


def _asset_to_out(db: Session, asset: FixedAsset) -> FixedAssetOut:
    books = list(
        db.execute(
            select(FaDepreciationBookSetup)
            .where(FaDepreciationBookSetup.fa_code == asset.code)
            .order_by(FaDepreciationBookSetup.depreciation_book_code)
        )
        .scalars()
        .all()
    )
    out = FixedAssetOut.model_validate(asset)
    out.books = [FaDeprBookOut.model_validate(b) for b in books]
    return out


def get_asset_dto(db: Session, code: str) -> FixedAssetOut:
    return _asset_to_out(db, get_asset(db, code))


def list_assets(db: Session, *, status: str | None = None) -> list[FixedAssetOut]:
    stmt = select(FixedAsset).order_by(FixedAsset.code)
    if status:
        stmt = stmt.where(FixedAsset.status == status)
    return [_asset_to_out(db, a) for a in db.execute(stmt).scalars().all()]


def assign_depreciation_book(
    db: Session, fa_code: str, payload: FaDeprBookAssignIn
) -> FaDepreciationBookSetup:
    asset = get_asset(db, fa_code)
    book = get_depreciation_book(db, payload.depreciation_book_code)
    existing = db.execute(
        select(FaDepreciationBookSetup).where(
            FaDepreciationBookSetup.fa_code == asset.code,
            FaDepreciationBookSetup.depreciation_book_code == book.code,
        )
    ).scalars().first()
    if existing is None:
        row = FaDepreciationBookSetup(
            fa_code=asset.code,
            depreciation_book_code=book.code,
            depreciation_method=payload.depreciation_method.value,
            depreciation_starting_date=payload.depreciation_starting_date,
            no_of_depreciation_months=payload.no_of_depreciation_months,
            salvage_value=payload.salvage_value,
            declining_balance_pct=payload.declining_balance_pct,
        )
        db.add(row)
        db.flush()
        db.refresh(row)
        return row
    existing.depreciation_method = payload.depreciation_method.value
    existing.depreciation_starting_date = payload.depreciation_starting_date
    existing.no_of_depreciation_months = payload.no_of_depreciation_months
    existing.salvage_value = payload.salvage_value
    existing.declining_balance_pct = payload.declining_balance_pct
    db.flush()
    db.refresh(existing)
    return existing


def create_asset(db: Session, payload: FixedAssetCreate) -> FixedAssetOut:
    code = normalize_code(payload.code, "fa_code")
    if db.get(FixedAsset, code) is not None:
        raise ConflictError(f"固定资产编码已存在: {code}")

    cls_code = normalize_code(payload.fa_class_code, "fa_class_code") if payload.fa_class_code else None
    if cls_code and db.get(FaClass, cls_code) is None:
        raise NotFoundError(f"固定资产大类不存在: {cls_code}")

    sub_code = normalize_code(payload.fa_subclass_code, "fa_subclass_code") if payload.fa_subclass_code else None
    sub_row = db.get(FaSubclass, sub_code) if sub_code else None
    if sub_code and sub_row is None:
        raise NotFoundError(f"固定资产子类不存在: {sub_code}")

    pg_code = (
        normalize_code(payload.fa_posting_group_code, "fa_posting_group_code")
        if payload.fa_posting_group_code
        else (sub_row.default_fa_posting_group_code if sub_row else None)
    )
    if not pg_code:
        raise ValidationError("创建固定资产必须指定 fa_posting_group_code（或所属子类已配置默认过账组）")
    get_posting_group(db, pg_code)

    asset = FixedAsset(
        code=code,
        name=payload.name.strip(),
        description=payload.description.strip(),
        fa_class_code=cls_code or (sub_row.fa_class_code if sub_row else None),
        fa_subclass_code=sub_code,
        fa_posting_group_code=pg_code,
        serial_no=payload.serial_no.strip() if payload.serial_no else None,
        location_label=payload.location_label.strip(),
        responsible_employee=payload.responsible_employee.strip(),
    )
    db.add(asset)
    db.flush()

    for b in payload.books:
        assign_depreciation_book(db, asset.code, b)

    db.refresh(asset)
    return _asset_to_out(db, asset)


def update_asset(db: Session, code: str, payload: FixedAssetUpdate) -> FixedAssetOut:
    asset = get_asset(db, code)
    if payload.name is not None:
        asset.name = payload.name.strip()
    if payload.description is not None:
        asset.description = payload.description.strip()
    if payload.serial_no is not None:
        asset.serial_no = payload.serial_no.strip() or None
    if payload.location_label is not None:
        asset.location_label = payload.location_label.strip()
    if payload.responsible_employee is not None:
        asset.responsible_employee = payload.responsible_employee.strip()
    if payload.status is not None:
        asset.status = payload.status.value
    db.flush()
    db.refresh(asset)
    return _asset_to_out(db, asset)


# ---------------------------------------------------------------------------
# GL Control Account Guards (IoC)
# ---------------------------------------------------------------------------


def _fa_account_delete_guard(db: Session, account_id: int, account_code: str) -> str | None:
    pg = db.execute(
        select(FaPostingGroup).where(
            (FaPostingGroup.acquisition_cost_account_id == account_id)
            | (FaPostingGroup.accumulated_depreciation_account_id == account_id)
            | (FaPostingGroup.depreciation_expense_account_id == account_id)
            | (FaPostingGroup.disposal_gain_account_id == account_id)
            | (FaPostingGroup.disposal_loss_account_id == account_id)
            | (FaPostingGroup.write_down_account_id == account_id)
            | (FaPostingGroup.write_down_expense_account_id == account_id)
            | (FaPostingGroup.appreciation_account_id == account_id)
            | (FaPostingGroup.maintenance_expense_account_id == account_id)
        )
    ).scalars().first()
    if pg is not None:
        return f"总账科目 {account_code} 已被固定资产过账组 {pg.code} 引用，禁止删除"
    return None


def _fa_direct_posting_guard(db: Session, account_id: int, account_code: str) -> str | None:
    pg = db.execute(
        select(FaPostingGroup).where(
            (FaPostingGroup.acquisition_cost_account_id == account_id)
            | (FaPostingGroup.accumulated_depreciation_account_id == account_id)
        )
    ).scalars().first()
    if pg is not None:
        return (
            f"总账科目 {account_code} 已绑定固定资产过账组 {pg.code}（原值/累计折旧控制科目），"
            "必须通过固定资产子账过账，禁止开启 direct_posting"
        )
    return None


_guards_registered = False


def register_assets_guards() -> None:
    global _guards_registered
    if _guards_registered:
        return
    register_account_delete_guard(_fa_account_delete_guard)
    register_direct_posting_guard(_fa_direct_posting_guard)
    _guards_registered = True
