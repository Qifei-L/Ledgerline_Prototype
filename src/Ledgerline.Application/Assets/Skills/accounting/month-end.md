# 月末结账（Month-End）

标准月末结账流程：先把本月单据都过账，再按顺序跑处理。会过账的处理都是操作（`run_operation`），按当前模式执行或确认。期间锁定后不能再改。工具用法见 tools。

## 顺序

1. 本月单据都已过账：`list_records` 未过账单据（表 `purchase_header` / `sales_header`，`filters` 按 `document_type`、`posting_date`）；`view_report` 6 Trial Balance 看试算平衡（借贷相等检查）。
2. 存货成本（有存货时）：`run_operation` `adjust_cost_item_entries`（`params`：`item_id` 空 = 全部、`post_to_gl`）；未自动过账成本时再跑 `post_inventory_cost_to_gl`。
3. 外币重估：`run_operation` `exch_rate_adjustment`（`params`：`starting_date`、`ending_date`、`posting_date`、`document_id`，客户 / 供应商 / 银行 / 科目开关；参数名用 `describe_report 596` 查）。先确认期末汇率已录入（表 `currency_exchange_rate`）。
4. 固定月末凭证：折旧、计提、预缴利润税（KH）等，在一般日记账录入过账（general-journal）。
5. 增值税：先 `view_report` 12 VAT Statement 核对申报数（KH 见 regions/KH 的 monthly-filing），再 `run_operation` `calc_post_vat_settlement`（`params`：`from`、`to`、`posting_date`、`document_id`、`settlement_account_id`）把本期未结增值税分录结转到结算科目并关闭。
6. 报表：试算平衡（`view_report` 6）；财务报表用 `view_report` / `run_report`，`report` 写 `profit-and-loss`（损益表）、`balance-sheet`（资产负债表）或 `cash-flow`（现金流量表），`params` 给 `from`、`to`（资产负债表为截止日），可选 `columns`（month / quarter / year）、`compare`（previous-period / previous-year）。资产负债表看 `check.balanced`，现金流量表看 `check.reconciled`；`unclassifiedAccounts` 不为空时，先在科目卡片上补科目大类 / 子类别（页 790 科目类别）。
7. 锁期间：`update_record` 表 `general_ledger_setup` 的 Allow Posting From/To；会计期间在表 `accounting_period`。

## 年末

- 结转损益：`run_operation` `close_income_statement`（`params`：`fiscal_year_ending_date`、`document_id`、`retained_earnings_account_id`）。结果是直接过账还是生成日记账行，以返回为准（待核实）。
- 关闭会计年度：`run_operation` `close_fiscal_year`；下一年度用 `create_fiscal_year`。

处理的参数先用 `list_operations`（`needs`）或对应报表的 `describe_report` 查；结算科目、留存收益科目等从账套设置读（科目表、过账设置），不要猜。
