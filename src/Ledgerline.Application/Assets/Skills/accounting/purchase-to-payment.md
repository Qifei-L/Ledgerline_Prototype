# 采购发票到付款（Purchase Invoice → Payment）

标准流程：录采购发票（单据），过账生成供应商分录、总账、增值税（和预扣税）分录；付款用收付款单（`create_payment_voucher_drafts`）录，核销到发票。工具用法见 tools。

## 采购发票

1. 表头：`insert_record` 表 `purchase_header`，`values` 给 `document_type: invoice`、`party_id`（供应商编号，带出名称、地址、过账组、付款条件、到期日），再给 `posting_date`、`document_date`、`external_document_no`（供应商发票号，过账时必填）。不给 `no` 就按编号序列取号。
2. 行：`insert_record` 表 `purchase_line`，`key`：`document_id`（表头的 system_id）、`line_no`（10000…）（主键以 describe_table 为准）。`values`：`type`（物料 / 总账科目…）、`ref_id`、`quantity`、`unit_price`。选 `ref_id` 会带出描述、单位、`vat_prod_id`（增值税产品组）、`wht_prod_id`（预扣税产品组）。
3. 合计：`get_document` 表 `purchase_header` + 单据号，返回行和单据合计（不含税、增值税、含税）。
4. 检查：`run_operation` `purch_document_test`，`key: {no}`。
5. 过账：`run_operation` `purch_post`，`key: {no}`。先预览：总账分录（费用 / 采购、进项增值税、应付账款，有预扣税时还有应交预扣税）和其他分录；用户确认后带 `confirm: true` 和 token 过账。结果里的 `no` 是已过账采购发票号（`get_document` 表 `purch_inv_header`）。

## 付款

1. 一般日记账（`gen_journal_line`，或付款批次）录一行：`account_type` 供应商、`account_id`、`document_type` 付款、`amount` 正数（借应付）、`bal_account_type` 银行账户、`bal_account_id`。
2. 核销：`applies_to_doc_type` 发票 + `applies_to_doc_no`（已过账发票号）；多张时在供应商分录上设 `applies_to_id`。见 apply-entries。
3. 过账同 general-journal。发票过账时已计提预扣税的，付款只付净额，不再预扣；没有发票的预付款行填 `wht_prod_id` 则在付款时预扣（见 regions/KH 的 withholding-tax）。

## 更正

已过账发票不能改：`run_operation` `cancel_posted_purch_invoice`、`correct_posted_purch_invoice` 或 `create_corrective_purch_credit_memo`（`key: {no}`），或开采购贷项凭证（`document_type: credit_memo`）。
