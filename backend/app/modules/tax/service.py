from __future__ import annotations

from collections import defaultdict
from datetime import date
from decimal import Decimal

from sqlalchemy import func, select
from sqlalchemy.orm import Session, selectinload

from app.core.primitives import (
    ConflictError,
    NotFoundError,
    RoundingPrecision,
    ValidationError,
    normalize_code,
)
from app.modules.gl import (
    get_account,
    get_currency_rounding_precision,
    get_gl_setup,
    register_account_delete_guard,
    validate_account_for_posting,
)
from app.modules.tax.engine import (
    AllocationSpec,
    ChainTaxItem,
    RateWindowSpec,
    TaxTypeSpec,
    calculate_line_taxes,
)
from app.modules.tax.models import (
    AccountSource,
    AllocationDirection,
    TaxAmountType,
    TaxCalcType,
    TaxType,
    TaxTypeAllocation,
    TaxTypeKind,
    TaxTypeRate,
    VatBusGroup,
    VatEntry,
    VatPostingSetup,
    VatPostingSetupTax,
    VatProdGroup,
    WhtEntry,
)
from app.modules.tax.schemas import (
    CalculatedLineOut,
    LineTaxResultOut,
    TaxCalcPreviewIn,
    TaxCalcPreviewOut,
    TaxGroupUpsert,
    TaxPostingBreakdownOut,
    TaxTypeAllocationIn,
    TaxTypeCreate,
    TaxTypeRateIn,
    TaxTypeUpdate,
    VatPostingSetupUpsert,
)

# ---------------------------------------------------------------------------
# IoC 守卫：防止删除被税务科目分配规则引用的总账科目
# ---------------------------------------------------------------------------

_TAX_GUARDS_REGISTERED = False


def _tax_account_delete_guard(db: Session, account_id: int, account_code: str) -> str | None:
    alloc = db.execute(
        select(TaxTypeAllocation).where(
            (TaxTypeAllocation.gl_account_id == account_id)
            | (TaxTypeAllocation.unrealized_gl_account_id == account_id)
        )
    ).scalars().first()
    if alloc is not None:
        return (
            f"总账科目 {account_code} 正被税种 {alloc.tax_type_code} 的分配行 #{alloc.line_no} 引用，禁止删除"
        )
    return None


def register_tax_gl_guards() -> None:
    """在应用启动时由 main.py 调用，向 GL 注册单向 IoC 科目防误删守卫。"""
    global _TAX_GUARDS_REGISTERED
    if _TAX_GUARDS_REGISTERED:
        return
    register_account_delete_guard(_tax_account_delete_guard)
    _TAX_GUARDS_REGISTERED = True


# ---------------------------------------------------------------------------
# 一、业务过账组 / 产品过账组 CRUD
# ---------------------------------------------------------------------------


def list_bus_groups(db: Session) -> list[VatBusGroup]:
    return list(db.execute(select(VatBusGroup).order_by(VatBusGroup.code)).scalars().all())


def upsert_bus_group(db: Session, payload: TaxGroupUpsert) -> VatBusGroup:
    code = normalize_code(payload.code, "bus_group_code")
    row = db.get(VatBusGroup, code)
    if row is None:
        row = VatBusGroup(code=code, description=payload.description.strip(), blocked=payload.blocked)
        db.add(row)
    else:
        row.description = payload.description.strip()
        row.blocked = payload.blocked
    db.flush()
    db.refresh(row)
    return row


def delete_bus_group(db: Session, code: str) -> None:
    norm = normalize_code(code, "bus_group_code")
    row = db.get(VatBusGroup, norm)
    if row is None:
        raise NotFoundError(f"未找到税务业务过账组: {norm}")
    used_setup = db.execute(
        select(VatPostingSetup.id).where(VatPostingSetup.bus_group_code == norm).limit(1)
    ).first()
    if used_setup is not None:
        raise ConflictError(f"业务过账组 {norm} 已被税务过账设置引用，禁止删除")
    used_entry = db.execute(
        select(VatEntry.entry_no).where(VatEntry.bus_group_code == norm).limit(1)
    ).first()
    if used_entry is not None:
        raise ConflictError(f"业务过账组 {norm} 已有历史税务分录，禁止删除")
    db.delete(row)
    db.flush()


