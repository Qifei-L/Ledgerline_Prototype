# 银行对账（Bank Account Reconciliation）

银行对账（Bank Account Reconciliation）：导入或录入对账单行，和银行分录匹配，差额转日记账，全部匹配后过账。工具用法见 tools；表名和主键先用 `describe_table`（`search: "bank"`）确认。

## 步骤

1. 对账单：`insert_record` 对账单表头（`bank_account_id`、`statement_date`、`statement_ending_balance`；`statement_type` 按页面的固定值）。`balance_last_statement` 来自银行账户上次对账。
2. 对账单行，三选一：
   - 导入：`run_operation` `bank_rec_import_statement`（导入格式在账套里设置；文件内容如何经 MCP 传入待核实）；
   - 手录：`insert_record` 表 `bank_acc_reconciliation_line`（`transaction_date`、`transaction_text`、`statement_amount`）；
   - `run_operation` `bank_rec_suggest_lines`：把截至对账日未对账的银行分录建成行。
3. 匹配：`run_operation` `bank_rec_match_automatically`（params `date_tolerance`），或 `bank_rec_match_manually`（`statement_line_nos`、`entry_nos`）；`bank_rec_remove_match` 取消匹配。
4. 未入账项（手续费、利息等）：`bank_rec_transfer_to_gen_jnl` 把未匹配行转到一般日记账（默认 `general` / `DEFAULT` 批次），补科目后过账，再回来匹配。
5. 检查：`get_record` 对账单表头，看 `total_difference`、`total_balance`、`gl_balance_lcy`。
6. 过账：`run_operation` `bank_rec_post`（预览 → 用户确认 → 带 token）。已过账对账单在 `bank_account_statement`。

各操作要的 `key` / `params` 用 `list_operations` 查（`needs`）。收付款对账日记账另有 `pmt_rec_*` 操作。
