from __future__ import annotations

from collections import defaultdict
from datetime import date
from decimal import Decimal
from typing import Any

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import (
    ConflictError,
    NotFoundError,
    RoundingPrecision,
    ValidationError,
    normalize_code,
    normalize_currency_code,
)
from app.infra.events import DomainEvent, EventType, stage_event
from app.modules.gl import (
    PostingLineInput,
    convert_amount,
    get_currency_rounding_precision,
    get_gl_setup,
    post_entries,
    resolve_dimension_set,
    reverse_transaction,
)
from app.modules.tax.engine import (
    calc_wht,
    calc_wht_gross_up,
    calculate_line_taxes,
    resolve_effective_rate,
)
from app.modules.tax.models import (
    AccountSource,
    AllocationDirection,
    TaxTypeKind,
    VatDirection,
    VatEntry,
    WhtDirection,
    WhtEntry,
)
from app.modules.tax.schemas import (
    StandaloneVatPostIn,
    StandaloneWhtPostIn,
    TaxPostedOut,
    TaxReverseIn,
    VatEntryOut,
    WhtEntryOut,
)
from app.modules.tax.service import get_tax_type, load_chain_spec, to_tax_type_spec


def _resolve_input_precision(db: Session, *, input_ccy: str | None) -> RoundingPrecision:
    """按输入币种（外币或本位币）解析严格舍入精度（修复 P0-2）。"""
    setup = get_gl_setup(db)
    if input_ccy is None or normalize_currency_code(input_ccy) == setup.lcy_code:
        return RoundingPrecision(Decimal(setup.amount_rounding_precision))
    return RoundingPrecision(get_currency_rounding_precision(db, normalize_currency_code(input_ccy)))


def _convert_three_currencies(
    db: Session,
    *,
    amount_in_input_ccy: Decimal,
    input_ccy: str | None,
    posting_date: date,
) -> tuple[Decimal, str | None, Decimal | None, str | None, Decimal | None]:
    """
    统一三币种折算辅助函数：
    返回 (lcy_amount, source_ccy, source_amount, acy_ccy, acy_amount)
    """
    setup = get_gl_setup(db)
    lcy_code = setup.lcy_code
    lcy_prec = RoundingPrecision(Decimal(setup.amount_rounding_precision))

    if input_ccy is None or normalize_currency_code(input_ccy) == lcy_code:
        lcy_amt = lcy_prec.round(amount_in_input_ccy)
        src_ccy = None
        src_amt = None
    else:
        src_ccy = normalize_currency_code(input_ccy)
        src_amt = amount_in_input_ccy
        lcy_amt = convert_amount(
            db,
            amount=amount_in_input_ccy,
            from_currency=src_ccy,
            to_currency=lcy_code,
            as_of_date=posting_date,
            rounding_step=Decimal(setup.amount_rounding_precision),
        )

    acy_ccy = setup.additional_reporting_ccy
    acy_amt: Decimal | None = None
    if acy_ccy:
        acy_step = (
            Decimal(setup.acy_rounding_precision)
            if setup.acy_rounding_precision is not None
            else Decimal(setup.amount_rounding_precision)
        )
        if src_ccy == acy_ccy and src_amt is not None:
            acy_amt = RoundingPrecision(acy_step).round(src_amt)
        else:
            acy_amt = convert_amount(
                db,
                amount=lcy_amt,
                from_currency=lcy_code,
                to_currency=acy_ccy,
                as_of_date=posting_date,
                rounding_step=acy_step,
            )

    return lcy_amt, src_ccy, src_amt, acy_ccy, acy_amt


def verify_tax_ties_to_gl(
    *,
    gl_entries: list[Any],
    vat_entries: list[VatEntry],
    wht_entries: list[WhtEntry],
    skip_line_accounts: set[int] | None = None,
) -> None:
    """
    对齐 Rust gl_tie::check_tax_ties_to_gl：
    校验本次过账写入总账的每个固定税务科目净借贷变动额，严格等于税务子账（VatEntry + WhtEntry）汇总金额。
    - VatEntry: INPUT 记借方 (+amt)，OUTPUT 记贷方 (-amt)（负数红字自然反转符号）
    - WhtEntry: PAYABLE 记贷方 (-amt)，RECEIVABLE 记借方 (+amt)
    """
    skip = skip_line_accounts or set()
    actual_by_acct: dict[int, Decimal] = defaultdict(lambda: Decimal("0"))
    for ge in gl_entries:
        actual_by_acct[ge.account_id] += Decimal(ge.amount)

    expected_by_acct: dict[int, Decimal] = defaultdict(lambda: Decimal("0"))
    for ve in vat_entries:
        if ve.gl_account_id in skip:
            continue
        amt = Decimal(ve.vat_amount) + Decimal(ve.unrealized_amount)
        signed = amt if ve.direction == VatDirection.INPUT.value else -amt
        expected_by_acct[ve.gl_account_id] += signed

    for we in wht_entries:
        if we.gl_account_id in skip:
            continue
        amt = Decimal(we.wht_amount)
        signed = -amt if we.direction == WhtDirection.PAYABLE.value else amt
        expected_by_acct[we.gl_account_id] += signed

    for acct_id, expected_amt in expected_by_acct.items():
        actual_amt = actual_by_acct.get(acct_id, Decimal("0"))
        if actual_amt != expected_amt:
            raise ConflictError(
                f"税务子账与总账勾稽失败（gl_tie）：科目 #{acct_id} 子账税额={expected_amt}，总账实际发生额={actual_amt}"
            )


def _resolve_vat_direction(doc_direction: AllocationDirection, is_counter_leg: bool) -> str:
    """
    由单据方向 + 分配行正负（反向征收对冲行）严格决定 VatDirection（修复 P0-1）：
    绝不根据金额正负反推，确保销售红字仍为 output（负税额），采购红字仍为 input（负税额）。
    """
    if doc_direction == AllocationDirection.PURCHASE:
        return VatDirection.OUTPUT.value if is_counter_leg else VatDirection.INPUT.value
    return VatDirection.INPUT.value if is_counter_leg else VatDirection.OUTPUT.value


