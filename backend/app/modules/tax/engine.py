from __future__ import annotations

from dataclasses import dataclass, field
from datetime import date
from decimal import Decimal

from app.core.primitives import RoundingMode, RoundingPrecision, ValidationError
from app.modules.tax.models import (
    AccountSource,
    AllocationDirection,
    TaxAmountType,
    TaxCalcType,
    TaxTypeKind,
)

HUNDRED = Decimal("100")


@dataclass(frozen=True)
class RateWindowSpec:
    effective_from: date
    effective_to: date | None
    rate_pct: Decimal


@dataclass(frozen=True)
class AllocationSpec:
    line_no: int
    direction: AllocationDirection
    pct: Decimal
    account_source: AccountSource
    gl_account_id: int | None
    unrealized_gl_account_id: int | None
    tax_tag_codes: str = ""


@dataclass(frozen=True)
class TaxTypeSpec:
    code: str
    kind: TaxTypeKind
    rate_pct: Decimal
    calc_type: TaxCalcType
    unrealized: bool
    in_register: bool
    blocked: bool
    amount_type: TaxAmountType = TaxAmountType.PERCENT
    fixed_amount: Decimal = Decimal("0")
    base_factor_num: int = 1
    base_factor_den: int = 1
    jurisdiction_code: str | None = None
    allocations: tuple[AllocationSpec, ...] = ()
    rates: tuple[RateWindowSpec, ...] = ()


@dataclass(frozen=True)
class ChainTaxItem:
    tax_type: TaxTypeSpec
    affects_subsequent_base: bool
    is_base_affected: bool = True


@dataclass(frozen=True)
class TaxPostingLine:
    gl_account_id: int | None
    to_line_account: bool
    amount: Decimal
    unrealized: bool
    is_counter_leg: bool = False
    tax_tag_codes: str = ""


@dataclass(frozen=True)
class CalculatedTaxItem:
    tax_type_code: str
    kind: TaxTypeKind
    amount_type: TaxAmountType
    calc_type: TaxCalcType
    jurisdiction_code: str | None
    rate_pct: Decimal
    base_amount: Decimal
    tax_amount: Decimal
    deductible_amount: Decimal
    non_deductible_base: Decimal
    non_deductible_amount: Decimal
    unrealized: bool
    in_register: bool
    main_gl_account_id: int | None
    postings: tuple[TaxPostingLine, ...]


@dataclass(frozen=True)
class CalculatedLine:
    line_key: int
    net_amount: Decimal
    gross_amount: Decimal
    taxes: tuple[CalculatedTaxItem, ...] = field(default_factory=tuple)


def resolve_effective_rate(tax_type: TaxTypeSpec, as_of: date) -> Decimal:
    """按业务日期解析生效税率；未命中历史区间时回退至 tax_type.rate_pct。"""
    matched: list[RateWindowSpec] = []
    for win in tax_type.rates:
        if win.effective_from <= as_of and (win.effective_to is None or as_of <= win.effective_to):
            matched.append(win)
    if not matched:
        return tax_type.rate_pct
    matched.sort(key=lambda w: w.effective_from, reverse=True)
    return matched[0].rate_pct


def calc_wht(
    taxable_base: Decimal,
    rate_pct: Decimal,
    precision: RoundingPrecision,
    mode: RoundingMode = RoundingMode.HALF_AWAY_FROM_ZERO,
) -> Decimal:
    """
    计算标准预提税（支持负数贷项通知单/退税，严格按币种精度舍入）：
    对绝对值舍入后恢复原符号，保证正负红字完全对称。
    """
    if rate_pct < 0 or rate_pct > HUNDRED:
        raise ValidationError(f"预提税税率必须在 0..100 之间，收到: {rate_pct}")
    if taxable_base == 0 or rate_pct == 0:
        return Decimal("0")
    sign = Decimal("-1") if taxable_base < 0 else Decimal("1")
    raw = (abs(taxable_base) * rate_pct) / HUNDRED
    return precision.round(raw, mode) * sign


