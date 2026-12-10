# i18n progress (branch `i18n`)

Goal: English is the working language in code, Chinese stays available, and no Chinese remains in .cs / .razor except the resource files.

## Mechanism as built

- `L.T("English")` / `L.T("fmt {0}", args)` in `src/Ledgerline.Domain/Common/L.cs`. English is the source text and the fallback. Chinese comes from the embedded `src/Ledgerline.Domain/Resources/zh.json` (flat `{"English": "中文"}`, sorted by UTF-8 key order).
- Language is `CultureInfo.CurrentUICulture`: `zh*` gives Chinese, anything else English. `L.In(lang, f)` runs `f` under another UI culture. `L.Missing` collects zh lookups that found no entry.
- `L.Cached<T>(...)` builds a value once per (language, file, line); it replaces `static readonly` tables of display text, which became properties.
- `L.InChinese("English")` returns the Chinese of a key whatever the current language is. Used for input aliases (CSV header names, spreadsheet column names) so Chinese input files keep matching while the UI is English.
- Every project has `GlobalUsings.cs` with `global using L = Ledgerline.Domain.Common.L;`. Razor: `_Imports.razor` has `@using static Ledgerline.Domain.Common.L`, so pages write `@T("...")` (in `DataTable.razor` use `L.T`, its type parameter is called `T`).
- Request localization: `Ledgerline.Prototypes/Components/Shared/UiLang.cs`. Cookie `.AspNetCore.Culture` (`c=<process culture>|uic=en|zh`), POST `/ui/lang` sets it and redirects back, default English. `LangSwitch.razor` (top bar and login page; the Chinese button label is the escape `\u4E2D\u6587`). The UI culture flows into the Blazor circuit and the REST API. Formats (`CurrentCulture`) are unchanged.
- MudBlazor: `MudLocalizerL` reads `Ledgerline.Prototypes/Resources/mud-zh.json` (88 keys) when the language is Chinese.
- Seeding: `PlatformSeeder.EnsureSeeded` runs the seed under `L.In(Ledgerline:SeedLanguage, ...)`, default the current language. The verification harness pins `Ledgerline:SeedLanguage=zh`.
- Naming collisions with the `L` alias were removed: seeding helper `L(...)` is now `Ln(...)`, `CvLedger` `L<T>` is `AppendableOf<T>`.
- Enum and status display names come from one place per enum (existing `Text()` / `Name()` extensions returning `L.T`). Stored text is never re-translated.

## Done

| Area | State |
|---|---|
| Mechanism, switch, Mud localizer, login page | done (commit 3846f73) |
| Domain (all folders, 3 commits) | done except the skip list below and the BcMaster seed range 976-1010 |
| Application, Infrastructure, Api | done except the skip list and `Application/Seeding/**`, `Application/Bulk/Bulk.cs`, `Application/Bulk/BulkItems.cs` (seed-like demo item data) |
| zh.json | 3569 entries |

## Counter (lines with CJK characters)

| | src string literals | Prototypes literals | comments |
|---|---|---|---|
| start | 5642 | 4934 | 3640 |
| after stage 1 | 5642 | 4849 | 3640 |
| after stage 3 | 0 | 0 | 3640 |

Run `python D:/repos/Ledgerline_Prototype-i18n-harness/i18n/count.py [-v]`.

## Status

- Stages 1-3 done: no Chinese string literal remains in any .cs / .razor outside `zh.json` and `mud-zh.json`. Static assets: `wwwroot/app.css` ("not built" label comes from `data-todo`), `datatable.css` (CSS escapes), `table-ux.js` (toasts follow `<html lang>`); `App.razor` sets `<html lang>` from the language.
- Stage 4 (comments to English) in progress, see "Next step".

## Verification at the end of stage 3

