# 录入记账凭证、收付款单与银行转账单（替代旧日记账）

**重要架构规则**：日记账（`gen_journal_line` / `gen_jnl_post_batch`）已退居为后端内部过账通道，**禁止 AI 直接写日记账行或直接过账日记账批次**。所有手工分录、收付款与银行互转，一律通过以下一等单据创建、过账和按单作废：

| 业务场景 | 创建工具 | 底层表 | 过账操作 | 作废/冲销操作 |
|---|---|---|---|---|
| **记账凭证**（工资、折旧、预提、结转、手工调整等） | `create_voucher_drafts` (`kind: "general_voucher"`) | `document` / `document_line` | `post_document` | `void_document` |
| **收付款单**（客户收款、付供应商、银行直付费用） | `create_payment_voucher_drafts` (`direction: "receipt" \| "payment"`) | `payment_voucher` / `payment_voucher_line` | `post_payment_voucher` | `void_payment_voucher` |
| **银行转账单**（银行/现金账户互转、换汇） | `create_voucher_drafts` (`kind: "bank_transfer"`) | `document` | `post_document` | `void_document` |

## 1. 记账凭证（`general_voucher`，编号 `JV-`）

1. 调用 **`create_voucher_drafts`**（支持单张或一次批量 1–200 张），每张包含 `posting_date`、`description`、`external_doc_no` 和借贷平衡的 `lines`：
   - 每行填 `account_type`（`gl_account` / `customer` / `vendor` / `bank_account`）、`account_id`、`description`、`debit` / `credit`（也兼容带正负号的 `amount`）、可选维度 `shortcut_dimension_1_code`。
   - **银行与现金控制科目铁律**：总账银行/现金控制科目（如 `1001` 库存现金、`1002` 银行存款）的 `direct_posting = false`，**严禁**用 `account_type: "gl_account"` 直接录！必须设 `account_type: "bank_account"` 并填入 `bank_account` 表里的真实银行账户代码（如 `CASH`、`ABA Bank`）。
2. 草稿直接保存不弹窗；接着对单张用 `run_operation(operation="post_document", key={"no": "<no>"})`，对多张用 **`batch_run_operation(operation="post_document", targets=[...])`** 一次预览影响并让用户一键确认过账。

## 2. 收付款单（`payment_voucher`，收款 `RV-` / 付款 `PV-`）

1. 涉及银行/现金收款或付款（含核销客户/供应商发票、银行直付水电房租等），优先调用 **`create_payment_voucher_drafts`**（支持单张或 1–200 张批量）：
   - 必填：`direction`（`receipt` 收款 / `payment` 付款）、`bank_account_id`（真实银行代码，如 `ABA Bank` / `CASH`）、`posting_date`、`counterparty`（对方名称）、`party_type`（`customer` / `vendor` / `gl_account`）、`party_id`、`amount`（正数）或 `lines` 多行明细（可带 `applies_to_doc_type` + `applies_to_doc_no` 核销发票）。
2. 过账用 `post_payment_voucher`（批量用 `batch_run_operation`）。

## 3. 精准作废 / 「删除」已过账凭证

- 每张记账凭证、收付款单、转账单都有**独立单据号与独立过账登记簿**：
  - 未过账草稿：可直接 `delete_record` 或 `batch_write_records(op="delete")` 删除。
  - 已过账单据：当用户说「删除/作废这 N 张凭证」时，直接用 `void_document` / `void_payment_voucher`（多张用 `batch_run_operation`）按单精准作废，每张只反向冲销自身分录，**不会误伤同日或同批的其他凭证**。
  - **冲销范围规则**：`reverse_transaction` / `reverse_register` 仅支持冲销由**记账凭证、转账单、核销单、收付款单、银行对账**过账生成的分录；发票、贷项通知单、库存/项目/生产/资产单据的分录会被拒绝，需使用各自单据的取消/作废/更正贷项通知单操作。
- 不在允许过账期间（General Ledger Setup 的 Allow Posting From/To）的日期会被拒；锁了就是锁了，不要绕。