def list_prod_groups(db: Session) -> list[VatProdGroup]:
    return list(db.execute(select(VatProdGroup).order_by(VatProdGroup.code)).scalars().all())


def upsert_prod_group(db: Session, payload: TaxGroupUpsert) -> VatProdGroup:
    code = normalize_code(payload.code, "prod_group_code")
    row = db.get(VatProdGroup, code)
    if row is None:
        row = VatProdGroup(code=code, description=payload.description.strip(), blocked=payload.blocked)
        db.add(row)
    else:
        row.description = payload.description.strip()
        row.blocked = payload.blocked
    db.flush()
    db.refresh(row)
    return row


def delete_prod_group(db: Session, code: str) -> None:
    norm = normalize_code(code, "prod_group_code")
    row = db.get(VatProdGroup, norm)
    if row is None:
        raise NotFoundError(f"未找到税务产品过账组: {norm}")
    used_setup = db.execute(
        select(VatPostingSetup.id).where(VatPostingSetup.prod_group_code == norm).limit(1)
    ).first()
    if used_setup is not None:
        raise ConflictError(f"产品过账组 {norm} 已被税务过账设置引用，禁止删除")
    used_entry = db.execute(
        select(VatEntry.entry_no).where(VatEntry.prod_group_code == norm).limit(1)
    ).first()
    if used_entry is not None:
        raise ConflictError(f"产品过账组 {norm} 已有历史税务分录，禁止删除")
    db.delete(row)
    db.flush()


# ---------------------------------------------------------------------------
# 二、税种（TaxType）、科目分配（Allocation）、历史税率（Rate）CRUD
# ---------------------------------------------------------------------------


def _validate_allocations(
    db: Session,
    allocations: list[TaxTypeAllocationIn],
    *,
    calc_type: TaxCalcType,
    unrealized: bool,
) -> None:
    seen_lines: set[int] = set()
    by_dir: dict[AllocationDirection, list[TaxTypeAllocationIn]] = defaultdict(list)

    for a in allocations:
        if a.line_no in seen_lines:
            raise ValidationError(f"税种分配行号重复: {a.line_no}")
        seen_lines.add(a.line_no)
        if a.pct == 0 or a.pct < Decimal("-100") or a.pct > Decimal("100"):
            raise ValidationError(f"分配行 #{a.line_no} 比例必须在 [-100, 100] 且非 0，收到: {a.pct}")
        if a.account_source == AccountSource.LINE_ACCOUNT:
            if a.gl_account_id is not None or a.unrealized_gl_account_id is not None:
                raise ValidationError(
                    f"分配行 #{a.line_no} 使用 line_account 时不得指定固定总账科目"
                )
        else:
            if a.gl_account_id is None:
                raise ValidationError(f"分配行 #{a.line_no} 使用 fixed 时必须指定 gl_account_id")
            acct = get_account(db, a.gl_account_id)
            validate_account_for_posting(acct, system_created=True)
            if unrealized:
                if a.unrealized_gl_account_id is None:
                    raise ValidationError(
                        f"未实现税种的固定分配行 #{a.line_no} 必须指定 unrealized_gl_account_id"
                    )
                u_acct = get_account(db, a.unrealized_gl_account_id)
                validate_account_for_posting(u_acct, system_created=True)
        by_dir[a.direction].append(a)

    # 强制比例之和不变量（修复 P1-8）：
    # - 反向征收（reverse_charge）：每方向分配比例之和必须为 0（正负对冲）
    # - 其他计算模式：每方向分配比例之和必须为 100（禁止税额凭空消失或超额分配）
    for direction, lines in by_dir.items():
        pct_sum = sum((Decimal(x.pct) for x in lines), Decimal("0"))
        if calc_type == TaxCalcType.REVERSE_CHARGE:
            if pct_sum != Decimal("0"):
                raise ValidationError(
                    f"反向征收税种在 {direction.value} 方向的分配比例之和必须为 0，当前为 {pct_sum}"
                )
        else:
            if pct_sum != Decimal("100"):
                raise ValidationError(
                    f"税种在 {direction.value} 方向的分配比例之和必须等于 100，当前为 {pct_sum}"
                )


