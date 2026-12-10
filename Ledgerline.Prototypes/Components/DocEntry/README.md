# DocEntry

Shared components for entering and showing a document card (sales / purchase invoice, orders, vouchers, bank documents, inventory documents). They were moved out of `Components/Shared` without renaming; namespace `Ledgerline.Prototypes.Components.DocEntry`, imported for every page by `Components/_Imports.razor`.

The reference page for document entry is `Pages/Trade/InvoicesPage.razor`.

Components that stay in `Shared`: lists / tables (`DataTable`, `ListViews`, `DateRangeFilter`, `FilterButton`, `ValueTable`, `GlEntryTable`, `VatEntryTable`), reports / drill (`AnalysisMode`, `DrillBar`, `DocNav*`), shell and helpers (`LangSwitch`, `ActionBar`, `UiBook`, `UiAuth`, `UiLang`, `PageMap`, `DateInput`, `CardParts`, ...), setup-only (`KindSelect`, `StatusSwitch`, `LookupBook`, `CurrencyDialog`, `RatePullDialog`, `LeaveDialog`).

## Components

"+N other pages" are non-document pages (cards of parties, items, accounts, setup, reports).

| Component | What it does | Parameters | Document pages that use it |
|---|---|---|---|
| `AccountPicker` | G/L account drop-down filtered by account kind | Value, ValueChanged, Label, Disabled, Kind, Variant | BankPayment, GlVouchers, NoteDocs, PhysCounts, +7 other pages |
| `AddressSection` | Ship-to / bill-to / contact / location block of a trade document | Sales, Inline, Contact, Location, ShipTo, BillTo, ReadOnly, Disabled (+ changed callbacks) | Invoices, NoteDocs, Orders, ReturnOrders, +1 other pages |
| `AutoSave` | Decides when a draft is saved (Edited, EditedNow, Flush, UseUrl) and shows Saving / Saved / failed | Save, AfterSave, DelayMs | Applications, BankPayment, BankTransfer, GlVouchers, InvDocs, Invoices, NoteDocs, Orders, PhysCounts, ReturnOrders, Transfers, +1 other pages |
| `Card` | Read-only card shell (title, FastTabs, FactBox) | Title, ChildContent, FactBox, FactBoxes | +1 other pages |
| `CardFactBox` | One FactBox (titled box) in the right pane of a card | Title, Tip, ChildContent | (CardPage), +6 other pages |
| `CardPage` | Card page shell: title bar with actions, FastTabs on the left, FactBox pane on the right | Title, ChildContent, FactBoxes, Actions | Applications, BankPayment, BankTransfer, GlVouchers, InvDocs, Invoices, NoteDocs, Orders, PhysCounts, ReturnOrders, Transfers, +8 other pages |
| `ChainTable` | Reversal / correction chain list | Steps | Applications, (CorrectionBanner), (PostedDocActions) |
| `ChargeAssignDialog` | Dialog to assign an item charge to receipts / shipments | Visible, Charge, Qty, Method, AssignTo, Assigns, Methods, Docs, Entries, OnDone | Invoices, NoteDocs |
| `CorrectionBanner` | Banner on a correction draft naming the document it corrects; chain mode in confirmations | DraftNo, Chain | BankPayment, BankTransfer, GlVouchers, InvDocs, Invoices, NoteDocs, Transfers |
| `DocLines<TLine>` (+ `DocColumn<TLine>`) | The line table with inline row editing, an automatically appended empty row and a rebuild of the table when the row count or the column set changes | `Lines`, `Columns` (list of `DocColumn`: `Header`, `HeaderClass`, `CellClass`, `Visible`, `Display`, `Edit`), `IsTyped`, `NewLine`, `LayoutKey`, `Appended`, `NarrowText` | Invoices |
| `DocFooter` | (`HideNotes` leaves the notes box out) Notes (editable draft / read-only posted) on the left, totals as child content on the right (`ll-doc-foot`) | `Notes`, `NotesChanged`, `ReadOnly`, `HideNotes`, `Label`, `ChildContent` | Invoices, all converted documents |
| `PostPreviewDialog` | The forced posting preview: date, party, line count and totals, parallel-currency totals, correction chain, error or the entries to be written; Post / Cancel | `Visible`, `Title`, `Date`, `PartyLabel`, `Party`, `LineCount`, `Totals`, `LineNet`, `ParallelRates`, `DraftNo`, `Preview`, `ThenNew`, `OnPost`, `ChildContent` (extra text before the entries) | Invoices, BankPayment, BankTransfer, Applications |
| `CopyDocDialog<TDoc>` | Copy-document dialog: search box over earlier documents, Copy button | `Visible`, `Docs`, `Text`, `Label`, `Hint`, `OnCopy` | Invoices |
| `DocTotals` | Vertical totals block inside `DocFooter`: line amount, extra rows, tax rows, total incl. tax (local currency too); `LineOnly` for documents without trial totals | `Totals`, `LineNet`, `Included`, `Currency`, `LineOnly`, `Extra` | Invoices, Orders, ReturnOrders |
| `DateField` | Date input with typed and picker entry | Value, ValueChanged, Label, Required, Disabled, Width | Applications, BankPayment, BankTransfer, (DeferralDialog), GlVouchers, InvDocs, Invoices, NoteDocs, Orders, PhysCounts, (PostedDocActions), ReturnOrders, Transfers, +14 other pages |
| `DeferralDialog` | Dialog to set the deferral template and period of a line | Visible, What, Template, Start, Periods, PostingDate, Amount, Currency, ReadOnly, OnDone | BankPayment, Invoices |
| `DimPicker` | One dimension value (department etc.) drop-down | Value, ValueChanged, Dimension, Label, Placeholder, Disabled, Variant | GlVouchers, InvDocs, NoteDocs, Orders, PhysCounts, ReturnOrders, Transfers, +2 other pages |
| `DimsPicker` | Department + project pair picker for a line | Dept, Project, ValueChanged, Label, Placeholder, Disabled, Variant | Invoices |
| `DocAttachments` | Attachments button and dialog of a document (file center) | No, EnsureNo | Applications, BankPayment, BankTransfer, GlVouchers, InvDocs, Invoices, NoteDocs, Orders, PhysCounts, ReturnOrders, Transfers, +2 other pages |
| `EntryTabs` | Entries of one document per ledger table, one tab per table (posted, or posting preview) | Entries, Date, OpenLinks, PageKey | Invoices, +1 other pages |
| `FactRow` | One label/value row of a FactBox | Label, Value, Value2, ChildContent, Strong, Head | +6 other pages |
| `FastTab` | Collapsible section of a card (MudExpansionPanel); fields flow in two columns; collapsed header shows the promoted fields | Title, Tip, Expanded, Wide, ChildContent | (AddressSection), Applications, BankPayment, BankTransfer, (CardPage), InvDocs, Invoices, NoteDocs, Orders, PhysCounts, ReturnOrders, Transfers, +9 other pages |
| `Field` | Label/value pair inside a FastTab, with importance (promoted / additional) and summary text | Label, Value, ChildContent, Importance, Summary, Tip, ValueTip, Numeric, Indent, Strong | (AddressSection), Applications, BankPayment, BankTransfer, (FastTab), InvDocs, Invoices, NoteDocs, Orders, (ParallelRateFields), PhysCounts, ReturnOrders, Transfers, +8 other pages |
| `ItemPicker` | Item drop-down | Value, ValueChanged, Label, Required, Disabled, Where | InvDocs, NoteDocs, Orders, ReturnOrders, Transfers, +4 other pages |
| `LinePicker` | Line "what" picker: item, account, charge or full-tax per line type | Kind, Item, Account, Charge, Charges, FullTaxes, FullTax, Only, Where, Disabled, ValueChanged | Invoices |
| `ParallelRateFields` | Parallel-currency rate inputs and the document totals in them | Date, DocumentDate, Values, ValuesChanged, Totals, Disabled, ReadOnly | Invoices, NoteDocs |
| `PersonPicker` | Salesperson / purchaser drop-down | Value, ValueChanged, Label, Disabled | Invoices, NoteDocs, Orders, ReturnOrders |
| `PostedDocActions` | Reverse / Correct buttons and state of a posted document | OnChanged | Applications, Orders, +1 other pages |
| `PreviewPanel` | Side panel listing the entries a posting would write (no posting) | Preview, OnClose | Applications, (PostedDocActions), +4 other pages |
| `RateField` | Exchange-rate input that pulls the rate for a currency and date | Currency, Date, Value, ValueChanged, Disabled | BankPayment, Invoices, NoteDocs, Orders, ReturnOrders |
| `TotalsLine` | One-line totals of a document (excl. tax, tax, total, local currency) | Totals, LineNet, Included | Invoices, Orders |

