"""计量单位（Units of Measure）主数据、分类、精确有理数换算与默认国际标准种子。"""

from __future__ import annotations

from collections.abc import Callable
from decimal import Decimal, ROUND_HALF_UP
from fractions import Fraction

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, NotFoundError, ValidationError
from app.modules.foundation.models import UnitOfMeasure, UomCategory
from app.modules.foundation.schemas import (
    UomCategoryCreate,
    UomCategoryUpdate,
    UomConvertOut,
    UomCreate,
    UomOut,
    UomSeedOut,
    UomUpdate,
)

# 供上层模块（inventory / assets / resources）注册删除前引用校验守卫，保持 L1 零上行依赖
UomDeleteGuard = Callable[[Session, str], None]
_UOM_DELETE_GUARDS: list[UomDeleteGuard] = []


def register_uom_delete_guard(guard: UomDeleteGuard) -> None:
    if guard not in _UOM_DELETE_GUARDS:
        _UOM_DELETE_GUARDS.append(guard)


def _norm_code(raw: str, field_name: str = "code") -> str:
    val = raw.strip().upper()
    if not val:
        raise ValidationError(f"{field_name} 不能为空")
    return val


def _quantize_step(value: Decimal, step: Decimal) -> Decimal:
    """按任意正数步长（如 1、0.01、0.001、0.05）四舍五入。"""
    if step <= 0:
        raise ValidationError(f"rounding_precision 必须大于 0，收到: {step}")
    sign = Decimal("-1") if value < 0 else Decimal("1")
    units = (abs(value) / step).quantize(Decimal("1"), rounding=ROUND_HALF_UP)
    res = (units * step) * sign
    # 规范化 -0 为 0
    return Decimal("0") if res == 0 else res


# ---------------------------------------------------------------------------
# 1. 计量单位分类（UomCategory）CRUD
# ---------------------------------------------------------------------------


def list_categories(db: Session) -> list[UomCategory]:
    return list(db.execute(select(UomCategory).order_by(UomCategory.code)).scalars().all())


def get_category(db: Session, code: str) -> UomCategory:
    c = _norm_code(code, "category_code")
    row = db.get(UomCategory, c)
    if row is None:
        raise NotFoundError(f"计量单位分类不存在: {c}")
    return row


def create_category(db: Session, payload: UomCategoryCreate) -> UomCategory:
    c = _norm_code(payload.code, "code")
    if db.get(UomCategory, c) is not None:
        raise ConflictError(f"计量单位分类已存在: {c}")
    row = UomCategory(
        code=c,
        name=payload.name.strip(),
        description=payload.description.strip(),
    )
    db.add(row)
    db.flush()
    db.refresh(row)
    return row


def update_category(db: Session, code: str, payload: UomCategoryUpdate) -> UomCategory:
    row = get_category(db, code)
    if payload.name is not None:
        row.name = payload.name.strip()
    if payload.description is not None:
        row.description = payload.description.strip()
    db.flush()
    db.refresh(row)
    return row


def delete_category(db: Session, code: str) -> None:
    row = get_category(db, code)
    has_uom = db.execute(
        select(UnitOfMeasure.code).where(UnitOfMeasure.category_code == row.code).limit(1)
    ).first()
    if has_uom is not None:
        raise ConflictError(f"计量单位分类 {row.code} 下仍存在计量单位，无法删除")
    db.delete(row)
    db.flush()


# ---------------------------------------------------------------------------
# 2. 计量单位（UnitOfMeasure）CRUD 与不变式校验
# ---------------------------------------------------------------------------


def _validate_uom_invariants(
    db: Session,
    *,
    code: str,
    category_code: str,
    is_reference: bool,
    factor_num: int,
    factor_den: int,
    rounding_precision: Decimal,
) -> None:
    if factor_num <= 0 or factor_den <= 0:
        raise ValidationError("换算系数分子 factor_num 与分母 factor_den 必须为正整数")
    if rounding_precision <= 0:
        raise ValidationError("舍入精度 rounding_precision 必须大于 0")
    if is_reference and (factor_num != 1 or factor_den != 1):
        raise ValidationError("基准单位（is_reference=True）的换算系数必须为 1/1")
    if is_reference:
        existing_ref = db.execute(
            select(UnitOfMeasure).where(
                UnitOfMeasure.category_code == category_code,
                UnitOfMeasure.is_reference.is_(True),
                UnitOfMeasure.code != code,
            )
        ).scalar_one_or_none()
        if existing_ref is not None:
            raise ConflictError(
                f"分类 {category_code} 已存在基准单位 {existing_ref.code}，每个分类最多只能有一个基准单位"
            )


def list_uoms(
    db: Session,
    *,
    category_code: str | None = None,
    active_only: bool = False,
    q: str | None = None,
) -> list[UnitOfMeasure]:
    stmt = select(UnitOfMeasure).order_by(UnitOfMeasure.category_code, UnitOfMeasure.code)
    if category_code:
        stmt = stmt.where(UnitOfMeasure.category_code == _norm_code(category_code, "category_code"))
    if active_only:
        stmt = stmt.where(UnitOfMeasure.active.is_(True))
    rows = list(db.execute(stmt).scalars().all())
    if q and q.strip():
        needle = q.strip().lower()
        rows = [
            r
            for r in rows
            if needle in r.code.lower()
            or needle in r.name.lower()
            or needle in r.symbol.lower()
            or (r.iso_code and needle in r.iso_code.lower())
        ]
    return rows