def _validate_rate_windows(windows: list[tuple[date, date | None]]) -> None:
    for start, end in windows:
        if end is not None and end < start:
            raise ValidationError(f"税率生效结束日 {end} 不能早于开始日 {start}")
    sorted_w = sorted(windows, key=lambda x: x[0])
    for i in range(len(sorted_w) - 1):
        cur_start, cur_end = sorted_w[i]
        nxt_start, _ = sorted_w[i + 1]
        if cur_end is None or cur_end >= nxt_start:
            raise ConflictError(
                f"税率生效日期区间存在重叠：[{cur_start}, {cur_end or '∞'}] 与 [{nxt_start}, ...]"
            )


def _tax_type_has_entries(db: Session, code: str) -> bool:
    vat_cnt = db.execute(
        select(func.count()).select_from(VatEntry).where(VatEntry.tax_type_code == code)
    ).scalar_one()
    if vat_cnt > 0:
        return True
    wht_cnt = db.execute(
        select(func.count()).select_from(WhtEntry).where(WhtEntry.tax_type_code == code)
    ).scalar_one()
    return wht_cnt > 0


def list_tax_types(db: Session) -> list[TaxType]:
    stmt = (
        select(TaxType)
        .options(selectinload(TaxType.allocations), selectinload(TaxType.rates))
        .order_by(TaxType.code)
    )
    return list(db.execute(stmt).scalars().all())


def get_tax_type(db: Session, code: str) -> TaxType:
    norm = normalize_code(code, "tax_type_code")
    stmt = (
        select(TaxType)
        .options(selectinload(TaxType.allocations), selectinload(TaxType.rates))
        .where(TaxType.code == norm)
    )
    row = db.execute(stmt).scalar_one_or_none()
    if row is None:
        raise NotFoundError(f"未找到税种: {norm}")
    return row


def create_tax_type(db: Session, payload: TaxTypeCreate) -> TaxType:
    code = normalize_code(payload.code, "tax_type_code")
    if db.get(TaxType, code) is not None:
        raise ConflictError(f"税种已存在: {code}")

    if payload.amount_type == TaxAmountType.DIVISION and payload.rate_pct >= Decimal("100"):
        raise ValidationError(f"价内税（division）税率必须小于 100%，收到: {payload.rate_pct}")

    _validate_allocations(
        db,
        payload.allocations,
        calc_type=payload.calc_type,
        unrealized=payload.unrealized,
    )
    _validate_rate_windows([(r.effective_from, r.effective_to) for r in payload.rates])

    jur = normalize_code(payload.jurisdiction_code, "jurisdiction_code") if payload.jurisdiction_code else None
    tt = TaxType(
        code=code,
        description=payload.description.strip(),
        kind=payload.kind.value,
        amount_type=payload.amount_type.value,
        rate_pct=payload.rate_pct,
        fixed_amount=payload.fixed_amount,
        base_factor_num=payload.base_factor_num,
        base_factor_den=payload.base_factor_den,
        calc_type=payload.calc_type.value,
        jurisdiction_code=jur,
        unrealized=payload.unrealized,
        in_register=payload.in_register,
        blocked=payload.blocked,
    )
    for a in payload.allocations:
        tt.allocations.append(
            TaxTypeAllocation(
                line_no=a.line_no,
                direction=a.direction.value,
                pct=a.pct,
                account_source=a.account_source.value,
                gl_account_id=a.gl_account_id,
                unrealized_gl_account_id=a.unrealized_gl_account_id,
                tax_tag_codes=a.tax_tag_codes.strip(),
            )
        )
    for r in payload.rates:
        tt.rates.append(
            TaxTypeRate(
                effective_from=r.effective_from,
                effective_to=r.effective_to,
                rate_pct=r.rate_pct,
                description=r.description.strip(),
            )
        )

    db.add(tt)
    db.flush()
    return get_tax_type(db, code)


