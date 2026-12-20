from __future__ import annotations

from datetime import date
from decimal import Decimal
from typing import Literal

from fastapi import APIRouter, Depends, Query, Response, status
from sqlalchemy.orm import Session

from app.core.primitives import AccountId
from app.core.state_machine import DocumentStatus
from app.infra.auth import Permission, require_permission
from app.infra.db import get_db
from app.modules.foundation import render_document
from app.modules.gl import closing, currencies, dimensions, posting, reports, reversal, service, vouchers
from app.modules.gl.models import AccountType, IncomeBalance
from app.modules.gl.schemas import (
    AccountDefaultDimensionOut,
    AccountDefaultDimensionUpsert,
    AccountLedgerOut,
    AccountingPeriodOut,
    AccountingPeriodUpdate,
    CloseIncomeStatementOut,
    CloseIncomeStatementRequest,
    ConvertAmountOut,
    CreateFiscalYearRequest,
    CurrencyOut,
    CurrencyUpsert,
    DimensionCreate,
    DimensionOut,
    DimensionSetOut,
    DimensionUpdate,
    DimensionValueCreate,
    DimensionValueOut,
    DimensionValueUpdate,
    ExchangeRateOut,
    ExchangeRateUpsert,
    FindEntriesOut,
    FxRevaluationOut,
    FxRevaluationRequest,
    GlAccountCreate,
    GlAccountOut,
    GlAccountUpdate,
    GlEntryOut,
    GlRegisterOut,
    GlSetupOut,
    GlSetupUpsert,
    JournalVoucherCreate,
    JournalVoucherLineCreate,
    JournalVoucherLineOut,
    JournalVoucherLineUpdate,
    JournalVoucherOut,
    JournalVoucherUpdate,
    PostVoucherRequest,
    PostedVoucherOut,
    PostingPreviewOut,
    ReverseTransactionRequest,
    TrialBalanceOut,
    VoucherCheckOut,
    VoucherCopyIn,
)

router = APIRouter(prefix="/api/v1/gl", tags=["General Ledger"])


# --- G/L Setup ---


@router.get("/setup", response_model=GlSetupOut, dependencies=[Depends(require_permission(Permission.GL_READ))])
def get_setup(db: Session = Depends(get_db)) -> GlSetupOut:
    return GlSetupOut.model_validate(service.get_gl_setup(db))


@router.put("/setup", response_model=GlSetupOut, dependencies=[Depends(require_permission(Permission.GL_SETUP))])
def put_setup(payload: GlSetupUpsert, db: Session = Depends(get_db)) -> GlSetupOut:
    return GlSetupOut.model_validate(service.upsert_gl_setup(db, payload))


# --- G/L Accounts ---


@router.post("/accounts", response_model=GlAccountOut, status_code=status.HTTP_201_CREATED, dependencies=[Depends(require_permission(Permission.GL_SETUP))])
def create_account(payload: GlAccountCreate, db: Session = Depends(get_db)) -> GlAccountOut:
    return GlAccountOut.model_validate(service.create_account(db, payload))


@router.get("/accounts", response_model=list[GlAccountOut], dependencies=[Depends(require_permission(Permission.GL_READ))])
def list_accounts(
    q: str | None = Query(default=None, description="按科目编号或名称模糊搜索"),
    account_type: AccountType | None = None,
    income_balance: IncomeBalance | None = None,
    blocked: bool | None = None,
    db: Session = Depends(get_db),
) -> list[GlAccountOut]:
    rows = service.list_accounts(
        db, q=q, account_type=account_type, income_balance=income_balance, blocked=blocked
    )
    return [GlAccountOut.model_validate(r) for r in rows]


@router.get("/accounts/{account_id}", response_model=GlAccountOut, dependencies=[Depends(require_permission(Permission.GL_READ))])
def get_account(account_id: int, db: Session = Depends(get_db)) -> GlAccountOut:
    return GlAccountOut.model_validate(service.get_account(db, AccountId(account_id)))


