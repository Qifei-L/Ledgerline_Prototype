# 查找分录（Navigate / Find Entries）

查找分录（Navigate / Find Entries）：给一个单据号（和过账日期），列出所有带这个号的分录和已过账单据。工具用法见 tools。

## 步骤

1. `navigate`，`document_id`（已过账发票号、日记账凭证号等）；同一号在不同日期用过时再给 `posting_date`。
2. 结果是每张表的记录数和过滤条件；用 `list_records` 读那张表（总账 `gl_entry`、增值税 `vat_entry`、客户 / 供应商 `cust_ledger_entry` / `vendor_ledger_entry`、银行 `bank_account_ledger_entry`、物料 `item_ledger_entry`、价值 `value_entry`、预扣税 `wht_entry`），已过账单据用 `get_document`。
3. 其他查法：
   - 总账分录：`list_records` 表 `gl_entry`，`filters` 例如 `gl_account_id` 为 `6*`、`posting_date` 为 `2026-11-01..2026-11-30`。
   - 科目期间发生额和余额：`view_report` 6 Trial Balance（`starting_date`、`ending_date`），或 `list_records` 表 `gl_account`（余额按工作日期计算）。
   - 过账批次：表 `gl_register`（注意：所有分录表与登记簿均已移除 `journal_batch_name` 字段，不要按该字段筛选）。
4. **指引用户查看单据明细报表**：按模块分为 7 张报表（均支持 `?kind=` 参数选择单据种类）：
   - 销售：`/reports/sales-document-detail`
   - 采购：`/reports/purchase-document-detail`
   - 银行/收付款：`/reports/bank-document-detail`
   - 总账凭证：`/reports/gl-document-detail`
   - 库存：`/reports/inventory-document-detail`
   - 固定资产：`/reports/asset-document-detail`
   - 项目：`/reports/project-document-detail`
5. 明细账页面已移除界面上的「选项」勾选框（按…汇总、按月分列、采购额/销售额、排除已冲销、按单据合并），不要指引用户在页面上勾选这些选项（但 URL 参数 `opt=`、`basis=`、`sum=` 仍可直接使用）。

过滤语法：`a..b` 区间、`..b`、`a|b`、`<>0`、`*文本*`、`t` 工作日期。