def update_tax_type(db: Session, code: str, payload: TaxTypeUpdate) -> TaxType:
    tt = get_tax_type(db, code)
    has_entries = _tax_type_has_entries(db, tt.code)

    # 过账后核心结构不可变锁（修复 P1-10）
    if payload.kind is not None and payload.kind.value != tt.kind:
        if has_entries:
            raise ConflictError(f"税种 {tt.code} 已有过账分录，禁止修改 kind")
        tt.kind = payload.kind.value

    if payload.amount_type is not None and payload.amount_type.value != tt.amount_type:
        if has_entries:
            raise ConflictError(f"税种 {tt.code} 已有过账分录，禁止修改 amount_type")
        tt.amount_type = payload.amount_type.value

    if payload.calc_type is not None and payload.calc_type.value != tt.calc_type:
        if has_entries:
            raise ConflictError(f"税种 {tt.code} 已有过账分录，禁止修改 calc_type")
        tt.calc_type = payload.calc_type.value

    if payload.unrealized is not None and payload.unrealized != tt.unrealized:
        if has_entries:
            raise ConflictError(f"税种 {tt.code} 已有过账分录，禁止切换 unrealized")
        tt.unrealized = payload.unrealized

    if payload.allocations is not None:
        if has_entries:
            raise ConflictError(f"税种 {tt.code} 已有过账分录，禁止直接覆盖历史科目分配规则")
        _validate_allocations(
            db,
            payload.allocations,
            calc_type=TaxCalcType(tt.calc_type),
            unrealized=tt.unrealized,
        )
        tt.allocations.clear()
        db.flush()
        for a in payload.allocations:
            tt.allocations.append(
                TaxTypeAllocation(
                    line_no=a.line_no,
                    direction=a.direction.value,
                    pct=a.pct,
                    account_source=a.account_source.value,
                    gl_account_id=a.gl_account_id,
                    unrealized_gl_account_id=a.unrealized_gl_account_id,
                    tax_tag_codes=a.tax_tag_codes.strip(),
                )
            )

    if payload.description is not None:
        tt.description = payload.description.strip()
    if payload.rate_pct is not None:
        tt.rate_pct = payload.rate_pct
    if payload.fixed_amount is not None:
        tt.fixed_amount = payload.fixed_amount
    if payload.base_factor_num is not None:
        tt.base_factor_num = payload.base_factor_num
    if payload.base_factor_den is not None:
        tt.base_factor_den = payload.base_factor_den
    if payload.jurisdiction_code is not None:
        tt.jurisdiction_code = normalize_code(payload.jurisdiction_code, "jurisdiction_code")
    if payload.in_register is not None:
        tt.in_register = payload.in_register
    if payload.blocked is not None:
        tt.blocked = payload.blocked

    db.flush()
    return get_tax_type(db, tt.code)


def delete_tax_type(db: Session, code: str) -> None:
    tt = get_tax_type(db, code)
    if _tax_type_has_entries(db, tt.code):
        raise ConflictError(f"税种 {tt.code} 已有历史税务分录，禁止删除")
    used = db.execute(
        select(VatPostingSetupTax.id).where(VatPostingSetupTax.tax_type_code == tt.code).limit(1)
    ).first()
    if used is not None:
        raise ConflictError(f"税种 {tt.code} 已被税务过账设置引用，禁止删除")
    db.delete(tt)
    db.flush()


def add_tax_type_rate(db: Session, code: str, payload: TaxTypeRateIn) -> TaxTypeRate:
    tt = get_tax_type(db, code)
    windows = [(r.effective_from, r.effective_to) for r in tt.rates]
    windows.append((payload.effective_from, payload.effective_to))
    _validate_rate_windows(windows)

    rate = TaxTypeRate(
        tax_type_code=tt.code,
        effective_from=payload.effective_from,
        effective_to=payload.effective_to,
        rate_pct=payload.rate_pct,
        description=payload.description.strip(),
    )
    db.add(rate)
    db.flush()
    db.refresh(rate)
    return rate