@router.patch("/accounts/{account_id}", response_model=GlAccountOut, dependencies=[Depends(require_permission(Permission.GL_SETUP))])
def update_account(
    account_id: int, payload: GlAccountUpdate, db: Session = Depends(get_db)
) -> GlAccountOut:
    return GlAccountOut.model_validate(service.update_account(db, AccountId(account_id), payload))


@router.delete("/accounts/{account_id}", status_code=status.HTTP_204_NO_CONTENT, dependencies=[Depends(require_permission(Permission.GL_SETUP))])
def delete_account(account_id: int, db: Session = Depends(get_db)) -> Response:
    service.delete_account(db, AccountId(account_id))
    return Response(status_code=status.HTTP_204_NO_CONTENT)


# --- Entries, Registers & Transaction Reversal ---


@router.get("/entries", response_model=list[GlEntryOut], dependencies=[Depends(require_permission(Permission.GL_READ))])
def list_entries(
    account_id: int | None = None,
    transaction_no: int | None = None,
    document_no: str | None = None,
    db: Session = Depends(get_db),
) -> list[GlEntryOut]:
    rows = service.list_entries(
        db, account_id=account_id, transaction_no=transaction_no, document_no=document_no
    )
    return [GlEntryOut.model_validate(r) for r in rows]


@router.get("/registers", response_model=list[GlRegisterOut], dependencies=[Depends(require_permission(Permission.GL_READ))])
def list_registers(db: Session = Depends(get_db)) -> list[GlRegisterOut]:
    return [GlRegisterOut.model_validate(r) for r in service.list_registers(db)]



# --- Reports (Trial Balance, Account Ledger, Find Entries) ---


@router.get("/reports/trial-balance", response_model=TrialBalanceOut, dependencies=[Depends(require_permission(Permission.REPORTS_READ))])
def trial_balance(
    from_date: date,
    to_date: date,
    include_zero: bool = False,
    exclude_closing_entries: bool = True,
    dimension_code: str | None = None,
    dimension_value_code: str | None = None,
    currency_view: Literal["lcy", "acy"] = Query(
        default="lcy", description="报表币种视角：lcy=本位币，acy=平行/系统币"
    ),
    db: Session = Depends(get_db),
) -> TrialBalanceOut:
    return reports.get_trial_balance(
        db,
        from_date=from_date,
        to_date=to_date,
        include_zero=include_zero,
        exclude_closing_entries=exclude_closing_entries,
        dimension_code=dimension_code,
        dimension_value_code=dimension_value_code,
        currency_view=currency_view,
    )


@router.get("/reports/account-ledger/{account_id}", response_model=AccountLedgerOut, dependencies=[Depends(require_permission(Permission.REPORTS_READ))])
def account_ledger(
    account_id: int,
    from_date: date,
    to_date: date,
    exclude_closing_entries: bool = False,
    dimension_code: str | None = None,
    dimension_value_code: str | None = None,
    currency_view: Literal["lcy", "acy"] = Query(
        default="lcy", description="报表币种视角：lcy=本位币，acy=平行/系统币"
    ),
    db: Session = Depends(get_db),
) -> AccountLedgerOut:
    return reports.get_account_ledger(
        db,
        AccountId(account_id),
        from_date=from_date,
        to_date=to_date,
        exclude_closing_entries=exclude_closing_entries,
        dimension_code=dimension_code,
        dimension_value_code=dimension_value_code,
        currency_view=currency_view,
    )


@router.get("/reports/find-entries", response_model=FindEntriesOut, dependencies=[Depends(require_permission(Permission.REPORTS_READ))])
def find_entries(
    document_no: str,
    posting_date: date | None = None,
    db: Session = Depends(get_db),
) -> FindEntriesOut:
    return reports.find_entries(db, document_no=document_no, posting_date=posting_date)


# --- Slice 5: Accounting Periods & Year-End Closing ---


@router.post("/periods/fiscal-year",
    response_model=list[AccountingPeriodOut],
    status_code=status.HTTP_201_CREATED,
 dependencies=[Depends(require_permission(Permission.GL_SETUP))])