## How the line table works (`DocLines`)

The page owns the line list and every state field; `DocLines` owns only the table mechanics. The page declares its columns (`DocColumn<TLine>`) with the cell contents as `RenderFragment<TLine>` methods, so the markup of every cell is the page's own.

| User action | What happens | Who calls what |
|---|---|---|
| Click a row | `MudTable` (`EditTrigger.RowClick`) turns the row into its `Edit` cells; the row is remembered in `DocLines._editing` through `RowEditPreview`. Clicking another row switches over (`CanCancelEdit=false`, nothing is reverted, because every input has already written to the line object). | `MudTable` -> `DocLines` |
| Type in a number box (quantity, price, discount, tax base, amount) | the line object is written; `AutoSave.Edited()` (saves about a second after typing stops) | page lambda in the column's `Edit` fragment |
| Pick a drop-down / picker, change type, tax, dimension, deferral, description, lot, notes, header field | the line object is written; `AutoSave.EditedNow()` (saves at once) | page lambda / `Pick*` / `SetKind` methods |
| Leave a field | `@onfocusout` on the div around `DocLines` and `DocFooter` calls `AutoSave.Flush()` | page |
| Remove a line (x) | `RemoveLine` then `EditedNow()`; the x is shown only when `IsTyped(line)` | page |
| Something is typed on the last row | after the next render `DocLines.OnAfterRender` sees `IsTyped(last)` and appends `NewLine(last)` (same type as the previous row), then `Appended` (page `StateHasChanged`). This was `OnAfterRender` of the invoice page before. | `DocLines` -> page |
| The row count or `LayoutKey()` (which optional columns exist: quantity block = 1, tax base = 2, lot / serial = 4) differs from what the table was built with, and a row is being edited | `@key` is changed so `MudTable` is rebuilt (it does not redraw while a row is edited), and in the next `OnAfterRender` the edited row is put back into editing with `SetEditingItem`. | `DocLines` |
| Screen narrower than 960px | the table is hidden by css (`ll-line-narrow`) and the notice (`NarrowText`) is shown. | css |