def delete_tax_type_rate(db: Session, code: str, rate_id: int) -> None:
    norm = normalize_code(code, "tax_type_code")
    row = db.get(TaxTypeRate, rate_id)
    if row is None or row.tax_type_code != norm:
        raise NotFoundError(f"未找到税种 {norm} 的历史税率 #{rate_id}")

    # 若该税率窗口内已有过账分录，禁止删除（修复 P1-10）
    vat_stmt = select(VatEntry.entry_no).where(
        VatEntry.tax_type_code == norm,
        VatEntry.vat_reporting_date >= row.effective_from,
    )
    if row.effective_to is not None:
        vat_stmt = vat_stmt.where(VatEntry.vat_reporting_date <= row.effective_to)
    if db.execute(vat_stmt.limit(1)).first() is not None:
        raise ConflictError(
            f"税种 {norm} 的历史税率窗口 [{row.effective_from}, {row.effective_to or '∞'}] 内已有 VAT 分录，禁止删除"
        )

    wht_stmt = select(WhtEntry.entry_no).where(
        WhtEntry.tax_type_code == norm,
        WhtEntry.posting_date >= row.effective_from,
    )
    if row.effective_to is not None:
        wht_stmt = wht_stmt.where(WhtEntry.posting_date <= row.effective_to)
    if db.execute(wht_stmt.limit(1)).first() is not None:
        raise ConflictError(
            f"税种 {norm} 的历史税率窗口 [{row.effective_from}, {row.effective_to or '∞'}] 内已有 WHT 分录，禁止删除"
        )

    db.delete(row)
    db.flush()


# ---------------------------------------------------------------------------
# 三、税务过账设置矩阵（BusGroup × ProdGroup -> 税种链）CRUD
# ---------------------------------------------------------------------------


def list_posting_setups(db: Session) -> list[VatPostingSetup]:
    stmt = (
        select(VatPostingSetup)
        .options(selectinload(VatPostingSetup.taxes))
        .order_by(VatPostingSetup.bus_group_code, VatPostingSetup.prod_group_code)
    )
    return list(db.execute(stmt).scalars().all())


def get_posting_setup(db: Session, bus_code: str, prod_code: str) -> VatPostingSetup:
    b = normalize_code(bus_code, "bus_group_code")
    p = normalize_code(prod_code, "prod_group_code")
    stmt = (
        select(VatPostingSetup)
        .options(selectinload(VatPostingSetup.taxes))
        .where(
            VatPostingSetup.bus_group_code == b,
            VatPostingSetup.prod_group_code == p,
        )
    )
    row = db.execute(stmt).scalar_one_or_none()
    if row is None:
        raise NotFoundError(f"未找到税务过账设置: ({b}, {p})")
    return row


