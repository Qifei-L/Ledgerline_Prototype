"""V1 前端适配层：子账只读列表桥接（应收/应付/银行/存货/固定资产/税务），统一输出 X-Total-Count 分页头。"""

from __future__ import annotations

from fastapi import APIRouter, Depends, Query, Response
from sqlalchemy.orm import Session

from app.compat_v1.middleware import paged_json_response
from app.core.dataset_query import DatasetQuery
from app.infra.auth import CurrentUser, Permission, require_permission
from app.infra.db import get_db
from app.modules.reporting import datasets

router = APIRouter(prefix="/api/v1/books/{code}", tags=["Compat V1 (Subledgers)"])


def _dataset_paged_v1(db: Session, dataset_code: str, *, offset: int, limit: int) -> Response:
    page = (offset // limit) + 1
    _, res = datasets.run_dataset_query(db, dataset_code, DatasetQuery(page=page, page_size=limit))
    return paged_json_response(res.items, offset=offset, limit=limit, total=res.total)


@router.get("/customers/entries")
def v1_ar_entries(
    code: str,
    offset: int = Query(default=0, ge=0),
    limit: int = Query(default=50, ge=1, le=200),
    _user: CurrentUser = Depends(require_permission(Permission.AR_READ)),
    db: Session = Depends(get_db),
) -> Response:
    return _dataset_paged_v1(db, "ar_ledger", offset=offset, limit=limit)


@router.get("/vendors/entries")
def v1_ap_entries(
    code: str,
    offset: int = Query(default=0, ge=0),
    limit: int = Query(default=50, ge=1, le=200),
    _user: CurrentUser = Depends(require_permission(Permission.AP_READ)),
    db: Session = Depends(get_db),
) -> Response:
    return _dataset_paged_v1(db, "ap_ledger", offset=offset, limit=limit)


@router.get("/bank/entries")
def v1_bank_entries(
    code: str,
    offset: int = Query(default=0, ge=0),
    limit: int = Query(default=50, ge=1, le=200),
    _user: CurrentUser = Depends(require_permission(Permission.BANK_READ)),
    db: Session = Depends(get_db),
) -> Response:
    return _dataset_paged_v1(db, "bank_ledger", offset=offset, limit=limit)


@router.get("/inventory/entries")
def v1_item_entries(
    code: str,
    offset: int = Query(default=0, ge=0),
    limit: int = Query(default=50, ge=1, le=200),
    _user: CurrentUser = Depends(require_permission(Permission.INVENTORY_READ)),
    db: Session = Depends(get_db),
) -> Response:
    return _dataset_paged_v1(db, "item_ledger", offset=offset, limit=limit)


@router.get("/inventory/value-entries")
def v1_value_entries(
    code: str,
    offset: int = Query(default=0, ge=0),
    limit: int = Query(default=50, ge=1, le=200),
    _user: CurrentUser = Depends(require_permission(Permission.INVENTORY_READ)),
    db: Session = Depends(get_db),
) -> Response:
    return _dataset_paged_v1(db, "value_entries", offset=offset, limit=limit)


@router.get("/assets/entries")
def v1_fa_entries(
    code: str,
    offset: int = Query(default=0, ge=0),
    limit: int = Query(default=50, ge=1, le=200),
    _user: CurrentUser = Depends(require_permission(Permission.FA_READ)),
    db: Session = Depends(get_db),
) -> Response:
    return _dataset_paged_v1(db, "fa_ledger", offset=offset, limit=limit)


@router.get("/tax/vat-entries")
def v1_vat_entries(
    code: str,
    offset: int = Query(default=0, ge=0),
    limit: int = Query(default=50, ge=1, le=200),
    _user: CurrentUser = Depends(require_permission(Permission.TAX_READ)),
    db: Session = Depends(get_db),
) -> Response:
    return _dataset_paged_v1(db, "vat_entries", offset=offset, limit=limit)


@router.get("/sales/drafts")
def v1_sales_drafts(code: str, _user: CurrentUser = Depends(require_permission(Permission.SALES_READ))) -> list[dict]:
    return []


@router.get("/purchases/drafts")
def v1_purchases_drafts(code: str, _user: CurrentUser = Depends(require_permission(Permission.PURCHASE_READ))) -> list[dict]:
    return []


@router.get("/customers/payment-vouchers")
def v1_customer_payment_vouchers(code: str, _user: CurrentUser = Depends(require_permission(Permission.AR_READ))) -> list[dict]:
    return []


@router.get("/vendors/payment-vouchers")
def v1_vendor_payment_vouchers(code: str, _user: CurrentUser = Depends(require_permission(Permission.AP_READ))) -> list[dict]:
    return []


@router.get("/customers/party-balances")
def v1_customer_party_balances(code: str, _user: CurrentUser = Depends(require_permission(Permission.AR_READ))) -> list[dict]:
    return []


@router.get("/vendors/party-balances")
def v1_vendor_party_balances(code: str, _user: CurrentUser = Depends(require_permission(Permission.AP_READ))) -> list[dict]:
    return []


@router.get("/customers/parties")
def v1_customer_parties(code: str, _user: CurrentUser = Depends(require_permission(Permission.AR_READ))) -> list[dict]:
    return []


@router.get("/vendors/parties")
def v1_vendor_parties(code: str, _user: CurrentUser = Depends(require_permission(Permission.AP_READ))) -> list[dict]:
    return []


@router.get("/inventory/documents")
def v1_inventory_documents(code: str, _user: CurrentUser = Depends(require_permission(Permission.INVENTORY_READ))) -> list[dict]:
    return []


@router.get("/inventory/items")
def v1_inventory_items(code: str, _user: CurrentUser = Depends(require_permission(Permission.INVENTORY_READ))) -> list[dict]:
    return []


@router.get("/inventory/locations")
def v1_inventory_locations(code: str, _user: CurrentUser = Depends(require_permission(Permission.INVENTORY_READ))) -> list[dict]:
    return []


@router.get("/bank/accounts")
def v1_bank_accounts(code: str, _user: CurrentUser = Depends(require_permission(Permission.BANK_READ))) -> list[dict]:
    return []


@router.get("/tax/vat-bus-groups")
def v1_vat_bus_groups(code: str, _user: CurrentUser = Depends(require_permission(Permission.TAX_READ))) -> list[dict]:
    return []


@router.get("/tax/vat-prod-groups")
def v1_vat_prod_groups(code: str, _user: CurrentUser = Depends(require_permission(Permission.TAX_READ))) -> list[dict]:
    return []


@router.get("/reports/{side}/statistics")
def v1_trade_statistics(
    code: str,
    side: str,
    from_date: str | None = Query(default=None, alias="from"),
    to_date: str | None = Query(default=None, alias="to"),
    _user: CurrentUser = Depends(require_permission(Permission.REPORTS_READ)),
) -> dict:
    return {
        "side": side,
        "from": from_date or "",
        "to": to_date or "",
        "group_by": "party",
        "base_currency": "USD",
        "decimals": 2,
        "rows": [],
        "total_net_amount": "0.00",
        "total_vat_amount": "0.00",
        "total_gross_amount": "0.00",
        "total_document_count": 0,
    }