def calc_wht_gross_up(
    net_base: Decimal,
    rate_pct: Decimal,
    precision: RoundingPrecision,
    mode: RoundingMode = RoundingMode.HALF_AWAY_FROM_ZERO,
) -> tuple[Decimal, Decimal]:
    """
    计算包税还原预提税（Gross-Up，支持负数红字退税，严格按币种精度舍入）：
    gross = round(|net| * 100 / (100 - rate_pct)) * sign
    wht   = gross - net
    """
    if rate_pct < 0 or rate_pct >= HUNDRED:
        raise ValidationError(f"包税还原税率必须在 [0, 100) 之间，收到: {rate_pct}")
    sign = Decimal("-1") if net_base < 0 else Decimal("1")
    abs_net = precision.round(abs(net_base), mode)
    if rate_pct == 0 or abs_net == 0:
        return abs_net * sign, Decimal("0")
    divisor = HUNDRED - rate_pct
    abs_gross = precision.round((abs_net * HUNDRED) / divisor, mode)
    abs_wht = (abs_gross - abs_net).normalize()
    return abs_gross * sign, abs_wht * sign


def _tax_factor_for_item(tt: TaxTypeSpec, rate: Decimal) -> Decimal:
    """计算单个比例税种的净额乘数因子（含 base_factor 分子分母与 division 价内税）。"""
    bf = Decimal(tt.base_factor_num) / Decimal(tt.base_factor_den)
    if tt.amount_type == TaxAmountType.DIVISION:
        if rate >= HUNDRED:
            raise ValidationError(f"价内税 {tt.code} 税率必须小于 100%，收到: {rate}")
        return bf * rate / (HUNDRED - rate)
    return bf * rate / HUNDRED


def _effective_multiplier_for_inclusive(
    chain: list[ChainTaxItem],
    as_of: date,
) -> Decimal:
    """
    计算含税价反算净额的总乘数（支持级联税基 affects_subsequent_base 与 is_base_affected）：
    - 排除 REVERSE_CHARGE / FULL_VAT / GROSS_UP / FIXED（固定从量税在调用方先扣除或单独处理）
    """
    running_base_factor = Decimal("1")
    total_added_tax_factor = Decimal("0")
    for item in chain:
        tt = item.tax_type
        if tt.calc_type in (TaxCalcType.REVERSE_CHARGE, TaxCalcType.FULL_VAT, TaxCalcType.GROSS_UP):
            continue
        if tt.amount_type == TaxAmountType.FIXED:
            continue
        rate = resolve_effective_rate(tt, as_of)
        base_f = running_base_factor if item.is_base_affected else Decimal("1")
        tax_factor = base_f * _tax_factor_for_item(tt, rate)
        total_added_tax_factor += tax_factor
        if item.affects_subsequent_base:
            running_base_factor += tax_factor
    return Decimal("1") + total_added_tax_factor


