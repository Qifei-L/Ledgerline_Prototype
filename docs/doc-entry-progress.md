# Doc entry (branch `doc-entry`)

Goal: the invoice page's entry design (FastTab header, `DocLines` inline row editing with an automatic empty row, `DocFooter` notes + totals, forced posting preview, AutoSave) applied to the other entry documents. Components live in `Ledgerline.Prototypes/Components/DocEntry/` (README there: component table, "How the line table works", per-document status).

## Done

- 26 document-entry components moved from `Components/Shared` to `Components/DocEntry` (namespace imported in `_Imports.razor`).
- Extracted from `InvoicesPage.razor`: `DocLines<TLine>` + `DocColumn<TLine>`, `DocFooter`, `DocTotals`, `PostPreviewDialog`, `CopyDocDialog<TDoc>`. Prerendered HTML of the invoice pages (sales / purchase, new / draft / posted, en and zh) is identical to before except generated ids and whitespace between sibling cells.
- Converted: OrdersPage, ReturnOrdersPage, NoteDocs (one commit each).

## Per document

| Document | State | Preview | UI post compared |
|---|---|---|---|
| OrdersPage | converted | own dialogs | yes (REST) |
| ReturnOrdersPage | converted | own dialogs | no (refused identically) |
| NoteDocs | converted | own confirmation | debit memo yes |
| GlVouchers | converted | own confirmation (no preview call) | yes |
| BankPaymentDocs (receipts, payments) | converted | PostPreviewDialog, `PaymentPostPreview.View` | yes, both |
| BankTransferDocs | converted, no lines | PostPreviewDialog, `TransferDocPostPreview` | yes |
| InvDocsPage (receipt, shipment) | converted | own confirmation (no preview call) | yes, both |
| TransfersPage | converted | own confirmation (no preview call) | yes, one-step only |
| PhysCountsPage | partly (generated lines, no DocLines) | own confirmation | yes |
| ApplicationDocs | partly (tick panels, no DocLines) | PostPreviewDialog, `ApplicationDocPostPreview` | yes, by ledger effect (no REST draft exists) |

Screenshots: `D:epos\Ledgerline_Prototype-i18n-harness\docentry\shots\<doc>-en.png`.

## Application layer additions (pure mapping, no new posting logic)

- `BankDocsApp.PaymentPostPreview.View` (`PostPreviewView.Of(gl, p)`), `BankDocsApp.TransferDocPostPreview` (+ private `TransferDryRun`), `FinanceApp.ApplicationDocPostPreview`.

## Kept on purpose

- No `PostPreviewDialog` where the Application layer has no preview call: vouchers, orders, return orders, memos, inventory documents, stock transfers, physical counts.
- Documents without free lines keep their structure (bank transfer, physical count, application document).
- Domain and Api unchanged. New zh entries: "Entry lines ({0})", "Overage {0} lines" (same Chinese as before).

## Next step

Drive the two-step stock transfer (Ship, then Receive) and a posted-correction run through the UI; then decide whether physical count and application lines should get a `DocLines` variant with fixed rows.

## Checks used

- HTML snapshots: start the built host, create sales / purchase drafts and posted invoices through REST, fetch the pages in en and zh, normalise ids, compare whitespace-insensitively.
- UI-driven: Playwright signs in with the seeded demo admin, picks party / warehouse, picks an item in the first row, edits the quantity, waits for the auto-save, then compares the saved document with one created through REST with the same inputs (header addresses are filled by the page from the party card, so those fields are ignored), and posts through the page dialog and through REST and compares the results.
