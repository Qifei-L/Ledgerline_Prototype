from __future__ import annotations

from collections import defaultdict
from datetime import date
from decimal import Decimal

from sqlalchemy import select
from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, NotFoundError, ValidationError, normalize_code
from app.infra.events import DomainEvent, EventType, stage_event
from app.modules.gl import (
    PostingLineInput,
    get_account,
    get_gl_setup,
    post_entries,
    resolve_dimension_set,
    reverse_transaction,
    validate_account_for_posting,
)
from app.modules.tax.models import (
    SettlementKind,
    TaxSettlement,
    TaxTypeKind,
    VatDirection,
    VatEntry,
    WhtDirection,
    WhtEntry,
)
from app.modules.tax.schemas import (
    TaxReverseIn,
    TaxSettlementCreateIn,
    VatSummaryBucketOut,
    VatSummaryOut,
    WhtSummaryBucketOut,
    WhtSummaryOut,
)


def _validate_settlement_dates(from_date: date, to_date: date, settlement_date: date) -> None:
    if from_date > to_date:
        raise ValidationError(f"结转起始日 {from_date} 不能晚于截止日 {to_date}")
    if settlement_date < to_date:
        raise ValidationError(f"结转过账日 {settlement_date} 不能早于申报期截止日 {to_date}")


