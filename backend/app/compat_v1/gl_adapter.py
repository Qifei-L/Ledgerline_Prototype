"""V1 前端适配层：总账科目表、总账分录（带 X-Total-Count 分页）、凭证草稿与过账、冲销、币种与维度。"""

from __future__ import annotations

from datetime import date
from decimal import Decimal
from typing import Any

from fastapi import APIRouter, Depends, Query, Response, status
from sqlalchemy import func, select
from sqlalchemy.orm import Session

from app.compat_v1.middleware import paged_json_response
from app.core.primitives import AccountId, NotFoundError, ValidationError
from app.infra.auth import CurrentUser, Permission, require_permission
from app.infra.db import get_db
from app.modules.gl import currencies, dimensions, posting, reports, reversal, service, vouchers
from app.modules.gl.models import AccountCategory, AccountType, GlEntry, IncomeBalance
from app.modules.gl.schemas import (
    GlAccountCreate,
    GlAccountUpdate,
    JournalVoucherCreate,
    JournalVoucherLineCreate,
    JournalVoucherUpdate,
    PostVoucherRequest,
    ReverseTransactionRequest,
)

router = APIRouter(prefix="/api/v1/books/{code}/gl", tags=["Compat V1 (GL)"])

_ZERO = Decimal("0.00")


def _cat_to_v1_class(cat: AccountCategory | None, ib: IncomeBalance) -> str:
    if cat == AccountCategory.ASSETS:
        return "asset"
    if cat == AccountCategory.LIABILITIES:
        return "liability"
    if cat == AccountCategory.EQUITY:
        return "equity"
    if cat == AccountCategory.INCOME:
        return "revenue"
    if cat in (AccountCategory.EXPENSE, AccountCategory.COST_OF_GOODS_SOLD):
        return "expense"
    return "asset" if ib == IncomeBalance.BALANCE_SHEET else "expense"


def _v1_class_to_cat_ib(cls_name: str) -> tuple[AccountCategory, IncomeBalance]:
    c = cls_name.strip().lower()
    if c == "asset":
        return AccountCategory.ASSETS, IncomeBalance.BALANCE_SHEET
    if c == "liability":
        return AccountCategory.LIABILITIES, IncomeBalance.BALANCE_SHEET
    if c == "equity":
        return AccountCategory.EQUITY, IncomeBalance.BALANCE_SHEET
    if c == "revenue":
        return AccountCategory.INCOME, IncomeBalance.INCOME_STATEMENT
    if c == "expense":
        return AccountCategory.EXPENSE, IncomeBalance.INCOME_STATEMENT
    raise ValidationError(f"不支持的 V1 科目大类: {cls_name}")


def _account_type_to_v1_kind(at: AccountType) -> str:
    if at == AccountType.HEADING:
        return "heading"
    if at in (AccountType.TOTAL, AccountType.BEGIN_TOTAL, AccountType.END_TOTAL):
        return "total"
    return "posting"


def _v1_kind_to_account_type(kind: str | None) -> AccountType:
    if not kind:
        return AccountType.POSTING
    k = kind.strip().lower()
    if k == "heading":
        return AccountType.HEADING
    if k == "total":
        return AccountType.TOTAL
    return AccountType.POSTING


def _account_to_v1(
    acc: Any,
    *,
    base_currency: str,
    balance: Decimal = _ZERO,
    has_entries: bool = False,
) -> dict[str, Any]:
    return {
        "id": acc.id,
        "code": acc.code,
        "name": acc.name,
        "class": _cat_to_v1_class(acc.account_category, acc.income_balance),
        "kind": _account_type_to_v1_kind(acc.account_type),
        "blocked": bool(acc.blocked),
        "direct_posting": bool(acc.direct_posting),
        "only_currency": acc.source_currency_code,
        "valuation": "balance" if acc.source_currency_revaluation else "none",
        "balance": str(balance.quantize(Decimal("0.01"))),
        "base_currency": base_currency,
        "has_entries": has_entries,
        "category_id": (
            {c.value: i for i, c in enumerate(AccountCategory, start=1)}.get(
                str(acc.account_category.value if hasattr(acc.account_category, "value") else acc.account_category)
            )
            if acc.account_category
            else None
        ),
        "category_name": str(acc.account_category.value if hasattr(acc.account_category, "value") else acc.account_category) if acc.account_category else None,
        "version": 1,
    }