def create_fiscal_year(
    payload: CreateFiscalYearRequest, db: Session = Depends(get_db)
) -> list[AccountingPeriodOut]:
    rows = closing.create_fiscal_year(
        db,
        fiscal_year=payload.fiscal_year,
        start_month=payload.start_month,
        num_periods=payload.num_periods,
    )
    return [AccountingPeriodOut.model_validate(r) for r in rows]


@router.get("/periods", response_model=list[AccountingPeriodOut], dependencies=[Depends(require_permission(Permission.GL_READ))])
def list_periods(
    fiscal_year: int | None = None, db: Session = Depends(get_db)
) -> list[AccountingPeriodOut]:
    rows = closing.list_periods(db, fiscal_year=fiscal_year)
    return [AccountingPeriodOut.model_validate(r) for r in rows]


@router.patch("/periods/{period_id}", response_model=AccountingPeriodOut, dependencies=[Depends(require_permission(Permission.GL_SETUP))])
def update_period(
    period_id: int, payload: AccountingPeriodUpdate, db: Session = Depends(get_db)
) -> AccountingPeriodOut:
    return AccountingPeriodOut.model_validate(closing.update_period(db, period_id, payload))


@router.post("/periods/{fiscal_year}/close", response_model=list[AccountingPeriodOut], dependencies=[Depends(require_permission(Permission.GL_SETUP))])
def close_fiscal_year(
    fiscal_year: int, db: Session = Depends(get_db)
) -> list[AccountingPeriodOut]:
    rows = closing.close_fiscal_year(db, fiscal_year)
    return [AccountingPeriodOut.model_validate(r) for r in rows]


@router.post("/closing/close-income-statement", response_model=CloseIncomeStatementOut, dependencies=[Depends(require_permission(Permission.GL_SETUP))])
def close_income_statement(
    payload: CloseIncomeStatementRequest, db: Session = Depends(get_db)
) -> CloseIncomeStatementOut:
    return closing.close_income_statement(db, payload)


# --- Slice 6: Dimensions & BC Dimension Set ID ---


@router.post("/dimensions", response_model=DimensionOut, status_code=status.HTTP_201_CREATED, dependencies=[Depends(require_permission(Permission.GL_SETUP))])
def create_dimension(payload: DimensionCreate, db: Session = Depends(get_db)) -> DimensionOut:
    return DimensionOut.model_validate(dimensions.create_dimension(db, payload))


@router.get("/dimensions", response_model=list[DimensionOut], dependencies=[Depends(require_permission(Permission.GL_READ))])
def list_dimensions(db: Session = Depends(get_db)) -> list[DimensionOut]:
    return [DimensionOut.model_validate(d) for d in dimensions.list_dimensions(db)]


@router.get("/dimensions/sets/{dimension_set_id}", response_model=DimensionSetOut, dependencies=[Depends(require_permission(Permission.GL_READ))])
def get_dimension_set(dimension_set_id: int, db: Session = Depends(get_db)) -> DimensionSetOut:
    return dimensions.get_dimension_set(db, dimension_set_id)


@router.get("/dimensions/{dimension_id}", response_model=DimensionOut, dependencies=[Depends(require_permission(Permission.GL_READ))])
def get_dimension(dimension_id: int, db: Session = Depends(get_db)) -> DimensionOut:
    return DimensionOut.model_validate(dimensions.get_dimension(db, dimension_id))


@router.patch("/dimensions/{dimension_id}", response_model=DimensionOut, dependencies=[Depends(require_permission(Permission.GL_SETUP))])
def update_dimension(
    dimension_id: int, payload: DimensionUpdate, db: Session = Depends(get_db)
) -> DimensionOut:
    return DimensionOut.model_validate(dimensions.update_dimension(db, dimension_id, payload))


@router.post("/dimensions/{dimension_id}/values",
    response_model=DimensionValueOut,
    status_code=status.HTTP_201_CREATED,
 dependencies=[Depends(require_permission(Permission.GL_SETUP))])
def create_dimension_value(
    dimension_id: int, payload: DimensionValueCreate, db: Session = Depends(get_db)
) -> DimensionValueOut:
    return DimensionValueOut.model_validate(
        dimensions.create_dimension_value(db, dimension_id, payload)
    )