def settle_vat(
    db: Session,
    payload: TaxSettlementCreateIn,
    *,
    user_id: str,
) -> TaxSettlement:
    """
    VAT 期末结转：
    - 支持按 jurisdiction_code 分税局独立结转（适配美国多税局/跨国多税号）
    - 修复 P1-4：同步汇总并清零各税科目的 ACY 余额，杜绝结转后残留汇率尾差
    - 修复 P1-5：严格跳过纯未实现（unrealized）分录，防止提前关单
    """
    _validate_settlement_dates(payload.from_date, payload.to_date, payload.settlement_date)
    settle_acct = get_account(db, payload.settlement_gl_account_id)
    validate_account_for_posting(settle_acct, system_created=False)

    gl_setup = get_gl_setup(db)
    has_acy = bool(gl_setup.additional_reporting_ccy)
    jur = normalize_code(payload.jurisdiction_code, "jurisdiction_code") if payload.jurisdiction_code else None

    stmt = (
        select(VatEntry)
        .where(
            VatEntry.closed.is_(False),
            VatEntry.reversed.is_(False),
            VatEntry.vat_reporting_date >= payload.from_date,
            VatEntry.vat_reporting_date <= payload.to_date,
        )
        .order_by(VatEntry.entry_no)
    )
    if payload.tax_kind is not None:
        stmt = stmt.where(VatEntry.tax_kind == payload.tax_kind.value)
    if jur is not None:
        stmt = stmt.where(VatEntry.jurisdiction_code == jur)

    entries = list(db.execute(stmt).scalars().all())

    matched: list[VatEntry] = []
    output_total = Decimal("0")
    input_total = Decimal("0")
    clearing_by_acct: dict[int, Decimal] = defaultdict(lambda: Decimal("0"))
    clearing_acy_by_acct: dict[int, Decimal] = defaultdict(lambda: Decimal("0"))
    net_acy = Decimal("0")

    for e in entries:
        # 修复 P1-5：只要是纯未实现分录（已实现税额为 0 且未实现税额非 0），跳过不关单
        if Decimal(e.vat_amount) == 0 and Decimal(e.unrealized_amount) != 0:
            continue
        matched.append(e)
        amt = Decimal(e.vat_amount)
        acy_amt = Decimal(e.additional_vat_amount) if e.additional_vat_amount is not None else Decimal("0")
        if e.direction == VatDirection.OUTPUT.value:
            output_total += amt
            if amt != 0:
                clearing_by_acct[e.gl_account_id] += amt
            if has_acy and acy_amt != 0:
                clearing_acy_by_acct[e.gl_account_id] += acy_amt
                net_acy += acy_amt
        else:
            input_total += amt
            if amt != 0:
                clearing_by_acct[e.gl_account_id] -= amt
            if has_acy and acy_amt != 0:
                clearing_acy_by_acct[e.gl_account_id] -= acy_amt
                net_acy -= acy_amt

    if not matched:
        raise ConflictError(
            f"申报期 {payload.from_date} ~ {payload.to_date} 内无可结转的未关闭 VAT 分录"
        )

    net_payable = output_total - input_total
    doc_no = (payload.document_no or f"VATSET-{payload.to_date.strftime('%Y%m')}").strip()
    dim_set_id = resolve_dimension_set(db, payload.dimensions) if payload.dimensions else None

    gl_lines: list[PostingLineInput] = []
    line_no = 1
    all_accts = sorted(set(clearing_by_acct.keys()) | set(clearing_acy_by_acct.keys()))
    for acct_id in all_accts:
        clear_amt = clearing_by_acct.get(acct_id, Decimal("0"))
        clear_acy = clearing_acy_by_acct.get(acct_id, Decimal("0"))
        if clear_amt == 0 and (not has_acy or clear_acy == 0):
            continue
        gl_lines.append(
            PostingLineInput(
                line_no=line_no,
                account_id=acct_id,
                posting_date=payload.settlement_date,
                document_date=payload.settlement_date,
                document_no=doc_no,
                amount=clear_amt,
                acy_amount=clear_acy if has_acy else None,
                description=payload.description or f"VAT settlement {payload.from_date}..{payload.to_date}",
                document_type="tax_settlement",
                dimension_set_id=dim_set_id,
                source_code="VATSETTLE",
                reason_code=payload.reason_code,
                system_created=True,
            )
        )
        line_no += 1

    if net_payable != 0 or (has_acy and net_acy != 0):
        gl_lines.append(
            PostingLineInput(
                line_no=line_no,
                account_id=payload.settlement_gl_account_id,
                posting_date=payload.settlement_date,
                document_date=payload.settlement_date,
                document_no=doc_no,
                amount=-net_payable,
                acy_amount=(-net_acy) if has_acy else None,
                description=payload.description or f"Net VAT payable {payload.from_date}..{payload.to_date}",
                document_type="tax_settlement",
                dimension_set_id=dim_set_id,
                source_code="VATSETTLE",
                reason_code=payload.reason_code,
            )
        )

    tx_no = 0
    if gl_lines:
        posted_tx, _reg, _entries = post_entries(db, gl_lines, user_id=user_id)
        tx_no = int(posted_tx)

    settlement = TaxSettlement(
        settlement_kind=SettlementKind.VAT.value,
        jurisdiction_code=jur,
        document_no=doc_no,
        from_date=payload.from_date,
        to_date=payload.to_date,
        settlement_date=payload.settlement_date,
        settlement_gl_account_id=payload.settlement_gl_account_id,
        gl_transaction_no=tx_no,
        output_amount=output_total,
        input_amount=input_total,
        net_payable_amount=net_payable,
        entry_count=len(matched),
        description=payload.description.strip(),
    )
    db.add(settlement)
    db.flush()

    for e in matched:
        e.closed = True
        e.closed_by_settlement_id = settlement.id

    db.flush()
    db.refresh(settlement)

    stage_event(
        db,
        DomainEvent(
            event_type=EventType.DOCUMENT_POSTED,
            domain="tax",
            actor=user_id,
            summary=f"VAT 期末结转 {doc_no} 完成（销项 {output_total}，进项 {input_total}，净应交 {net_payable}）",
            record_kind="tax_settlement",
            record_id=str(settlement.id),
            payload={"settlement_id": settlement.id, "gl_transaction_no": tx_no},
        ),
    )
    return settlement


