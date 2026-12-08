# 销售发票到收款（Sales Invoice → Receipt）

标准流程：录销售发票，过账生成客户分录、收入、销项增值税；收款用收付款单（`create_payment_voucher_drafts`）录并核销到发票。工具用法见 tools。

## 销售发票

1. 表头：`insert_record` 表 `sales_header`，`values` 给 `document_type: invoice`、`party_id`（客户编号，可选值用 `lookup` `sales_header.party_id`；带出名称、地址、过账组、付款条件、到期日），再给 `posting_date`、`document_date`。不给 `no` 就自动生成。超过信用额度时结果里有 `warnings`（系统提示），写入仍成功，要告诉用户。
2. 行：`insert_record` 表 `sales_line`，`key`：`document_id`（表头的 system_id）、`line_no`（10000…）；`values`：`type`（`gl_account` / `item`…）、`ref_id`、`quantity`、`unit_price`。选 `ref_id` 带出描述、单位、`vat_prod_id` 等。字段以 `describe_table sales_line` 为准。
3. 合计：`get_document` 表 `sales_header` + 单据号（表头、行、不含税 / 增值税 / 含税合计和税额明细）。检查：`run_operation` `sales_document_test`，`key: {no}`。
4. 过账：`run_operation` `sales_post`，`key: {no}`，先预览（应收、收入、销项增值税），用户确认后带 token 过账。结果里的 `no` 是已过账销售发票号（`get_document` 表 `sales_invoice_header`）。
5. 先有订单的用销售订单（`document_type: order`）；预收款用 `sales_post_prepayment_invoice`。

## 收款

1. 一般日记账（`gen_journal_line`）录一行：`account_type` 客户、`account_id`、`document_type` 付款、`amount` 负数（贷应收）、`bal_account_type` 银行账户、`bal_account_id`。
2. 核销：`applies_to_doc_type` 发票 + `applies_to_doc_no`，或在客户分录（`cust_ledger_entry`）上设 `applies_to_id`（见 apply-entries）。
3. 过账同 general-journal。客户代扣我方税款（客户预扣）时，收款按结算份额记预缴税款（借银行、借预缴预扣税、贷应收），由客户的预扣税设置决定，具体字段待核实。

## 更正

已过账销售发票：`run_operation` `cancel_posted_sales_invoice`（取消）、`correct_posted_sales_invoice`（取消并生成新的草稿发票）、`create_corrective_sales_credit_memo`（生成更正贷项凭证草稿），`key: {no}`，都先预览再确认。
