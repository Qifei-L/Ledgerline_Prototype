# 核销往来分录（Apply Entries）

核销：付款 / 收款与发票、贷项凭证相互冲抵，剩余金额（Remaining Amount）减少，全额核销的分录关闭（Open = No）。工具用法见 tools。

## 核销前必查（币种与本位币核对）

核销前务必同时核对双方分录的 `currency_id`（留空 `""` 表示本位币 LCY，非空为外币）以及 `remaining_amount` / `remaining_amount_lcy`：
- 若币种不同且本位币金额悬殊（例如付款是 550 USD，发票是 550 KHR ≈ 0.14 USD），**不要只看原币数字相等就核销**，必须先停下来向用户确认是否存在币种录错。

## 过账时核销（付款/收款尚未过账时常用）

在新建付款单/收款单（`create_payment_voucher_drafts`）或日记账付款 / 收款行上二选一：

- `applies_to_doc_type` + `applies_to_doc_no`：核销一张**已过账**单据（发票必须先过账，草稿发票没有未结分录可核销）。
- `applies_to_id`：核销多张。先用 `update_record` / `batch_write_records` 把要核销的未结分录（表 `vendor_ledger_entry` / `cust_ledger_entry`，主键 `{entry_no}`）的 `applies_to_id` 设为同一个非空标识字符串（例如付款单号），需要部分核销时改 `amount_to_apply`；再在付款行填同一个 `applies_to_id`。字段能不能改以 `describe_table` 的 `editable` 为准。

过账预览里能看到被改动的往来分录（`*_ledger_entries_changed`）和新的明细分录（核销记录）。汇率差额、付款折扣、付款容差在核销时自动生成明细分录。

## 已过账分录之间核销

### 方式一（推荐）：生成核销单草稿 `create_application_draft` + `post_document`

对已过账的收/付款分录与发票分录做一对一、多对多核销或应收应付互抵时，优先用单据化核销单：
1. 调用 `create_application_draft`：`side` 给 `"customer"` 或 `"vendor"`，`party_id` 给客户/供应商编号，`entry_nos` 给要互冲的未结 `entry_no` 列表（或用 `lines` 精细指定；应收应付互抵时再给 `netting_vendor_id`）。
2. 用 `run_operation` `post_document`（`key: {no}`）过账该核销单（无需手工逐条修改 `applies_to_id`）。

### 方式二（二步法）：标记 `applies_to_id` + `post_application_vend` / `post_application_cust`

如果直接调用 `post_application_vend` / `post_application_cust`，**必须严格按两步执行**：
1. **先标记目标未结分录**：用 `update_record`（多笔用 `batch_write_records(op="modify")`）把要被核销的未结分录（`vendor_ledger_entry` / `cust_ledger_entry`，主键 `{entry_no}`）的 `applies_to_id` 设为一个非空标记字符串（例如 `"PAY-T002"`；部分核销时同时设置 `amount_to_apply`）。
2. **再执行核销操作**：调用 `run_operation` / `batch_run_operation` 执行 `post_application_vend` / `post_application_cust`：`key: {entry_no}`（发起核销的付款/收款分录号），`params` 给**与第一步完全一致的** `applies_to_id` 字符串、`document_id`、`posting_date`。

⚠️ **切勿跳过第 1 步**，也不要把目标 `entry_no` 数字（如 `2` 或 `[2]`）直接传给 `params.applies_to_id`——未标记的账簿分录会触发 `Apply.NoAppliesToId` 错误。

## 查看与撤销

- 未结余额：`list_records` 表 `vendor_ledger_entry` / `cust_ledger_entry`，`filters` 给供应商 / 客户编号和 `open: true`（字段名以 describe_table 为准）。
- 核销明细：表 `detailed_vendor_ledg_entry` / `detailed_cust_ledg_entry`。
- 撤销核销：`run_operation` `unapply_vend_entries` / `unapply_cust_entries`（`key: {entry_no}`，`params` 给 `document_id`、`posting_date`），或按一条明细分录 `unapply_dtl_vend_entry` / `unapply_dtl_cust_entry`；核销单用 `void_document`；先预览再确认。
