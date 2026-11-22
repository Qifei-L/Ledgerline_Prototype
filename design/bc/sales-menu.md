# BC 销售菜单（原样）

来源：BC 源码 BusinessManagerRoleCenter.Page.al（Business Manager 角色中心）左侧"销售"菜单。顺序照源码，不分组。中文按英文原意翻译，未对照 BC 官方中文版。

1. 客户（Customers）
2. 物品（Items）
3. 物品费用（Item Charges）
4. 销售报价（Sales Quotes）
5. 销售订单（Sales Orders）
6. 框架销售订单（Blanket Sales Orders）
7. 销售发票（Sales Invoices）
8. 销售贷项通知单（Sales Credit Memos）
9. 销售退货单（Sales Return Orders）
10. 催款单（Reminders）
11. 财务费用通知单（Finance Charge Memos）
12. 已过账销售发票（Posted Sales Invoices）
13. 已过账销售贷项通知单（Posted Sales Credit Memos）
14. 已过账销售退货收货单（Posted Sales Return Receipts）
15. 已过账销售发货单（Posted Sales Shipments）
16. 已发出的催款单（Issued Reminders）
17. 已发出的财务费用通知单（Issued Finance Charge Memos）

## 客户分类账、客户明细账在 BC 里的位置

- 客户分类账分录（Customer Ledger Entries，页面 25）：是记录。从客户列表或客户卡片上的"分录"进入。
- 客户明细试算表（Customer - Detail Trial Bal.，报表 104）：是报表。在客户列表的"报表 › 财务报表"组里（CustomerList.Page.al，FinanceReports 组），同组还有：对账单（Statement）、计划对账单（Scheduled Statements）、截至某日余额（Customer - Balance to Date）、试算平衡（Customer - Trial Balance）、账龄汇总（Customer - Summary Aging）。
