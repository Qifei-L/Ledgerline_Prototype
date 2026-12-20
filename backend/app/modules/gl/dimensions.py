from __future__ import annotations

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import (
    AccountId,
    ConflictError,
    DimensionSetId,
    NotFoundError,
    ValidationError,
    normalize_code,
)
from app.modules.gl.models import (
    AccountDefaultDimension,
    Dimension,
    DimensionSet,
    DimensionSetEntry,
    DimensionValue,
    DimensionValuePosting,
    GlAccount,
)
from app.modules.gl.schemas import (
    AccountDefaultDimensionUpsert,
    DimensionCreate,
    DimensionSetOut,
    DimensionUpdate,
    DimensionValueCreate,
    DimensionValueUpdate,
)
from app.modules.gl.service import get_account


# ---------------------------------------------------------------------------
# 维度（Dimension）与维度值（DimensionValue）主数据管理
# ---------------------------------------------------------------------------


def create_dimension(db: Session, payload: DimensionCreate) -> Dimension:
    code = normalize_code(payload.code, "code")
    exists = db.execute(select(Dimension.id).where(Dimension.code == code)).scalar_one_or_none()
    if exists is not None:
        raise ConflictError(f"维度 {code} 已存在")

    dim = Dimension(code=code, name=payload.name.strip(), blocked=payload.blocked)
    db.add(dim)
    db.flush()
    db.refresh(dim)
    return dim


def list_dimensions(db: Session) -> list[Dimension]:
    return list(db.execute(select(Dimension).order_by(Dimension.code.asc())).scalars().all())


def get_dimension(db: Session, dimension_id: int) -> Dimension:
    dim = db.get(Dimension, dimension_id)
    if dim is None:
        raise NotFoundError(f"维度 ID {dimension_id} 不存在")
    return dim


def update_dimension(db: Session, dimension_id: int, payload: DimensionUpdate) -> Dimension:
    dim = get_dimension(db, dimension_id)
    data = payload.model_dump(exclude_unset=True)
    if "name" in data and data["name"] is not None:
        dim.name = data["name"].strip()
    if "blocked" in data and data["blocked"] is not None:
        dim.blocked = data["blocked"]
    db.flush()
    db.refresh(dim)
    return dim


def create_dimension_value(
    db: Session, dimension_id: int, payload: DimensionValueCreate
) -> DimensionValue:
    dim = get_dimension(db, dimension_id)
    code = normalize_code(payload.code, "code")
    exists = db.execute(
        select(DimensionValue.id).where(
            DimensionValue.dimension_id == dim.id,
            DimensionValue.code == code,
        )
    ).scalar_one_or_none()
    if exists is not None:
        raise ConflictError(f"维度 {dim.code} 下已存在维度值 {code}")

    val = DimensionValue(
        dimension_id=dim.id,
        code=code,
        name=payload.name.strip(),
        blocked=payload.blocked,
    )
    db.add(val)
    db.flush()
    db.refresh(val)
    return val


def list_dimension_values(db: Session, dimension_id: int) -> list[DimensionValue]:
    get_dimension(db, dimension_id)
    return list(
        db.execute(
            select(DimensionValue)
            .where(DimensionValue.dimension_id == dimension_id)
            .order_by(DimensionValue.code.asc())
        )
        .scalars()
        .all()
    )


def update_dimension_value(
    db: Session, dimension_id: int, value_id: int, payload: DimensionValueUpdate
) -> DimensionValue:
    get_dimension(db, dimension_id)
    val = db.execute(
        select(DimensionValue).where(
            DimensionValue.id == value_id,
            DimensionValue.dimension_id == dimension_id,
        )
    ).scalar_one_or_none()
    if val is None:
        raise NotFoundError(f"维度 {dimension_id} 下不存在维度值 ID {value_id}")

    data = payload.model_dump(exclude_unset=True)
    if "name" in data and data["name"] is not None:
        val.name = data["name"].strip()
    if "blocked" in data and data["blocked"] is not None:
        val.blocked = data["blocked"]
    db.flush()
    db.refresh(val)
    return val