- `bash cmp.sh json` and `bash cmp.sh direct` under zh: IDENTICAL to baseline. `bash i18n/runen.sh json|direct`: same 13-failure pattern, ledger balanced (debit = credit = 23156725.51), Chinese in the en dump outside script-typed data: 0.
- `missing-zh` empty; `python i18n/checknorm.py`: 0 mismatches.
- Page check (`python i18n/pagecheck.py en|zh`): 28 pages (home, GL, AR/AP, bank, trade, items, tax, settings, setup, login), seeded demo admin, HTTP 200 everywhere, 0 host-log exceptions. Language en: 0 Chinese characters on every page (seed language en). Language zh: Chinese pages (about 2,000 to 6,500 CJK characters each).
- The page check seeds with `Ledgerline__SeedLanguage=<lang>`; stored data is never re-translated, so a book seeded in zh stays Chinese under the en cookie.

## Places that match both languages (design, not leftovers)

- Stored display text is compared through `L.Norm(x) == "English key"` (both languages match) in DocNav, EntryTabs, FinReport, BcConfigPage and others; `L.StartsWithText` / `L.PrefixLength` for stored prefixes ("Adjust cost "); `L.InChinese` for input aliases (DateInput "Today", CSV headers).
- `Components/Shared/DocNavPanel.razor` `AdjPrefix` is current-language only. DateInput date suffix characters are unicode escapes.
- Fragments whose English depends on translated arguments (for example "{0}s ·" with a side text, "documents{0})") read best-effort in English; review at the next English page review.
- Chinese 一般产品过账组 aliasing: see `norm-log.tsv`.

## Not converted on purpose (stored-value comparisons, aliases, patterns)

These literals stay Chinese because they are matched against stored Chinese values, are input aliases, or are pattern/attribute text. They need a decision (move to the resource, or a dual match) before the "no Chinese in .cs" goal can be met. Kinds: `pattern` (switch/is patterns), `compare` (== / Equals), `string-op:*` (StartsWith/Contains/Replace on stored text), `attribute` (CodeAlias etc.), `field-init` / `prop-init` / `default-param` (instance or compile-time contexts), `index-key` / `dict-key`, `regex`, `const` locals.