def _entry_to_v1(e: GlEntry, *, base_currency: str) -> dict[str, Any]:
    amt = Decimal(e.amount)
    tx_amt = Decimal(e.source_amount) if e.source_amount is not None else amt
    return {
        "transaction": {"kernel": e.transaction_no},
        "date": {"date": e.posting_date.isoformat(), "closing": bool(e.is_closing_entry)},
        "kind": e.document_type or "general",
        "reversal": bool(e.reversed),
        "header": {
            "source_code": e.source_code or "GENJNL",
            "document_type": e.document_type or "general",
            "document_no": e.document_no or "",
            "external_document_no": e.external_document_no,
            "reason": e.reason_code,
            "user": e.user_id or "system",
        },
        "facts": {
            "source": e.source_code or "GENJNL",
            "system_created": bool(e.system_created_entry),
            "dimensions": [],
        },
        "account": e.account_id,
        "currency": e.source_currency_code or base_currency,
        "transaction_amount": str(tx_amt.quantize(Decimal("0.01"))),
        "base": str(amt.quantize(Decimal("0.01"))),
        "correction": bool(e.correction),
        "entry_no": e.entry_no,
        "reversed": bool(e.reversed),
        "reversed_by_entry_no": e.reversed_by_entry_no,
        "reversed_entry_no": e.reversed_entry_no,
    }


# --- 1. Chart of Accounts ---


@router.get("/accounts")
def v1_list_accounts(
    code: str,
    q: str | None = None,
    _user: CurrentUser = Depends(require_permission(Permission.GL_READ)),
    db: Session = Depends(get_db),
) -> list[dict[str, Any]]:
    setup = service.get_gl_setup(db)
    accs = service.list_accounts(db, q=q)
    # 一次 SQL 聚合获取各科目余额与是否有分录
    bal_rows = db.execute(
        select(
            GlEntry.account_id,
            func.coalesce(func.sum(GlEntry.amount), 0),
            func.count(GlEntry.entry_no),
        ).group_by(GlEntry.account_id)
    ).all()
    bal_map = {int(r[0]): (Decimal(str(r[1])), int(r[2]) > 0) for r in bal_rows}
    return [
        _account_to_v1(
            a,
            base_currency=setup.lcy_code,
            balance=bal_map.get(a.id, (_ZERO, False))[0],
            has_entries=bal_map.get(a.id, (_ZERO, False))[1],
        )
        for a in accs
    ]