@router.get("/dimensions/{dimension_id}/values", response_model=list[DimensionValueOut], dependencies=[Depends(require_permission(Permission.GL_READ))])
def list_dimension_values(
    dimension_id: int, db: Session = Depends(get_db)
) -> list[DimensionValueOut]:
    return [
        DimensionValueOut.model_validate(v)
        for v in dimensions.list_dimension_values(db, dimension_id)
    ]


@router.patch("/dimensions/{dimension_id}/values/{value_id}",
    response_model=DimensionValueOut,
 dependencies=[Depends(require_permission(Permission.GL_SETUP))])
def update_dimension_value(
    dimension_id: int,
    value_id: int,
    payload: DimensionValueUpdate,
    db: Session = Depends(get_db),
) -> DimensionValueOut:
    return DimensionValueOut.model_validate(
        dimensions.update_dimension_value(db, dimension_id, value_id, payload)
    )


@router.put("/accounts/{account_id}/dimensions",
    response_model=AccountDefaultDimensionOut,
 dependencies=[Depends(require_permission(Permission.GL_SETUP))])
def upsert_account_default_dimension(
    account_id: int,
    payload: AccountDefaultDimensionUpsert,
    db: Session = Depends(get_db),
) -> AccountDefaultDimensionOut:
    return AccountDefaultDimensionOut.model_validate(
        dimensions.upsert_account_default_dimension(db, AccountId(account_id), payload)
    )


@router.get("/accounts/{account_id}/dimensions",
    response_model=list[AccountDefaultDimensionOut],
 dependencies=[Depends(require_permission(Permission.GL_READ))])
def list_account_default_dimensions(
    account_id: int, db: Session = Depends(get_db)
) -> list[AccountDefaultDimensionOut]:
    return [
        AccountDefaultDimensionOut.model_validate(r)
        for r in dimensions.list_account_default_dimensions(db, AccountId(account_id))
    ]


@router.delete("/accounts/{account_id}/dimensions/{dimension_id}",
    status_code=status.HTTP_204_NO_CONTENT,
 dependencies=[Depends(require_permission(Permission.GL_SETUP))])
def delete_account_default_dimension(
    account_id: int, dimension_id: int, db: Session = Depends(get_db)
) -> Response:
    dimensions.delete_account_default_dimension(db, AccountId(account_id), dimension_id)
    return Response(status_code=status.HTTP_204_NO_CONTENT)


# --- Slice 7: SAP-Style Currencies, Exchange Rates (TCURR) & FX Revaluation (FAGL_FCV) ---


@router.put("/currencies", response_model=CurrencyOut, dependencies=[Depends(require_permission(Permission.GL_SETUP))])
def upsert_currency(payload: CurrencyUpsert, db: Session = Depends(get_db)) -> CurrencyOut:
    return CurrencyOut.model_validate(currencies.upsert_currency(db, payload))


@router.get("/currencies", response_model=list[CurrencyOut], dependencies=[Depends(require_permission(Permission.GL_READ))])
def list_currencies(db: Session = Depends(get_db)) -> list[CurrencyOut]:
    return [CurrencyOut.model_validate(c) for c in currencies.list_currencies(db)]


@router.get("/currencies/{code}", response_model=CurrencyOut, dependencies=[Depends(require_permission(Permission.GL_READ))])
def get_currency(code: str, db: Session = Depends(get_db)) -> CurrencyOut:
    return CurrencyOut.model_validate(currencies.get_currency(db, code))


@router.put("/exchange-rates", response_model=ExchangeRateOut, dependencies=[Depends(require_permission(Permission.GL_SETUP))])
def upsert_exchange_rate(
    payload: ExchangeRateUpsert, db: Session = Depends(get_db)
) -> ExchangeRateOut:
    return ExchangeRateOut.model_validate(currencies.upsert_exchange_rate(db, payload))


@router.get("/exchange-rates", response_model=list[ExchangeRateOut], dependencies=[Depends(require_permission(Permission.GL_READ))])
def list_exchange_rates(
    from_currency: str | None = None,
    to_currency: str | None = None,
    rate_type: str | None = None,
    db: Session = Depends(get_db),
) -> list[ExchangeRateOut]:
    rows = currencies.list_exchange_rates(
        db, from_currency=from_currency, to_currency=to_currency, rate_type=rate_type
    )
    return [ExchangeRateOut.model_validate(r) for r in rows]