def post_standalone_vat(
    db: Session,
    payload: StandaloneVatPostIn,
    *,
    user_id: str,
) -> TaxPostedOut:
    """
    [LEGACY L3 ENTRYPOINT - 待向 L5 purchases/sales 与 L5 journals 收敛，禁止向前端暴露独立纯税录入窗]
    架构注记（FIXME）：同级子账不应拥有脱离 L5 商业单据（窗口 ①）或 L5 跨子账记账凭证（窗口 ②）的独立凭证入口；
    所有纯税调整（如海关进口 VAT tax_only）与常规拆税均应归入 L5 purchases 或 L5 journals 统一编排过账。

    独立增值税/流转税单据过账（当前仅供 L3 算税内核测试）：
    - 修复 P0-1：贷项通知单/负数红字严格保持原进销项方向并记负税额
    - 修复 P0-2：外币按原币种精度计税舍入后再折算 LCY / ACY
    - 修复 P0-3：0% 零税率与免税单据跳过 0 额总账行，但仍保留 VatEntry 税基留痕
    - 修复 P1-5：unrealized=True 时 base_amount=0、base 记入 unrealized_base
    - 修复 P1-6：禁止业务行/往来科目与固定税科目碰撞绕过 gl_tie
    """
    setup = get_gl_setup(db)
    vat_date = payload.vat_reporting_date or payload.posting_date
    doc_no = (payload.document_no or f"TAX-{payload.posting_date.strftime('%Y%m%d')}").strip()
    dim_set_id = resolve_dimension_set(db, payload.dimensions) if payload.dimensions else None

    chain = load_chain_spec(db, payload.bus_group_code, payload.prod_group_code)
    if not chain:
        raise ValidationError(
            f"税务过账设置 ({payload.bus_group_code}, {payload.prod_group_code}) 未配置任何税种"
        )

    # 修复 P1-6：校验业务行科目与往来科目不得与本次税种链的固定税科目冲突
    fixed_tax_accts: set[int] = set()
    for item in chain:
        for a in item.tax_type.allocations:
            if a.direction == payload.direction and a.account_source == AccountSource.FIXED:
                if a.gl_account_id is not None:
                    fixed_tax_accts.add(a.gl_account_id)
                if a.unrealized_gl_account_id is not None:
                    fixed_tax_accts.add(a.unrealized_gl_account_id)
    if payload.tax_only:
        if payload.prices_include_vat:
            raise ValidationError(
                "纯税行模式（tax_only）不支持含税价倒算，请直接传入计税基数"
            )
    else:
        if payload.line_gl_account_id is None:
            raise ValidationError("非纯税行模式必须提供业务主行科目 line_gl_account_id")
        if payload.counterparty_gl_account_id is None:
            raise ValidationError("非纯税行模式必须提供往来/资金科目 counterparty_gl_account_id")

    if payload.line_gl_account_id is not None and payload.line_gl_account_id in fixed_tax_accts:
        raise ValidationError(
            f"业务主行科目 #{payload.line_gl_account_id} 不得与固定税务科目相同"
        )
    if (
        payload.counterparty_gl_account_id is not None
        and payload.counterparty_gl_account_id in fixed_tax_accts
    ):
        raise ValidationError(
            f"往来/资金科目 #{payload.counterparty_gl_account_id} 不得与固定税务科目相同"
        )

    src_ccy = (
        normalize_currency_code(payload.source_currency_code)
        if payload.source_currency_code
        else None
    )
    is_foreign = src_ccy is not None and src_ccy != setup.lcy_code
    input_prec = _resolve_input_precision(db, input_ccy=src_ccy)

    calc_src = calculate_line_taxes(
        line_key=1,
        input_amount=payload.amount,
        quantity=payload.quantity,
        direction=payload.direction,
        as_of=vat_date,
        prices_include_vat=payload.prices_include_vat,
        chain=chain,
        line_gl_account_id=payload.line_gl_account_id,
        precision=input_prec,
    )

    sign = 1 if payload.direction == AllocationDirection.PURCHASE else -1
    gl_lines: list[PostingLineInput] = []
    line_no = 1

    # 1) 业务主行（净额；纯税行 tax_only=True 时跳过，仅过账税行及必要配平科目）
    net_lcy, s_ccy, s_net, a_ccy, a_net = _convert_three_currencies(
        db, amount_in_input_ccy=calc_src.net_amount, input_ccy=src_ccy, posting_date=payload.posting_date
    )
    if not payload.tax_only and net_lcy != 0:
        assert payload.line_gl_account_id is not None
        gl_lines.append(
            PostingLineInput(
                line_no=line_no,
                account_id=payload.line_gl_account_id,
                posting_date=payload.posting_date,
                document_date=payload.posting_date,
                document_no=doc_no,
                amount=net_lcy * sign,
                description=payload.description or f"Tax doc {doc_no}",
                document_type=payload.document_type,
                source_currency_code=s_ccy,
                source_amount=(s_net * sign) if s_net is not None else None,
                acy_amount=(a_net * sign) if a_net is not None else None,
                dimension_set_id=dim_set_id,
                source_code=payload.source_code or "TAXJNL",
                reason_code=payload.reason_code,
            )
        )
        line_no += 1

    # 2) 各税项分配过账行 + 待创建的 VatEntry 元数据
    pending_vat_rows: list[dict[str, Any]] = []
    total_gl_delta = Decimal("0") if payload.tax_only else (net_lcy * sign)
    total_src_delta = Decimal("0") if payload.tax_only else ((s_net * sign) if s_net is not None else Decimal("0"))
    total_acy_delta = Decimal("0") if payload.tax_only else ((a_net * sign) if a_net is not None else Decimal("0"))
    line_accounts_used: set[int] = set()

    for tax_item in calc_src.taxes:
        base_lcy, _, base_src, _, base_acy = _convert_three_currencies(
            db, amount_in_input_ccy=tax_item.base_amount, input_ccy=src_ccy, posting_date=payload.posting_date
        )
        non_ded_base_lcy, _, _, _, _ = _convert_three_currencies(
            db,
            amount_in_input_ccy=tax_item.non_deductible_base,
            input_ccy=src_ccy,
            posting_date=payload.posting_date,
        )
        non_ded_amt_lcy, _, _, _, _ = _convert_three_currencies(
            db,
            amount_in_input_ccy=tax_item.non_deductible_amount,
            input_ccy=src_ccy,
            posting_date=payload.posting_date,
        )

        for p in tax_item.postings:
            p_lcy, _, p_src, _, p_acy = _convert_three_currencies(
                db, amount_in_input_ccy=p.amount, input_ccy=src_ccy, posting_date=payload.posting_date
            )
            assert p.gl_account_id is not None

            if p_lcy != 0:
                gl_amt = p_lcy * sign
                gl_src = (p_src * sign) if p_src is not None else None
                gl_acy = (p_acy * sign) if p_acy is not None else None
                gl_lines.append(
                    PostingLineInput(
                        line_no=line_no,
                        account_id=p.gl_account_id,
                        posting_date=payload.posting_date,
                        document_date=payload.posting_date,
                        document_no=doc_no,
                        amount=gl_amt,
                        description=f"{tax_item.tax_type_code} ({tax_item.rate_pct}%)",
                        document_type=payload.document_type,
                        source_currency_code=s_ccy,
                        source_amount=gl_src,
                        acy_amount=gl_acy,
                        dimension_set_id=dim_set_id,
                        source_code=payload.source_code or "TAXJNL",
                        reason_code=payload.reason_code,
                        system_created=True,
                    )
                )
                line_no += 1
                total_gl_delta += gl_amt
                if gl_src is not None:
                    total_src_delta += gl_src
                if gl_acy is not None:
                    total_acy_delta += gl_acy

            if p.to_line_account:
                line_accounts_used.add(p.gl_account_id)
                continue

            # 修复 P0-3：即使 0% 零税率/免税导致 p_lcy == 0，只要 in_register=True 且有计税基数或税额，仍写入 VatEntry
            if p_lcy == 0 and (not tax_item.in_register or base_lcy == 0):
                continue

            # 修复 P0-1 & P2-1：按单据方向 + 是否为反向征收对冲行确定 direction 与符号（不依赖 gl_amt >= 0）
            entry_dir = _resolve_vat_direction(payload.direction, p.is_counter_leg)
            is_primary_leg = not p.is_counter_leg
            # 对冲行 p.amount 本身带负号，在自身方向（如反向征收的 output 腿）上应取反为正（红字时为负）
            leg_sign = Decimal("-1") if p.is_counter_leg else Decimal("1")
            signed_vat_lcy = p_lcy * leg_sign
            signed_vat_src = (p_src * leg_sign) if (is_foreign and p_src is not None) else None
            signed_vat_acy = (p_acy * leg_sign) if p_acy is not None else None

            # 修复 P1-5：unrealized=True 时 base 记入 unrealized_base，base_amount=0
            pending_vat_rows.append(
                {
                    "direction": entry_dir,
                    "tax_type_code": tax_item.tax_type_code,
                    "tax_kind": tax_item.kind.value,
                    "calc_type": tax_item.calc_type.value,
                    "jurisdiction_code": tax_item.jurisdiction_code,
                    "tax_tag_codes": p.tax_tag_codes,
                    "rate_pct": tax_item.rate_pct,
                    "base_amount": Decimal("0") if p.unrealized else base_lcy,
                    "vat_amount": Decimal("0") if p.unrealized else signed_vat_lcy,
                    "non_deductible_base": non_ded_base_lcy if is_primary_leg else Decimal("0"),
                    "non_deductible_amount": non_ded_amt_lcy if is_primary_leg else Decimal("0"),
                    "unrealized_base": base_lcy if p.unrealized else Decimal("0"),
                    "unrealized_amount": signed_vat_lcy if p.unrealized else Decimal("0"),
                    "source_currency_code": s_ccy,
                    "source_base_amount": base_src if is_foreign else None,
                    "source_vat_amount": signed_vat_src,
                    "additional_currency_code": a_ccy,
                    "additional_base_amount": base_acy,
                    "additional_vat_amount": signed_vat_acy,
                    "gl_account_id": p.gl_account_id,
                }
            )

    # 3) 对方往来/资金科目（精确配平 total_gl_delta）
    if total_gl_delta != 0:
        if payload.counterparty_gl_account_id is None:
            raise ValidationError(
                "当前纯税行存在非零净税额，必须提供对方科目 counterparty_gl_account_id"
            )
        gl_lines.append(
            PostingLineInput(
                line_no=line_no,
                account_id=payload.counterparty_gl_account_id,
                posting_date=payload.posting_date,
                document_date=payload.posting_date,
                document_no=doc_no,
                amount=-total_gl_delta,
                description=payload.description or f"Counterparty {doc_no}",
                document_type=payload.document_type,
                source_currency_code=s_ccy,
                source_amount=(-total_src_delta) if is_foreign else None,
                acy_amount=(-total_acy_delta) if a_ccy else None,
                dimension_set_id=dim_set_id,
                source_code=payload.source_code or "TAXJNL",
                reason_code=payload.reason_code,
            )
        )

    if not gl_lines:
        raise ValidationError("纯税行未生成任何非零总账分录（计算税额为 0）")
    tx_no, _reg, gl_entries = post_entries(db, gl_lines, user_id=user_id)

    vat_entries: list[VatEntry] = []
    for row in pending_vat_rows:
        ve = VatEntry(
            posting_date=payload.posting_date,
            vat_reporting_date=vat_date,
            document_type=payload.document_type,
            document_no=doc_no,
            bus_group_code=normalize_code(payload.bus_group_code, "bus_group_code"),
            prod_group_code=normalize_code(payload.prod_group_code, "prod_group_code"),
            gl_transaction_no=int(tx_no),
            dimension_set_id=dim_set_id,
            counterparty_type=payload.counterparty_type,
            counterparty_no=payload.counterparty_no,
            counterparty_name=payload.counterparty_name.strip(),
            counterparty_tin=payload.counterparty_tin.strip(),
            description=payload.description.strip(),
            source_code=payload.source_code or "TAXJNL",
            reason_code=payload.reason_code,
            **row,
        )
        db.add(ve)
        vat_entries.append(ve)

    db.flush()
    verify_tax_ties_to_gl(
        gl_entries=gl_entries,
        vat_entries=vat_entries,
        wht_entries=[],
        skip_line_accounts=line_accounts_used,
    )
    for ve in vat_entries:
        db.refresh(ve)

    stage_event(
        db,
        DomainEvent(
            event_type=EventType.DOCUMENT_POSTED,
            domain="tax",
            actor=user_id,
            summary=f"税务凭证 {doc_no} 已过账（事务号 #{int(tx_no)}，生成 {len(vat_entries)} 条 VAT 分录）",
            record_kind="tax_vat",
            record_id=str(int(tx_no)),
            payload={"gl_transaction_no": int(tx_no), "vat_entry_count": len(vat_entries)},
        ),
    )

    return TaxPostedOut(
        gl_transaction_no=int(tx_no),
        document_no=doc_no,
        vat_entries=[VatEntryOut.model_validate(v) for v in vat_entries],
        wht_entries=[],
    )