def get_uom(db: Session, code: str) -> UnitOfMeasure:
    c = _norm_code(code, "uom_code")
    row = db.get(UnitOfMeasure, c)
    if row is None:
        raise NotFoundError(f"计量单位不存在: {c}")
    return row


def create_uom(db: Session, payload: UomCreate) -> UnitOfMeasure:
    c = _norm_code(payload.code, "code")
    cat = _norm_code(payload.category_code, "category_code")
    get_category(db, cat)
    if db.get(UnitOfMeasure, c) is not None:
        raise ConflictError(f"计量单位已存在: {c}")

    _validate_uom_invariants(
        db,
        code=c,
        category_code=cat,
        is_reference=payload.is_reference,
        factor_num=payload.factor_num,
        factor_den=payload.factor_den,
        rounding_precision=payload.rounding_precision,
    )
    row = UnitOfMeasure(
        code=c,
        name=payload.name.strip(),
        symbol=payload.symbol.strip(),
        iso_code=payload.iso_code.strip().upper() if payload.iso_code else None,
        category_code=cat,
        is_reference=payload.is_reference,
        factor_num=payload.factor_num,
        factor_den=payload.factor_den,
        rounding_precision=payload.rounding_precision,
        active=payload.active,
    )
    db.add(row)
    db.flush()
    db.refresh(row)
    return row


def update_uom(db: Session, code: str, payload: UomUpdate) -> UnitOfMeasure:
    row = get_uom(db, code)
    new_cat = _norm_code(payload.category_code, "category_code") if payload.category_code is not None else row.category_code
    if new_cat != row.category_code:
        get_category(db, new_cat)

    new_is_ref = payload.is_reference if payload.is_reference is not None else row.is_reference
    new_num = payload.factor_num if payload.factor_num is not None else row.factor_num
    new_den = payload.factor_den if payload.factor_den is not None else row.factor_den
    new_prec = payload.rounding_precision if payload.rounding_precision is not None else Decimal(row.rounding_precision)

    _validate_uom_invariants(
        db,
        code=row.code,
        category_code=new_cat,
        is_reference=new_is_ref,
        factor_num=new_num,
        factor_den=new_den,
        rounding_precision=new_prec,
    )

    if payload.name is not None:
        row.name = payload.name.strip()
    if payload.symbol is not None:
        row.symbol = payload.symbol.strip()
    if payload.iso_code is not None:
        row.iso_code = payload.iso_code.strip().upper() or None
    row.category_code = new_cat
    row.is_reference = new_is_ref
    row.factor_num = new_num
    row.factor_den = new_den
    row.rounding_precision = new_prec
    if payload.active is not None:
        row.active = payload.active

    db.flush()
    db.refresh(row)
    return row


def delete_uom(db: Session, code: str) -> None:
    row = get_uom(db, code)
    for guard in _UOM_DELETE_GUARDS:
        guard(db, row.code)
    db.delete(row)
    db.flush()


# ---------------------------------------------------------------------------
# 3. 公开契约：校验 & 精确有理数换算（零 ORM 泄漏）
# ---------------------------------------------------------------------------


def validate_uom_code(db: Session, code: str, *, require_active: bool = True) -> UomOut:
    """供上层模块校验并获取计量单位元数据（返回纯 Pydantic DTO，无 ORM 泄漏）。"""
    row = get_uom(db, code)
    if require_active and not row.active:
        raise ValidationError(f"计量单位 {row.code} 已停用，禁止使用")
    return UomOut.model_validate(row)


def convert_uom_qty(
    db: Session,
    *,
    qty: Decimal,
    from_uom_code: str,
    to_uom_code: str,
    round_result: bool = True,
) -> UomConvertOut:
    """
    同分类内精确有理数换算：
      exact = qty * (from.factor_num / from.factor_den) / (to.factor_num / to.factor_den)
    全程先用 Fraction 合并有理数比率再转 Decimal，避免 1/3、1/12、1/60 等中间浮点截断误差。
    """
    src = get_uom(db, from_uom_code)
    dst = get_uom(db, to_uom_code)
    if not src.active:
        raise ValidationError(f"源计量单位 {src.code} 已停用")
    if not dst.active:
        raise ValidationError(f"目标计量单位 {dst.code} 已停用")
    if src.category_code != dst.category_code:
        raise ValidationError(
            f"不同分类的计量单位不可直接换算: {src.code}({src.category_code}) -> {dst.code}({dst.category_code})"
        )

    if src.code == dst.code:
        exact_qty = Decimal(qty)
    else:
        ratio = Fraction(src.factor_num, src.factor_den) / Fraction(dst.factor_num, dst.factor_den)
        exact_qty = (Decimal(qty) * Decimal(ratio.numerator)) / Decimal(ratio.denominator)

    final_qty = _quantize_step(exact_qty, Decimal(dst.rounding_precision)) if round_result else exact_qty
    return UomConvertOut(
        from_uom_code=src.code,
        to_uom_code=dst.code,
        category_code=src.category_code,
        input_qty=Decimal(qty),
        exact_qty=exact_qty,
        converted_qty=final_qty,
        rounding_precision=Decimal(dst.rounding_precision),
    )