- `src/Ledgerline.Domain/BcConfig/BcConfigModels.cs`: prop-init 439
- `src/Ledgerline.Domain/Common/BcMaster.cs`: attribute 77-80,96-98,105-108,115-117,243-244; compare 651; default-param 648; prop-init 60,194
- `src/Ledgerline.Domain/Common/DraftLog.cs`: index-key 66,68; string-op:StartsWith 81
- `src/Ledgerline.Domain/Finance/Bank.cs`: pattern 204
- `src/Ledgerline.Domain/Finance/BankDocs.cs`: pattern 192-194
- `src/Ledgerline.Domain/Finance/Bills.cs`: field-init 26
- `src/Ledgerline.Domain/Finance/CvLedger.cs`: pattern 38-40,45
- `src/Ledgerline.Domain/Finance/FinanceOps.cs`: pattern 228
- `src/Ledgerline.Domain/Finance/PartyCard.cs`: compare 374-375; pattern 47-48,57-58,63,68,73,78,299,369
- `src/Ledgerline.Domain/Finance/Reminders.cs`: compare 167
- `src/Ledgerline.Domain/GeneralLedger/Analysis.cs`: compare 188; pattern 362
- `src/Ledgerline.Domain/GeneralLedger/Deferrals.cs`: pattern 97-98
- `src/Ledgerline.Domain/GeneralLedger/GlBook.cs`: string-op:StartsWith 393-395,595-596
- `src/Ledgerline.Domain/GeneralLedger/GlOps.cs`: pattern 779-780,892-895,902-903,1152,1159-1160; string-op:GetValueOrDefault 203
- `src/Ledgerline.Domain/GeneralLedger/Parallel.cs`: pattern 32-33,39-40
- `src/Ledgerline.Domain/GeneralLedger/PostedDocActions.cs`: string-op:EndsWith 265,297,299; string-op:StartsWith 102-104,259,261,278,304
- `src/Ledgerline.Domain/Inventory/InvDocs.cs`: pattern 132-133
- `src/Ledgerline.Domain/Inventory/Warehouse.cs`: pattern 328-329
- `src/Ledgerline.Domain/Reporting/FinReport.cs`: compare 619,676-679,686,737,758,790,809,824,843-844; pattern 470,898-902; prop-init 84
- `src/Ledgerline.Domain/Tax/GlVat.cs`: pattern 20-21,428; string-op:StartsWith 405
- `src/Ledgerline.Domain/Tax/TaxEngine.cs`: attribute 15-16,22-23,29-31,37-39,45-48,54-56
- `src/Ledgerline.Domain/Trade/InvoiceDrafts.cs`: pattern 376-378
- `src/Ledgerline.Domain/Trade/NotesAndReturns.cs`: pattern 71-72,78-79,176-177,614-616
- `src/Ledgerline.Domain/Trade/Orders.cs`: compare 792; pattern 21-22; string-op:EndsWith 792,869,897; string-op:Match 782
- `src/Ledgerline.Application/Ai/SkillsAndMcpService.cs`: pattern 1011-1012
- `src/Ledgerline.Application/Banking/BankImportAndMatchService.cs`: pattern 736-738
- `src/Ledgerline.Application/BcConfig/BcConfigService.cs`: const 347,393,429
- `src/Ledgerline.Application/Bulk/BulkItems.cs`: compare 141; pattern 279
- `src/Ledgerline.Application/Bulk/SpreadsheetImporter.cs`: pattern 832,834,836,838,840,866,868
- `src/Ledgerline.Application/FixedAssets/FixedAssetService.cs`: pattern 2266-2271,2277-2280,2286-2288
- `src/Ledgerline.Application/Inventory/InventoryApp.cs`: compare 1104
- `src/Ledgerline.Application/Ledger/FinReportApp.cs`: compare 249,256,274
- `src/Ledgerline.Application/Ledger/FinanceApp.cs`: compare 138,857; index-key 760-763
- `src/Ledgerline.Application/Ledger/LedgerApp.cs`: compare 729,737; const 481,579
- `src/Ledgerline.Application/Manufacturing/ManufacturingService.cs`: pattern 1770-1772,1778-1782
- `src/Ledgerline.Application/Projects/ProjectAndResourceService.cs`: pattern 1742-1743,1749-1750,1756-1759,1765-1768,1774-1776
- `src/Ledgerline.Application/Seeding/CambodiaBook.cs`: compare 63; field-init 13
- `src/Ledgerline.Application/Seeding/DemoBook.cs`: compare 278,280,358,361; default-param 391
- `src/Ledgerline.Application/Seeding/InventoryCostDemo.cs`: field-init 13-14
- `src/Ledgerline.Application/Seeding/ThaiBook.cs`: compare 60
- `src/Ledgerline.Application/Seeding/VietnamBook.cs`: compare 56
- `src/Ledgerline.Application/Service/ServiceManagementService.cs`: pattern 993-996,1002-1007,1013-1016,1022-1027,1033-1036,1042-1044
- `src/Ledgerline.Application/Trade/NotesApp.cs`: pattern 275,348-349
- `src/Ledgerline.Application/Trade/TradeApp.cs`: compare 298
- `src/Ledgerline.Application/TradeExt/TradeExtService.cs`: pattern 1580-1581,1587-1589,1595-1599,1605-1606
- `src/Ledgerline.Application/Wms/WmsService.cs`: pattern 1178-1183,1189-1191,1197-1199,1205-1209
- `src/Ledgerline.Infrastructure/Ai/DefaultAiAdapters.cs`: attribute 540,546,558,561; index-key 217; string-op:Contains 501
- `src/Ledgerline.Infrastructure/Platform/BuiltInRateSourceProviders.cs`: prop-init 27

Excluded from conversion for now (stage 4, seeds): `src/Ledgerline.Application/Seeding/**`, `src/Ledgerline.Application/Bulk/Bulk.cs`, `src/Ledgerline.Application/Bulk/BulkItems.cs`, `Domain/Common/BcMaster.cs` lines 976-1010, and one date format list `Application/Banking/BankFormatParsers.cs:47` (`yyyy年M月d日` formats, input formats, must stay).