def post_standalone_wht(
    db: Session,
    payload: StandaloneWhtPostIn,
    *,
    user_id: str,
) -> TaxPostedOut:
    """
    [LEGACY L3 ENTRYPOINT - 待向 L5 purchases/sales 付款核销与 L5 journals 收敛，禁止向前端暴露独立纯税录入窗]
    架构注记（FIXME）：预提所得税（WHT）发生在供应商结算/费用支付或跨子账凭证环节，应归入窗口 ①（采购/付款单据）
    或窗口 ②（L5 跨子账记账凭证）统一与应付/银行子账联动落库，不应单独设立纯税凭证窗口。

    独立预提税（WHT）单据过账（当前仅供 L3 算税内核测试）：
    - 修复 P0-2：按原币种精度计算并舍入 WHT（不再误用 lcy_prec）
    - 修复 P1-7：支持负数基数（预提税贷项通知单/退税）
    - 自动执行 gl_tie 勾稽校验
    """
    setup = get_gl_setup(db)
    doc_no = (payload.document_no or f"WHT-{payload.posting_date.strftime('%Y%m%d')}").strip()
    dim_set_id = resolve_dimension_set(db, payload.dimensions) if payload.dimensions else None

    tt = get_tax_type(db, payload.tax_type_code)
    if tt.blocked:
        raise ValidationError(f"预提税税种 {tt.code} 已停用")
    if tt.kind != TaxTypeKind.WHT.value:
        raise ValidationError(f"税种 {tt.code} 的类型为 {tt.kind}，非预提税（wht）")

    tt_spec = to_tax_type_spec(tt)
    rate_pct = resolve_effective_rate(tt_spec, payload.posting_date)

    wht_gl_account_id = payload.wht_gl_account_id
    if wht_gl_account_id is None:
        target_dir = (
            AllocationDirection.PURCHASE
            if payload.direction == WhtDirection.PAYABLE
            else AllocationDirection.SALES
        )
        for a in tt_spec.allocations:
            if a.direction == target_dir and a.account_source == AccountSource.FIXED and a.gl_account_id:
                wht_gl_account_id = a.gl_account_id
                break
    if wht_gl_account_id is None:
        raise ValidationError(f"预提税税种 {tt.code} 未指定 wht_gl_account_id 且无匹配固定分配科目")

    if wht_gl_account_id in (payload.expense_or_ap_gl_account_id, payload.cash_or_ap_gl_account_id):
        raise ValidationError("预提税科目不得与费用/往来或资金科目相同")

    src_ccy = (
        normalize_currency_code(payload.source_currency_code)
        if payload.source_currency_code
        else None
    )
    is_foreign = src_ccy is not None and src_ccy != setup.lcy_code
    input_prec = _resolve_input_precision(db, input_ccy=src_ccy)

    if payload.gross_up:
        taxable_src, wht_src = calc_wht_gross_up(payload.base_amount, rate_pct, input_prec)
        net_cash_src = taxable_src - wht_src
    else:
        taxable_src = input_prec.round(payload.base_amount)
        wht_src = calc_wht(taxable_src, rate_pct, input_prec)
        net_cash_src = taxable_src - wht_src

    base_lcy, s_ccy, s_base, a_ccy, a_base = _convert_three_currencies(
        db, amount_in_input_ccy=taxable_src, input_ccy=src_ccy, posting_date=payload.posting_date
    )
    wht_lcy, _, s_wht, _, a_wht = _convert_three_currencies(
        db, amount_in_input_ccy=wht_src, input_ccy=src_ccy, posting_date=payload.posting_date
    )
    net_cash_lcy = base_lcy - wht_lcy
    net_cash_acy = (a_base - a_wht) if (a_base is not None and a_wht is not None) else None

    sign = 1 if payload.direction == WhtDirection.PAYABLE else -1
    gl_lines: list[PostingLineInput] = [
        PostingLineInput(
            line_no=1,
            account_id=payload.expense_or_ap_gl_account_id,
            posting_date=payload.posting_date,
            document_date=payload.posting_date,
            document_no=doc_no,
            amount=base_lcy * sign,
            description=payload.description or f"WHT base {doc_no}",
            document_type=payload.document_type,
            source_currency_code=s_ccy,
            source_amount=(s_base * sign) if (is_foreign and s_base is not None) else None,
            acy_amount=(a_base * sign) if a_base is not None else None,
            dimension_set_id=dim_set_id,
            source_code=payload.source_code or "TAXJNL",
            reason_code=payload.reason_code,
        ),
        PostingLineInput(
            line_no=2,
            account_id=payload.cash_or_ap_gl_account_id,
            posting_date=payload.posting_date,
            document_date=payload.posting_date,
            document_no=doc_no,
            amount=-net_cash_lcy * sign,
            description=payload.description or f"WHT net {doc_no}",
            document_type=payload.document_type,
            source_currency_code=s_ccy,
            source_amount=(-net_cash_src * sign) if is_foreign else None,
            acy_amount=(-net_cash_acy * sign) if net_cash_acy is not None else None,
            dimension_set_id=dim_set_id,
            source_code=payload.source_code or "TAXJNL",
            reason_code=payload.reason_code,
        ),
        PostingLineInput(
            line_no=3,
            account_id=wht_gl_account_id,
            posting_date=payload.posting_date,
            document_date=payload.posting_date,
            document_no=doc_no,
            amount=-wht_lcy * sign,
            description=f"WHT {tt.code} ({rate_pct}%)",
            document_type=payload.document_type,
            source_currency_code=s_ccy,
            source_amount=(-s_wht * sign) if (is_foreign and s_wht is not None) else None,
            acy_amount=(-a_wht * sign) if a_wht is not None else None,
            dimension_set_id=dim_set_id,
            source_code=payload.source_code or "TAXJNL",
            reason_code=payload.reason_code,
            system_created=True,
        ),
    ]

    tx_no, _reg, gl_entries = post_entries(db, gl_lines, user_id=user_id)

    we = WhtEntry(
        posting_date=payload.posting_date,
        document_type=payload.document_type,
        document_no=doc_no,
        direction=payload.direction.value,
        tax_type_code=tt.code,
        jurisdiction_code=tt.jurisdiction_code,
        wht_nature=payload.wht_nature.value,
        payee_type=payload.payee_type.value,
        gross_up=payload.gross_up,
        rate_pct=rate_pct,
        taxable_base=base_lcy,
        wht_amount=wht_lcy,
        source_currency_code=s_ccy,
        source_taxable_base=s_base if is_foreign else None,
        source_wht_amount=s_wht if is_foreign else None,
        additional_currency_code=a_ccy,
        additional_taxable_base=a_base,
        additional_wht_amount=a_wht,
        counterparty_no=payload.counterparty_no,
        counterparty_name=payload.counterparty_name.strip(),
        counterparty_tin=payload.counterparty_tin.strip(),
        certificate_no=payload.certificate_no,
        gl_account_id=wht_gl_account_id,
        gl_transaction_no=int(tx_no),
        dimension_set_id=dim_set_id,
        description=payload.description.strip(),
        source_code=payload.source_code or "TAXJNL",
        reason_code=payload.reason_code,
    )
    db.add(we)
    db.flush()

    verify_tax_ties_to_gl(gl_entries=gl_entries, vat_entries=[], wht_entries=[we])
    db.refresh(we)

    stage_event(
        db,
        DomainEvent(
            event_type=EventType.DOCUMENT_POSTED,
            domain="tax",
            actor=user_id,
            summary=f"预提税凭证 {doc_no} 已过账（事务号 #{int(tx_no)}，税额 {wht_lcy}）",
            record_kind="tax_wht",
            record_id=str(int(tx_no)),
            payload={"gl_transaction_no": int(tx_no), "wht_entry_no": we.entry_no},
        ),
    )

    return TaxPostedOut(
        gl_transaction_no=int(tx_no),
        document_no=doc_no,
        vat_entries=[],
        wht_entries=[WhtEntryOut.model_validate(we)],
    )