def _allocate_tax_amount(
    tt: TaxTypeSpec,
    direction: AllocationDirection,
    base_amount: Decimal,
    tax_amount: Decimal,
    line_gl_account_id: int | None,
    precision: RoundingPrecision,
    mode: RoundingMode,
) -> tuple[Decimal, Decimal, Decimal, int | None, tuple[TaxPostingLine, ...]]:
    """
    按 TaxTypeAllocation 拆分税额到各过账科目（支持固定科目与 line_account 不可抵扣）。
    返回：(deductible_amount, non_deductible_base, non_deductible_amount, main_gl_account_id, postings)
    """
    dir_allocs = [a for a in tt.allocations if a.direction == direction]
    if not dir_allocs:
        raise ValidationError(
            f"税种 {tt.code} 未配置方向 {direction.value!r} 的科目分配规则（TaxTypeAllocation）"
        )

    postings: list[TaxPostingLine] = []
    deductible_amount = Decimal("0")
    non_deductible_amount = Decimal("0")
    non_deductible_pct_sum = Decimal("0")
    main_gl_account_id: int | None = None

    positive_allocs = [a for a in dir_allocs if a.pct > 0]
    negative_allocs = [a for a in dir_allocs if a.pct < 0]

    def _emit_group(group: list[AllocationSpec], is_counter: bool) -> None:
        nonlocal deductible_amount, non_deductible_amount, non_deductible_pct_sum, main_gl_account_id
        if not group:
            return
        sign = Decimal("-1") if is_counter else Decimal("1")
        total_pct = sum((abs(a.pct) for a in group), Decimal("0"))
        target_group_total = precision.round((tax_amount * total_pct) / HUNDRED, mode) * sign
        allocated_so_far = Decimal("0")
        for idx, alloc in enumerate(group):
            if idx == len(group) - 1:
                amt = target_group_total - allocated_so_far
            else:
                amt = precision.round((tax_amount * alloc.pct) / HUNDRED, mode)
                allocated_so_far += amt

            if alloc.account_source == AccountSource.LINE_ACCOUNT:
                acct = line_gl_account_id
                to_line = True
                non_deductible_amount += amt
                non_deductible_pct_sum += abs(alloc.pct)
            else:
                acct = alloc.unrealized_gl_account_id if tt.unrealized else alloc.gl_account_id
                if acct is None:
                    raise ValidationError(
                        f"税种 {tt.code} 分配行 #{alloc.line_no} 缺少"
                        f"{'未实现税额科目' if tt.unrealized else '总账科目'}"
                    )
                to_line = False
                if not is_counter:
                    deductible_amount += amt
                    if main_gl_account_id is None:
                        main_gl_account_id = acct

            postings.append(
                TaxPostingLine(
                    gl_account_id=acct,
                    to_line_account=to_line,
                    amount=amt,
                    unrealized=tt.unrealized,
                    is_counter_leg=is_counter,
                    tax_tag_codes=alloc.tax_tag_codes,
                )
            )

    _emit_group(positive_allocs, is_counter=False)
    _emit_group(negative_allocs, is_counter=True)

    non_deductible_base = (
        precision.round((base_amount * non_deductible_pct_sum) / HUNDRED, mode)
        if non_deductible_pct_sum > 0
        else Decimal("0")
    )
    if main_gl_account_id is None and postings:
        main_gl_account_id = postings[0].gl_account_id

    return (
        deductible_amount,
        non_deductible_base,
        non_deductible_amount,
        main_gl_account_id,
        tuple(postings),
    )