def settle_wht(
    db: Session,
    payload: TaxSettlementCreateIn,
    *,
    user_id: str,
) -> TaxSettlement:
    """WHT 期末结转：支持按 jurisdiction_code 分税局结转，并同步清零 LCY + ACY 余额（修复 P1-4）。"""
    _validate_settlement_dates(payload.from_date, payload.to_date, payload.settlement_date)
    settle_acct = get_account(db, payload.settlement_gl_account_id)
    validate_account_for_posting(settle_acct, system_created=False)

    gl_setup = get_gl_setup(db)
    has_acy = bool(gl_setup.additional_reporting_ccy)
    jur = normalize_code(payload.jurisdiction_code, "jurisdiction_code") if payload.jurisdiction_code else None

    stmt = (
        select(WhtEntry)
        .where(
            WhtEntry.closed.is_(False),
            WhtEntry.reversed.is_(False),
            WhtEntry.posting_date >= payload.from_date,
            WhtEntry.posting_date <= payload.to_date,
        )
        .order_by(WhtEntry.entry_no)
    )
    if jur is not None:
        stmt = stmt.where(WhtEntry.jurisdiction_code == jur)

    entries = list(db.execute(stmt).scalars().all())
    if not entries:
        raise ConflictError(
            f"申报期 {payload.from_date} ~ {payload.to_date} 内无可结转的未关闭 WHT 分录"
        )

    payable_total = Decimal("0")
    receivable_total = Decimal("0")
    clearing_by_acct: dict[int, Decimal] = defaultdict(lambda: Decimal("0"))
    clearing_acy_by_acct: dict[int, Decimal] = defaultdict(lambda: Decimal("0"))
    net_acy = Decimal("0")

    for e in entries:
        amt = Decimal(e.wht_amount)
        acy_amt = Decimal(e.additional_wht_amount) if e.additional_wht_amount is not None else Decimal("0")
        if e.direction == WhtDirection.PAYABLE.value:
            payable_total += amt
            clearing_by_acct[e.gl_account_id] += amt
            if has_acy and acy_amt != 0:
                clearing_acy_by_acct[e.gl_account_id] += acy_amt
                net_acy += acy_amt
        else:
            receivable_total += amt
            clearing_by_acct[e.gl_account_id] -= amt
            if has_acy and acy_amt != 0:
                clearing_acy_by_acct[e.gl_account_id] -= acy_amt
                net_acy -= acy_amt

    net_payable = payable_total - receivable_total
    doc_no = (payload.document_no or f"WHTSET-{payload.to_date.strftime('%Y%m')}").strip()
    dim_set_id = resolve_dimension_set(db, payload.dimensions) if payload.dimensions else None

    gl_lines: list[PostingLineInput] = []
    line_no = 1
    all_accts = sorted(set(clearing_by_acct.keys()) | set(clearing_acy_by_acct.keys()))
    for acct_id in all_accts:
        clear_amt = clearing_by_acct.get(acct_id, Decimal("0"))
        clear_acy = clearing_acy_by_acct.get(acct_id, Decimal("0"))
        if clear_amt == 0 and (not has_acy or clear_acy == 0):
            continue
        gl_lines.append(
            PostingLineInput(
                line_no=line_no,
                account_id=acct_id,
                posting_date=payload.settlement_date,
                document_date=payload.settlement_date,
                document_no=doc_no,
                amount=clear_amt,
                acy_amount=clear_acy if has_acy else None,
                description=payload.description or f"WHT settlement {payload.from_date}..{payload.to_date}",
                document_type="tax_settlement",
                dimension_set_id=dim_set_id,
                source_code="WHTSETTLE",
                reason_code=payload.reason_code,
                system_created=True,
            )
        )
        line_no += 1

    if net_payable != 0 or (has_acy and net_acy != 0):
        gl_lines.append(
            PostingLineInput(
                line_no=line_no,
                account_id=payload.settlement_gl_account_id,
                posting_date=payload.settlement_date,
                document_date=payload.settlement_date,
                document_no=doc_no,
                amount=-net_payable,
                acy_amount=(-net_acy) if has_acy else None,
                description=payload.description or f"Net WHT payable {payload.from_date}..{payload.to_date}",
                document_type="tax_settlement",
                dimension_set_id=dim_set_id,
                source_code="WHTSETTLE",
                reason_code=payload.reason_code,
            )
        )

    tx_no = 0
    if gl_lines:
        posted_tx, _reg, _entries = post_entries(db, gl_lines, user_id=user_id)
        tx_no = int(posted_tx)

    settlement = TaxSettlement(
        settlement_kind=SettlementKind.WHT.value,
        jurisdiction_code=jur,
        document_no=doc_no,
        from_date=payload.from_date,
        to_date=payload.to_date,
        settlement_date=payload.settlement_date,
        settlement_gl_account_id=payload.settlement_gl_account_id,
        gl_transaction_no=tx_no,
        output_amount=payable_total,
        input_amount=receivable_total,
        net_payable_amount=net_payable,
        entry_count=len(entries),
        description=payload.description.strip(),
    )
    db.add(settlement)
    db.flush()

    for e in entries:
        e.closed = True
        e.closed_by_settlement_id = settlement.id

    db.flush()
    db.refresh(settlement)
    return settlement