def reverse_tax_transaction(
    db: Session,
    gl_transaction_no: int,
    payload: TaxReverseIn,
    *,
    user_id: str,
) -> TaxPostedOut:
    """
    原子冲销整笔税务交易（修复 P2-2：禁止早于原过账日冲销，未传日期时保留原 vat_reporting_date）。
    """
    vat_rows = list(
        db.execute(
            select(VatEntry)
            .where(VatEntry.gl_transaction_no == gl_transaction_no)
            .order_by(VatEntry.entry_no)
        ).scalars().all()
    )
    wht_rows = list(
        db.execute(
            select(WhtEntry)
            .where(WhtEntry.gl_transaction_no == gl_transaction_no)
            .order_by(WhtEntry.entry_no)
        ).scalars().all()
    )
    if not vat_rows and not wht_rows:
        raise NotFoundError(f"未找到事务号为 {gl_transaction_no} 的税务子账分录")

    for v in vat_rows:
        if v.closed:
            raise ConflictError(f"VAT 分录 #{v.entry_no} 已被期末结转关闭，请先冲销对应税务结转单")
        if v.reversed or v.reversed_entry_no is not None:
            raise ConflictError(f"VAT 分录 #{v.entry_no} 已冲销或本身为冲销分录，禁止重复冲销")
    for w in wht_rows:
        if w.closed:
            raise ConflictError(f"WHT 分录 #{w.entry_no} 已被期末结转关闭，请先冲销对应税务结转单")
        if w.reversed or w.reversed_entry_no is not None:
            raise ConflictError(f"WHT 分录 #{w.entry_no} 已冲销或本身为冲销分录，禁止重复冲销")

    orig_date = vat_rows[0].posting_date if vat_rows else wht_rows[0].posting_date
    rev_date = payload.reversal_date or orig_date
    if rev_date < orig_date:
        raise ValidationError(f"冲销日期 {rev_date} 不能早于原过账日期 {orig_date}")

    gl_rev = reverse_transaction(
        db,
        gl_transaction_no,
        reversal_date=rev_date,
        use_correction=True,
        user_id=user_id,
        reason_code=payload.reason_code,
        allow_subledger=True,
    )
    rev_tx_no = gl_rev.entries[0].transaction_no
    rev_doc_no = gl_rev.entries[0].document_no

    new_vats: list[VatEntry] = []
    for orig in vat_rows:
        rev_vat_date = payload.reversal_date if payload.reversal_date is not None else orig.vat_reporting_date
        rev_v = VatEntry(
            posting_date=rev_date,
            vat_reporting_date=rev_vat_date,
            document_type=orig.document_type,
            document_no=rev_doc_no,
            direction=orig.direction,
            tax_type_code=orig.tax_type_code,
            tax_kind=orig.tax_kind,
            calc_type=orig.calc_type,
            jurisdiction_code=orig.jurisdiction_code,
            tax_tag_codes=orig.tax_tag_codes,
            rate_pct=orig.rate_pct,
            bus_group_code=orig.bus_group_code,
            prod_group_code=orig.prod_group_code,
            base_amount=-Decimal(orig.base_amount),
            vat_amount=-Decimal(orig.vat_amount),
            non_deductible_base=-Decimal(orig.non_deductible_base),
            non_deductible_amount=-Decimal(orig.non_deductible_amount),
            unrealized_base=-Decimal(orig.unrealized_base),
            unrealized_amount=-Decimal(orig.unrealized_amount),
            source_currency_code=orig.source_currency_code,
            source_base_amount=(-Decimal(orig.source_base_amount))
            if orig.source_base_amount is not None
            else None,
            source_vat_amount=(-Decimal(orig.source_vat_amount))
            if orig.source_vat_amount is not None
            else None,
            additional_currency_code=orig.additional_currency_code,
            additional_base_amount=(-Decimal(orig.additional_base_amount))
            if orig.additional_base_amount is not None
            else None,
            additional_vat_amount=(-Decimal(orig.additional_vat_amount))
            if orig.additional_vat_amount is not None
            else None,
            gl_account_id=orig.gl_account_id,
            gl_transaction_no=rev_tx_no,
            dimension_set_id=orig.dimension_set_id,
            counterparty_type=orig.counterparty_type,
            counterparty_no=orig.counterparty_no,
            counterparty_name=orig.counterparty_name,
            counterparty_tin=orig.counterparty_tin,
            description=payload.description or f"Reversal of {orig.document_no}",
            source_code=orig.source_code,
            reason_code=payload.reason_code,
            reversed=True,
            reversed_entry_no=orig.entry_no,
        )
        db.add(rev_v)
        db.flush()
        orig.reversed = True
        orig.reversed_by_entry_no = rev_v.entry_no
        new_vats.append(rev_v)

    new_whts: list[WhtEntry] = []
    for orig in wht_rows:
        rev_w = WhtEntry(
            posting_date=rev_date,
            document_type=orig.document_type,
            document_no=rev_doc_no,
            direction=orig.direction,
            tax_type_code=orig.tax_type_code,
            jurisdiction_code=orig.jurisdiction_code,
            wht_nature=orig.wht_nature,
            payee_type=orig.payee_type,
            gross_up=orig.gross_up,
            rate_pct=orig.rate_pct,
            taxable_base=-Decimal(orig.taxable_base),
            wht_amount=-Decimal(orig.wht_amount),
            source_currency_code=orig.source_currency_code,
            source_taxable_base=(-Decimal(orig.source_taxable_base))
            if orig.source_taxable_base is not None
            else None,
            source_wht_amount=(-Decimal(orig.source_wht_amount))
            if orig.source_wht_amount is not None
            else None,
            additional_currency_code=orig.additional_currency_code,
            additional_taxable_base=(-Decimal(orig.additional_taxable_base))
            if orig.additional_taxable_base is not None
            else None,
            additional_wht_amount=(-Decimal(orig.additional_wht_amount))
            if orig.additional_wht_amount is not None
            else None,
            counterparty_no=orig.counterparty_no,
            counterparty_name=orig.counterparty_name,
            counterparty_tin=orig.counterparty_tin,
            certificate_no=orig.certificate_no,
            gl_account_id=orig.gl_account_id,
            gl_transaction_no=rev_tx_no,
            dimension_set_id=orig.dimension_set_id,
            description=payload.description or f"Reversal of {orig.document_no}",
            source_code=orig.source_code,
            reason_code=payload.reason_code,
            reversed=True,
            reversed_entry_no=orig.entry_no,
        )
        db.add(rev_w)
        db.flush()
        orig.reversed = True
        orig.reversed_by_entry_no = rev_w.entry_no
        new_whts.append(rev_w)

    db.flush()
    for v in new_vats:
        db.refresh(v)
    for w in new_whts:
        db.refresh(w)

    return TaxPostedOut(
        gl_transaction_no=rev_tx_no,
        document_no=rev_doc_no,
        vat_entries=[VatEntryOut.model_validate(v) for v in new_vats],
        wht_entries=[WhtEntryOut.model_validate(w) for w in new_whts],
    )