# ---------------------------------------------------------------------------
# 4. 国际标准默认计量单位种子（幂等，含 UN/CEFACT Rec 20 电子发票代码）
# ---------------------------------------------------------------------------

_DEFAULT_CATEGORIES: list[tuple[str, str, str]] = [
    ("UNIT", "件数/数量", "离散计数类单位（个、件、双、打、套等）"),
    ("WEIGHT", "重量", "质量/重量类单位（千克、克、吨、磅）"),
    ("VOLUME", "体积/容积", "液体与立方体积类单位（升、毫升、立方米）"),
    ("LENGTH", "长度", "线性长度类单位（米、厘米、毫米、千米）"),
    ("AREA", "面积", "平面面积类单位（平方米）"),
    ("TIME", "时间", "工时与周期类单位（小时、分钟、工作日）"),
]

# (code, name, symbol, iso_code, category_code, is_ref, num, den, rounding_precision)
_DEFAULT_UOMS: list[tuple[str, str, str, str | None, str, bool, int, int, str]] = [
    # UNIT (基准: PCS)
    ("PCS", "个/件", "pcs", "H87", "UNIT", True, 1, 1, "1"),
    ("PAIR", "双/对", "pair", "PR", "UNIT", False, 2, 1, "1"),
    ("DOZEN", "打", "dz", "DZN", "UNIT", False, 12, 1, "0.01"),
    ("BOX", "箱/盒", "box", "BX", "UNIT", False, 1, 1, "1"),
    ("PACK", "包/袋", "pack", "PK", "UNIT", False, 1, 1, "1"),
    ("SET", "套/组", "set", "SET", "UNIT", False, 1, 1, "1"),
    # WEIGHT (基准: KG)
    ("KG", "千克", "kg", "KGM", "WEIGHT", True, 1, 1, "0.001"),
    ("G", "克", "g", "GRM", "WEIGHT", False, 1, 1000, "0.01"),
    ("TON", "公吨", "t", "TNE", "WEIGHT", False, 1000, 1, "0.0001"),
    ("LB", "磅", "lb", "LBR", "WEIGHT", False, 45359237, 100000000, "0.001"),
    # VOLUME (基准: L)
    ("L", "升", "L", "LTR", "VOLUME", True, 1, 1, "0.001"),
    ("ML", "毫升", "mL", "MLT", "VOLUME", False, 1, 1000, "0.01"),
    ("CBM", "立方米", "m³", "MTQ", "VOLUME", False, 1000, 1, "0.0001"),
    # LENGTH (基准: M)
    ("M", "米", "m", "MTR", "LENGTH", True, 1, 1, "0.001"),
    ("CM", "厘米", "cm", "CMT", "LENGTH", False, 1, 100, "0.01"),
    ("MM", "毫米", "mm", "MMT", "LENGTH", False, 1, 1000, "0.01"),
    ("KM", "千米", "km", "KMT", "LENGTH", False, 1000, 1, "0.001"),
    # AREA (基准: SQM)
    ("SQM", "平方米", "m²", "MTK", "AREA", True, 1, 1, "0.01"),
    # TIME (基准: HR)
    ("HR", "小时", "h", "HUR", "TIME", True, 1, 1, "0.01"),
    ("MIN", "分钟", "min", "MIN", "TIME", False, 1, 60, "0.01"),
    ("DAY", "工作日(8h)", "day", "DAY", "TIME", False, 8, 1, "0.01"),
]


def seed_default_uoms(db: Session) -> UomSeedOut:
    """幂等写入国际标准计量单位分类与常用单位。"""
    cat_created = 0
    uom_created = 0

    for code, name, desc in _DEFAULT_CATEGORIES:
        if db.get(UomCategory, code) is None:
            db.add(UomCategory(code=code, name=name, description=desc))
            cat_created += 1
    db.flush()

    for code, name, symbol, iso_code, cat_code, is_ref, num, den, prec in _DEFAULT_UOMS:
        if db.get(UnitOfMeasure, code) is None:
            db.add(
                UnitOfMeasure(
                    code=code,
                    name=name,
                    symbol=symbol,
                    iso_code=iso_code,
                    category_code=cat_code,
                    is_reference=is_ref,
                    factor_num=num,
                    factor_den=den,
                    rounding_precision=Decimal(prec),
                    active=True,
                )
            )
            uom_created += 1
    db.flush()

    return UomSeedOut(
        categories_created=cat_created,
        uoms_created=uom_created,
        total_categories=len(list_categories(db)),
        total_uoms=len(list_uoms(db)),
    )