def upsert_posting_setup(db: Session, payload: VatPostingSetupUpsert) -> VatPostingSetup:
    b = normalize_code(payload.bus_group_code, "bus_group_code")
    p = normalize_code(payload.prod_group_code, "prod_group_code")
    if db.get(VatBusGroup, b) is None:
        raise NotFoundError(f"业务过账组不存在: {b}")
    if db.get(VatProdGroup, p) is None:
        raise NotFoundError(f"产品过账组不存在: {p}")

    seen_seq: set[int] = set()
    seen_types: set[str] = set()
    normalized_taxes: list[tuple[int, str, bool, bool]] = []
    for item in payload.taxes:
        if item.seq in seen_seq:
            raise ValidationError(f"税种链序号 seq 重复: {item.seq}")
        seen_seq.add(item.seq)
        tc = normalize_code(item.tax_type_code, "tax_type_code")
        if tc in seen_types:
            raise ValidationError(f"同一过账设置下税种重复: {tc}")
        seen_types.add(tc)
        if db.get(TaxType, tc) is None:
            raise NotFoundError(f"税种不存在: {tc}")
        normalized_taxes.append((item.seq, tc, item.affects_subsequent_base, item.is_base_affected))

    stmt = (
        select(VatPostingSetup)
        .options(selectinload(VatPostingSetup.taxes))
        .where(VatPostingSetup.bus_group_code == b, VatPostingSetup.prod_group_code == p)
    )
    setup = db.execute(stmt).scalar_one_or_none()
    if setup is None:
        setup = VatPostingSetup(
            bus_group_code=b,
            prod_group_code=p,
            description=payload.description.strip(),
            vat_identifier=payload.vat_identifier.strip(),
            vat_clause_code=payload.vat_clause_code.strip() if payload.vat_clause_code else None,
            blocked=payload.blocked,
        )
        db.add(setup)
        db.flush()
    else:
        existing_chain = [
            (t.seq, t.tax_type_code, t.affects_subsequent_base, t.is_base_affected)
            for t in sorted(setup.taxes, key=lambda x: x.seq)
        ]
        new_chain = sorted(normalized_taxes, key=lambda x: x[0])
        if existing_chain != new_chain:
            used = db.execute(
                select(VatEntry.entry_no)
                .where(VatEntry.bus_group_code == b, VatEntry.prod_group_code == p)
                .limit(1)
            ).first()
            if used is not None:
                raise ConflictError(
                    f"税务过账设置 ({b}, {p}) 已有历史分录，禁止修改税种链结构"
                )
        setup.description = payload.description.strip()
        setup.vat_identifier = payload.vat_identifier.strip()
        setup.vat_clause_code = payload.vat_clause_code.strip() if payload.vat_clause_code else None
        setup.blocked = payload.blocked
        setup.taxes.clear()
        db.flush()

    for seq, tc, affects, affected in sorted(normalized_taxes, key=lambda x: x[0]):
        setup.taxes.append(
            VatPostingSetupTax(
                seq=seq,
                tax_type_code=tc,
                affects_subsequent_base=affects,
                is_base_affected=affected,
            )
        )
    db.flush()
    return get_posting_setup(db, b, p)


def delete_posting_setup(db: Session, bus_code: str, prod_code: str) -> None:
    setup = get_posting_setup(db, bus_code, prod_code)
    used = db.execute(
        select(VatEntry.entry_no)
        .where(
            VatEntry.bus_group_code == setup.bus_group_code,
            VatEntry.prod_group_code == setup.prod_group_code,
        )
        .limit(1)
    ).first()
    if used is not None:
        raise ConflictError(
            f"税务过账设置 ({setup.bus_group_code}, {setup.prod_group_code}) 已有历史分录，禁止删除"
        )
    db.delete(setup)
    db.flush()


# ---------------------------------------------------------------------------
# 四、将 ORM 税务配置转换为纯函数引擎 Spec 并提供计算预览
# ---------------------------------------------------------------------------


def to_tax_type_spec(tt: TaxType) -> TaxTypeSpec:
    return TaxTypeSpec(
        code=tt.code,
        kind=TaxTypeKind(tt.kind),
        amount_type=TaxAmountType(tt.amount_type),
        rate_pct=Decimal(tt.rate_pct),
        fixed_amount=Decimal(tt.fixed_amount),
        base_factor_num=tt.base_factor_num,
        base_factor_den=tt.base_factor_den,
        calc_type=TaxCalcType(tt.calc_type),
        jurisdiction_code=tt.jurisdiction_code,
        unrealized=tt.unrealized,
        in_register=tt.in_register,
        blocked=tt.blocked,
        allocations=tuple(
            AllocationSpec(
                line_no=a.line_no,
                direction=AllocationDirection(a.direction),
                pct=Decimal(a.pct),
                account_source=AccountSource(a.account_source),
                gl_account_id=a.gl_account_id,
                unrealized_gl_account_id=a.unrealized_gl_account_id,
                tax_tag_codes=a.tax_tag_codes,
            )
            for a in tt.allocations
        ),
        rates=tuple(
            RateWindowSpec(
                effective_from=r.effective_from,
                effective_to=r.effective_to,
                rate_pct=Decimal(r.rate_pct),
            )
            for r in tt.rates
        ),
    )