def list_vat_entries(
    db: Session,
    *,
    from_date: date | None = None,
    to_date: date | None = None,
    direction: str | None = None,
    open_only: bool = False,
) -> list[VatEntry]:
    stmt = select(VatEntry).order_by(VatEntry.entry_no)
    if from_date is not None:
        stmt = stmt.where(VatEntry.vat_reporting_date >= from_date)
    if to_date is not None:
        stmt = stmt.where(VatEntry.vat_reporting_date <= to_date)
    if direction is not None:
        stmt = stmt.where(VatEntry.direction == direction)
    if open_only:
        stmt = stmt.where(VatEntry.closed.is_(False), VatEntry.reversed.is_(False))
    return list(db.execute(stmt).scalars().all())


def list_wht_entries(
    db: Session,
    *,
    from_date: date | None = None,
    to_date: date | None = None,
    direction: str | None = None,
    open_only: bool = False,
) -> list[WhtEntry]:
    stmt = select(WhtEntry).order_by(WhtEntry.entry_no)
    if from_date is not None:
        stmt = stmt.where(WhtEntry.posting_date >= from_date)
    if to_date is not None:
        stmt = stmt.where(WhtEntry.posting_date <= to_date)
    if direction is not None:
        stmt = stmt.where(WhtEntry.direction == direction)
    if open_only:
        stmt = stmt.where(WhtEntry.closed.is_(False), WhtEntry.reversed.is_(False))
    return list(db.execute(stmt).scalars().all())


