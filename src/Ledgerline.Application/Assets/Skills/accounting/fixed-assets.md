# Fixed Assets (Acquisition, Depreciation, Disposal, Reclassification & Maintenance)

How to manage fixed assets, calculate monthly depreciation, dispose of assets (a part is split off first by reclassification), cancel erroneous entries, reclassify assets, and record maintenance or insurance in this book.

## Setup to Read First

- `fa_posting_group` (page 5606): acquisition cost, accumulated depreciation, depreciation expense, gain/loss on disposal, and maintenance G/L accounts.
- `depreciation_book` (page 5611): active depreciation books and G/L integration flags.
- `fixed_asset` (page 5601) and `fa_depreciation_book` (page 5612): asset cards, depreciation method (`straight_line`, `declining_balance_1`, `declining_balance_2`, `db1_sl`, `db2_sl`, `manual`), starting/ending dates, and useful life.

## Common Workflows

1. **Acquire a Fixed Asset**: Create the `fixed_asset` card and `fa_depreciation_book` row, then either post a `fa_gl_journal_line` (`fa_posting_type = acquisition_cost`) or enter a Purchase Invoice line of type `fixed_asset` and post it.
2. **Monthly Depreciation**: Run `fa_calculate_depreciation` (`params`: `depreciation_book_id`, `posting_date`, `document_id`; do NOT pass `journal_batch_name` — it has been removed). It calculates and posts the depreciation directly.
3. **Disposal**:
   - An asset is disposed of whole: post a `fa_gl_journal_line` with `fa_posting_type = disposal` (or a Sales Invoice line of type `fixed_asset`). The disposal's entries that take the acquisition cost and depreciation off carry FA Posting Category `disposal`.
   - Selling part of an asset (no percentage disposal): first `fa_reclassify` the part to a new asset card (`reclassify_pct`, with `reclassify_depreciation = true` to move its depreciation too), then dispose of that card.
4. **Correcting Mistakes & Reclassifying**:
   - Never edit posted `fa_ledger_entry` rows. Use `fa_cancel_entry` to reverse an erroneous FA ledger entry.
   - Use `fa_reclassify` to transfer part or all of an asset's cost to another fixed asset card; its accumulated depreciation moves only with `reclassify_depreciation = true`.
5. **Maintenance & Insurance**: Track repairs via `fa_maintenance_entry` / `fa_gl_journal_line` (`fa_posting_type = maintenance`) and policies via `fa_insurance`.
