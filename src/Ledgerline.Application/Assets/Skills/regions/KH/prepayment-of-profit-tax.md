# 柬埔寨预缴利润税（Prepayment of Tax on Income）

每月按当月营业额的 1% 预缴利润税，年度汇算时抵减当年利润税。账套里用专门的日记账批次和科目处理。

## 在账套里看设置

- 标准凭证模板“预缴利润税”（PREPMT-TAX）：起步账套自带一行（借 1126 预缴利润税 / 贷 222106 应交预缴利润税，金额 0），每月按当月营业额 1% 填金额通过记账凭证过账。
- 科目：预缴利润税（资产，起始科目 1126）和应交预缴利润税（负债，222106）。以账套科目表为准，用 `list_records` 表 `gl_account` 确认，不要只凭编号。
- 营业额：增值税申报表“月度申报”的 P2 行（`view_report` 12 VAT Statement，对应申报表名）给出当月营业额。

## 每月步骤

1. `view_report` 12 VAT Statement，取当月 P2 行营业额。
2. 预缴额 = 营业额 × 1%（按账套金额精度舍入）。
3. `run_operation` `get_standard_gen_journals`（`params`：`journal_template: general`、`journal_batch: DEFAULT`、`code: PREPMT-TAX`）：标准日记账的那一行进到批次里。
4. 在这一行（`list_records` 表 `gen_journal_line`，`filters` 给模板和批次）用 `update_record` 填 `posting_date`（月末）和 `amount`：借预缴利润税，贷应交预缴利润税。
5. `run_operation` `gen_jnl_post_batch`（`params`：`journal_template`、`journal_batch: DEFAULT`）：预览 → 用户确认 → 带 token 过账。
6. 缴税时再录付款：借应交预缴利润税，贷银行。

## 待核实

- 1% 的适用范围（是否含特别税、哪些收入计入营业额）、享受免税期或最低税的企业是否仍需预缴：以 GDT 规定为准。
- 财务报表（资产负债表）按科目逐个列示：1126 在其他流动资产，222106、222110 在应交税费，不做 IAS 12.71 抵销；需要抵销列示时在报表外处理。
