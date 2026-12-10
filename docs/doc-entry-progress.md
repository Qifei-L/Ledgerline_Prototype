# Doc entry (branch `doc-entry`)

Goal: the invoice page's entry design (FastTab header, `DocLines` inline row editing with an automatic empty row, `DocFooter` notes + totals, forced posting preview, AutoSave) applied to the other entry documents. Components live in `Ledgerline.Prototypes/Components/DocEntry/` (README there: component table, "How the line table works", per-document status).

## Done

- 26 document-entry components moved from `Components/Shared` to `Components/DocEntry` (namespace imported in `_Imports.razor`).
- Extracted from `InvoicesPage.razor`: `DocLines<TLine>` + `DocColumn<TLine>`, `DocFooter`, `DocTotals`, `PostPreviewDialog`, `CopyDocDialog<TDoc>`. Prerendered HTML of the invoice pages (sales / purchase, new / draft / posted, en and zh) is identical to before except generated ids and whitespace between sibling cells.
- Converted: OrdersPage, ReturnOrdersPage, NoteDocs (one commit each).

## Per document

| Document | State |
|---|---|
| OrdersPage | converted, UI-saved draft and UI posting equal REST |
| ReturnOrdersPage | converted, UI-saved draft equal REST (post refused identically, see README) |
| NoteDocs | converted, UI draft equal REST; sales debit memo posting equal REST |
| GlVouchers, BankPaymentDocs, BankTransferDocs, InvDocsPage, TransfersPage, PhysCountsPage, ApplicationDocs | not started |

## Kept on purpose

- `PostPreviewDialog` is only usable where the Application layer returns a `PostPreviewView` (today only `TradeApp.InvoiceDraftPreview`). Orders, return orders and memos keep their own action / confirmation dialogs. Bank documents have `PostingPreview` results (`BankDocsApp.PaymentDocPreview`, `TransferDocPreview`), a different type shown by `PreviewPanel`; converting that to `PostPreviewView` needs `PostPreviewView.Of(gl, p)` which lives in the Application layer: not done (no new preview logic).
- No part of Domain / Application / Api changed. One new zh.json entry (default narrow-screen notice of `DocLines`).

## Next step

Convert `GlVouchers.razor` (own copy of the pattern: columns in a `LineCols(...)` method, one `RenderFragment` method per cell, `IsTyped` / `NewLine` / `LayoutKey`, `DocFooter` with the notes field moved out of the header, then drop the "Add a line" button). Then BankPaymentDocs, BankTransferDocs, InvDocsPage, TransfersPage, PhysCountsPage, ApplicationDocs. After each: build, `bash i18n/verify.sh`, `python i18n/pagecheck.py alt`, a UI-driven check (Playwright, headless Chrome) that the saved draft equals the same document created through REST, one commit.

## Checks used

- HTML snapshots: start the built host, create sales / purchase drafts and posted invoices through REST, fetch the pages in en and zh, normalise ids, compare whitespace-insensitively.
- UI-driven: Playwright signs in with the seeded demo admin, picks party / warehouse, picks an item in the first row, edits the quantity, waits for the auto-save, then compares the saved document with one created through REST with the same inputs (header addresses are filled by the page from the party card, so those fields are ignored), and posts through the page dialog and through REST and compares the results.
