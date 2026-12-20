# Ledgerline (Python Backend + V4 Fluent UI v9 Frontend)

## 1. Quick Start

### Backend (`Python 3.11+` / `FastAPI` / `SQLAlchemy 2.0` / `Pydantic v2`)
```bash
cd backend
python3 -m venv .venv
source .venv/bin/activate
pip install -e ".[dev]"

# Optional: seed Chart of Accounts, Bank, Customer, 10% VAT, Dimensions, KHR FX & sample vouchers
DATABASE_URL="sqlite:///./ledgerline_dev.db" python3 -m scripts.seed_demo

# Run API server (native /api/v1/* only)
LEDGERLINE_ENABLE_COMPAT_V1=0 DATABASE_URL="sqlite:///./ledgerline_dev.db" \
  uvicorn app.main:app --host 127.0.0.1 --port 8000 --reload
```

### Frontend (`React 19` / `TypeScript` / `Vite` / `Fluent UI v9`)
```bash
cd frontend
npm install
npm run dev
```

Open V4 directly in your browser:
- **G/L Entries (`ListTemplate`)**: `http://127.0.0.1:5173/v4/b/DEFAULT/entries`
- **New Journal Entry (`DocumentTemplate` + Scheme A Dual Popups)**: `http://127.0.0.1:5173/v4/b/DEFAULT/vouchers/new`
- **Read-Only Journal Entry Document (`InspectionTemplate`, Manager.io style)**:
  - Simple 2-line voucher: `http://127.0.0.1:5173/v4/b/DEFAULT/vouchers/INIT-001`
  - Composite voucher (VAT + FX + Dimensions + AR Applies-to): `http://127.0.0.1:5173/v4/b/DEFAULT/vouchers/JE-2026-205`
- **Chart of Accounts (`ListTemplate`)**: `http://127.0.0.1:5173/v4/b/DEFAULT/accounts`
- **Financial Reports (`ReportTemplate`)**:
  - `http://127.0.0.1:5173/v4/b/DEFAULT/reports/income-statement`
  - `http://127.0.0.1:5173/v4/b/DEFAULT/reports/balance-sheet`
  - `http://127.0.0.1:5173/v4/b/DEFAULT/reports/trial-balance`

## 2. V4 Directory Map (`frontend/src/v4/`)
- `V4Shell.tsx` & `v4Theme.ts` — Flat `#FFFFFF` zero-card workspace shell with `#F8FAFC` sidebar
- `api.ts` — 100% native `/api/v1/*` typed client
- `templates/`
  - `ListTemplate.tsx` — Search, filter tabs, flat table, row drill-down
  - `DocumentTemplate.tsx` — Fast voucher authoring container + balanced footer bar
  - `InspectionTemplate.tsx` — Manager.io-style monochrome printable accounting document sheet
  - `ReportTemplate.tsx` — Financial statement layout with parameters & summary strip
  - `PopupTemplate.tsx` — Unified modal dialog shell (tabs, search bar, body, balanced footer)
- `components/`
  - `AccountFieldPopup.tsx` — Left prefix icon popup (5 subledger tabs, multi-select batch insertion & open-invoice reconciliation)
  - `LineAttributesPopup.tsx` — Right micro-icon popup (`Tax (VAT)` split preview, `Dimensions`, `Currency (FX)` conversion)
  - `PostingPreviewPopup.tsx` — 6-tab pre-posting simulation (`G/L`, `Tax (VAT)`, `Bank`, `Receivables`, `Payables`, `Fixed Assets`)
- `pages/`
  - `VoucherEntryPage.tsx`, `VoucherInspectionPage.tsx`, `EntriesListPage.tsx`, `AccountsListPage.tsx`, `ReportsPage.tsx`

## 3. Architecture Tests & `# FIXME` Notes
Run DAG boundary checks from `backend/`:
```bash
pytest tests/test_architecture_boundaries.py
```
Search `# FIXME` across `backend/app/modules/` for annotated backend convergence items:
1. `app/modules/tax/router.py` & `posting.py`: Standalone L3 tax posting endpoints marked for convergence into L5 `purchases`/`sales` and `journals`.
2. `app/modules/journals/models.py`: `CompositeJournalHeader.batch_code` and `auto_reverse_date` / `auto_post_reversal` marked for removal from persistent voucher headers.
