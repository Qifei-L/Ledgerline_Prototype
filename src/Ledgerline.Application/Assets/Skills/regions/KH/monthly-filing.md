# 柬埔寨月度申报（Monthly Tax Return）

每月一次向税务总局（GDT）申报：增值税、预扣税、预缴利润税、工资薪金税等。本系统用增值税申报单（VAT Return）和报表准备数据，提交本身在 GDT 系统里完成。

## 步骤

1. 月末先结账到能出数（见 accounting/month-end），预缴利润税凭证已过账（prepayment-of-profit-tax）。
2. 核对增值税：`view_report` 12 VAT Statement，`statement_name` 用账套里的月度申报表（`list_records` 表 `vat_statement_name` 查名称，如“月度申报”），`starting_date` / `ending_date` 为当月。瑞尔金额用平行币种 KHR：每笔分录过账时已按它自己日期的 NBC 汇率换算好，报表选币种 KHR 时直接加总。
3. 预扣税：`view_report` 50100 WHT Report（当月），按申报表汇总我方代扣的税款和证明号。
4. 增值税申报单（VAT Return，表 `vat_report_header`；申报期间表 `vat_return_period`）：
   - 新建（`insert_record`）或打开当月申报单，`run_operation` `vat_return_suggest_lines`（`key: {no}`）按申报表生成行；
   - 核对后 `vat_return_release`，在 GDT 提交后 `vat_return_submit`（只标记为已提交，不对外发送）；都先预览、再确认。
5. 增值税结算：`run_operation` `calc_post_vat_settlement`（预览 → 用户确认 → 带 token 过账），把当月增值税结转到结算科目。
6. 缴税：一般日记账录付款（借各应交税费，贷银行），过账。

## 待核实

- 截止日：常见口径为次月 20 日前申报缴纳预扣税、工资薪金税、预缴利润税，增值税次月 25 日前（大中纳税人在线申报）；以 GDT 最新规定为准。
- 工资薪金税（ToS）在本系统里如何计算：目前只有科目（222107 应交工资薪金税），没有工资模块，按日记账录入。
