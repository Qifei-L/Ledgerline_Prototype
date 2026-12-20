"""Seed a clean local Ledgerline database with sample master data & V4 journal vouchers."""

from datetime import date
from decimal import Decimal

import app.main  # noqa: F401 - register all SQLAlchemy models
from app.infra.db import Base, SessionLocal, engine
from app.modules.bank import service as bank_svc
from app.modules.bank.schemas import BankAccountCreate, BankPostingGroupUpsert
from app.modules.gl import currencies as ccy_svc
from app.modules.gl import dimensions as dim_svc
from app.modules.gl import service as gl_svc
from app.modules.gl.models import AccountCategory, AccountType, IncomeBalance
from app.modules.gl.schemas import (
    CurrencyUpsert,
    DimensionCreate,
    DimensionValueCreate,
    ExchangeRateUpsert,
    GlAccountCreate,
    GlSetupUpsert,
)
from app.modules.journals import service as jnl_svc
from app.modules.journals.models import JournalAccountType
from app.modules.journals.schemas import (
    CompositeJournalCreate,
    CompositeJournalLineCreate,
    CompositeJournalPostIn,
)
from app.modules.receivables import service as ar_svc
from app.modules.receivables.schemas import CustomerCreate, CustomerPostingGroupUpsert
from app.modules.tax import service as tax_svc
from app.modules.tax.models import (
    AccountSource,
    AllocationDirection,
    TaxAmountType,
    TaxCalcType,
    TaxTypeKind,
)
from app.modules.tax.schemas import (
    TaxGroupUpsert,
    TaxTypeAllocationIn,
    TaxTypeCreate,
    VatPostingSetupTaxIn,
    VatPostingSetupUpsert,
)