# ---------------------------------------------------------------------------
# BC Dimension Set ID：规范化排序签名去重 + 反查字典
# ---------------------------------------------------------------------------


def resolve_dimension_set(db: Session, pairs: dict[str, str]) -> DimensionSetId:
    """
    将 {"DEPT": "SALES", "PROJ": "P001"} 解析为全局唯一去重的整数 DimensionSetId。
    相同组合无论传参顺序如何，永远命中同一个 dimension_set_id。
    """
    if not pairs:
        raise ValidationError("维度组合不能为空")

    normalized: dict[str, str] = {}
    for raw_dim, raw_val in pairs.items():
        dim_code = normalize_code(raw_dim, "dimension_code")
        val_code = normalize_code(raw_val, "dimension_value_code")
        normalized[dim_code] = val_code

    resolved_pairs: list[tuple[Dimension, DimensionValue]] = []
    for dim_code in sorted(normalized.keys()):
        val_code = normalized[dim_code]
        dim = db.execute(select(Dimension).where(Dimension.code == dim_code)).scalar_one_or_none()
        if dim is None:
            raise NotFoundError(f"维度 {dim_code} 不存在")
        if dim.blocked:
            raise ValidationError(f"维度 {dim_code} 已被禁用")

        val = db.execute(
            select(DimensionValue).where(
                DimensionValue.dimension_id == dim.id,
                DimensionValue.code == val_code,
            )
        ).scalar_one_or_none()
        if val is None:
            raise NotFoundError(f"维度 {dim_code} 下不存在维度值 {val_code}")
        if val.blocked:
            raise ValidationError(f"维度值 {dim_code}={val_code} 已被禁用")
        resolved_pairs.append((dim, val))

    signature = "|".join(f"{d.code}={v.code}" for d, v in resolved_pairs)
    existing = db.execute(
        select(DimensionSet).where(DimensionSet.signature == signature)
    ).scalar_one_or_none()
    if existing is not None:
        return DimensionSetId(existing.id)

    ds = DimensionSet(signature=signature)
    db.add(ds)
    db.flush()

    for dim, val in resolved_pairs:
        db.add(
            DimensionSetEntry(
                dimension_set_id=ds.id,
                dimension_id=dim.id,
                dimension_value_id=val.id,
            )
        )
    db.flush()
    return DimensionSetId(ds.id)


def get_dimension_set(db: Session, dimension_set_id: int) -> DimensionSetOut:
    ds = db.get(DimensionSet, dimension_set_id)
    if ds is None:
        raise NotFoundError(f"维度组合 ID {dimension_set_id} 不存在")

    rows = db.execute(
        select(Dimension.code, DimensionValue.code)
        .join(DimensionSetEntry, DimensionSetEntry.dimension_id == Dimension.id)
        .join(DimensionValue, DimensionValue.id == DimensionSetEntry.dimension_value_id)
        .where(DimensionSetEntry.dimension_set_id == ds.id)
        .order_by(Dimension.code.asc())
    ).all()

    return DimensionSetOut(
        dimension_set_id=ds.id,
        signature=ds.signature,
        dimensions={dim_code: val_code for dim_code, val_code in rows},
    )


# ---------------------------------------------------------------------------
# 科目默认/必填维度规则（对应 BC Table 352 Default Dimension）
# ---------------------------------------------------------------------------


def upsert_account_default_dimension(
    db: Session, account_id: AccountId, payload: AccountDefaultDimensionUpsert
) -> AccountDefaultDimension:
    account = get_account(db, account_id)
    dim = get_dimension(db, payload.dimension_id)

    if payload.value_posting == DimensionValuePosting.SAME_CODE and payload.dimension_value_id is None:
        raise ValidationError("value_posting='same_code' 时必须指定 dimension_value_id")
    if payload.value_posting == DimensionValuePosting.NO_CODE and payload.dimension_value_id is not None:
        raise ValidationError("value_posting='no_code' 时不能指定 dimension_value_id")

    if payload.dimension_value_id is not None:
        val = db.get(DimensionValue, payload.dimension_value_id)
        if val is None or val.dimension_id != dim.id:
            raise ValidationError(f"维度值 ID {payload.dimension_value_id} 不属于维度 {dim.code}")

    rule = db.execute(
        select(AccountDefaultDimension).where(
            AccountDefaultDimension.account_id == account.id,
            AccountDefaultDimension.dimension_id == dim.id,
        )
    ).scalar_one_or_none()
    if rule is None:
        rule = AccountDefaultDimension(
            account_id=account.id,
            dimension_id=dim.id,
            dimension_value_id=payload.dimension_value_id,
            value_posting=payload.value_posting.value,
        )
        db.add(rule)
    else:
        rule.dimension_value_id = payload.dimension_value_id
        rule.value_posting = payload.value_posting.value

    db.flush()
    db.refresh(rule)
    return rule