@router.get("/accounts/{account_id}")
def v1_get_account(
    code: str,
    account_id: int,
    _user: CurrentUser = Depends(require_permission(Permission.GL_READ)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    setup = service.get_gl_setup(db)
    acc = service.get_account(db, AccountId(account_id))
    bal, cnt = db.execute(
        select(
            func.coalesce(func.sum(GlEntry.amount), 0),
            func.count(GlEntry.entry_no),
        ).where(GlEntry.account_id == account_id)
    ).one()
    return _account_to_v1(
        acc,
        base_currency=setup.lcy_code,
        balance=Decimal(str(bal)),
        has_entries=int(cnt) > 0,
    )


@router.post("/accounts", status_code=status.HTTP_201_CREATED)
def v1_create_account(
    code: str,
    body: dict[str, Any],
    _user: CurrentUser = Depends(require_permission(Permission.GL_SETUP)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    cat, ib = _v1_class_to_cat_ib(str(body.get("class") or "asset"))
    acc = service.create_account(
        db,
        GlAccountCreate(
            code=str(body["code"]),
            name=str(body["name"]),
            account_type=_v1_kind_to_account_type(body.get("kind")),
            income_balance=ib,
            account_category=cat,
            direct_posting=bool(body.get("direct_posting", True)),
            source_currency_code=body.get("only_currency"),
        ),
    )
    return {"id": acc.id, "code": acc.code, "name": acc.name}


@router.put("/accounts/{account_id}")
def v1_update_account(
    code: str,
    account_id: int,
    body: dict[str, Any],
    _user: CurrentUser = Depends(require_permission(Permission.GL_SETUP)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    setup = service.get_gl_setup(db)
    patch_kwargs: dict[str, Any] = {}
    if "code" in body and body["code"]:
        patch_kwargs["code"] = str(body["code"])
    if "name" in body and body["name"]:
        patch_kwargs["name"] = str(body["name"])
    if "blocked" in body:
        patch_kwargs["blocked"] = bool(body["blocked"])
    if "direct_posting" in body:
        patch_kwargs["direct_posting"] = bool(body["direct_posting"])
    if "only_currency" in body:
        patch_kwargs["source_currency_code"] = body["only_currency"]
    if body.get("class"):
        cat, ib = _v1_class_to_cat_ib(str(body["class"]))
        patch_kwargs["account_category"] = cat
        patch_kwargs["income_balance"] = ib
    if body.get("kind"):
        patch_kwargs["account_type"] = _v1_kind_to_account_type(str(body["kind"]))

    acc = service.update_account(db, AccountId(account_id), GlAccountUpdate(**patch_kwargs))
    return _account_to_v1(acc, base_currency=setup.lcy_code)


@router.delete("/accounts/{account_id}")
def v1_delete_account(
    code: str,
    account_id: int,
    _user: CurrentUser = Depends(require_permission(Permission.GL_SETUP)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    service.delete_account(db, AccountId(account_id))
    return {"id": account_id, "deleted": True}


# --- 2. G/L Entries (Paginated with X-Total-Count / X-Next-Offset) ---


@router.get("/entries")
def v1_list_entries(
    code: str,
    offset: int = Query(default=0, ge=0),
    limit: int = Query(default=50, ge=1, le=200),
    account_id: int | None = None,
    tx_no: int | None = None,
    document_no: str | None = None,
    from_date: date | None = Query(default=None, alias="from"),
    to_date: date | None = Query(default=None, alias="to"),
    q: str | None = None,
    _user: CurrentUser = Depends(require_permission(Permission.GL_READ)),
    db: Session = Depends(get_db),
) -> Response:
    setup = service.get_gl_setup(db)
    stmt = select(GlEntry)
    count_stmt = select(func.count()).select_from(GlEntry)

    if account_id is not None:
        stmt = stmt.where(GlEntry.account_id == account_id)
        count_stmt = count_stmt.where(GlEntry.account_id == account_id)
    if tx_no is not None:
        stmt = stmt.where(GlEntry.transaction_no == tx_no)
        count_stmt = count_stmt.where(GlEntry.transaction_no == tx_no)
    if document_no:
        stmt = stmt.where(GlEntry.document_no == document_no)
        count_stmt = count_stmt.where(GlEntry.document_no == document_no)
    if from_date is not None:
        stmt = stmt.where(GlEntry.posting_date >= from_date)
        count_stmt = count_stmt.where(GlEntry.posting_date >= from_date)
    if to_date is not None:
        stmt = stmt.where(GlEntry.posting_date <= to_date)
        count_stmt = count_stmt.where(GlEntry.posting_date <= to_date)
    if q:
        like = f"%{q.strip()}%"
        cond = GlEntry.document_no.ilike(like) | GlEntry.description.ilike(like)
        stmt = stmt.where(cond)
        count_stmt = count_stmt.where(cond)

    total = int(db.scalar(count_stmt) or 0)
    rows = db.scalars(
        stmt.order_by(GlEntry.posting_date.desc(), GlEntry.entry_no.desc()).offset(offset).limit(limit)
    ).all()
    items = [_entry_to_v1(r, base_currency=setup.lcy_code) for r in rows]
    return paged_json_response(items, offset=offset, limit=limit, total=total)


# --- 4. Voucher Drafts (CRUD + Post) ---


def _voucher_to_v1_draft(v: Any) -> dict[str, Any]:
    lines_out = []
    max_line_no = 0
    for ln in getattr(v, "lines", []) or []:
        max_line_no = max(max_line_no, ln.line_no)
        amt = Decimal(ln.amount)
        lines_out.append(
            {
                "line_no": ln.line_no,
                "account_type": "gl_account",
                "account_id": ln.account_id,
                "description": ln.description or "",
                "debit": str(amt.quantize(Decimal("0.01"))) if amt > 0 else "0.00",
                "credit": str((-amt).quantize(Decimal("0.01"))) if amt < 0 else "0.00",
            }
        )
    return {
        "id": v.id,
        "document_no": v.voucher_no or f"DRAFT-{v.id}",
        "posting_date": v.posting_date.isoformat(),
        "description": v.description or "",
        "lines": lines_out,
        "next_line_no": max_line_no + 1,
        "version": 1,
    }


@router.get("/vouchers/drafts")
def v1_list_drafts(
    code: str,
    offset: int = Query(default=0, ge=0),
    limit: int = Query(default=50, ge=1, le=200),
    _user: CurrentUser = Depends(require_permission(Permission.GL_READ)),
    db: Session = Depends(get_db),
) -> Response:
    all_v = vouchers.list_vouchers(db)
    drafts = [v for v in all_v if str(v.status).lower() in ("draft", "open")]
    total = len(drafts)
    items = [_voucher_to_v1_draft(v) for v in drafts[offset : offset + limit]]
    return paged_json_response(items, offset=offset, limit=limit, total=total)


@router.post("/vouchers/drafts", status_code=status.HTTP_201_CREATED)
def v1_create_draft(
    code: str,
    body: dict[str, Any] | None = None,
    _user: CurrentUser = Depends(require_permission(Permission.GL_POST)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    body = body or {}
    pdate = date.fromisoformat(body["posting_date"]) if body.get("posting_date") else date.today()
    v = vouchers.create_voucher(
        db,
        JournalVoucherCreate(
            posting_date=pdate,
            document_date=pdate,
            voucher_no=body.get("document_no"),
            description=str(body.get("description") or ""),
            lines=[],
        ),
    )
    return _voucher_to_v1_draft(v)


@router.get("/vouchers/drafts/{draft_id}")
def v1_get_draft(
    code: str,
    draft_id: int,
    _user: CurrentUser = Depends(require_permission(Permission.GL_READ)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    return _voucher_to_v1_draft(vouchers.get_voucher(db, draft_id))


@router.put("/vouchers/drafts/{draft_id}")
def v1_save_draft(
    code: str,
    draft_id: int,
    body: dict[str, Any],
    _user: CurrentUser = Depends(require_permission(Permission.GL_POST)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    v = vouchers.get_voucher(db, draft_id)
    pdate = date.fromisoformat(body["posting_date"]) if body.get("posting_date") else v.posting_date
    vouchers.update_voucher(
        db,
        draft_id,
        JournalVoucherUpdate(
            posting_date=pdate,
            voucher_no=body.get("document_no") or v.voucher_no,
            description=str(body.get("description") or ""),
        ),
    )
    # 替换明细行
    for existing in list(v.lines):
        vouchers.delete_voucher_line(db, draft_id, existing.id)
    for idx, ln in enumerate(body.get("lines") or [], start=1):
        if ln.get("account_id") is None:
            continue
        dr = Decimal(str(ln.get("debit") or "0"))
        cr = Decimal(str(ln.get("credit") or "0"))
        signed = dr - cr
        vouchers.add_voucher_line(
            db,
            draft_id,
            JournalVoucherLineCreate(
                line_no=int(ln.get("line_no") or idx),
                account_id=int(ln["account_id"]),
                description=str(ln.get("description") or ""),
                amount=signed,
            ),
        )
    return _voucher_to_v1_draft(vouchers.get_voucher(db, draft_id))


@router.delete("/vouchers/drafts/{draft_id}")
def v1_delete_draft(
    code: str,
    draft_id: int,
    _user: CurrentUser = Depends(require_permission(Permission.GL_POST)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    vouchers.void_voucher(db, draft_id)
    return {"id": draft_id, "deleted": True}


@router.post("/vouchers/drafts/{draft_id}/post")
def v1_post_draft(
    code: str,
    draft_id: int,
    user: CurrentUser = Depends(require_permission(Permission.GL_POST)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    res = posting.post_voucher(
        db,
        draft_id,
        user_id=user.effective_actor(),
    )
    return {
        "draft_id": draft_id,
        "document_no": res.voucher.voucher_no or "",
        "transaction_id": f"kernel:{res.transaction_no}",
        "line_count": len(res.entries),
    }



# --- 3. Posted Vouchers & Reversal ---


@router.get("/vouchers")
def v1_list_posted_vouchers(
    code: str,
    offset: int = Query(default=0, ge=0),
    limit: int = Query(default=50, ge=1, le=200),
    _user: CurrentUser = Depends(require_permission(Permission.GL_READ)),
    db: Session = Depends(get_db),
) -> Response:
    # 按 transaction_no 聚合已过账凭证
    tx_rows = db.execute(
        select(
            GlEntry.transaction_no,
            func.min(GlEntry.posting_date),
            func.min(GlEntry.document_no),
            func.min(GlEntry.external_document_no),
            func.min(GlEntry.source_code),
            func.min(GlEntry.document_type),
            func.min(GlEntry.description),
            func.min(GlEntry.user_id),
            func.coalesce(func.sum(GlEntry.debit_amount), 0),
        )
        .group_by(GlEntry.transaction_no)
        .order_by(GlEntry.transaction_no.desc())
    ).all()
    total = len(tx_rows)
    sliced = tx_rows[offset : offset + limit]
    items = [
        {
            "id": {"kernel": int(r[0])},
            "date": {"date": r[1].isoformat(), "closing": False},
            "kind": r[5] or "general",
            "header": {
                "source_code": r[4] or "GENJNL",
                "document_type": r[5] or "general",
                "document_no": r[2] or "",
                "external_document_no": r[3],
                "reason": None,
                "user": r[7] or "system",
            },
            "description": r[6] or "",
            "reverses": None,
            "reversed_by": None,
            "amount": str(Decimal(str(r[8])).quantize(Decimal("0.01"))),
        }
        for r in sliced
    ]
    return paged_json_response(items, offset=offset, limit=limit, total=total)


def _parse_tx_no(tx: str) -> int:
    cleaned = tx.strip()
    if cleaned.upper().startswith("TX-"):
        cleaned = cleaned[3:]
    elif cleaned.startswith("kernel:"):
        cleaned = cleaned.split(":", 1)[1]
    try:
        return int(cleaned)
    except ValueError as exc:
        raise ValidationError(f"无效的凭证事务编号: {tx}") from exc


@router.get("/vouchers/{tx}")
def v1_get_posted_voucher(
    code: str,
    tx: str,
    _user: CurrentUser = Depends(require_permission(Permission.GL_READ)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    tx_no = _parse_tx_no(tx)
    setup = service.get_gl_setup(db)
    entries = db.scalars(
        select(GlEntry).where(GlEntry.transaction_no == tx_no).order_by(GlEntry.entry_no)
    ).all()
    if not entries:
        raise NotFoundError(f"未找到事务编号 {tx_no} 的已过账凭证")
    first = entries[0]
    return {
        "id": {"kernel": tx_no},
        "date": {"date": first.posting_date.isoformat(), "closing": bool(first.is_closing_entry)},
        "kind": first.document_type or "general",
        "header": {
            "source_code": first.source_code or "GENJNL",
            "document_type": first.document_type or "general",
            "document_no": first.document_no or "",
            "external_document_no": first.external_document_no,
            "reason": first.reason_code,
            "user": first.user_id or "system",
        },
        "description": first.description or "",
        "reverses": None,
        "reversed_by": None,
        "lines": [_entry_to_v1(e, base_currency=setup.lcy_code) for e in entries],
    }


@router.post("/vouchers/{tx}/reverse")
def v1_reverse_voucher(
    code: str,
    tx: str,
    body: dict[str, Any] | None = None,
    user: CurrentUser = Depends(require_permission(Permission.GL_POST)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    tx_no = _parse_tx_no(tx)
    body = body or {}
    rev_date = date.fromisoformat(body["reversal_date"]) if body.get("reversal_date") else date.today()
    res = reversal.reverse_transaction(
        db,
        tx_no,
        reversal_date=rev_date,
        use_correction=bool(body.get("use_correction", False)),
        reason_code=body.get("reason") or "REV",
        user_id=user.effective_actor(),
    )
    return {
        "original": {"kernel": tx_no},
        "reversal": {"kernel": res.transaction_no},
        "reversal_date": rev_date.isoformat(),
    }


# --- 5. Currencies, Dimensions, Categories & Find Entries ---


@router.get("/currencies")
def v1_currencies(
    code: str,
    _user: CurrentUser = Depends(require_permission(Permission.GL_READ)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    setup = service.get_gl_setup(db)
    rows = currencies.list_currencies(db)
    return {
        "base_currency": setup.lcy_code,
        "base_scale": 2,
        "currencies": [
            {
                "code": c.code,
                "scale": 2,
                "realized_gain_account_id": c.realized_gains_account_id,
                "realized_loss_account_id": c.realized_losses_account_id,
                "unrealized_gain_account_id": c.unrealized_gains_account_id,
                "unrealized_loss_account_id": c.unrealized_losses_account_id,
            }
            for c in rows
            if c.code != setup.lcy_code
        ],
    }


@router.get("/parallel-currencies")
def v1_parallel_currencies(
    code: str,
    _user: CurrentUser = Depends(require_permission(Permission.GL_READ)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    setup = service.get_gl_setup(db)
    acy = setup.additional_reporting_ccy
    return {
        "base_currency": setup.lcy_code,
        "reporting": {
            "base_currency": setup.lcy_code,
            "reporting_currency": acy,
            "active": bool(acy),
            "problem": None,
            "missing_rates": [],
        },
        "parallel": [],
    }


@router.get("/reporting-currency")
def v1_reporting_currency(
    code: str,
    _user: CurrentUser = Depends(require_permission(Permission.GL_READ)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    setup = service.get_gl_setup(db)
    acy = setup.additional_reporting_ccy
    return {
        "base_currency": setup.lcy_code,
        "reporting_currency": acy,
        "active": bool(acy),
        "problem": None,
        "missing_rates": [],
    }


@router.get("/dimensions")
def v1_dimensions(
    code: str,
    _user: CurrentUser = Depends(require_permission(Permission.GL_READ)),
    db: Session = Depends(get_db),
) -> list[dict[str, Any]]:
    dims = dimensions.list_dimensions(db)
    out = []
    for d in dims:
        vals = dimensions.list_dimension_values(db, d.code)
        out.append(
            {
                "code": d.code,
                "name": d.name,
                "blocked": bool(d.blocked),
                "used": len(vals) > 0,
                "values": {
                    v.code: {"name": v.name, "blocked": bool(v.blocked), "used": False}
                    for v in vals
                },
            }
        )
    return out


@router.get("/categories")
def v1_categories(
    code: str,
    _user: CurrentUser = Depends(require_permission(Permission.GL_READ)),
) -> list[dict[str, Any]]:
    return []


@router.get("/find-entries")
def v1_find_entries(
    code: str,
    doc: str | None = None,
    date_val: date | None = Query(default=None, alias="date"),
    _user: CurrentUser = Depends(require_permission(Permission.REPORTS_READ)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    setup = service.get_gl_setup(db)
    if not doc:
        return {
            "total_count": 0,
            "truncated": False,
            "counts": {},
            "gl_entries": [],
            "ar_ap_entries": [],
            "bank_entries": [],
            "item_entries": [],
            "vat_entries": [],
            "fa_entries": [],
            "value_entries": [],
            "detailed_cv_entries": [],
            "wht_entries": [],
            "project_entries": [],
            "service_entries": [],
            "capacity_entries": [],
            "posted_trade_documents": [],
        }
    res = reports.find_entries(db, document_no=doc, posting_date=date_val)
    gl_entries = db.scalars(
        select(GlEntry).where(GlEntry.document_no == doc).order_by(GlEntry.entry_no)
    ).all()
    gl_out = [_entry_to_v1(e, base_currency=setup.lcy_code) for e in gl_entries]
    return {
        "total_count": len(gl_out),
        "truncated": False,
        "counts": {"gl": len(gl_out)},
        "gl_entries": gl_out,
        "ar_ap_entries": [],
        "bank_entries": [],
        "item_entries": [],
        "vat_entries": [],
        "fa_entries": [],
        "value_entries": [],
        "detailed_cv_entries": [],
        "wht_entries": [],
        "project_entries": [],
        "service_entries": [],
        "capacity_entries": [],
        "posted_trade_documents": [],
    }


@router.get("/period-close")
def v1_period_close(
    code: str,
    _user: CurrentUser = Depends(require_permission(Permission.GL_READ)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    setup = service.get_gl_setup(db)
    return {
        "lock_date": setup.lock_date.isoformat() if setup.lock_date else None,
        "fiscal_year_start": 1,
        "retained_earnings_account_id": None,
        "base_rounding": str(setup.amount_rounding_precision),
        "base_rounding_gain_account_id": None,
        "base_rounding_loss_account_id": None,
        "closed_years": [],
        "reporting_currency": setup.additional_reporting_ccy,
        "reporting_currency_active": bool(setup.additional_reporting_ccy),
        "version": 1,
    }


@router.get("/posting-window")
def v1_posting_window(
    code: str,
    _user: CurrentUser = Depends(require_permission(Permission.GL_READ)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    setup = service.get_gl_setup(db)
    return {
        "lock_date": setup.lock_date.isoformat() if setup.lock_date else None,
        "posting_from_formula": setup.allow_posting_from.isoformat() if setup.allow_posting_from else None,
        "posting_to": None,
        "deferral_posting_from": None,
        "deferral_posting_to": None,
        "version": 1,
    }


@router.patch("/vouchers/drafts/{draft_id}")
def v1_patch_draft(
    code: str,
    draft_id: int,
    body: dict[str, Any],
    _user: CurrentUser = Depends(require_permission(Permission.GL_POST)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    v = vouchers.get_voucher(db, draft_id)
    hdr = body.get("header")
    if isinstance(hdr, dict):
        pdate = date.fromisoformat(hdr["posting_date"]) if hdr.get("posting_date") else v.posting_date
        vouchers.update_voucher(
            db,
            draft_id,
            JournalVoucherUpdate(
                posting_date=pdate,
                voucher_no=hdr.get("document_no") or v.voucher_no,
                description=str(hdr.get("description") or ""),
            ),
        )
    del_nos = set(int(x) for x in (body.get("delete") or []))
    upsert_lines = body.get("upsert") or []
    upsert_nos = {int(ln["line_no"]) for ln in upsert_lines if ln.get("line_no") is not None}
    for existing in list(v.lines):
        if existing.line_no in del_nos or existing.line_no in upsert_nos:
            vouchers.delete_voucher_line(db, draft_id, existing.id)

    rejected = []
    for ln in upsert_lines:
        lno = int(ln.get("line_no") or 1)
        acc_id = ln.get("account_id")
        if not acc_id:
            continue
        dr = Decimal(str(ln.get("debit") or "0"))
        cr = Decimal(str(ln.get("credit") or "0"))
        try:
            vouchers.add_voucher_line(
                db,
                draft_id,
                JournalVoucherLineCreate(
                    line_no=lno,
                    account_id=int(acc_id),
                    description=str(ln.get("description") or ""),
                    amount=dr - cr,
                ),
            )
        except Exception as exc:
            rejected.append({"line_no": lno, "message": str(exc)})

    refreshed = vouchers.get_voucher(db, draft_id)
    max_lno = max((x.line_no for x in refreshed.lines), default=0)
    return {
        "id": refreshed.id,
        "version": int(body.get("expected_version") or 1) + 1,
        "document_no": refreshed.voucher_no or f"DRAFT-{refreshed.id}",
        "next_line_no": max_lno + 1,
        "rejected": rejected,
    }


@router.post("/vouchers/drafts/{draft_id}/preview")
def v1_preview_draft(
    code: str,
    draft_id: int,
    _user: CurrentUser = Depends(require_permission(Permission.GL_READ)),
    db: Session = Depends(get_db),
) -> dict[str, Any]:
    setup = service.get_gl_setup(db)
    v = vouchers.get_voucher(db, draft_id)
    accs = {a.id: a for a in service.list_accounts(db)}
    lines_out = []
    tot_dr = _ZERO
    tot_cr = _ZERO
    for ln in v.lines:
        amt = Decimal(ln.amount)
        dr = amt if amt > 0 else _ZERO
        cr = -amt if amt < 0 else _ZERO
        tot_dr += dr
        tot_cr += cr
        acc = accs.get(ln.account_id)
        lines_out.append(
            {
                "transaction": {"kernel": 0},
                "date": {"date": v.posting_date.isoformat(), "closing": False},
                "document_no": v.voucher_no or f"DRAFT-{v.id}",
                "account": ln.account_id,
                "account_code": acc.code if acc else str(ln.account_id),
                "account_name": acc.name if acc else "",
                "currency": setup.lcy_code,
                "transaction_amount": str(amt.quantize(Decimal("0.01"))),
                "debit": str(dr.quantize(Decimal("0.01"))),
                "credit": str(cr.quantize(Decimal("0.01"))),
                "parallel": {},
            }
        )
    return {
        "transactions": [{"kernel": 0}],
        "lines": lines_out,
        "total_debit": str(tot_dr.quantize(Decimal("0.01"))),
        "total_credit": str(tot_cr.quantize(Decimal("0.01"))),
    }
