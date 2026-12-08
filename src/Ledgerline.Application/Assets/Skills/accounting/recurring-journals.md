# Recurring General Journals & Cost Allocations

How to set up recurring general journal lines (fixed, variable, or reversing) with automatic allocation splits (e.g. monthly rent, prepaid amortization, or shared overhead across departments).

## Tables & Pages

- `recurring_gen_jnl_line` (page 283, Recurring General Journal): defines `recurring_method` (`fixed`, `variable`, `balance`, `reversing_fixed`, `reversing_variable`, `reversing_balance`), `recurring_frequency` (e.g. `1M`, `1Q`, `1Y`), `posting_date`, `expiration_date`, `account_type`, `account_id`, `amount`, and `bal_account_id`.
- `gen_jnl_allocation` (Allocations sub-table): splits a recurring line's amount across multiple G/L accounts or dimensions by `allocation_pct` (must total 100%) or `allocation_quantity`.

## Common Workflows

1. **Set Up a Recurring Entry**: Insert a row in `recurring_gen_jnl_line` with its `recurring_method` and `recurring_frequency`. If the expense should be split across departments or accounts, add rows to `gen_jnl_allocation`.
2. **Post a Period**: Run `recurring_jnl_post` (always preview first and ask the user to confirm). Posting creates the G/L entries (and next-day reversing entries for `reversing_*` methods), advances `posting_date` by `recurring_frequency`, and clears `amount` on `variable` lines for the next period.
