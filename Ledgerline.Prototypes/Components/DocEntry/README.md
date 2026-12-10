# DocEntry

Shared components for entering and showing a document card (sales / purchase invoice, orders, vouchers, bank documents, inventory documents). They were moved out of `Components/Shared` without renaming; namespace `Ledgerline.Prototypes.Components.DocEntry`, imported for every page by `Components/_Imports.razor`.

The reference page for document entry is `Pages/Trade/InvoicesPage.razor`.

Components that stay in `Shared`: lists / tables (`DataTable`, `ListViews`, `DateRangeFilter`, `FilterButton`, `ValueTable`, `GlEntryTable`, `VatEntryTable`), reports / drill (`AnalysisMode`, `DrillBar`, `DocNav*`), shell and helpers (`LangSwitch`, `ActionBar`, `UiBook`, `UiAuth`, `UiLang`, `PageMap`, `DateInput`, `CardParts`, ...), setup-only (`KindSelect`, `StatusSwitch`, `LookupBook`, `CurrencyDialog`, `RatePullDialog`, `LeaveDialog`).

## Components

"+N other pages" are non-document pages (cards of parties, items, accounts, setup, reports).

| Component | What it does | Parameters | Document pages that use it |
|---|---|---|---|
| `AccountPicker` | G/L account drop-down filtered by account kind | Value, ValueChanged, Label, Disabled, Kind | BankPayment, GlVouchers, NoteDocs, PhysCounts, +7 other pages |
| `AddressSection` | Ship-to / bill-to / contact / location block of a trade document | Sales, Inline, Contact, Location, ShipTo, BillTo, ReadOnly, Disabled (+ changed callbacks) | Invoices, NoteDocs, Orders, ReturnOrders, +1 other pages |
| `AutoSave` | Decides when a draft is saved (Edited, EditedNow, Flush, UseUrl) and shows Saving / Saved / failed | Save, AfterSave, DelayMs | Applications, BankPayment, BankTransfer, GlVouchers, InvDocs, Invoices, NoteDocs, Orders, PhysCounts, ReturnOrders, Transfers, +1 other pages |
| `Card` | Read-only card shell (title, FastTabs, FactBox) | Title, ChildContent, FactBox, FactBoxes | +1 other pages |
| `CardFactBox` | One FactBox (titled box) in the right pane of a card | Title, Tip, ChildContent | (CardPage), +6 other pages |
| `CardPage` | Card page shell: title bar with actions, FastTabs on the left, FactBox pane on the right | Title, ChildContent, FactBoxes, Actions | Applications, BankPayment, BankTransfer, GlVouchers, InvDocs, Invoices, NoteDocs, Orders, PhysCounts, ReturnOrders, Transfers, +8 other pages |
| `ChainTable` | Reversal / correction chain list | Steps | Applications, (CorrectionBanner), (PostedDocActions) |
| `ChargeAssignDialog` | Dialog to assign an item charge to receipts / shipments | Visible, Charge, Qty, Method, AssignTo, Assigns, Methods, Docs, Entries, OnDone | Invoices, NoteDocs |
| `CorrectionBanner` | Banner on a correction draft naming the document it corrects; chain mode in confirmations | DraftNo, Chain | BankPayment, BankTransfer, GlVouchers, InvDocs, Invoices, NoteDocs, Transfers |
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