Known wording issue: 附加费 maps to the single English "Item charge" everywhere (the mapping is zh to en only); in the reminder context it should read "Additional fee". Fix by giving that call site its own English and its own zh entry.

## Next step (exact)

Stage 4, comments to English. Tool: `i18ntool cmscan|cmapply|cmstrip` (`i18n/tool/Comments.cs`). Work dir `i18n/work/cm`:
1. `cmscan` writes `work/cm/comments.tsv` (`id<TAB>file:line<TAB>text`, one row per comment line containing CJK) and (by a small script) `view.tsv`.
2. Write English into `work/cm/cen.tsv` (`id<TAB>English`). Plain technical English, same meaning; UI names use the English wording from zh.json.
3. `cmapply` rewrites only those lines (comment prefix and closing marker kept).
4. Verify: `cmstrip` into `work/cm-after`, then `diff -r work/cm-before work/cm-after` must be empty (`work/cm-before` is the stripped baseline taken before any comment edit). Then build repo and harness, `bash cmp.sh json`.
5. Commit per batch. Ids change on rescan, so write `cen.tsv` only against the current `comments.tsv`.
6. Also left: comments in `wwwroot/*.css`, `wwwroot/*.js`, `*.razor.css`, `ReconnectModal.razor.js` (not covered by the tool; by hand).
7. Final: counters 0 / 0 / 0, `cmp.sh json|direct`, `runen.sh`, `pagecheck.py en|zh`.

## Scripts (outside the repo, in `D:\repos\Ledgerline_Prototype-i18n-harness`)

- `i18n/run.sh [quick]`: builds repo and harness, runs zh json (and direct unless `quick`), then the en run and `encheck.py` (writes `i18n/en-findings.txt`). ALWAYS build the harness before `cmp.sh` (it uses `--no-build`).
- `i18n/hostcheck.ps1 [-Port 5877]`: starts the built host, fetches `/login` with each culture cookie (via curl.exe) and Accept-Language, stops only its own PID.
- `i18n/count.py [-v]`: the three counters.
- `i18n/zhmerge.py patch.json`: merge into zh.json (sorted, refuses conflicting values).
- Roslyn tool `i18n/tool` (`dotnet build -c Release` there; references the SDK Roslyn DLLs). `i18n/scan.sh <name> <paths>` writes `work/<name>/` (`strings.tsv`, `skips.tsv`, `ctx.tsv`, ...). `i18n/sv.sh <name> from to` prints `id zh`. Write English as lines `id english` into `work/<name>/en.txt` (later lines override), `python i18n/mk.py <name>` makes `en.tsv`, then `i18n/apply.sh <name> <paths>` rewrites the files and merges zh.json; it aborts on key conflicts (same English, different Chinese; see `conflicts.txt`): vary the English. Ids change when `exclude.txt` changes, so rescan before writing English. `exclude.txt` lines are `path-substring:from-to`.
- Work dirs: `work/dom-common`, `work/dom`, `work/app` (done).
- `i18n/pagecheck.py <en|zh> [port]`: starts the built host (in-memory, seed language = arg) on a free port, signs in with the seeded demo admin, fetches 28 pages with the culture cookie, prints HTTP status, Chinese characters and title per page and host-log exceptions; stops only its own PID.
- `i18n/ui.sh scan|apply <name> <paths> [--cs]`: razor / Prototypes .cs rewriter (`rscan`/`rapply` in `tool/Razor.cs`), work dirs `work/ui-*`; `i18n/verify.sh`: builds both, zh json compare, missing-zh, counters. `i18n/checknorm.py`: L.Norm key ambiguity check.
- Comment tool: `dotnet i18n/tool/bin/Release/net10.0/i18ntool.dll cmscan|cmapply|cmstrip <outdir> <paths...>`.