@router.get("/exchange-rates/convert", response_model=ConvertAmountOut, dependencies=[Depends(require_permission(Permission.GL_READ))])
def convert_currency_amount(
    amount: Decimal,
    from_currency: str,
    to_currency: str,
    as_of_date: date,
    rate_type: str = "M",
    db: Session = Depends(get_db),
) -> ConvertAmountOut:
    converted = currencies.convert_amount(
        db,
        amount,
        from_currency,
        to_currency,
        as_of_date=as_of_date,
        rate_type=rate_type,
    )
    return ConvertAmountOut(
        from_currency=from_currency.strip().upper(),
        to_currency=to_currency.strip().upper(),
        rate_type=rate_type.strip().upper(),
        as_of_date=as_of_date,
        source_amount=amount,
        converted_amount=converted,
    )


@router.post("/fx/revalue", response_model=FxRevaluationOut, dependencies=[Depends(require_permission(Permission.GL_POST))])
def run_fx_revaluation(
    payload: FxRevaluationRequest, db: Session = Depends(get_db)
) -> FxRevaluationOut:
    return currencies.run_fx_revaluation(db, payload)


# --- Slice 10: Print / PDF / Excel Export (通过 foundation 公开渲染契约，零反向耦合) ---

@router.get("/reports/trial-balance/export", tags=["GL Export"], dependencies=[Depends(require_permission(Permission.REPORTS_READ))])
def export_trial_balance(
    from_date: date,
    to_date: date,
    currency_view: str = Query(default="lcy", pattern="^(lcy|acy)$"),
    format: str = Query(default="xlsx", description="输出格式：html / pdf / xlsx / csv"),
    template_code: str | None = None,
    db: Session = Depends(get_db),
) -> Response:
    tb = reports.get_trial_balance(
        db, from_date=from_date, to_date=to_date, currency_view=currency_view
    )
    setup = service.get_gl_setup(db)
    doc_data = tb.model_dump(mode="json")
    doc_data["currency_code"] = (
        setup.additional_reporting_ccy if currency_view == "acy" else setup.lcy_code
    )
    raw, media_type, ext = render_document(
        db,
        doc_type="trial_balance",
        target=format,
        data=doc_data,
        template_code=template_code,
    )
    fname = f"trial_balance_{from_date}_{to_date}.{ext}"
    headers = {} if ext == "html" else {"Content-Disposition": f'attachment; filename="{fname}"'}
    return Response(content=raw, media_type=media_type, headers=headers)


@router.get("/reports/account-ledger/{account_id}/export", tags=["GL Export"], dependencies=[Depends(require_permission(Permission.REPORTS_READ))])
def export_account_ledger(
    account_id: int,
    from_date: date,
    to_date: date,
    currency_view: str = Query(default="lcy", pattern="^(lcy|acy)$"),
    format: str = Query(default="xlsx", description="输出格式：html / pdf / xlsx / csv"),
    template_code: str | None = None,
    db: Session = Depends(get_db),
) -> Response:
    ledger = reports.get_account_ledger(
        db,
        account_id=account_id,
        from_date=from_date,
        to_date=to_date,
        currency_view=currency_view,
    )
    setup = service.get_gl_setup(db)
    doc_data = ledger.model_dump(mode="json")
    doc_data["period_range"] = f"{from_date} ~ {to_date}"
    doc_data["currency_code"] = (
        setup.additional_reporting_ccy if currency_view == "acy" else setup.lcy_code
    )
    raw, media_type, ext = render_document(
        db,
        doc_type="account_ledger",
        target=format,
        data=doc_data,
        template_code=template_code,
    )
    fname = f"account_ledger_{ledger.account_code}_{from_date}_{to_date}.{ext}"
    headers = {} if ext == "html" else {"Content-Disposition": f'attachment; filename="{fname}"'}
    return Response(content=raw, media_type=media_type, headers=headers)