# ---------------------------------------------------------------------------
# Trade Document Tax Buffer Integration (for Purchases / Sales Posting Pipeline)
# ---------------------------------------------------------------------------

from dataclasses import dataclass, field


@dataclass
class TradeVatBufferResult:
    """采购/销售单据行税务缓冲结果（不直接写库，等待主单据统一过账总账后再落税账）。"""
    net_amount_lcy: Decimal
    total_tax_lcy: Decimal
    non_deductible_amount_lcy: Decimal
    deductible_tax_lcy: Decimal
    gross_amount_lcy: Decimal
    gl_lines: list[PostingLineInput] = field(default_factory=list)
    pending_vat_rows: list[dict[str, Any]] = field(default_factory=list)


@dataclass
class TradeWhtBufferResult:
    """采购/销售单据预提税（WHT）缓冲结果。"""
    tax_type_code: str
    rate_pct: Decimal
    taxable_base_lcy: Decimal
    wht_amount_lcy: Decimal
    gl_account_id: int
    gl_line: PostingLineInput
    pending_wht_row: dict[str, Any]


def prepare_trade_vat_to_buffer(
    db: Session,
    *,
    direction: AllocationDirection,
    posting_date: date,
    document_type: str,
    document_no: str,
    bus_group_code: str,
    prod_group_code: str,
    amount: Decimal,
    quantity: Decimal = Decimal("1"),
    prices_include_vat: bool = False,
    sign_multiplier: int = 1,
    counterparty_type: str = "",
    counterparty_no: str | None = None,
    counterparty_name: str = "",
    counterparty_tin: str = "",
    description: str = "",
    dimension_set_id: int | None = None,
    source_code: str = "PURCH",
) -> TradeVatBufferResult:
    """
    为采购/销售单据行计算 VAT/GST/复合税，并生成：
    1) 可抵扣/销项税的总账缓冲行（仅税科目，不含主行与往来科目，由主单据缓冲器统一汇总）；
    2) 不可抵扣进项税金额（供采购主单据资本化计入存货/固定资产/费用成本）；
    3) 待落库的 VatEntry 元数据（待主单据拿到唯一 gl_transaction_no 后统一提交）。
    sign_multiplier: 正常单据传 1，红字贷项通知单传 -1。
    """
    setup = get_gl_setup(db)
    lcy_prec = RoundingPrecision(Decimal(setup.amount_rounding_precision))
    chain = load_chain_spec(db, bus_group_code, prod_group_code)

    calc = calculate_line_taxes(
        line_key=1,
        input_amount=Decimal(amount),
        quantity=Decimal(quantity),
        direction=direction,
        as_of=posting_date,
        prices_include_vat=prices_include_vat,
        chain=chain,
        line_gl_account_id=None,
        precision=lcy_prec,
    )

    # 采购正数单据进项税在借方(+1)，采购红字在贷方(-1)；
    # 销售正数单据销项税在贷方(-1)，销售红字在借方(+1)。
    base_dir_sign = 1 if direction == AllocationDirection.PURCHASE else -1
    gl_sign = base_dir_sign * sign_multiplier

    gl_lines: list[PostingLineInput] = []
    pending_vat_rows: list[dict[str, Any]] = []
    total_non_ded = Decimal("0")
    total_deductible = Decimal("0")

    for tax_item in calc.taxes:
        base_lcy = lcy_prec.round(tax_item.base_amount) * sign_multiplier
        non_ded_base_lcy = lcy_prec.round(tax_item.non_deductible_base) * sign_multiplier
        non_ded_amt_lcy = lcy_prec.round(tax_item.non_deductible_amount)
        total_non_ded += non_ded_amt_lcy

        for p in tax_item.postings:
            p_lcy = lcy_prec.round(p.amount)
            # 不可抵扣税（account_source == LINE）在采购单据中直接资本化进存货/资产/费用行，不单独作为独立税科目行
            if p.to_line_account:
                continue
            if p.gl_account_id is None:
                continue

            if p_lcy != 0:
                gl_amt = p_lcy * gl_sign
                if not p.is_counter_leg:
                    total_deductible += p_lcy
                gl_lines.append(
                    PostingLineInput(
                        line_no=0,
                        account_id=p.gl_account_id,
                        posting_date=posting_date,
                        document_date=posting_date,
                        document_no=document_no,
                        amount=gl_amt,
                        description=f"{tax_item.tax_type_code} {document_no}" + (f" {description}" if description else ""),
                        document_type=document_type,
                        dimension_set_id=dimension_set_id,
                        source_code=source_code,
                        system_created=True,
                    )
                )

            if p_lcy == 0 and (not tax_item.in_register or base_lcy == 0):
                continue

            entry_dir = _resolve_vat_direction(direction, p.is_counter_leg)
            is_primary_leg = not p.is_counter_leg
            leg_sign = (Decimal("-1") if p.is_counter_leg else Decimal("1")) * sign_multiplier
            signed_vat_lcy = p_lcy * leg_sign

            pending_vat_rows.append(
                {
                    "posting_date": posting_date,
                    "vat_reporting_date": posting_date,
                    "document_type": document_type,
                    "document_no": document_no,
                    "bus_group_code": normalize_code(bus_group_code, "bus_group_code"),
                    "prod_group_code": normalize_code(prod_group_code, "prod_group_code"),
                    "dimension_set_id": dimension_set_id,
                    "counterparty_type": counterparty_type,
                    "counterparty_no": counterparty_no,
                    "counterparty_name": counterparty_name.strip(),
                    "counterparty_tin": counterparty_tin.strip(),
                    "description": description.strip(),
                    "source_code": source_code,
                    "direction": entry_dir,
                    "tax_type_code": tax_item.tax_type_code,
                    "tax_kind": tax_item.kind.value,
                    "calc_type": tax_item.calc_type.value,
                    "jurisdiction_code": tax_item.jurisdiction_code,
                    "tax_tag_codes": p.tax_tag_codes,
                    "rate_pct": tax_item.rate_pct,
                    "base_amount": Decimal("0") if p.unrealized else base_lcy,
                    "vat_amount": Decimal("0") if p.unrealized else signed_vat_lcy,
                    "non_deductible_base": non_ded_base_lcy if is_primary_leg else Decimal("0"),
                    "non_deductible_amount": (non_ded_amt_lcy * sign_multiplier) if is_primary_leg else Decimal("0"),
                    "unrealized_base": base_lcy if p.unrealized else Decimal("0"),
                    "unrealized_amount": signed_vat_lcy if p.unrealized else Decimal("0"),
                    "gl_account_id": p.gl_account_id,
                }
            )

    net_lcy = lcy_prec.round(calc.net_amount)
    total_tax = lcy_prec.round(total_deductible + total_non_ded)
    gross_lcy = lcy_prec.round(calc.gross_amount)
    return TradeVatBufferResult(
        net_amount_lcy=net_lcy,
        total_tax_lcy=total_tax,
        non_deductible_amount_lcy=lcy_prec.round(total_non_ded),
        deductible_tax_lcy=lcy_prec.round(total_deductible),
        gross_amount_lcy=gross_lcy,
        gl_lines=gl_lines,
        pending_vat_rows=pending_vat_rows,
    )


