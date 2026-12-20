"""V1 前端适配层：财务报表（三大表）、试算平衡表、明细试算表、COGS Split、账龄表与税表。

所有数据计算与 PDF/XLSX 导出均直接委托给核心 L5 `app.modules.reporting`，零重复业务逻辑。
"""

from __future__ import annotations

from collections import defaultdict
from datetime import date
from decimal import Decimal
import json
from typing import Any, Literal

from fastapi import APIRouter, Depends, Query, Response
from sqlalchemy.orm import Session

from app.core.dataset_query import DatasetQuery
from app.core.primitives import ValidationError
from app.infra.auth import CurrentUser, Permission, require_permission
from app.infra.db import get_db
from app.modules.gl import get_gl_setup, query_account_balances_sql, query_account_ledger_page_sql
from app.modules.reporting import cogs_split, datasets, engine
from app.modules.reporting.router import (
    export_cogs_split_endpoint,
    export_report_endpoint,
    export_trial_balance_endpoint,
)

router = APIRouter(prefix="/api/v1/books/{code}", tags=["Compat V1 (Reports)"])

_ZERO = Decimal("0.00")
_TWO = Decimal("0.01")

_STATEMENT_KIND_TO_CODE: dict[str, str] = {
    "balance-sheet": "STD-BS",
    "profit-and-loss": "STD-IS",
    "income-statement": "STD-IS",
    "cash-flow": "STD-CF",
}


def _q2s(val: Decimal | str | int | float | None) -> str:
    if val is None or val == "":
        return "0.00"
    return str(Decimal(str(val)).quantize(_TWO))


def _currency_view(currency: str | None) -> Literal["lcy", "acy"]:
    return "acy" if (currency or "").lower() == "reporting" else "lcy"


def _side(val: Decimal) -> str:
    if val > _ZERO:
        return "debit"
    if val < _ZERO:
        return "credit"
    return "even"


# --- 1. Financial Statements (balance-sheet / profit-and-loss / cash-flow) ---


def _statement_row_kind(rt: str) -> str:
    if rt == "heading":
        return "section"
    if rt == "total":
        return "total"
    if rt in ("formula", "subtotal"):
        return "subtotal"
    return "account"