def main() -> None:
    Base.metadata.create_all(bind=engine)
    with SessionLocal() as db:
        if gl_svc.list_accounts(db):
            print("Database already contains accounts; skipping seed.")
            return

        gl_svc.upsert_gl_setup(db, GlSetupUpsert(lcy_code="USD"))
        gl_svc.create_account(
            db,
            GlAccountCreate(
                code="10010",
                name="Petty Cash",
                account_type=AccountType.POSTING,
                income_balance=IncomeBalance.BALANCE_SHEET,
                account_category=AccountCategory.ASSETS,
            ),
        )
        a_bank_ctrl = gl_svc.create_account(
            db,
            GlAccountCreate(
                code="10100",
                name="Cash at Bank (Control)",
                account_type=AccountType.POSTING,
                income_balance=IncomeBalance.BALANCE_SHEET,
                account_category=AccountCategory.ASSETS,
                direct_posting=False,
                reconciliation_account=True,
            ),
        )
        a_ar_ctrl = gl_svc.create_account(
            db,
            GlAccountCreate(
                code="11200",
                name="Accounts Receivable (Control)",
                account_type=AccountType.POSTING,
                income_balance=IncomeBalance.BALANCE_SHEET,
                account_category=AccountCategory.ASSETS,
                direct_posting=False,
                reconciliation_account=True,
            ),
        )
        a_vat_in = gl_svc.create_account(
            db,
            GlAccountCreate(
                code="11600",
                name="Input VAT Receivable",
                account_type=AccountType.POSTING,
                income_balance=IncomeBalance.BALANCE_SHEET,
                account_category=AccountCategory.ASSETS,
                direct_posting=False,
            ),
        )
        a_vat_out = gl_svc.create_account(
            db,
            GlAccountCreate(
                code="21600",
                name="Output VAT Payable",
                account_type=AccountType.POSTING,
                income_balance=IncomeBalance.BALANCE_SHEET,
                account_category=AccountCategory.LIABILITIES,
                direct_posting=False,
            ),
        )
        a_eq = gl_svc.create_account(
            db,
            GlAccountCreate(
                code="30100",
                name="Share Capital",
                account_type=AccountType.POSTING,
                income_balance=IncomeBalance.BALANCE_SHEET,
                account_category=AccountCategory.EQUITY,
            ),
        )
        a_rev = gl_svc.create_account(
            db,
            GlAccountCreate(
                code="40100",
                name="Product Sales Revenue",
                account_type=AccountType.POSTING,
                income_balance=IncomeBalance.INCOME_STATEMENT,
                account_category=AccountCategory.INCOME,
            ),
        )
        a_rent = gl_svc.create_account(
            db,
            GlAccountCreate(
                code="62100",
                name="Office Rent & Utilities",
                account_type=AccountType.POSTING,
                income_balance=IncomeBalance.INCOME_STATEMENT,
                account_category=AccountCategory.EXPENSE,
            ),
        )

        bank_svc.upsert_posting_group(
            db, BankPostingGroupUpsert(code="BANK-USD", name="USD Bank Group", gl_account_id=a_bank_ctrl.id)
        )
        bank_svc.create_bank_account(
            db,
            BankAccountCreate(
                code="ABA-USD",
                name="ABA USD Operating",
                bank_name="ABA Bank",
                account_no="001-234-567",
                posting_group_code="BANK-USD",
            ),
        )

        ar_svc.upsert_posting_group(
            db,
            CustomerPostingGroupUpsert(
                code="AR-DOM",
                name="Domestic Customers",
                receivables_account_id=a_ar_ctrl.id,
                sales_revenue_account_id=a_rev.id,
            ),
        )
        ar_svc.create_customer(
            db,
            CustomerCreate(
                code="CUST-001",
                name="Mekong Trading Co., Ltd.",
                customer_posting_group_code="AR-DOM",
            ),
        )

        tax_svc.upsert_bus_group(db, TaxGroupUpsert(code="DOMESTIC", description="Domestic Counterparty"))
        tax_svc.upsert_prod_group(db, TaxGroupUpsert(code="STD10", description="Standard Rated 10%"))
        tax_svc.create_tax_type(
            db,
            TaxTypeCreate(
                code="VAT10",
                description="Standard VAT 10%",
                kind=TaxTypeKind.VAT,
                amount_type=TaxAmountType.PERCENT,
                rate_pct=Decimal("10"),
                calc_type=TaxCalcType.NORMAL,
                allocations=[
                    TaxTypeAllocationIn(
                        line_no=1,
                        direction=AllocationDirection.PURCHASE,
                        pct=Decimal("100"),
                        account_source=AccountSource.FIXED,
                        gl_account_id=a_vat_in.id,
                    ),
                    TaxTypeAllocationIn(
                        line_no=2,
                        direction=AllocationDirection.SALES,
                        pct=Decimal("100"),
                        account_source=AccountSource.FIXED,
                        gl_account_id=a_vat_out.id,
                    ),
                ],
            ),
        )
        tax_svc.upsert_posting_setup(
            db,
            VatPostingSetupUpsert(
                bus_group_code="DOMESTIC",
                prod_group_code="STD10",
                description="Standard VAT 10%",
                vat_identifier="VAT10",
                taxes=[VatPostingSetupTaxIn(seq=1, tax_type_code="VAT10")],
            ),
        )

        d_dept = dim_svc.create_dimension(db, DimensionCreate(code="DEPT", name="Department"))
        dim_svc.create_dimension_value(db, d_dept.id, DimensionValueCreate(code="SALES", name="Sales & Distribution"))

        d_proj = dim_svc.create_dimension(db, DimensionCreate(code="PROJ", name="Project"))
        dim_svc.create_dimension_value(db, d_proj.id, DimensionValueCreate(code="PP-HQ", name="Phnom Penh HQ"))

        ccy_svc.upsert_currency(
            db, CurrencyUpsert(code="USD", name="US Dollar", rounding_precision=Decimal("0.01"))
        )
        ccy_svc.upsert_currency(
            db, CurrencyUpsert(code="KHR", name="Cambodian Riel", rounding_precision=Decimal("1"))
        )
        ccy_svc.upsert_exchange_rate(
            db,
            ExchangeRateUpsert(
                from_currency="KHR",
                to_currency="USD",
                rate_type="M",
                effective_date=date(2026, 1, 1),
                rate=Decimal("1"),
                ratio_from=4050,
                ratio_to=1,
            ),
        )

        # Sample vouchers: simple 2-line capital deposit + 2 customer invoices + rich composite settlement
        jnl_svc.create_voucher(
            db,
            CompositeJournalCreate(
                voucher_no="INIT-001",
                posting_date=date(2026, 12, 1),
                description="Initial share capital deposit into ABA USD operating account",
                lines=[
                    CompositeJournalLineCreate(
                        account_type=JournalAccountType.BANK_ACCOUNT,
                        subledger_code="ABA-USD",
                        description="Shareholder capital wire transfer",
                        amount=Decimal("50000.00"),
                    ),
                    CompositeJournalLineCreate(
                        account_type=JournalAccountType.GL_ACCOUNT,
                        gl_account_id=a_eq.id,
                        description="Issued paid-in share capital",
                        amount=Decimal("-50000.00"),
                    ),
                ],
            ),
            user_id="owner",
        )
        jnl_svc.post_voucher(db, "INIT-001", CompositeJournalPostIn(posting_date=date(2026, 12, 1)), user_id="owner")

        for doc_no, dt, desc, amt in [
            ("INV-1001", date(2026, 12, 5), "December batch #1 equipment supply", Decimal("12000.00")),
            ("INV-1002", date(2026, 12, 12), "December batch #2 consumables", Decimal("6500.00")),
        ]:
            jnl_svc.create_voucher(
                db,
                CompositeJournalCreate(
                    voucher_no=doc_no,
                    posting_date=dt,
                    description=desc,
                    lines=[
                        CompositeJournalLineCreate(
                            account_type=JournalAccountType.CUSTOMER,
                            subledger_code="CUST-001",
                            subledger_doc_type="invoice",
                            description=desc,
                            amount=amt,
                        ),
                        CompositeJournalLineCreate(
                            account_type=JournalAccountType.GL_ACCOUNT,
                            gl_account_id=a_rev.id,
                            description=desc,
                            amount=-amt,
                        ),
                    ],
                ),
                user_id="owner",
            )
            jnl_svc.post_voucher(db, doc_no, CompositeJournalPostIn(posting_date=dt), user_id="owner")

        jnl_svc.create_voucher(
            db,
            CompositeJournalCreate(
                voucher_no="JE-2026-205",
                posting_date=date(2026, 12, 20),
                document_date=date(2026, 12, 20),
                external_document_no="ABA-REF-9921",
                description="Customer settlement net of office rent offset (VAT & KHR FX)",
                lines=[
                    CompositeJournalLineCreate(
                        account_type=JournalAccountType.BANK_ACCOUNT,
                        subledger_code="ABA-USD",
                        description="Net wire settlement received into ABA USD",
                        amount=Decimal("17400.00"),
                    ),
                    CompositeJournalLineCreate(
                        account_type=JournalAccountType.GL_ACCOUNT,
                        gl_account_id=a_rent.id,
                        description="December office rent paid in KHR (10% VAT incl.)",
                        amount=Decimal("1100.00"),
                        source_currency_code="KHR",
                        source_amount=Decimal("4455000.00"),
                        vat_direction="purchase",
                        vat_bus_group_code="DOMESTIC",
                        vat_prod_group_code="STD10",
                        prices_include_vat=True,
                        dimensions={"DEPT": "SALES", "PROJ": "PP-HQ"},
                    ),
                    CompositeJournalLineCreate(
                        account_type=JournalAccountType.CUSTOMER,
                        subledger_code="CUST-001",
                        subledger_doc_type="receipt",
                        applies_to_doc_no="INV-1001",
                        description="Customer receipt applied to INV-1001",
                        amount=Decimal("-12000.00"),
                    ),
                    CompositeJournalLineCreate(
                        account_type=JournalAccountType.CUSTOMER,
                        subledger_code="CUST-001",
                        subledger_doc_type="receipt",
                        applies_to_doc_no="INV-1002",
                        description="Customer receipt applied to INV-1002",
                        amount=Decimal("-6500.00"),
                    ),
                ],
            ),
            user_id="owner",
        )
        jnl_svc.post_voucher(db, "JE-2026-205", CompositeJournalPostIn(posting_date=date(2026, 12, 20)), user_id="owner")
        db.commit()
        print("Seeded DEFAULT book successfully (INIT-001, INV-1001, INV-1002, JE-2026-205).")


if __name__ == "__main__":
    main()