def load_chain_spec(db: Session, bus_code: str, prod_code: str) -> list[ChainTaxItem]:
    b = normalize_code(bus_code, "bus_group_code")
    p = normalize_code(prod_code, "prod_group_code")
    bus_grp = db.get(VatBusGroup, b)
    if bus_grp is None:
        raise NotFoundError(f"业务过账组不存在: {b}")
    if bus_grp.blocked:
        raise ValidationError(f"业务过账组 {b} 已停用")
    prod_grp = db.get(VatProdGroup, p)
    if prod_grp is None:
        raise NotFoundError(f"产品过账组不存在: {p}")
    if prod_grp.blocked:
        raise ValidationError(f"产品过账组 {p} 已停用")

    setup = get_posting_setup(db, b, p)
    if setup.blocked:
        raise ValidationError(f"税务过账设置 ({b}, {p}) 已停用")

    chain: list[ChainTaxItem] = []
    for link in sorted(setup.taxes, key=lambda x: x.seq):
        tt = get_tax_type(db, link.tax_type_code)
        if tt.blocked:
            raise ValidationError(f"税种 {tt.code} 已停用")
        chain.append(
            ChainTaxItem(
                tax_type=to_tax_type_spec(tt),
                affects_subsequent_base=link.affects_subsequent_base,
                is_base_affected=link.is_base_affected,
            )
        )
    return chain


def preview_tax_calculation(db: Session, payload: TaxCalcPreviewIn) -> TaxCalcPreviewOut:
    gl_setup = get_gl_setup(db)
    if payload.rounding_step is not None:
        step = Decimal(payload.rounding_step)
    elif payload.currency_code:
        step = get_currency_rounding_precision(db, payload.currency_code)
    else:
        step = Decimal(gl_setup.amount_rounding_precision)
    precision = RoundingPrecision(step)

    calc_lines: list[CalculatedLineOut] = []
    total_net = Decimal("0")
    total_tax = Decimal("0")
    total_non_ded = Decimal("0")
    total_gross = Decimal("0")

    for line in payload.lines:
        chain = load_chain_spec(db, payload.bus_group_code, line.prod_group_code)
        res = calculate_line_taxes(
            line_key=line.line_key,
            input_amount=line.amount,
            quantity=line.quantity,
            direction=payload.direction,
            as_of=payload.posting_date,
            prices_include_vat=payload.prices_include_vat,
            chain=chain,
            line_gl_account_id=line.line_gl_account_id,
            precision=precision,
        )
        total_net += res.net_amount
        total_gross += res.gross_amount
        tax_outs: list[LineTaxResultOut] = []
        for t in res.taxes:
            total_tax += t.tax_amount
            total_non_ded += t.non_deductible_amount
            tax_outs.append(
                LineTaxResultOut(
                    tax_type_code=t.tax_type_code,
                    kind=t.kind.value,
                    amount_type=t.amount_type.value,
                    calc_type=t.calc_type.value,
                    jurisdiction_code=t.jurisdiction_code,
                    rate_pct=t.rate_pct,
                    base_amount=t.base_amount,
                    tax_amount=t.tax_amount,
                    deductible_amount=t.deductible_amount,
                    non_deductible_base=t.non_deductible_base,
                    non_deductible_amount=t.non_deductible_amount,
                    unrealized=t.unrealized,
                    in_register=t.in_register,
                    postings=[
                        TaxPostingBreakdownOut(
                            gl_account_id=p.gl_account_id,
                            to_line_account=p.to_line_account,
                            amount=p.amount,
                            unrealized=p.unrealized,
                            is_counter_leg=p.is_counter_leg,
                            tax_tag_codes=p.tax_tag_codes,
                        )
                        for p in t.postings
                    ],
                )
            )
        calc_lines.append(
            CalculatedLineOut(
                line_key=res.line_key,
                net_amount=res.net_amount,
                gross_amount=res.gross_amount,
                taxes=tax_outs,
            )
        )

    return TaxCalcPreviewOut(
        total_net=total_net,
        total_tax=total_tax,
        total_non_deductible=total_non_ded,
        total_gross=total_gross,
        lines=calc_lines,
    )