`DocLines` re-renders whenever its page does (the `Columns` list is new on every render), so `OnAfterRender` runs on the same occasions as the page's own did before the extraction.

## Documents

Status of the entry design (header in FastTabs, `DocLines`, `DocFooter`, `PostPreviewDialog`) per document page. Filled in as each page is converted.

| Document | Converted | Kept as it was and why |
|---|---|---|
| Sales / purchase invoice (`Pages/Trade/InvoicesPage.razor`) | reference (components extracted from it) | - |
| Sales / purchase order (`Pages/Trade/OrdersPage.razor`) | yes | Header FastTabs, all fields, the Receive / Ship / Invoice / Prepayment dialogs (they are quantity dialogs, not posting confirmations; no preview call exists for orders in the Application layer, so no `PostPreviewDialog`), posted-lines `DataTable`. Notes field moved from the General tab to the footer; the horizontal totals strip became `DocTotals`; the "Add a line" button is gone (empty row is appended automatically). Functional check: UI-saved draft and UI "Ship and invoice" posting equal the same document made through REST. |
| Sales / purchase return order (`Pages/Trade/ReturnOrdersPage.razor`) | yes | Header FastTabs and all fields, the original-invoice line copy dialog (button moved next to the lines heading), the Return receipt / shipment and credit memo dialogs and their posting calls, read-only grid of non-editable orders. No `PostPreviewDialog` (no preview call for these actions). Notes moved to the footer; the strip with the line amount became `DocTotals LineOnly` (no trial totals exist for return orders). Functional check: UI-saved draft equals REST (both sides); the receipt / shipment post is refused identically by UI and REST in the demo setup (exact cost reversal requires an original invoice), so a successful post was not compared. |
| Credit / debit memos (`Pages/Trade/NoteDocs.razor`) | yes | Header FastTabs and all fields, the original-invoice copy dialog, the charge-assignment dialog, the posting confirmation (its own `_confirm` dialog built from `NoteTotalsView`; the Application layer has no `PostPreviewView` call for memos, so no `PostPreviewDialog`), read-only `DataTable` of posted lines. Notes moved to the footer; the horizontal totals strip became a page-local vertical block `NoteTotals` (the totals type is `NoteTotalsView`, not `DocTotalsView`, so `DocTotals` is not used). Functional check: UI-saved draft equals REST for debit note (sales) and credit memo (sales, purchase); posting through the page equals REST posting for the sales debit memo; credit memo item lines are refused identically by UI and REST (exact cost reversal in the demo setup). |
| Journal voucher (`Pages/Gl/GlVouchers.razor`) | yes | `DocLines` (account / bank toggle, dimensions, debit, credit), `DocFooter HideNotes` with a page-local debit / credit / balance block. Own confirmation dialog kept: the Application layer has no voucher preview call. Posted lines stay a read-only grid. UI draft and UI post equal REST. Screenshot `docentry/shots/glvouchers-en.png`. |
| Bank receipt / payment (`Pages/Finance/BankPaymentDocs.razor`) | yes | `DocLines` (type, party / account, description, dimensions, amount), `DocFooter HideNotes` total, `PostPreviewDialog` fed by `PaymentPostPreview.View`, applied-entries table in its child content; apply and deferral dialogs unchanged. UI draft and UI post equal REST (receipts and payments). Screenshots `shots/bankpayment-en.png`, `shots/bankreceipt-en.png`. |
| Bank transfer (`Pages/Finance/BankTransferDocs.razor`) | yes, no line table | One from / to pair, so no lines: General and More FastTabs in label-left rows, `PostPreviewDialog` through `TransferDocPostPreview`. UI draft and UI post equal REST. Screenshot `shots/banktransfer-en.png`. |
| Inventory receipt / shipment (`Pages/Items/InvDocsPage.razor`) | yes | `DocLines` (item, lot / serial, due date, stock, quantity, cost, estimated amount, dimensions), `DocFooter HideNotes` quantity and amount. Own confirmation kept (no preview call for inventory documents). UI draft and UI post equal REST for both kinds. Screenshots `shots/invreceipt-en.png`, `shots/invshipment-en.png`. |
| Stock transfer (`Pages/Items/TransfersPage.razor`) | yes | `DocLines`, `DocFooter HideNotes` total quantity, own confirmation kept (no preview call); receive dialog untouched. UI draft and UI post (one-step transfer) equal REST; the two-step Ship / Receive path was not driven. Screenshot `shots/transfer-en.png`. |
| Physical count (`Pages/Items/PhysCountsPage.razor`) | partly | Count lines are generated by "New count" and only the counted quantity is typed, so no `DocLines` / empty row: the existing `DataTable` stays. Balancing-account tab in label-left rows with `DimsPicker`, `DocFooter` with shortage / overage. Own confirmation kept (no preview call). Counted quantities and post equal REST. Screenshot `shots/physcount-en.png`. |
| Application document (`Pages/Finance/ApplicationDocs.razor`) | partly | Ticking open entries in two panels, no free lines: panels stay, header rows `ll-rows`, `PostPreviewDialog` through `ApplicationDocPostPreview` (replaces the old summary + side panel button). Panel tables scroll sideways instead of clipping. No REST draft exists for application documents, so the UI post was compared by ledger effect (remaining amounts of the entries) with `POST /api/applications`: equal. Screenshot `shots/application-en.png`. |

Screenshots are in `D:epos\Ledgerline_Prototype-i18n-harness\docentry\shots\` (outside the repo).

Column width classes (`ll-lc-*` in `wwwroot/app.css`, three tiers): `no`, `kind`, `lot`, `date`, `stock`, `est`, `onh`, `rqty` were added; the English label column of `ll-rows` forms is 160px. Checked at 1280 and 1440, en and zh, on 16 document cards: no clipped header or label.