def list_account_default_dimensions(
    db: Session, account_id: AccountId
) -> list[AccountDefaultDimension]:
    get_account(db, account_id)
    return list(
        db.execute(
            select(AccountDefaultDimension)
            .where(AccountDefaultDimension.account_id == int(account_id))
            .order_by(AccountDefaultDimension.dimension_id.asc())
        )
        .scalars()
        .all()
    )


def delete_account_default_dimension(
    db: Session, account_id: AccountId, dimension_id: int
) -> None:
    get_account(db, account_id)
    rule = db.execute(
        select(AccountDefaultDimension).where(
            AccountDefaultDimension.account_id == int(account_id),
            AccountDefaultDimension.dimension_id == dimension_id,
        )
    ).scalar_one_or_none()
    if rule is None:
        raise NotFoundError(f"科目 {int(account_id)} 上不存在维度 {dimension_id} 的默认规则")
    db.delete(rule)
    db.flush()


def validate_account_dimensions(
    db: Session, account: GlAccount, dimension_set_id: int | None
) -> None:
    """过账时校验科目级维度规则（code_mandatory / same_code / no_code）。"""
    rules = list(
        db.execute(
            select(AccountDefaultDimension).where(
                AccountDefaultDimension.account_id == account.id
            )
        )
        .scalars()
        .all()
    )
    if not rules:
        return

    entry_map: dict[int, int] = {}
    if dimension_set_id is not None:
        rows = db.execute(
            select(DimensionSetEntry.dimension_id, DimensionSetEntry.dimension_value_id).where(
                DimensionSetEntry.dimension_set_id == dimension_set_id
            )
        ).all()
        entry_map = {dim_id: val_id for dim_id, val_id in rows}

    for rule in rules:
        dim = db.get(Dimension, rule.dimension_id)
        dim_label = dim.code if dim else str(rule.dimension_id)
        actual_val_id = entry_map.get(rule.dimension_id)

        if rule.value_posting == DimensionValuePosting.CODE_MANDATORY.value:
            if actual_val_id is None:
                raise ValidationError(f"科目 {account.code} 过账必须填写维度 {dim_label}")
        elif rule.value_posting == DimensionValuePosting.SAME_CODE.value:
            if actual_val_id != rule.dimension_value_id:
                raise ValidationError(f"科目 {account.code} 的维度 {dim_label} 必须使用指定的固定维度值")
        elif rule.value_posting == DimensionValuePosting.NO_CODE.value:
            if actual_val_id is not None:
                raise ValidationError(f"科目 {account.code} 禁止填写维度 {dim_label}")


def find_matching_dimension_set_ids(
    db: Session, dimension_code: str, dimension_value_code: str
) -> set[int]:
    """报表按维度切片查询：返回包含指定 (dimension_code, dimension_value_code) 的全部 dimension_set_id。"""
    dim_code = normalize_code(dimension_code, "dimension_code")
    val_code = normalize_code(dimension_value_code, "dimension_value_code")

    ids = (
        db.execute(
            select(DimensionSetEntry.dimension_set_id)
            .join(Dimension, Dimension.id == DimensionSetEntry.dimension_id)
            .join(DimensionValue, DimensionValue.id == DimensionSetEntry.dimension_value_id)
            .where(Dimension.code == dim_code, DimensionValue.code == val_code)
        )
        .scalars()
        .all()
    )
    return set(ids)