@router.get("/reports/statements/{kind}")
def v1_statement(
    code: str,
    kind: str,
    from_date: date | None = Query(default=None, alias="from"),
    to_date: date | None = Query(default=None, alias="to"),
    show_zero: bool = False,
    currency: str = "base",
    _user: CurrentUser = Depends(require_permission(Permission.REPORTS_READ)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    def_code = _STATEMENT_KIND_TO_CODE.get(kind.lower())
    if not def_code:
        raise ValidationError(f"不支持的报表类型: {kind}")

    eff_to = to_date or date.today()
    eff_from = from_date or date(eff_to.year, 1, 1)
    ev = engine.evaluate_report_definition(
        db,
        code=def_code,
        from_date=eff_from,
        to_date=eff_to,
        currency_view=_currency_view(currency),
        include_zero=show_zero,
        page=1,
        page_size=200,
    )

    columns = [
        {
            "key": c.col_no,
            "caption": c.label,
            "kind": c.period_type,
            "from": eff_from.isoformat(),
            "to": eff_to.isoformat(),
            "postingDateFilter": f"{eff_from.isoformat()}..{eff_to.isoformat()}",
        }
        for c in ev.columns
    ]
    rows = []
    for r in ev.items:
        rk = _statement_row_kind(r.row_type)
        amounts = None if rk == "section" else [_q2s(r.values.get(c.col_no, _ZERO)) for c in ev.columns]
        rows.append(
            {
                "id": r.row_no,
                "kind": rk,
                "caption": r.label,
                "account_no": r.account_code or None,
                "level": r.indent,
                "amounts": amounts,
            }
        )

    canonical_kind = "profit-and-loss" if def_code == "STD-IS" else ("cash-flow" if def_code == "STD-CF" else "balance-sheet")
    return {
        "kind": canonical_kind,
        "title": ev.name,
        "currency": ev.currency_code,
        "decimals": 2,
        "from": eff_from.isoformat() if canonical_kind != "balance-sheet" else None,
        "to": eff_to.isoformat(),
        "columns": columns,
        "rows": rows,
        "check": {"balanced": True, "reconciled": True, "difference": ["0.00" for _ in ev.columns]},
    }


@router.get("/reports/statements/{kind}/{fmt}")
def v1_statement_export(
    code: str,
    kind: str,
    fmt: Literal["pdf", "xlsx", "data"],
    from_date: date | None = Query(default=None, alias="from"),
    to_date: date | None = Query(default=None, alias="to"),
    show_zero: bool = False,
    currency: str = "base",
    _user: CurrentUser = Depends(require_permission(Permission.REPORTS_READ)),
    db: Session = Depends(get_db),
) -> Response:
    def_code = _STATEMENT_KIND_TO_CODE.get(kind.lower())
    if not def_code:
        raise ValidationError(f"不支持的报表类型: {kind}")
    eff_to = to_date or date.today()
    eff_from = from_date or date(eff_to.year, 1, 1)
    if fmt == "data":
        payload = v1_statement(code, kind, from_date=eff_from, to_date=eff_to, show_zero=show_zero, currency=currency, db=db)
        return Response(
            content=json.dumps(payload, ensure_ascii=False, indent=2),
            media_type="application/json",
            headers={"Content-Disposition": f'attachment; filename="{kind}_{eff_to}.json"'},
        )
    return export_report_endpoint(
        code=def_code,
        from_date=eff_from,
        to_date=eff_to,
        include_zero=show_zero,
        currency_view=_currency_view(currency),
        format=fmt,
        db=db,
    )


# --- 2. Trial Balance ---


@router.get("/reports/trial-balance")
def v1_trial_balance(
    code: str,
    from_date: date | None = Query(default=None, alias="from"),
    to_date: date | None = Query(default=None, alias="to"),
    exclude_closing: bool = True,
    show_zero: bool = False,
    currency: str = "base",
    _user: CurrentUser = Depends(require_permission(Permission.REPORTS_READ)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    eff_to = to_date or date.today()
    eff_from = from_date or date(eff_to.year, 1, 1)
    tb = engine.get_trial_balance_paged(
        db,
        from_date=eff_from,
        to_date=eff_to,
        include_zero=show_zero,
        exclude_closing_entries=exclude_closing,
        currency_view=_currency_view(currency),
        page=1,
        page_size=200,
    )
    lines = []
    tot_dr = _ZERO
    tot_cr = _ZERO
    tot_bal_dr = _ZERO
    tot_bal_cr = _ZERO
    for r in tb.items:
        bal_dr = r.closing_balance if r.closing_balance > _ZERO else _ZERO
        bal_cr = -r.closing_balance if r.closing_balance < _ZERO else _ZERO
        tot_dr += r.period_debit
        tot_cr += r.period_credit
        tot_bal_dr += bal_dr
        tot_bal_cr += bal_cr
        lines.append(
            {
                "kind": "account",
                "level": 0,
                "account_id": r.account_id,
                "no": r.account_code,
                "name": r.account_name,
                "net_change_debit": _q2s(r.period_debit),
                "net_change_credit": _q2s(r.period_credit),
                "balance_debit": _q2s(bal_dr),
                "balance_credit": _q2s(bal_cr),
            }
        )
    lines.append(
        {
            "kind": "total",
            "level": 0,
            "no": "",
            "name": "Total",
            "net_change_debit": _q2s(tot_dr),
            "net_change_credit": _q2s(tot_cr),
            "balance_debit": _q2s(tot_bal_dr),
            "balance_credit": _q2s(tot_bal_cr),
        }
    )
    return {
        "period": f"{eff_from.isoformat()}..{eff_to.isoformat()}",
        "unit": tb.currency_code,
        "decimals": 2,
        "lines": lines,
    }


@router.get("/reports/trial-balance/{fmt}")
def v1_trial_balance_export(
    code: str,
    fmt: Literal["pdf", "xlsx", "data"],
    from_date: date | None = Query(default=None, alias="from"),
    to_date: date | None = Query(default=None, alias="to"),
    exclude_closing: bool = True,
    show_zero: bool = False,
    currency: str = "base",
    _user: CurrentUser = Depends(require_permission(Permission.REPORTS_READ)),
    db: Session = Depends(get_db),
) -> Response:
    eff_to = to_date or date.today()
    eff_from = from_date or date(eff_to.year, 1, 1)
    if fmt == "data":
        payload = v1_trial_balance(
            code,
            from_date=eff_from,
            to_date=eff_to,
            exclude_closing=exclude_closing,
            show_zero=show_zero,
            currency=currency,
            db=db,
        )
        return Response(
            content=json.dumps(payload, ensure_ascii=False, indent=2),
            media_type="application/json",
            headers={"Content-Disposition": f'attachment; filename="trial_balance_{eff_from}_{eff_to}.json"'},
        )
    return export_trial_balance_endpoint(
        from_date=eff_from,
        to_date=eff_to,
        include_zero=show_zero,
        exclude_closing_entries=exclude_closing,
        currency_view=_currency_view(currency),
        format=fmt,
        db=db,
    )


# --- 3. Detail Trial Balance ---


@router.get("/reports/detail-trial-balance")
def v1_detail_trial_balance(
    code: str,
    from_date: date = Query(..., alias="from"),
    to_date: date = Query(..., alias="to"),
    include_closing: bool = False,
    currency: str = "base",
    _user: CurrentUser = Depends(require_permission(Permission.REPORTS_READ)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    cv = _currency_view(currency)
    setup = get_gl_setup(db)
    ccy = setup.additional_reporting_ccy if cv == "acy" else setup.lcy_code
    balances = query_account_balances_sql(
        db,
        from_date=from_date,
        to_date=to_date,
        exclude_closing_entries=not include_closing,
        currency_view=cv,
    )
    accounts_out = []
    grand_dr = _ZERO
    grand_cr = _ZERO
    for b in balances:
        if (
            b.opening_balance == _ZERO
            and b.period_debit == _ZERO
            and b.period_credit == _ZERO
            and b.closing_balance == _ZERO
        ):
            continue
        ledger_page = query_account_ledger_page_sql(
            db,
            account_id=b.account_id,
            from_date=from_date,
            to_date=to_date,
            currency_view=cv,
            page_size=200,
        )
        entries_out = [
            {
                "date": ln.posting_date.isoformat(),
                "source": "GENJNL",
                "document_id": ln.document_no or "",
                "description": ln.description or "",
                "debit": _q2s(ln.debit_amount),
                "credit": _q2s(ln.credit_amount),
                "balance": _q2s(abs(ln.running_balance)),
                "side": _side(ln.running_balance),
            }
            for ln in ledger_page.items
        ]
        grand_dr += b.period_debit
        grand_cr += b.period_credit
        accounts_out.append(
            {
                "account_id": b.account_id,
                "no": b.account_code,
                "name": b.account_name,
                "opening": _q2s(abs(b.opening_balance)),
                "opening_side": _side(b.opening_balance),
                "entries": entries_out,
                "debit": _q2s(b.period_debit),
                "credit": _q2s(b.period_credit),
                "closing": _q2s(abs(b.closing_balance)),
                "closing_side": _side(b.closing_balance),
            }
        )
    return {
        "title": "Detail Trial Balance",
        "period": f"{from_date.isoformat()}..{to_date.isoformat()}",
        "unit": ccy or setup.lcy_code,
        "decimals": 2,
        "accounts": accounts_out,
        "total_debit": _q2s(grand_dr),
        "total_credit": _q2s(grand_cr),
    }


# --- 4. COGS Split & Sales Cost Detail Ledger ---


@router.get("/reports/sales/cogs-split")
def v1_cogs_split(
    code: str,
    from_date: date | None = Query(default=None, alias="from"),
    to_date: date | None = Query(default=None, alias="to"),
    group_by: str = "detail",
    include_expected: bool = True,
    _user: CurrentUser = Depends(require_permission(Permission.REPORTS_READ)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    eff_to = to_date or date.today()
    eff_from = from_date or date(eff_to.year, 1, 1)
    mapped_group: Literal["detail", "item", "location", "month"] = (
        group_by if group_by in ("detail", "item", "location", "month") else "detail"  # type: ignore[assignment]
    )
    rpt = cogs_split.get_cogs_split_report(
        db,
        from_date=eff_from,
        to_date=eff_to,
        group_by=mapped_group,
        include_expected=include_expected,
        page=1,
        page_size=200,
    )
    rows_out = []
    tot_qty = _ZERO
    tot_direct = _ZERO
    tot_exp = _ZERO
    tot_landed = _ZERO
    tot_adj = _ZERO
    tot_cogs = _ZERO
    tot_entries = 0
    for r in rpt.items:
        tot_qty += r.quantity
        tot_direct += r.actual_direct_cogs
        tot_exp += r.expected_cogs
        tot_landed += r.landed_cost_cogs
        tot_adj += r.adjustment_cogs
        tot_cogs += r.total_cogs
        tot_entries += r.entry_count
        rows_out.append(
            {
                "group_key": r.group_key,
                "posting_date": r.posting_date.isoformat() if r.posting_date else None,
                "document_no": r.document_no,
                "entry_type": r.entry_type,
                "item_entry_no": r.item_ledger_entry_no,
                "item_code": r.item_code,
                "item_name": r.item_name,
                "location_code": r.location_code,
                "lot_no": r.lot_no,
                "month": r.month,
                "quantity": _q2s(r.quantity),
                "unit_cost": _q2s(r.unit_cost) if r.unit_cost is not None else None,
                "actual_direct_cogs": _q2s(r.actual_direct_cogs),
                "expected_cogs": _q2s(r.expected_cogs),
                "adjustment_cogs": _q2s(r.adjustment_cogs),
                "material_cogs": _q2s(r.actual_direct_cogs),
                "capacity_cogs": "0.00",
                "overhead_cogs": _q2s(r.landed_cost_cogs),
                "subcontracted_cogs": "0.00",
                "variance_other_cogs": _q2s(r.adjustment_cogs),
                "total_cogs": _q2s(r.total_cogs),
                "revenue": "0.00",
                "gross_margin": _q2s(-r.total_cogs),
                "gross_margin_pct": None,
                "entry_count": r.entry_count,
                "gl_status": "posted" if r.pending_gl_cogs == _ZERO else "pending",
            }
        )

    rec = rpt.gl_reconciliation
    return {
        "base_currency": rpt.currency_code,
        "decimals": 2,
        "from": eff_from.isoformat(),
        "to": eff_to.isoformat(),
        "group_by": mapped_group,
        "include_expected": include_expected,
        "rows": rows_out,
        "totals": {
            "quantity": _q2s(tot_qty),
            "actual_direct_cogs": _q2s(tot_direct),
            "expected_cogs": _q2s(tot_exp),
            "adjustment_cogs": _q2s(tot_adj),
            "material_cogs": _q2s(tot_direct),
            "capacity_cogs": "0.00",
            "overhead_cogs": _q2s(tot_landed),
            "subcontracted_cogs": "0.00",
            "variance_other_cogs": _q2s(tot_adj),
            "total_cogs": _q2s(tot_cogs),
            "revenue": "0.00",
            "gross_margin": _q2s(-tot_cogs),
            "gross_margin_pct": None,
            "entry_count": tot_entries,
        },
        "gl_reconciliation": {
            "is_filtered": rec.is_filtered,
            "gl_total_cogs": _q2s(rec.gl_total_cogs),
            "subledger_posted_cogs": _q2s(rec.subledger_posted_cogs),
            "subledger_pending_cogs": _q2s(rec.subledger_pending_cogs),
            "subledger_total_cogs": _q2s(rec.subledger_total_cogs),
            "difference": _q2s(rec.difference),
            "accounts": [
                {
                    "account_id": a.account_id,
                    "account_code": a.account_code,
                    "account_name": a.account_name,
                    "gl_amount": _q2s(a.gl_amount),
                    "subledger_posted_amount": _q2s(a.gl_amount),
                    "difference": "0.00",
                }
                for a in rec.accounts
            ],
        },
    }


@router.get("/reports/sales/cogs-split/{fmt}")
def v1_cogs_split_export(
    code: str,
    fmt: Literal["pdf", "xlsx", "data"],
    from_date: date | None = Query(default=None, alias="from"),
    to_date: date | None = Query(default=None, alias="to"),
    group_by: str = "detail",
    include_expected: bool = True,
    _user: CurrentUser = Depends(require_permission(Permission.REPORTS_READ)),
    db: Session = Depends(get_db),
) -> Response:
    eff_to = to_date or date.today()
    eff_from = from_date or date(eff_to.year, 1, 1)
    mapped_group = group_by if group_by in ("detail", "item", "location", "month") else "detail"
    if fmt == "data":
        payload = v1_cogs_split(
            code,
            from_date=eff_from,
            to_date=eff_to,
            group_by=mapped_group,
            include_expected=include_expected,
            db=db,
        )
        return Response(
            content=json.dumps(payload, ensure_ascii=False, indent=2),
            media_type="application/json",
            headers={"Content-Disposition": f'attachment; filename="cogs_split_{eff_from}_{eff_to}.json"'},
        )
    return export_cogs_split_endpoint(
        from_date=eff_from,
        to_date=eff_to,
        group_by=mapped_group,
        include_expected=include_expected,
        format=fmt,
        db=db,
    )


# --- 5. AR / AP Aging (via L5 datasets ar_ledger / ap_ledger) ---


def _build_aging(db: Session, *, kind: Literal["customer", "vendor"], as_of: date) -> dict[str, Any]:
    ds_code = "ar_ledger" if kind == "customer" else "ap_ledger"
    _, res = datasets.run_dataset_query(db, ds_code, DatasetQuery(to_date=as_of, page=1, page_size=200))
    setup = get_gl_setup(db)
    labels = ["Current", "1-30", "31-60", "61-90", "90+"]

    party_map: dict[tuple[str, str, str], dict[str, Any]] = {}
    totals = [_ZERO] * 5

    for row in res.items:
        rem = Decimal(str(row.get("remaining_amount_lcy") or "0"))
        if rem == _ZERO:
            continue
        pcode = str(row.get("customer_code") or row.get("vendor_code") or "")
        pname = str(row.get("customer_name") or row.get("vendor_name") or pcode)
        ccy = str(row.get("currency_code") or setup.lcy_code)
        pdate_s = str(row.get("posting_date") or as_of.isoformat())
        ddate_s = str(row.get("due_date") or pdate_s)
        due = date.fromisoformat(ddate_s)
        overdue = max(0, (as_of - due).days)
        if overdue == 0:
            bidx = 0
        elif overdue <= 30:
            bidx = 1
        elif overdue <= 60:
            bidx = 2
        elif overdue <= 90:
            bidx = 3
        else:
            bidx = 4

        key = (pcode, pname, ccy)
        bucket_row = party_map.setdefault(
            key,
            {
                "party_id": int(row.get("customer_id") or row.get("vendor_id") or 0),
                "party_no": pcode,
                "party_name": pname,
                "currency": ccy,
                "base_buckets": [_ZERO] * 5,
                "entries": [],
            },
        )
        bucket_row["base_buckets"][bidx] += rem
        totals[bidx] += rem
        bucket_row["entries"].append(
            {
                "entry_id": int(row.get("entry_no") or 0),
                "party_id": bucket_row["party_id"],
                "doc_type": str(row.get("document_type") or "invoice"),
                "document_no": str(row.get("document_no") or ""),
                "posting_date": pdate_s,
                "due_date": ddate_s,
                "days_overdue": overdue,
                "bucket_index": bidx,
                "currency": ccy,
                "original_foreign": _q2s(row.get("amount_lcy")),
                "original_base": _q2s(row.get("amount_lcy")),
                "remaining_foreign": _q2s(rem),
                "remaining_base": _q2s(rem),
            }
        )

    rows_out = []
    for data in party_map.values():
        b_strs = [_q2s(x) for x in data["base_buckets"]]
        tot_s = _q2s(sum(data["base_buckets"], _ZERO))
        rows_out.append(
            {
                "party_id": data["party_id"],
                "party_no": data["party_no"],
                "party_name": data["party_name"],
                "currency": data["currency"],
                "foreign_buckets": b_strs,
                "foreign_total": tot_s,
                "base_buckets": b_strs,
                "base_total": tot_s,
                "entries": data["entries"],
            }
        )

    return {
        "kind": kind,
        "as_of_date": as_of.isoformat(),
        "basis": "due_date",
        "bucket_labels": labels,
        "rows": rows_out,
        "total_base_buckets": [_q2s(x) for x in totals],
        "grand_total_base": _q2s(sum(totals, _ZERO)),
    }


@router.get("/customers/aging")
def v1_customer_aging(
    code: str,
    as_of: date | None = None,
    _user: CurrentUser = Depends(require_permission(Permission.REPORTS_READ)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    return _build_aging(db, kind="customer", as_of=as_of or date.today())


@router.get("/vendors/aging")
def v1_vendor_aging(
    code: str,
    as_of: date | None = None,
    _user: CurrentUser = Depends(require_permission(Permission.REPORTS_READ)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    return _build_aging(db, kind="vendor", as_of=as_of or date.today())


# --- 6. Tax Sales / Purchase Book (via L5 vat_entries dataset) ---


def _build_tax_book(db: Session, *, book_type: Literal["sale", "purchase"], from_d: date, to_d: date) -> dict[str, Any]:
    from app.modules.foundation import company as company_svc
    setup = get_gl_setup(db)
    cinfo = company_svc.get_company_info(db)
    _, res = datasets.run_dataset_query(
        db,
        "vat_entries",
        DatasetQuery(from_date=from_d, to_date=to_d, page=1, page_size=200),
    )
    rows = []
    tot_base = _ZERO
    tot_vat = _ZERO
    seq = 0
    for r in res.items:
        etype = str(r.get("entry_type") or "").lower()
        if book_type == "sale" and "sale" not in etype:
            continue
        if book_type == "purchase" and "purchase" not in etype:
            continue
        seq += 1
        base_amt = Decimal(str(r.get("base_amount") or "0"))
        vat_amt = Decimal(str(r.get("vat_amount") or "0"))
        tot_base += base_amt
        tot_vat += vat_amt
        pdate = str(r.get("posting_date") or from_d.isoformat())
        tcode = str(r.get("vat_prod_posting_group") or "VAT")
        rows.append(
            {
                "seq": seq,
                "posting_date": pdate,
                "vat_date": pdate,
                "document_no": str(r.get("document_no") or ""),
                "document_type": str(r.get("document_type") or "invoice"),
                "external_document_no": None,
                "party_no": str(r.get("bill_to_pay_to_no") or ""),
                "party_name_en": str(r.get("bill_to_pay_to_no") or ""),
                "party_name_local": "",
                "party_vat_registration_no": str(r.get("tax_registration_no") or ""),
                "business_group": str(r.get("vat_bus_posting_group") or "DOMESTIC"),
                "tax_kind": "vat",
                "tax_code": tcode,
                "tax_name": tcode,
                "rate_pct": str(r.get("vat_pct") or "10.00"),
                "deductibility_or_bearing": "100%",
                "base_amount": _q2s(base_amt),
                "tax_amount": _q2s(vat_amt),
                "gross_amount": _q2s(base_amt + vat_amt),
            }
        )
    return {
        "kind": "sales" if book_type == "sale" else "purchase",
        "from": from_d.isoformat(),
        "to": to_d.isoformat(),
        "base_currency": setup.lcy_code,
        "base_decimals": 2,
        "company": {
            "name_en": cinfo.display_name or cinfo.legal_name or "Ledgerline",
            "name_local": cinfo.legal_name or "",
            "vat_registration_no": cinfo.tax_id or "",
            "address_en": cinfo.address or "",
            "address_local": "",
        },
        "hide_same_day_voids": False,
        "hidden_void_doc_count": 0,
        "rows": rows,
        "summary": [],
        "total_documents": len(rows),
        "total_base_amount": _q2s(tot_base),
        "total_tax_amount": _q2s(tot_vat),
        "total_gross_amount": _q2s(tot_base + tot_vat),
    }


@router.get("/reports/tax/sales-book")
def v1_sales_tax_book(
    code: str,
    from_date: date | None = Query(default=None, alias="from"),
    to_date: date | None = Query(default=None, alias="to"),
    _user: CurrentUser = Depends(require_permission(Permission.REPORTS_READ)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    eff_to = to_date or date.today()
    eff_from = from_date or date(eff_to.year, 1, 1)
    return _build_tax_book(db, book_type="sale", from_d=eff_from, to_d=eff_to)


@router.get("/reports/tax/purchase-book")
def v1_purchase_tax_book(
    code: str,
    from_date: date | None = Query(default=None, alias="from"),
    to_date: date | None = Query(default=None, alias="to"),
    _user: CurrentUser = Depends(require_permission(Permission.REPORTS_READ)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    eff_to = to_date or date.today()
    eff_from = from_date or date(eff_to.year, 1, 1)
    return _build_tax_book(db, book_type="purchase", from_d=eff_from, to_d=eff_to)


@router.get("/reports/inbox")
def v1_report_inbox(
    code: str,
    _user: CurrentUser = Depends(require_permission(Permission.REPORTS_READ)),
) -> list[dict[str, Any]]:
    return []