def reverse_settlement(
    db: Session,
    settlement_id: int,
    payload: TaxReverseIn,
    *,
    user_id: str,
) -> TaxSettlement:
    """原子冲销税务结转单：冲销总账结转分录，并重新打开被该结转单关闭的所有 VAT/WHT 分录。"""
    settlement = db.get(TaxSettlement, settlement_id)
    if settlement is None:
        raise NotFoundError(f"未找到税务结转单 #{settlement_id}")
    if settlement.reversed:
        raise ConflictError(f"税务结转单 #{settlement_id} 已冲销，禁止重复冲销")

    rev_date = payload.reversal_date or settlement.settlement_date
    if rev_date < settlement.settlement_date:
        raise ValidationError(f"冲销日期 {rev_date} 不能早于原结转日期 {settlement.settlement_date}")

    rev_tx_no: int | None = None
    if settlement.gl_transaction_no > 0:
        gl_rev = reverse_transaction(
            db,
            settlement.gl_transaction_no,
            reversal_date=rev_date,
            use_correction=True,
            user_id=user_id,
            reason_code=payload.reason_code,
            allow_subledger=True,
        )
        rev_tx_no = gl_rev.entries[0].transaction_no

    if settlement.settlement_kind == SettlementKind.VAT.value:
        vats = list(
            db.execute(
                select(VatEntry).where(VatEntry.closed_by_settlement_id == settlement.id)
            ).scalars().all()
        )
        for v in vats:
            v.closed = False
            v.closed_by_settlement_id = None
    else:
        whts = list(
            db.execute(
                select(WhtEntry).where(WhtEntry.closed_by_settlement_id == settlement.id)
            ).scalars().all()
        )
        for w in whts:
            w.closed = False
            w.closed_by_settlement_id = None

    settlement.reversed = True
    settlement.reversal_gl_transaction_no = rev_tx_no
    db.flush()
    db.refresh(settlement)
    return settlement


def list_settlements(db: Session, *, kind: str | None = None) -> list[TaxSettlement]:
    stmt = select(TaxSettlement).order_by(TaxSettlement.id.desc())
    if kind is not None:
        stmt = stmt.where(TaxSettlement.settlement_kind == kind)
    return list(db.execute(stmt).scalars().all())