def calculate_line_taxes(
    *,
    line_key: int,
    input_amount: Decimal,
    direction: AllocationDirection,
    as_of: date,
    prices_include_vat: bool,
    chain: list[ChainTaxItem],
    line_gl_account_id: int | None,
    precision: RoundingPrecision,
    quantity: Decimal = Decimal("1"),
    mode: RoundingMode = RoundingMode.HALF_AWAY_FROM_ZERO,
) -> CalculatedLine:
    """
    纯函数：对单个业务行执行有序税种链计算。
    支持：
    - amount_type: percent / fixed（从量定额）/ division（价内税，如中国从价消费税）
    - base_factor_num / base_factor_den（精确有理数税基系数，如印尼 11/12、柬埔寨 9/10）
    - affects_subsequent_base + is_base_affected（Odoo 级联与免疫）
    - 含税反算、反向征收、全额税、包税还原（支持 FCT 级联）、部分不可抵扣、负数贷项通知单
    """
    if not chain:
        amt = precision.round(input_amount, mode)
        return CalculatedLine(line_key=line_key, net_amount=amt, gross_amount=amt, taxes=())

    if prices_include_vat and any(item.tax_type.calc_type == TaxCalcType.GROSS_UP for item in chain):
        raise ValidationError("包税还原（gross_up）税种不支持与 prices_include_vat=True 同时使用")

    # 1) 确定初始净额基数（含税反算时，先扣除不参与级联的固定从量税）
    if prices_include_vat:
        mult = _effective_multiplier_for_inclusive(chain, as_of)
        fixed_total = Decimal("0")
        for item in chain:
            tt = item.tax_type
            if tt.amount_type == TaxAmountType.FIXED and tt.calc_type == TaxCalcType.NORMAL:
                fixed_total += precision.round(quantity * tt.fixed_amount, mode)
        net_amount = precision.round((input_amount - fixed_total) / mult, mode)
    else:
        net_amount = precision.round(input_amount, mode)

    # 找到最后一个参与总价的普通非级联税项索引（用于含税反算 1 步长尾差吸收，避免被尾随的 REVERSE_CHARGE 屏蔽）
    last_normal_idx: int | None = None
    for idx, item in enumerate(chain):
        tt = item.tax_type
        if (
            tt.calc_type == TaxCalcType.NORMAL
            and tt.amount_type != TaxAmountType.FIXED
            and not item.affects_subsequent_base
        ):
            last_normal_idx = idx

    # 2) 按序执行税种链
    running_base = net_amount
    calculated_items: list[CalculatedTaxItem] = []
    added_to_gross = Decimal("0")

    for idx, item in enumerate(chain):
        tt = item.tax_type
        rate = resolve_effective_rate(tt, as_of)
        effective_base_src = running_base if item.is_base_affected else net_amount
        bf_num = Decimal(tt.base_factor_num)
        bf_den = Decimal(tt.base_factor_den)

        if tt.calc_type == TaxCalcType.FULL_VAT:
            tax_base = Decimal("0")
            tax_amt = precision.round(input_amount, mode)
        elif tt.calc_type == TaxCalcType.GROSS_UP:
            gross_u, tax_amt = calc_wht_gross_up(effective_base_src, rate, precision, mode)
            tax_base = gross_u
        elif tt.amount_type == TaxAmountType.FIXED:
            tax_base = effective_base_src
            tax_amt = precision.round(quantity * tt.fixed_amount, mode)
        elif tt.amount_type == TaxAmountType.DIVISION:
            if rate >= HUNDRED:
                raise ValidationError(f"价内税 {tt.code} 税率必须小于 100%，收到: {rate}")
            adj_base = (effective_base_src * bf_num) / bf_den
            tax_base = precision.round(adj_base, mode)
            tax_amt = precision.round((adj_base * rate) / (HUNDRED - rate), mode)
        else:
            adj_base = (effective_base_src * bf_num) / bf_den
            tax_base = precision.round(adj_base, mode)
            tax_amt = precision.round((adj_base * rate) / HUNDRED, mode)

        # 含税反算时，由最后一个 NORMAL 非级联税项吸收 <= 1 步长的舍入尾差
        if prices_include_vat and last_normal_idx is not None and idx == last_normal_idx:
            expected_last_tax = precision.round(input_amount, mode) - net_amount - added_to_gross
            if abs(expected_last_tax - tax_amt) <= precision.step:
                tax_amt = expected_last_tax

        deductible, non_ded_base, non_ded_amt, main_acct, postings = _allocate_tax_amount(
            tt=tt,
            direction=direction,
            base_amount=tax_base,
            tax_amount=tax_amt,
            line_gl_account_id=line_gl_account_id,
            precision=precision,
            mode=mode,
        )

        calculated_items.append(
            CalculatedTaxItem(
                tax_type_code=tt.code,
                kind=tt.kind,
                amount_type=tt.amount_type,
                calc_type=tt.calc_type,
                jurisdiction_code=tt.jurisdiction_code,
                rate_pct=rate,
                base_amount=tax_base,
                tax_amount=tax_amt,
                deductible_amount=deductible,
                non_deductible_base=non_ded_base,
                non_deductible_amount=non_ded_amt,
                unrealized=tt.unrealized,
                in_register=tt.in_register,
                main_gl_account_id=main_acct,
                postings=postings,
            )
        )

        if tt.calc_type == TaxCalcType.NORMAL:
            added_to_gross += tax_amt
            if item.affects_subsequent_base:
                running_base = running_base + tax_amt
        elif tt.calc_type == TaxCalcType.GROSS_UP and item.affects_subsequent_base:
            running_base = running_base + tax_amt

    gross_amount = (
        precision.round(input_amount, mode)
        if prices_include_vat
        else (net_amount + added_to_gross)
    )
    return CalculatedLine(
        line_key=line_key,
        net_amount=net_amount,
        gross_amount=gross_amount,
        taxes=tuple(calculated_items),
    )