def commit_trade_vat_entries(
    db: Session,
    *,
    pending_vat_rows: list[dict[str, Any]],
    gl_transaction_no: int,
) -> list[int]:
    """将主单据缓冲计算好的税账分录绑定唯一 gl_transaction_no 并落库。"""
    entry_nos: list[int] = []
    for row in pending_vat_rows:
        ve = VatEntry(gl_transaction_no=int(gl_transaction_no), **row)
        db.add(ve)
        db.flush()
        entry_nos.append(int(ve.entry_no))
    return entry_nos


def prepare_trade_wht_to_buffer(
    db: Session,
    *,
    tax_type_code: str,
    direction: WhtDirection,
    posting_date: date,
    document_type: str,
    document_no: str,
    taxable_base_lcy: Decimal,
    sign_multiplier: int = 1,
    wht_nature: str = "service",
    payee_type: str = "resident_entity",
    counterparty_no: str | None = None,
    counterparty_name: str = "",
    counterparty_tin: str = "",
    description: str = "",
    dimension_set_id: int | None = None,
    source_code: str = "PURCH",
) -> TradeWhtBufferResult:
    """为采购/销售发票计算预提税（WHT）并生成税科目总账缓冲行与待落库 WhtEntry。"""
    setup = get_gl_setup(db)
    lcy_prec = RoundingPrecision(Decimal(setup.amount_rounding_precision))
    tt = get_tax_type(db, tax_type_code)
    if tt.kind != TaxTypeKind.WHT.value:
        raise ValidationError(f"税种 {tt.code} 类型为 {tt.kind}，非预提税（withholding）")

    spec = to_tax_type_spec(tt)
    target_dir = AllocationDirection.PURCHASE if direction == WhtDirection.PAYABLE else AllocationDirection.SALES
    wht_gl_account_id = None
    for a in spec.allocations:
        if a.direction == target_dir and a.account_source == AccountSource.FIXED and a.gl_account_id:
            wht_gl_account_id = a.gl_account_id
            break
    if wht_gl_account_id is None:
        for a in spec.allocations:
            if a.account_source == AccountSource.FIXED and a.gl_account_id:
                wht_gl_account_id = a.gl_account_id
                break
    if wht_gl_account_id is None:
        raise ValidationError(f"预提税税种 {tt.code} 未配置固定分配总账科目")
    rate_pct = resolve_effective_rate(spec, posting_date)
    wht_lcy = calc_wht(Decimal(taxable_base_lcy), rate_pct, lcy_prec)

    # 采购发票代扣应付 WHT：贷方(-1)；红字借方(+1)
    base_dir_sign = -1 if direction == WhtDirection.PAYABLE else 1
    gl_amt = wht_lcy * base_dir_sign * sign_multiplier

    gl_line = PostingLineInput(
        line_no=0,
        account_id=wht_gl_account_id,
        posting_date=posting_date,
        document_date=posting_date,
        document_no=document_no,
        amount=gl_amt,
        description=f"WHT {tt.code} ({rate_pct}%) {document_no}",
        document_type=document_type,
        dimension_set_id=dimension_set_id,
        source_code=source_code,
        system_created=True,
    )
    pending_row = {
        "posting_date": posting_date,
        "document_type": document_type,
        "document_no": document_no,
        "direction": direction.value,
        "tax_type_code": tt.code,
        "jurisdiction_code": tt.jurisdiction_code,
        "wht_nature": wht_nature,
        "payee_type": payee_type,
        "gross_up": False,
        "rate_pct": rate_pct,
        "taxable_base": lcy_prec.round(Decimal(taxable_base_lcy)) * sign_multiplier,
        "wht_amount": wht_lcy * sign_multiplier,
        "counterparty_no": counterparty_no,
        "counterparty_name": counterparty_name.strip(),
        "counterparty_tin": counterparty_tin.strip(),
        "gl_account_id": wht_gl_account_id,
        "dimension_set_id": dimension_set_id,
        "description": description.strip() or f"WHT {tt.code} {document_no}",
        "source_code": source_code,
    }
    return TradeWhtBufferResult(
        tax_type_code=tt.code,
        rate_pct=rate_pct,
        taxable_base_lcy=lcy_prec.round(Decimal(taxable_base_lcy)),
        wht_amount_lcy=wht_lcy,
        gl_account_id=wht_gl_account_id,
        gl_line=gl_line,
        pending_wht_row=pending_row,
    )


def commit_trade_wht_entry(
    db: Session,
    *,
    pending_wht_row: dict[str, Any],
    gl_transaction_no: int,
) -> int:
    """将主单据缓冲计算好的预提税分录绑定唯一 gl_transaction_no 并落库。"""
    we = WhtEntry(gl_transaction_no=int(gl_transaction_no), **pending_wht_row)
    db.add(we)
    db.flush()
    return int(we.entry_no)