def get_vat_summary(db: Session, *, from_date: date, to_date: date) -> VatSummaryOut:
    if from_date > to_date:
        raise ValidationError(f"起始日期 {from_date} 不能晚于截止日期 {to_date}")
    rows = list(
        db.execute(
            select(VatEntry).where(
                VatEntry.vat_reporting_date >= from_date,
                VatEntry.vat_reporting_date <= to_date,
                VatEntry.reversed.is_(False),
            )
        ).scalars().all()
    )

    total_out_base = Decimal("0")
    total_out_vat = Decimal("0")
    total_in_base = Decimal("0")
    total_in_vat = Decimal("0")
    total_non_ded = Decimal("0")

    bucket_map: dict[tuple[str, str], dict] = {}
    for r in rows:
        b = Decimal(r.base_amount)
        v = Decimal(r.vat_amount)
        nd = Decimal(r.non_deductible_amount)
        if r.direction == VatDirection.OUTPUT.value:
            total_out_base += b
            total_out_vat += v
        else:
            total_in_base += b
            total_in_vat += v
        total_non_ded += nd

        key = (r.tax_type_code, r.direction)
        slot = bucket_map.setdefault(
            key,
            {
                "entry_count": 0,
                "base_amount": Decimal("0"),
                "vat_amount": Decimal("0"),
                "non_deductible_amount": Decimal("0"),
                "additional_vat_amount": None,
            },
        )
        slot["entry_count"] += 1
        slot["base_amount"] += b
        slot["vat_amount"] += v
        slot["non_deductible_amount"] += nd
        if r.additional_vat_amount is not None:
            slot["additional_vat_amount"] = (slot["additional_vat_amount"] or Decimal("0")) + Decimal(
                r.additional_vat_amount
            )

    buckets = [
        VatSummaryBucketOut(
            tax_type_code=k[0],
            direction=k[1],
            **vals,
        )
        for k, vals in sorted(bucket_map.items())
    ]

    return VatSummaryOut(
        from_date=from_date,
        to_date=to_date,
        total_output_base=total_out_base,
        total_output_vat=total_out_vat,
        total_input_base=total_in_base,
        total_input_vat=total_in_vat,
        total_non_deductible_vat=total_non_ded,
        net_payable_vat=total_out_vat - total_in_vat,
        buckets=buckets,
    )


def get_wht_summary(db: Session, *, from_date: date, to_date: date) -> WhtSummaryOut:
    if from_date > to_date:
        raise ValidationError(f"起始日期 {from_date} 不能晚于截止日期 {to_date}")
    rows = list(
        db.execute(
            select(WhtEntry).where(
                WhtEntry.posting_date >= from_date,
                WhtEntry.posting_date <= to_date,
                WhtEntry.reversed.is_(False),
            )
        ).scalars().all()
    )

    total_base = Decimal("0")
    total_payable = Decimal("0")
    total_receivable = Decimal("0")
    bucket_map: dict[tuple[str, str, str], dict] = {}

    for r in rows:
        b = Decimal(r.taxable_base)
        w = Decimal(r.wht_amount)
        total_base += b
        if r.direction == WhtDirection.PAYABLE.value:
            total_payable += w
        else:
            total_receivable += w

        key = (r.wht_nature, r.payee_type, r.tax_type_code)
        slot = bucket_map.setdefault(
            key,
            {
                "entry_count": 0,
                "taxable_base": Decimal("0"),
                "wht_amount": Decimal("0"),
                "additional_wht_amount": None,
            },
        )
        slot["entry_count"] += 1
        slot["taxable_base"] += b
        slot["wht_amount"] += w
        if r.additional_wht_amount is not None:
            slot["additional_wht_amount"] = (slot["additional_wht_amount"] or Decimal("0")) + Decimal(
                r.additional_wht_amount
            )

    buckets = [
        WhtSummaryBucketOut(
            wht_nature=k[0],
            payee_type=k[1],
            tax_type_code=k[2],
            **vals,
        )
        for k, vals in sorted(bucket_map.items())
    ]

    return WhtSummaryOut(
        from_date=from_date,
        to_date=to_date,
        total_taxable_base=total_base,
        total_wht_payable=total_payable,
        total_wht_receivable=total_receivable,
        buckets=buckets,
    )
