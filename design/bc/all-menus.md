# Business Central 角色中心导航总表（all-menus）

> 来源：Microsoft Dynamics 365 Business Central 源码（GitHub `StefanMaron/MSDyn365BC.Code.History`，分支 `w1-29`，W1 国际版）。读取 BaseApp 中全部 `PageType = RoleCenter` 页面的 `actions` 区，并合并 BaseApp 自带及微软第一方扩展应用（Excel Reports、Power BI Reports、E-Documents、Intrastat、Subscription Billing、Quality Management、Sustainability、Subcontracting、Field Service Integration、Company Hub、Late Payment Predictor）对角色中心的 pageextension。
> 中文为按英文 Caption 的直译，**不是**微软官方 zh-CN 翻译；括号内英文为 BC 原文。只用 BC 自己的分节名，未自创分组。

## 图例

- **角色缩写**：见第 1 部分表格第一列。条目后的“角色”列出包含此条目的角色中心；带 `*` 表示该角色只在首页顶部导航栏（area(embedding)）放了它，不在左侧分节菜单（area(sections)）里。
- `［应用：X］`：该条目来自微软第一方扩展应用 X（非 BaseApp）；租户未装该应用就不会出现。
- `（隐藏）`：源码里设了 `Visible`（false 或按条件显示）；`（已过时）`：带 `ObsoleteState`，将被移除。
- `视图`：BC 用同一页面加筛选（RunPageView）做出的不同菜单项；去重按“同一对象 + 同一筛选”。
- `又名`：同一对象在其他角色中心里用了不同的 Caption。
- 对象编号：Page/Report 为 BC 对象 ID；Codeunit 类条目（如“银行存款”“调整汇率”）源码按名称调用，未列 ID。

## 第 1 部分：角色中心清单

BaseApp 共 **40 个** RoleCenter 页面（另有 `Blank Role Center` 供 EMPLOYEE 概要文件使用，无菜单）。按本文合并优先级排序。

| 缩写 | 中文名 | 页面 Caption（English） | Page ID | 使用它的概要文件（Profile） | 左侧分节（area(sections)） |
|---|---|---|---|---|---|
| BM | 业务经理 | Business Manager | 9022 | BUSINESS MANAGER（Business Manager）；O365 SALES（O365 Sales Activities）；Business Manager Evaluation（Business Manager Evaluation） | 财务（Finance）、资金管理（Cash Management）、销售（Sales）、采购（Purchasing）、质量管理（Quality Management）［Quality Management］ |
| FIN | 财务（部门） | Finance Manager Role Center | 8901 | FIN（Finance） | Power BI 报表（Power BI Reports）［PowerBIReports］、总账（General Ledger）、资金管理（Cash Management）、成本会计（Cost Accounting）、应收款（Receivables）、应付款（Payables）、固定资产（Fixed Assets）、库存（Inventory）、设置（Setup） |
| SLM | 销售与营销（部门） | Sales & Marketing Manager RC | 8907 | SALES（Sales And Marketing） | Power BI 报表（Power BI Reports）［PowerBIReports］、销售（Sales）、订单处理（Order Processing）、订阅计费（Subscription Billing）［SubscriptionBilling］、营销（Marketing）、库存与定价（Inventory & Pricing）、销售 - Dataverse（Sales - Dataverse）、设置（Setup） |
| PUR | 采购（部门） | Purchasing Manager Role Center | 8905 | PURCH（Purchasing） | Power BI 报表（Power BI Reports）［PowerBIReports］、采购（Purchasing）、计划（Planning）、库存与成本核算（Inventory & Costing）、设置（Setup） |
| WHS | 库存与仓库（部门） | Warehouse Manager Role Center | 8909 | WAREHOUSE（Inventory and Warehouse） | Power BI 报表（Power BI Reports）［PowerBIReports］、订单与联系人（Orders & Contacts）、计划与运营（Planning & Operations）、货物处理（Goods Handling）、库存（Inventory）、组装（Assembly）、仓库（Warehouse） |
| MFG | 生产（部门） | Manufacturing Manager RC | 8903 | MANUFACTURING（Manufacturing） | Power BI 报表（Power BI Reports）［PowerBIReports］、产品定义（Product Definitions）、产能（Capacities）、计划（Planning）、运营（Operations）、成本（Cost）、设置（Setup）、旧版报表（Legacy Reports）、外协（Subcontracting）［Subcontracting］ |
| PRJ | 项目（部门） | Project Manager Role Center | 8904 | PROJECTS（Project） | Power BI 报表（Power BI Reports）［PowerBIReports］、项目（Projects） |
| RES | 资源（部门） | Resource Manager Role Center | 8906 | RESOURCING（Resource） | 资源（Resources）、工时表（Time Sheets） |
| SRV | 服务（部门） | Service Manager Role Center | 8908 | SERVICES（Service） | 合同（Contracts）、计划与调度（Planning & Dispatching）、订单处理（Order Processing）、设置（Setup）、Dynamics 365 Field Service［FieldServiceIntegration］ |
| HR | 人力资源（部门） | Human Resources Manager RC | 8902 | HR（Human Resources） | 员工（Employees）、设置（Setup） |
| ADM | 系统管理（部门） | Administrator Role Center | 8900 | ADMIN（System Administration） | 常规（General）、数据（Data）、用户（Users）、权限（Permissions）、工作流（Workflow）、服务（Services）、Microsoft 365、Copilot、RapidStart 快速配置（RapidStart） |
| ACC | 会计 | Accountant | 9027 | ACCOUNTANT（Accountant） | 财务（Finance）、日记账（Journals）、资金管理（Cash Management）、成本会计（Cost Accounting）、固定资产（Fixed Assets）、已过账单据（Posted Documents） |
| ACM | 会计经理 | Accounting Manager | 9001 | ACCOUNTING MANAGER（Accounting Manager） | 日记账（Journals）、固定资产（Fixed Assets）、现金流量（Cash Flow）、成本会计（Cost Accounting）、已过账单据（Posted Documents）、管理（Administration） |
| BK | 簿记员 | Bookkeeper | 9004 | BOOKKEEPER（Bookkeeper） | 已过账单据（Posted Documents）、审批（Approvals）、管理（Administration） |
| PSB | 总裁 - 小型企业 | President - Small Business | 9020 | PRESIDENT - SMALL BUSINESS（President - Small Business） | 日记账（Journals）、工作表（Worksheets）、已过账单据（Posted Documents）、财务（Finance）、资金管理（Cash Management）、营销（Marketing）、销售（Sales）、采购（Purchasing）、资源（Resources）、人力资源（Human Resources）、固定资产（Fixed Assets）、管理（Administration） |
| TM | 团队成员 | Team Member | 9028 | TEAM MEMBER（Team Member） | 财务（Finance）、销售（Sales）、采购（Purchasing） |
| SOP | 销售订单处理员 | Sales Order Processor | 9006 | ORDER PROCESSOR（Sales Order Processor） | 销售（Sales）、采购（Purchasing）、库存（Inventory）、已过账单据（Posted Documents） |
| PA | 采购代理 | Purchasing Agent | 9007 | PURCHASING AGENT（Purchasing Agent） | 已过账单据（Posted Documents）、质量检验（Quality Inspection）［Quality Management］ |
| SRM | 销售与关系经理 | Sales and Relationship Manager | 9026 | SALES AND RELATIONSHIP MANAGER（Sales and Relationship Manager） | 销售（Sales）、已过账单据（Posted Documents）、销售/采购管理（Administration Sales/Purchase）、分析（Analysis）、订阅计费（Subscription Billing）［SubscriptionBilling］、Power BI 报表（Power BI Reports）［SubscriptionBilling］、使用量数据（Usage Data）［SubscriptionBilling］、订阅计费设置（Subscription Billing Setup）［SubscriptionBilling］ |
| SM | 销售经理 | Sales Manager | 9005 | SALES MANAGER（Sales Manager） | 销售/采购管理（Administration Sales/Purchase） |
| PM | 项目经理 | Project Manager | 9015 | PROJECT MANAGER（Project Manager） | 销售与采购（Sales & Purchases）、项目（Projects）、资源（Resources）、日记账（Journals）、已过账单据（Posted Documents）、Dynamics 365 Field Service［FieldServiceIntegration］ |
| RM | 资源经理 | Resource Manager | 9014 | RESOURCE MANAGER（Resource Manager） | 管理（Administration） |
| PP | 生产经理（生产计划员） | Manufacturing Manager | 9010 | PRODUCTION PLANNER（Manufacturing Manager） | 生产订单（Production Orders）、销售与采购（Sales & Purchases）、日记账（Journals）、工作表（Worksheets）、产品设计（Product Design）、产能（Capacities）、外协（Subcontracting）［Subcontracting］ |
| SSC | 车间主管 - 综合制造 | Shop Supervisor - Manufacturing Comprehensive | 9012 | SHOP SUPERVISOR（Shop Supervisor - Manufacturing Comprehensive） | 日记账（Journals）、管理（Administration）、质量检验（Quality Inspection）［Quality Management］ |
| SSF | 车间主管 - 基础制造 | Shop Supervisor - Manufacturing Foundation | 9011 | SHOP SUPERVISOR - FOUNDATION（Shop Supervisor - Manufacturing Foundation） | 日记账（Journals）、管理（Administration） |
| MO | 机器操作员 - 综合制造 | Machine Operator - Manufacturing Comprehensive | 9013 | MACHINE OPERATOR（Machine Operator - Manufacturing Comprehensive） | 质量检验（Quality Inspection）［Quality Management］ |
| SD | 服务经理（服务调度员） | Service Manager | 9016 | DISPATCHER（Service Manager） | 服务管理（Service Management）、已过账单据（Posted Documents） |
| ST | 外勤技术员 - 客户服务 | Outbound Technician - Customer Service | 9017 | OUTBOUND TECHNICIAN（Outbound Technician - Customer Service） | —（无分节，只有首页导航栏/操作） |
| IM | 库存经理（基础仓储） | Inventory Manager | 9008 | SHIPPING AND RECEIVING（Inventory Manager） | 销售与采购（Sales & Purchases）、参考数据（Reference Data）、日记账（Journals）、工作表（Worksheet）、已过账单据（Posted Documents）、质量检验（Quality Inspection）［Quality Management］ |
| SRW | 收发货 - WMS | Shipping and Receiving - Warehouse Management System | 9000 | SHIPPING AND RECEIVING - WMS（Shipping and Receiving - Warehouse Management System） | 销售与采购（Sales & Purchases）、参考数据（Reference Data）、日记账（Journals）、工作表（Worksheet）、已过账单据（Posted Documents）、已登记单据（Registered Documents） |
| WW | 仓库工人 - WMS | Warehouse Worker - Warehouse Management System | 9009 | WAREHOUSE WORKER - WMS（Warehouse Worker - Warehouse Management System） | 参考数据（Reference Data）、日记账（Journals）、工作表（Worksheet）、已登记单据（Registered Documents） |
| SEC | 用户/安全组/权限管理 | Administration of users, security groups and permissions | 9024 | SECURITY ADMINISTRATOR（Administration of users, security groups and permissions） | 用户管理（User Management）、权限管理（Permissions Management）、应用管理（App Management）、业务事件（Business Events）、数据隐私（Data Privacy） |
| IT | IT 经理 | IT Manager | 9018 | IT MANAGER（IT Manager） | 作业队列（Job Queue）、工作流（Workflow）、Intrastat 欧盟内贸易申报（Intrastat）、增值税(VAT)登记号（VAT Registration Numbers）、分析视图（Analysis View）、数据隐私（Data Privacy） |
| ARA | 应收账款管理员 | Accounts Receivable Administrator | 9003 | —（无概要文件直接引用） | 已过账单据（Posted Documents） |
| AR | 应收账款（AR 管理员概要文件所用） | Account Receivables | 9077 | AR ADMINISTRATOR（Accounts Receivable Administrator） | 已过账单据（Posted Documents）、销售单据（Sales Documents）、催款单据（Reminder Documents）、报表（Reports） |
| APA | 应付账款管理员 | Accounts Payable Administrator | 9045 | A/P Administrator（Accounts Payable Administrator） | 已过账单据（Posted Documents）、采购单据（Purchase Documents）、报表（Reports） |
| APC | 应付账款协调员 | Accounts Payable Coordinator | 9002 | AP COORDINATOR（Accounts Payable Coordinator） | 已过账单据（Posted Documents） |
| PRES | 总裁 | President | 9019 | PRESIDENT（President） | —（无分节，只有首页导航栏/操作） |
| OAM | 外包会计经理 | Outsourced Accounting Manager | 9023 | ACCOUNTING SERVICES（Outsourced Accounting Manager） | —（无分节，只有首页导航栏/操作） |
| RS | RapidStart 实施顾问 | RapidStart Services Implementer | 9021 | RAPIDSTART SERVICES（RapidStart Services Implementer） | —（无分节，只有首页导航栏/操作） |

## 第 2 部分：合并后的完整导航树

合并规则（详见第 4 部分）：模块顺序先取业务经理（BM）的分节顺序（财务、资金管理、销售、采购），其余按首次出现顺序；仅来自扩展应用的模块（质量管理、订阅计费、Power BI 报表）放在最后；每个条目的“归属位置”取优先级最高的角色中心里它所在的分节/子组（BM → 各部门角色中心 → 其他角色）。加粗行是 BC 原有分节/子组名，用“›”连接；模块标题下第一段（无加粗行）是直接挂在该分节下的条目。

| 模块 | 条目数 |
|---|---|
| 财务（Finance） | 123 |
| 资金管理（Cash Management） | 36 |
| 销售（Sales） | 145 |
| 采购（Purchasing） | 92 |
| 成本会计（Cost Accounting） | 18 |
| 固定资产（Fixed Assets） | 54 |
| 库存（Inventory） | 63 |
| 营销（Marketing） | 8 |
| 仓库（Warehouse） | 86 |
| 组装（Assembly） | 9 |
| 生产（Manufacturing） | 66 |
| 项目（Projects） | 36 |
| 资源（Resources） | 33 |
| 服务（Service） | 81 |
| 人力资源（Human Resources） | 25 |
| 管理（Administration） | 135 |
| 审批（Approvals） | 2 |
| 质量管理（Quality Management） | 2 |
| 订阅计费（Subscription Billing） | 31 |
| Power BI 报表（Power BI Reports） | 102 |
| **合计** | **1147** |

### 财务（Finance）

- 普通日记账（General Journals） — Page 251 · 视图：`where ("Template Type" = const (General), Recurring = const (false))` · 角色：BM, ACC, ACM, PSB, TM, BK*, ARA*, APC*
- 科目表（Chart of Accounts） — Page 16 · 角色：BM, FIN, ACC, PSB, TM, ACM*, BK*
- 总账科目类别（G/L Account Categories） — Page 790 · 角色：BM, FIN, ACC, TM
- 总账预算（G/L Budgets） — Page 121 · 又名：预算（Budgets） · 角色：BM, FIN, ACC*, ACM*, PRES*
- 固定资产（Fixed Assets） — Page 5601 · 角色：BM, FIN, ACC, ACM, PSB
- 财务报表（Financial Reporting） — Page 108 · 角色：BM, FIN, ACC, ACM, TM, PRES*
- 销售预算（Sales Budgets） — Page 9374 · 角色：BM, SLM, SRM, SM*
- 采购预算（Purchase Budgets） — Page 9373 · 角色：BM, PUR
- 销售分析报表（Sales Analysis Reports） — Page 9376 · 角色：BM, SLM, SRM, SM*
- 采购分析报表（Purchase Analysis Reports） — Page 9375 · 角色：BM, PUR
- 库存分析报表（Inventory Analysis Reports） — Page 9377 · 角色：BM, FIN
- 增值税(VAT)申报表（VAT Returns） — Page 744 · 角色：BM, FIN, ACC*
- 币种（Currencies） — Page 5 · 角色：BM, FIN, ACC, ACM, BK, PSB, TM
- 员工（Employees） — Page 5201 · 角色：BM, HR, ACC, PSB, TM
- 增值税(VAT)报表（VAT Statements） — Page 320 · 角色：BM, ACC, PSB, TM, ACM*, BK*
- 维度（Dimensions） — Page 536 · 角色：BM, FIN, ACC, ACM, PSB
- 分摊账户（Allocation Accounts） — Page 2673 · 角色：BM
- 已过账普通日记账（Posted General Journals） — Page 182 · 角色：BM, ACC
- Intrastat 报表（Intrastat Reports） — Page 4811 ［应用：Intrastat］ · 角色：BM, ACC
- 定期普通日记账（Recurring General Journals） — Page 251 · 视图：`where ("Template Type" = const (General), Recurring = const (true))` · 又名：定期日记账（Recurring Journals） · 角色：ACC, ACM, PSB, BK*

**总账（General Ledger）**

- 按维度分析（Analysis by Dimensions） — Page 556 · 又名：分析视图（Analysis Views） · 角色：FIN, ACC, ACM, PRES*

**总账（General Ledger） › 增值税(VAT)（VAT）**

- 增值税(VAT)报表（VAT Statements） — Page 317 · 角色：FIN
- EC 销售列表报表（EC Sales List Reports） — Page 323 · 又名：EC 销售列表（EC Sales List） · 角色：FIN, ACC*, ACM*

**总账（General Ledger） › 增值税(VAT)（VAT） › 报表（Reports）**

- 增值税(VAT)例外（VAT Exceptions） — Report 31 · 角色：FIN
- 增值税(VAT)登记簿（VAT Register） — Report 13 · 角色：FIN
- 批量增值税(VAT)登记号检查（Batch VAT Registration No. Check） — Report 32 · 角色：FIN
- 增值税(VAT)报表（VAT Statement） — Report 12 · 角色：FIN
- 增值税(VAT) - VIES 申报税务机关（VAT- VIES Declaration Tax Auth） — Report 19 · 角色：FIN
- 增值税(VAT) - VIES 申报磁盘...（VAT- VIES Declaration Disk...） — Report 88 · 角色：FIN
- 日记簿 - 增值税(VAT)分录（Day Book VAT Entry） — Report 2500 · 角色：FIN
- 日记簿 - 客户分类账分录（Day Book Cust. Ledger Entry） — Report 2501 · 角色：FIN
- 日记簿 - 供应商分类账分录（Day Book Vendor Ledger Entry） — Report 2502 · 角色：FIN

**总账（General Ledger） › 公司间（Intercompany）**

- 公司间普通日记账（Intercompany General Journal） — Page 610 · 角色：FIN
- 公司间收件箱交易（Intercompany Inbox Transactions） — Page 615 · 角色：FIN
- 公司间发件箱交易（Intercompany Outbox Transactions） — Page 611 · 角色：FIN
- 已处理公司间收件箱交易（Handled Intercompany Inbox Transactions） — Page 617 · 角色：FIN
- 已处理公司间发件箱交易（Handled Intercompany Outbox Transactions） — Page 613 · 角色：FIN
- 公司间交易（IC Transaction） — Report 512 · 角色：FIN

**总账（General Ledger） › 合并（Consolidation）**

- 业务单元（Business Units） — Page 240 · 角色：FIN
- 导出合并...（Export Consolidation...） — Report 91 · 角色：FIN
- 总账合并抵销（G/L Consolidation Eliminations） — Report 16 · 角色：FIN

**总账（General Ledger） › 日记账（Journals）**

- 普通日记账（General Journals） — Page 39 · 角色：FIN
- 定期普通日记账（Recurring General Journals） — Page 283 · 角色：FIN

**总账（General Ledger） › 登记簿/分录（Register/Entries）**

- 总账登记簿（G/L Registers） — Page 116 · 角色：FIN, SLM, PUR, ACC, ACM, BK, PM, ARA, AR, APC
- 查找分录...（Find entries...） — Page 344 · 角色：FIN, SLM, PUR, WHS, MFG, PRJ, RES, SRV, TM, RM, IM, SRW, WW, MO*, PRES*, OAM*
- 总账分录（General Ledger Entries） — Page 20 · 角色：FIN
- 总账预算分录（G/L Budget Entries） — Page 120 · 角色：FIN
- 增值税(VAT)分录（VAT Entries） — Page 315 · 角色：FIN
- 分析视图分录（Analysis View Entries） — Page 558 · 角色：FIN
- 分析视图预算分录（Analysis View Budget Entries） — Page 559 · 角色：FIN
- 物料预算分录（Item Budget Entries） — Page 7133 · 角色：FIN

**总账（General Ledger） › 报表（Reports） › 分录（Entries）**

- 总账登记簿（G/L Register） — Report 3 · 角色：FIN
- 明细试算平衡表（Detail Trial Balance） — Report 4 · 角色：FIN
- 维度 - 明细（Dimensions - Detail） — Report 28 · 角色：FIN
- 维度 - 合计（Dimensions - Total） — Report 27 · 角色：FIN
- 维度值过账检查（Dimension Check Value Posting） — Report 30 · 角色：FIN

**总账（General Ledger） › 报表（Reports） › 财务报表（Financial Statement）**

- 财务报表（Financial Report） — Report 25 · 角色：FIN
- 试算平衡表（Excel）（Trial Balance (Excel)） — Report 4405 ［应用：ExcelReports］ · 角色：FIN
- 试算平衡表/预算（Excel）（Trial Balance/Budget (Excel)） — Report 4406 ［应用：ExcelReports］ · 角色：FIN
- 试算平衡表（已过时）（Trial Balance (Obsolete)） — Report 6 （已过时） · 角色：FIN
- 试算平衡表/预算（已过时）（Trial Balance/Budget (Obsolete)） — Report 9 （已过时） · 角色：FIN
- 试算平衡表/上年（Trial Balance/Previous Year） — Report 7 · 角色：FIN
- 期末试算平衡表（Closing Trial Balance） — Report 10 · 角色：FIN
- 合并试算平衡表（Consolidated Trial Balance） — Report 17 · 角色：FIN
- 合并试算平衡表 (4)（Consolidated Trial Balance (4)） — Report 18 · 角色：FIN
- 预算（Budget） — Report 8 · 角色：FIN
- 按期间试算平衡表（Trial Balance by Period） — Report 38 · 角色：FIN
- 会计年度余额（Fiscal Year Balance） — Report 36 · 角色：FIN
- 余额对比 - 上年（Balance Comp. - Prev. Year） — Report 37 · 角色：FIN
- 资产负债表（Balance Sheet） — Codeunit “Run Acc. Sched. Balance Sheet” · 角色：FIN
- 利润表（Income Statement） — Codeunit “Run Acc. Sched. Income Stmt.” · 角色：FIN
- 现金流量表（Cash Flow Statement） — Codeunit “Run Acc. Sched. CashFlow Stmt.” · 角色：FIN
- 留存收益表（Retained Earnings Statement） — Codeunit “Run Acc. Sched. Retained Earn.” · 角色：FIN

**总账（General Ledger） › 报表（Reports） › 杂项（Miscellaneous）**

- 外币余额（Foreign Currency Balance） — Report 503 · 角色：FIN
- 客户与供应商账户对账（Reconcile Cust. and Vend. Accs） — Report 33 · 又名：客户与供应商账户对账（Reconcile Customer and Vendor Accounts） · 角色：FIN, AR
- 总账递延汇总（G/L Deferral Summary） — Report 1700 · 角色：FIN

**总账（General Ledger） › 报表（Reports） › 设置清单（Setup List）**

- 科目表（Chart of Accounts） — Report 1 · 角色：FIN
- 变更日志设置列表（Change Log Setup List） — Report 508 · 角色：FIN

**总账（General Ledger） › 报表（Reports） › Excel 报表（Excel Reports）**

- 按期间试算平衡表（Excel）（Trial Balance by Period (Excel)） — Report 4408 ［应用：ExcelReports］ · 角色：FIN
- 试算平衡表/上年（Excel）（Trial Balance/Previous Year (Excel)） — Report 4407 ［应用：ExcelReports］ · 角色：FIN
- 合并试算平衡表（Excel）（Consolidated Trial Balance (Excel)） — Report 4410 ［应用：ExcelReports］ · 角色：FIN

**总账（General Ledger） › 设置（Setup）**

- 总账设置（General Ledger Setup） — Page 118 · 角色：FIN
- 递延模板（Deferral Templates） — Page 1701 · 又名：递延（Deferrals） · 角色：FIN, ACC
- 普通日记账模板（General Journal Templates） — Page 101 · 角色：FIN
- 增值税(VAT)报告设置（VAT Report Setup） — Page 743 · 角色：FIN

**设置（Setup）**

- 常规过账设置（General Posting Setup） — Page 314 · 角色：FIN
- 收到单据设置（Incoming Documents Setup） — Page 191 · 角色：FIN, ADM
- 会计期间（Accounting Periods） — Page 100 · 角色：FIN, ACC, ACM, BK, PSB
- 标准文本代码（Standard Text Codes） — Page 8 · 角色：FIN
- 编号系列（No. Series） — Page 456 · 又名：编号系列（Number Series） · 角色：FIN, ADM, ACC, ACM, BK, IT*

**设置（Setup） › 增值税(VAT)（VAT）**

- 增值税(VAT)过账设置（VAT Posting Setup） — Page 472 · 角色：FIN
- 增值税(VAT)条款（VAT Clauses） — Page 747 · 角色：FIN
- 增值税(VAT)税率变更设置（VAT Rate Change Setup） — Page 550 · 角色：FIN
- 增值税(VAT)报表模板（VAT Statement Templates） — Page 318 · 角色：FIN
- 增值税(VAT)报告配置（VAT Reports Configuration） — Page 746 · 角色：FIN

**设置（Setup） › Intrastat 欧盟内贸易申报（Intrastat）**

- 关税号（Tariff Numbers） — Page 310 · 角色：FIN, IT
- 交易类型（Transaction Types） — Page 308 · 角色：FIN, IT
- 交易规格（Transaction Specifications） — Page 406 · 角色：FIN, IT
- 运输方式（Transport Methods） — Page 309 · 角色：FIN, IT
- 入境/出境点（Entry/Exit Points） — Page 394 · 角色：FIN, IT
- 区域（Areas） — Page 405 · 角色：FIN, IT

**设置（Setup） › 公司间（Intercompany）**

- 公司间设置（Intercompany Setup） — Page 653 · 角色：FIN
- 公司间伙伴（Intercompany Partners） — Page 608 · 又名：伙伴（Partners） · 角色：FIN, ACC
- 公司间科目表（Intercompany Chart of Accounts） — Page 605 · 又名：公司间科目表（IC Chart of Accounts） · 角色：FIN, ACC
- 公司间维度（Intercompany Dimensions） — Page 600 · 角色：FIN, ACC

**设置（Setup） › 维度（Dimensions）**

- 维度组合（Dimension Combinations） — Page 538 · 角色：FIN
- 默认维度优先级（Default Dimension Priorities） — Page 543 · 角色：FIN

**设置（Setup） › 追踪代码（Trail Codes）**

- 来源代码（Source Codes） — Page 257 · 角色：FIN
- 原因代码（Reason Codes） — Page 259 · 角色：FIN, PSB, IT*
- 来源代码设置（Source Code Setup） — Page 279 · 角色：FIN

**设置（Setup） › 过账组（Posting Groups）**

- 常规业务过账组（Gen. Business Posting Groups） — Page 312 · 角色：FIN
- 常规产品过账组（General Product Posting Groups） — Page 313 · 角色：FIN
- 客户过账组（Customer Posting Groups） — Page 110 · 角色：FIN
- 供应商过账组（Vendor Posting Groups） — Page 111 · 角色：FIN
- 银行账户过账组（Bank Account Posting Groups） — Page 373 · 角色：FIN, ACC, ACM, PSB
- 库存过账组（Inventory Posting Groups） — Page 112 · 角色：FIN
- 固定资产过账组（FA Posting Groups） — Page 5613 · 角色：FIN
- 增值税(VAT)业务过账组（VAT Business Posting Groups） — Page 470 · 角色：FIN
- 增值税(VAT)产品过账组（VAT Product Posting Groups） — Page 471 · 角色：FIN

**日记账（Journals）**

- 采购日记账（Purchase Journals） — Page 251 · 视图：`where ("Template Type" = const (Purchases), Recurring = const (false))` · 角色：ACC, ACM, SOP, PA*, APC*
- 销售日记账（Sales Journals） — Page 251 · 视图：`where ("Template Type" = const (Sales), Recurring = const (false))` · 角色：ACC, ACM, SOP, ARA*
- 公司间普通日记账（IC General Journals） — Page 251 · 视图：`where ("Template Type" = const (Intercompany), Recurring = const (false))` · 角色：ACC, ACM

**增值税(VAT)登记号（VAT Registration Numbers）**

- 增值税(VAT)登记号格式（VAT Registration No. Formats） — Page 575 · 角色：IT

### 资金管理（Cash Management）

- 现金流量预测（Cash Flow Forecasts） — Page 849 · 角色：BM, FIN, ACC, ACM
- 现金流量科目表（Chart of Cash Flow Accounts） — Page 851 · 角色：BM, FIN, ACC, ACM
- 现金流量手动收入（Cash Flow Manual Revenues） — Page 857 · 角色：BM, FIN, ACC, ACM
- 现金流量手动支出（Cash Flow Manual Expenses） — Page 859 · 角色：BM, FIN, ACC, ACM
- 收款日记账（Cash Receipt Journals） — Page 251 · 视图：`where ("Template Type" = const ("Cash Receipts"), Recurring = const (false))` · 角色：BM, ACC, ACM, PSB, TM, BK*, SOP*, ARA*
- 付款日记账（Payment Journals） — Page 251 · 视图：`where ("Template Type" = const (Payments), Recurring = const (false))` · 角色：BM, ACC, ACM, PSB, TM, BK*, APC*
- 银行账户（Bank Accounts） — Page 371 · 角色：BM, FIN, ACC, PSB, TM, ACM*, BK*, ARA*, APC*
- 银行账户对账单（Bank Acc. Statements） — Page 389 · 角色：BM, ACC, TM
- 付款对账日记账（Payment Recon. Journals） — Page 1294 · 又名：付款对账日记账（Payment Reconciliation Journals） · 角色：BM, FIN, ACC, TM
- 直接借记托收（Direct Debit Collections） — Page 1207 · 角色：BM, FIN, ACC, TM, ARA*
- 付款条件（Payment Terms） — Page 4 · 角色：BM, FIN, SLM, ACC
- 银行存款（Bank Deposits） — Codeunit “Open Deposits Page” · 又名：银行存款（Bank Deposit）、待过账银行存款（Bank Deposits to Post） · 角色：BM, FIN, ACC, PSB, ACM*, BK*
- 银行对账（Bank Account Reconciliations） — Page 388 · 角色：BM, FIN, ACC
- 应收应付（Receivables-Payables） — Page 159 · 角色：FIN
- 付款登记（Payment Registration） — Page 981 · 又名：登记客户付款（Register Customer Payments） · 角色：FIN
- 已过账银行存款（Posted Bank Deposits） — Codeunit “Open P. Bank Deposits L. Page” · 又名：已过账银行存款列表（Posted Bank Deposit List） · 角色：FIN, ACC, ACM, BK, PSB, ARA

**现金流量（Cash Flow）**

- 现金流量工作表（Cash Flow Worksheet） — Page 841 · 角色：FIN

**对账（Reconciliation）**

- 已过账付款对账（Posted Payment Reconciliations） — Page 1299 · 角色：FIN

**日记账（Journals）**

- 收款日记账（Cash Receipt Journals） — Page 255 · 角色：FIN
- 付款日记账（Payment Journals） — Page 256 · 角色：FIN

**分类账分录（Ledger Entries）**

- 银行账户分类账分录（Bank Account Ledger Entries） — Page 372 · 角色：FIN
- 支票分类账分录（Check Ledger Entries） — Page 374 · 角色：FIN
- 现金流量分类账分录（Cash Flow Ledger Entries） — Page 850 · 角色：FIN

**报表（Reports）**

- 银行账户登记簿（Bank Account Register） — Report 1403 · 角色：FIN
- 银行账户 - 支票明细（Bank Account - Check Details） — Report 1406 · 角色：FIN
- 银行账户 - 标签（Bank Account - Labels） — Report 1405 · 角色：FIN
- 银行账户 - 列表（Bank Account - List） — Report 1402 · 角色：FIN
- 银行账户 - 明细试算平衡表（Bank Acc. - Detail Trial Bal.） — Report 1404 · 角色：FIN
- 应收应付（Receivables-Payables） — Report 5 · 角色：FIN
- 现金流量日期列表（Cash Flow Date List） — Report 846 · 角色：FIN
- 现金流量维度 - 明细（Cash Flow Dimensions - Detail） — Report 852 · 角色：FIN

**设置（Setup）**

- 付款核销规则（Payment Application Rules） — Page 1252 · 角色：FIN
- 现金流量设置（Cash Flow Setup） — Page 846 · 角色：FIN
- 现金流量报表选择（Cash Flow Report Selections） — Page 865 · 角色：FIN
- 报表选择 银行账户（Report Selections Bank Account） — Page 385 · 角色：FIN, ADM
- 付款方式（Payment Methods） — Page 427 · 角色：FIN, SLM

### 销售（Sales）

- 客户（Customers） — Page 22 · 又名：客户列表（Customer List） · 角色：BM, FIN, SLM, WHS, SRV, TM, SOP, SRM, IM, SRW, WW, ACC*, ACM*, BK*, PSB*, SM*, PM*, SD*, ST*, ARA*, AR*, PRES*, OAM*
- 物料（Items） — Page 31 · 角色：BM, SLM, PUR, WHS, MFG, SRV, SOP, SRM, PP, IM, SRW, WW, ACM*, PSB*, PA*, SM*, PM*, SSC*, SSF*, MO*, SD*, ST*, ARA*, APC*, OAM*
- 物料费用（Item Charges） — Page 5800 · 角色：BM, FIN, SLM, SOP, SRM
- 销售报价单（Sales Quotes） — Page 9300 · 角色：BM, SLM, TM, SOP, SRM, AR, PSB*, SM*, PRES*
- 销售订单（Sales Orders） — Page 9305 · 角色：BM, SLM, PUR, WHS, MFG, TM, SOP, SRM, PP, IM, SRW, AR, ACM*, BK*, PSB*, PA*, SM*, SSC*, SSF*, ARA*, PRES*
- 销售框架订单（Blanket Sales Orders） — Page 9303 · 角色：BM, SLM, PUR, TM, SOP, SRM, PP
- 销售发票（Sales Invoices） — Page 9301 · 角色：BM, FIN, SLM, TM, SOP, SRM, PM, AR, BK*, SM*, ARA*, PRES*
- 销售贷项通知单（Sales Credit Memos） — Page 9302 · 角色：BM, FIN, SLM, PSB, TM, SOP, SRM, PM, AR
- 销售退货单（Sales Return Orders） — Page 9304 · 角色：BM, SLM, WHS, SOP, SRM, IM, SRW, ARA*, AR*
- 催款单（Reminders） — Page 436 · 角色：BM, FIN, TM, SOP, AR, ACM*, ARA*
- 财务费用通知单（Finance Charge Memos） — Page 448 · 角色：BM, FIN, TM, SOP, AR, ACM*, ARA*
- 已过账销售发票（Posted Sales Invoices） — Page 143 · 角色：BM, FIN, SLM, WHS, ACC, ACM, BK, PSB, TM, SOP, SRM, PM, ARA, AR, OAM*
- 已过账销售贷项通知单（Posted Sales Credit Memos） — Page 144 · 角色：BM, FIN, SLM, WHS, ACC, ACM, BK, PSB, TM, SOP, SRM, PM, ARA, AR
- 已过账销售退货收货单（Posted Sales Return Receipts） — Page 6662 · 又名：已过账退货收货单（Posted Return Receipts） · 角色：BM, FIN, SLM, WHS, BK, SOP, SRM, IM, SRW, ARA, AR
- 已过账销售发货单（Posted Sales Shipments） — Page 142 · 又名：已过账发货单（Posted Shipments）、已过账销售发货单（Posted Sales Shipment） · 角色：BM, FIN, SLM, WHS, BK, PSB, SOP, SRM, PM, IM, SRW, ARA, AR
- 已出具催款单（Issued Reminders） — Page 440 · 角色：BM, FIN, ACC, ACM, BK, PSB, TM, SOP, SRM, ARA, AR
- 已出具财务费用通知单（Issued Finance Charge Memos） — Page 452 · 又名：已出具财务费用通知单（Issued Fin. Charge Memos）、已出具财务费用通知单（Issued Fi. Charge Memos） · 角色：BM, FIN, ACC, ACM, BK, PSB, TM, SOP, SRM, ARA, AR
- 联系人（Contacts） — Page 5052 · 角色：SLM, PUR, SRV, PSB, SRM, SM*, PRES*
- 销售员/采购员（Salespeople/Purchasers） — Page 14 · 又名：销售员（Salespeople） · 角色：SLM, PUR, PSB, SRM, SM
- 团队（Teams） — Page 5105 · 角色：SLM, SM*
- 任务（Tasks） — Page 5099 · 角色：SLM
- 商机（Opportunities） — Page 5123 · 角色：SLM, SRM
- 组装物料清单(BOM)（Assembly BOM） — Page 36 · 角色：PSB
- 客户发票折扣（Customer Invoice Discount） — Page 23 · 又名：客户发票折扣（Cust. Invoice Discounts） · 角色：PSB, SRM, SM

**应收款（Receivables）**

- 创建定期销售发票（Create Recurring Sales Invoices） — Report 172 · 又名：创建定期发票（Create Recurring Invoices） · 角色：FIN, AR

**应收款（Receivables） › 合并（Combine）**

- 合并发货单...（Combine Shipments...） — Report 295 · 角色：FIN
- 合并退货收货单...（Combine Return Receipts...） — Report 6653 · 角色：FIN

**应收款（Receivables） › 日记账（Journals）**

- 销售日记账（Sales Journals） — Page 253 · 角色：FIN

**应收款（Receivables） › 登记簿/分录（Registers/Entries）**

- 客户分类账分录（Customer Ledger Entries） — Page 25 · 角色：FIN, SLM
- 催款/财务费用分录（Reminder/Fin. Charge Entries） — Page 444 · 角色：FIN
- 客户明细分类账分录（Detailed Customer Ledger Entries） — Page 573 · 角色：FIN, SLM

**应收款（Receivables） › 报表（Reports）**

- 客户账龄明细（Customer Detailed Aging） — Report 106 · 角色：FIN
- 客户对账单（Customer Statement） — Codeunit “Customer Layout - Statement” · 角色：FIN
- 客户登记簿（Customer Register） — Report 103 · 角色：FIN, SLM
- 客户 - 截至日期余额（Customer - Balance to Date） — Report 121 · 角色：FIN, SLM, AR
- 客户 - 明细试算平衡表（Customer - Detail Trial Bal.） — Report 104 · 角色：FIN
- 客户 - 列表（Customer - List） — Report 101 （已过时） · 角色：FIN, SLM, WHS, AR
- 客户 - 账龄汇总（Customer - Summary Aging） — Report 105 · 角色：FIN
- 客户 - 账龄汇总（简化）（Customer - Summary Aging Simp.） — Report 109 · 角色：FIN, AR
- 客户 - 订单汇总（Customer - Order Summary） — Report 107 · 角色：FIN, SLM
- 客户 - 订单明细（Customer - Order Detail） — Report 108 · 角色：FIN, SLM
- 客户标签（Customer Labels） — Report 110 · 角色：FIN, SLM, WHS
- 客户 - 排名列表（Excel）（Customer - Top List (Excel)） — Report 4409 ［应用：ExcelReports］ · 角色：FIN, SLM
- 客户前 10 名列表（已过时）（Customer Top 10 List (Obsolete)） — Report 111 （已过时） · 角色：FIN, SLM
- 销售统计（Sales Statistics） — Report 112 （已过时） · 角色：FIN, SLM
- 客户/物料销售（Customer/Item Sales） — Report 113 · 角色：FIN, SLM, AR
- 销售员销售统计（Salesperson Sales Statistics） — Report 114 · 角色：FIN, SLM
- 销售员佣金（Salesperson Commission） — Report 115 · 角色：FIN, SLM
- 应收账款账龄（Excel）（Aged Accounts Receivable (Excel)） — Report 4402 ［应用：ExcelReports］ · 角色：FIN, AR
- 客户 - 销售列表（Customer - Sales List） — Report 119 （已过时） · 角色：FIN, SLM
- 应收账款账龄（已过时）（Aged Accounts Receivable (Obsolete)） — Report 120 （已过时） · 角色：FIN, AR
- 客户试算平衡表（Customer Trial Balance） — Report 129 · 又名：客户 - 试算平衡表（Customer - Trial Balance） · 角色：FIN, SLM, AR
- EC 销售列表（EC Sales List） — Report 130 · 角色：FIN, SLM

**应收款（Receivables） › 设置（Setup）**

- 销售与应收款设置（Sales & Receivables Setup） — Page 459 · 角色：FIN, SLM
- 付款登记设置（Payment Registration Setup） — Page 982 · 角色：FIN
- 报表选择 催款/财务费用（Report Selections Reminder/Fin. Charge） — Page 524 · 角色：FIN, ADM
- 催款条件（Reminder Terms） — Page 837 · 角色：FIN
- 财务费用条款（Finance Charge Terms） — Page 6 · 角色：FIN

**预算与分析（Budgets & Analysis）**

- 按维度销售分析（Sales Analysis by Dimensions） — Page 9371 · 又名：销售分析视图列表（Sales Analysis View List） · 角色：SLM, SRM, IT, SM*
- 需求预测（Demand Forecast） — Page 99000921 · 又名：需求预测（Demand Forecasts）、生产预测（Production Forecasts） ［应用：BaseApp］ · 角色：SLM, PUR, MFG, PP*
- 商机分析（Opportunity Analysis） — Page 5131 · 角色：SLM

**报表（Reports）**

- 销售递延汇总（Sales Deferral Summary） — Report 1701 · 角色：SLM

**报表（Reports） › 销售员/团队（Salespeople/Teams）**

- 销售员任务（Salesperson Tasks） — Report 5057 · 角色：SLM
- 销售员商机（Salesperson Opportunities） — Report 5058 · 角色：SLM
- 团队任务（Team Tasks） — Report 5059 · 角色：SLM

**报表（Reports） › 联系人（Contacts）**

- 联系人标签（Contact Labels） — Report 5056 · 角色：SLM
- 联系人 - 公司汇总（Contact - Company Summary） — Report 5051 · 角色：SLM
- 问卷 - 资料（Questionnaire - Handouts） — Report 5066 · 角色：SLM
- 联系人列表（Contact List） — Report 5050 · 角色：SLM
- 联系人 - 个人汇总（Contact - Person Summary） — Report 5053 · 角色：SLM
- 联系人 - 封面（Contact - Cover Sheet） — Report 5055 · 角色：SLM

**报表（Reports） › 商机（Opportunities）**

- 商机 - 列表（Opportunity - List） — Report 5061 · 角色：SLM
- 商机 - 明细（Opportunity - Details） — Report 5068 · 角色：SLM
- 销售周期 - 分析（Sales Cycle - Analysis） — Report 5062 · 角色：SLM

**订单处理（Order Processing）**

- 供货证书（Certificates of Supply） — Page 780 · 角色：SLM, PUR, SRV
- 订单计划（Order Planning） — Page 5522 · 角色：SLM, PUR, WHS, MFG

**订单处理（Order Processing） › 登记簿/分录（Registers/Entries）**

- 物料追溯（Item Tracing） — Page 6520 · 角色：SLM, PUR, WHS, MFG
- 销售报价单存档（Sales Quote Archives） — Page 9348 · 角色：SLM, SOP, SRM
- 销售订单存档（Sales Order Archives） — Page 9349 · 角色：SLM, SOP, SRM
- 销售退货单存档（Sales Return Order Archives） — Page 6629 · 角色：SLM, SOP, SRM
- 价值分录（Value Entries） — Page 5802 · 角色：SLM, PUR, WHS

**订单处理（Order Processing） › 报表（Reports）**

- 销售预留可用量（Sales Reservation Avail.） — Report 209 （已过时） · 角色：SLM

**库存与定价（Inventory & Pricing）**

- 非库存物料（Nonstock Items） — Page 5726 · 又名：目录物料（Catalog Items） · 角色：SLM, PUR, WHS, SRV, IM, PA*
- 物料属性（Item Attributes） — Page 7500 · 角色：SLM, SOP, SRM
- 销售价格工作表（Sales Price Worksheet） — Page 9079 · 视图：`where ("Object Type" = const (Page), "Object ID" = const (7023))` · 角色：SLM

**库存与定价（Inventory & Pricing） › 报表（Reports）**

- 库存销售统计（Inventory Sales Statistics） — Report 712 · 角色：SLM
- 库存成本与价格表（Inventory Cost and Price List） — Report 716 · 角色：SLM, PUR
- 物料费用 - 明细（Item Charges - Specification） — Report 5806 · 角色：SLM, PUR
- 库存客户销售（Inventory Customer Sales） — Report 713 · 角色：SLM
- 非库存物料销售（Nonstock Item Sales） — Report 5700 · 角色：SLM, PUR
- 库存可用性（Inventory Availability） — Report 705 · 角色：SLM, PUR
- 库存订单明细（Inventory Order Details） — Report 708 · 角色：SLM
- 价格表（Price List） — Page 9079 · 视图：`where ("Object Type" = const (Report), "Object ID" = const (715))` · 角色：SLM
- 库存 - 销售欠交订单（Inventory - Sales Back Orders） — Report 718 · 角色：SLM
- 库存前十名列表（Inventory Top 10 List） — Report 711 · 角色：SLM
- 物料替代（Item Substitutions） — Report 5701 · 角色：SLM, PUR, MFG
- 按单组装 - 销售（Assemble to Order - Sales） — Report 915 ［应用：BaseApp］ · 角色：SLM, WHS

**销售 - Dataverse（Sales - Dataverse）**

- 销售订单 - Dynamics 365 Sales（Sales Orders - Dynamics 365 Sales） — Page 5353 · 又名：销售订单 - Microsoft Dynamics 365 Sales（Sales Orders - Microsoft Dynamics 365 Sales） · 角色：SLM, SOP, PSB*, SRM*, SM*
- 报价单 - Dynamics 365 Sales（Quotes - Dynamics 365 Sales） — Page 5351 · 角色：SLM
- 案例 - Dynamics 365 for Customer Service（Cases - Dynamics 365 for Customer Service） — Page 5349 · 又名：案例 - Dynamics 365 Customer Service（Cases - Dynamics 365 Customer Service） · 角色：SLM, SRV, SRM*, IT*
- 商机 - Dynamics 365 Sales（Opportunities - Dynamics 365 Sales） — Page 5343 · 角色：SLM
- 账户 - Dynamics 365 Sales（Accounts - Dynamics 365 Sales） — Page 5341 · 角色：SLM
- 交易币种 - Dynamics 365 Sales（Transaction Currencies - Dynamics 365 Sales） — Page 5345 · 角色：SLM
- 单位组 - Dynamics 365 Sales（Unit Groups - Dynamics 365 Sales） — Page 5362 · 角色：SLM
- 产品 - Dynamics 365 Sales（Products - Dynamics 365 Sales） — Page 5348 · 角色：SLM
- 联系人 - Dynamics 365 Sales（Contacts - Dynamics 365 Sales） — Page 5342 · 角色：SLM
- 耦合数据同步错误（Coupled Data Synchronization Errors） — Page 5333 · 角色：SLM, SRV, PM

**设置（Setup）**

- 订单承诺设置（Order Promising Setup） — Page 99000958 · 角色：SLM
- 报表选择 销售（Report Selections Sales） — Page 306 · 角色：SLM, ADM
- 标准销售代码（Standard Sales Codes） — Page 172 · 角色：SLM, PSB
- 物料折扣组（Item Discount Groups） — Page 513 · 又名：物料折扣组（Item Disc. Groups） · 角色：SLM, PUR, PSB, SRM, SM
- 装运方式（Shipment Methods） — Page 11 · 角色：SLM, PUR
- 货运代理（Shipping Agents） — Page 428 · 又名：货运代理（Shipping Agent） · 角色：SLM, IM, SRW, WW
- 退货原因（Return Reasons） — Page 6635 · 角色：SLM, PUR
- 客户模板（Customer Templates） — Page 1381 · 角色：SLM

**设置（Setup） › 销售分析（Sales Analysis）**

- 销售分析列模板（Sales Analysis Column Templates） — Report 7117 · 角色：SLM
- 销售分析行模板（Sales Analysis Line Templates） — Report 7114 · 角色：SLM

**设置（Setup） › 客户（Customer）**

- 客户价格组（Customer Price Groups） — Page 7 · 角色：SLM, SRM
- 客户折扣组（Customer Discount Groups） — Page 512 · 角色：SLM

**设置（Setup） › 物料（Item）**

- 非库存物料设置（Nonstock Item Setup） — Page 5732 · 角色：SLM, PUR, WHS

**设置（Setup） › 营销（Marketing）**

- 营销设置（Marketing Setup） — Page 5094 · 角色：SLM
- 互动模板设置（Interaction Template Setup） — Page 5186 · 角色：SLM
- 业务关系（Business Relations） — Page 5060 · 角色：SLM
- 行业组（Industry Groups） — Page 5066 · 角色：SLM
- Web 来源（Web Sources） — Page 5069 · 角色：SLM
- 岗位职责（Job Responsibilities） — Page 5080 · 角色：SLM
- 组织层级（Organizational Levels） — Page 5085 · 角色：SLM
- 互动组（Interaction Groups） — Page 5074 · 角色：SLM
- 互动模板（Interaction Templates） — Page 5075 · 角色：SLM
- 称谓（Salutations） — Page 5153 · 角色：SLM
- 邮寄组（Mailing Groups） — Page 5063 · 角色：SLM
- 营销活动状态（Campaign Status） — Page 5090 · 角色：SLM
- 销售周期（Sales Cycles） — Page 5119 · 角色：SLM, SRM
- 关闭商机代码（Close Opportunity Codes） — Page 5133 · 角色：SLM
- 问卷设置（Questionnaire Setup） — Page 5109 · 角色：SLM
- 活动（Activities） — Page 5103 · 角色：SLM

**已过账单据（Posted Documents）**

- 销售框架订单归档（Blanket Sales Order Archives） — Page 6622 · 角色：SOP, SRM

**销售与采购（Sales & Purchases）**

- 已下达（Released） — Page 9305 · 视图：`where (Status = filter (Released))` · 角色：IM, SRW
- 部分已发货（Partially Shipped） — Page 9305 · 视图：`where (Status = filter (Released), "Completely Shipped" = filter (false))` · 角色：IM, SRW

**（仅在首页导航栏出现 / Embedding）**

- 余额（Balance） — Page 22 · 视图：`where ("Balance (LCY)" = filter (<> 0))` · 角色：ACC*, ACM*, BK*, PSB*, ARA*, AR*
- 已发货未开票（Shipped Not Invoiced） — Page 9305 · 视图：`where ("Shipped Not Invoiced" = const (true))` · 角色：SOP*
- 已全部发货未开票（Completely Shipped Not Invoiced） — Page 9305 · 视图：`where ("Completely Shipped" = const (true), "Shipped Not Invoiced" = const (true))` · 角色：SOP*
- 未结（Open） — Page 9305 · 视图：`where (Status = filter (Open))` · 角色：SM*
- 未结（Open） — Page 9301 · 视图：`where (Status = filter (Open))` · 角色：SM*
- 销售分析报表（Sales Analysis Report） — Page 9376 · 视图：`where ("Analysis Area" = filter (Sales))` · 角色：PRES*

### 采购（Purchasing）

- 供应商（Vendors） — Page 27 · 角色：BM, FIN, PUR, WHS, TM, SOP, PP, IM, SRW, WW, ACC*, ACM*, BK*, PSB*, PA*, APA*, APC*
- 收到的单据（Incoming Documents） — Page 190 · 角色：BM, FIN, TM, ACC*, ACM*
- 采购报价单（Purchase Quotes） — Page 9306 · 角色：BM, PUR, TM, SOP, APA, PA*
- 采购订单（Purchase Orders） — Page 9307 · 角色：BM, PUR, WHS, MFG, TM, SOP, PM, PP, IM, SRW, ACC*, ACM*, BK*, PSB*, PA*, SSC*, SSF*, APC*
- 采购框架订单（Blanket Purchase Orders） — Page 9310 · 角色：BM, PUR, TM, SOP, PP, PA*
- 采购发票（Purchase Invoices） — Page 9308 · 角色：BM, FIN, PUR, TM, SOP, PM, APA, ACC*, BK*, PA*, APC*
- 采购贷项通知单（Purchase Credit Memos） — Page 9309 · 角色：BM, FIN, PUR, TM, SOP, PM, APA, PA*, APC*
- 采购退货单（Purchase Return Orders） — Page 9311 · 角色：BM, PUR, WHS, SOP, SRW, PA*, APC*
- 已过账采购发票（Posted Purchase Invoices） — Page 146 · 角色：BM, FIN, PUR, WHS, ACC, ACM, BK, PSB, TM, SOP, PA, PM, ARA, APA, APC
- 已过账采购贷项通知单（Posted Purchase Credit Memos） — Page 147 · 角色：BM, FIN, PUR, WHS, ACC, ACM, BK, PSB, TM, SOP, PA, PM, ARA, APA, APC
- 已过账采购收货单（Posted Purchase Receipts） — Page 145 · 角色：BM, FIN, PUR, WHS, BK, PSB, TM, SOP, PA, PM, IM, SRW, APC
- 已过账采购退货发货单（Posted Purchase Return Shipments） — Page 6652 · 又名：已过账退货发货单（Posted Return Shipments） · 角色：BM, FIN, PUR, WHS, BK, SOP, PA, IM, SRW, APC
- 调拨单（Transfer Orders） — Page 5742 · 角色：PUR, WHS, MFG, SOP, PP*, SSC*, SSF*, IM*, SRW*, WW*
- 外协工作表（Subcontracting Worksheets） — Page 20504 ［应用：Subcontracting］ · 角色：PUR, MFG
- 外协工作表（已过时）（Subcontracting Worksheets (Obsolete)） — Page 99000886 ［应用：BaseApp］ （已过时） · 角色：PUR, MFG
- 供应商发票折扣（Vendor Invoice Discounts） — Page 28 · 又名：供应商发票折扣（Vend. Invoice Discounts） · 角色：PSB, SRM, SM

**应付款（Payables） › 日记账（Journals）**

- 采购日记账（Purchase Journals） — Page 254 · 角色：FIN, PUR

**应付款（Payables） › 登记簿/分录（Registers/Entries）**

- 供应商分类账分录（Vendor Ledger Entries） — Page 29 · 角色：FIN, PUR
- 供应商明细分类账分录（Detailed Vendor Ledger Entries） — Page 574 · 角色：FIN, PUR
- 贷记转账登记簿（Credit Transfer Registers） — Page 1205 · 角色：FIN
- 员工分类账分录（Employee Ledger Entries） — Page 5237 · 角色：FIN
- 员工明细分类账分录（Detailed Employee Ledger Entries） — Page 5238 · 角色：FIN

**应付款（Payables） › 报表（Reports）**

- 应付账款账龄（Excel）（Aged Accounts Payable (Excel)） — Report 4403 ［应用：ExcelReports］ · 角色：FIN
- 应付账款账龄（已过时）（Aged Accounts Payable (Obsolete)） — Report 322 （已过时） · 角色：FIN
- 暂缓付款（已过时）（Payments on Hold (Obsolete)） — Report 319 （已过时） · 角色：FIN
- 采购统计（Purchase Statistics） — Report 312 · 角色：FIN, PUR, APA
- 供应商物料目录（Vendor Item Catalog） — Report 320 · 角色：FIN, PUR
- 供应商登记簿（Vendor Register） — Report 303 · 角色：FIN
- 供应商 - 截至日期余额（Vendor - Balance to Date） — Report 321 · 角色：FIN, PUR
- 供应商 - 明细试算平衡表（Vendor - Detail Trial Balance） — Report 304 · 角色：FIN, PUR
- 供应商 - 标签（Vendor - Labels） — Report 310 · 角色：FIN
- 供应商 - 清单（已过时）（Vendor - List (Obsolete)） — Report 301 （已过时） · 角色：FIN, PUR
- 供应商 - 订单明细（Vendor - Order Detail） — Report 308 · 角色：FIN
- 供应商 - 订单汇总（Vendor - Order Summary） — Report 307 · 角色：FIN
- 供应商 - 采购清单（Vendor - Purchase List） — Report 309 · 角色：FIN, PUR
- 供应商 - 排名清单（Excel）（Vendor - Top List (Excel)） — Report 4404 ［应用：ExcelReports］ · 角色：FIN
- 供应商 - 账龄汇总（已过时）（Vendor - Summary Aging (Obsolete)） — Report 305 （已过时） · 角色：FIN, PUR
- 供应商 - 前10名清单（已过时）（Vendor - Top 10 List (Obsolete)） — Report 311 （已过时） · 角色：FIN, PUR
- 供应商 - 试算平衡表（Vendor - Trial Balance） — Report 329 · 角色：FIN, PUR
- 供应商/物料采购（Vendor/Item Purchases） — Report 313 · 角色：FIN, PUR

**应付款（Payables） › 设置（Setup）**

- 采购与应付款设置（Purchases & Payables Setup） — Page 460 · 角色：FIN, PUR

**预算与分析（Budgets & Analysis）**

- 按维度采购分析（Purchase Analysis by Dimensions） — Page 9370 · 又名：采购分析视图列表（Purchase Analysis View List） · 角色：PUR, IT
- 分析采购订单（Analyze Purchase Orders） — Query “Purch. Order Perf. Analysis” · 角色：PUR

**登记簿/分录（Registers/Entries）**

- 采购报价单存档（Purchase Quote Archives） — Page 9346 · 角色：PUR, IM
- 采购订单存档（Purchase Order Archives） — Page 9347 · 角色：PUR, IM
- 采购退货单存档（Purchase Return Order Archives） — Page 6646 · 角色：PUR, IM

**报表（Reports）**

- 库存采购订单（Inventory Purchase Orders） — Report 709 · 角色：PUR
- 库存交易明细（Inventory Transaction Detail） — Report 704 · 角色：PUR, MFG
- 库存再订货（Inventory Reorders） — Report 717 · 角色：PUR
- 物料/供应商目录（Item/Vendor Catalog） — Report 720 · 角色：PUR
- 库存 - 供应商采购（Inventory - Vendor Purchases） — Report 714 · 角色：PUR
- 采购递延汇总（Purchasing Deferral Summary） — Report 1702 · 角色：PUR

**计划（Planning）**

- 服务订单（Service Orders） — Page 9318 ［应用：BaseApp］ · 角色：PUR, WHS, SRV, SD, ST*
- 组装订单（Assembly Orders） — Page 902 · 角色：PUR, WHS, MFG, SOP, PA*, IM*, SRW*, WW*
- 项目（Projects） — Page 89 · 角色：PUR, MFG, PRJ, PM, RM*
- 计划生产订单（Planned Production Orders） — Page 9324 · 又名：计划生产订单（Planned Prod. Orders） ［应用：BaseApp］ · 角色：PUR, MFG, PP, SSC*, SSF*
- 确认计划生产订单（Firm Planned Prod. Orders） — Page 9325 · 又名：确认计划生产订单（Firm Planned Production Orders） ［应用：BaseApp］ · 角色：PUR, MFG, PP, SSC*, SSF*
- 请购工作表（Requisition Worksheets） — Page 291 · 角色：PUR, MFG
- 定期请购工作表（Recurring Requisition Worksheets） — Page 296 · 角色：PUR, MFG

**计划（Planning） › 报表（Reports）**

- 采购预留可用性（Purchase Reservation Avail.） — Report 409 · 角色：PUR
- 生产订单 - 缺料清单（Prod. Order - Shortage List） — Report 99000788 ［应用：BaseApp］ · 角色：PUR, MFG
- 生产订单 - 领料单（Prod. Order - Mat. Requisition） — Report 99000765 ［应用：BaseApp］ · 角色：PUR, WHS, MFG

**计划（Planning） › 报表（Reports） › 库存（Inventory）**

- 库存 - 成本差异（Inventory - Cost Variance） — Report 721 · 角色：PUR
- 库存 - 可用性计划（已过时）（Inventory - Availability Plan (Obsolete)） — Report 707 （已过时） · 角色：PUR
- 库存 - 可用性计划（Excel）（Inventory - Availability Plan (Excel)） — Report 719 · 角色：PUR
- 库存 - 入库调拨（Inventory - Inbound Transfer） — Report 5702 · 角色：PUR

**库存与成本核算（Inventory & Costing）**

- 库存单位(SKU)（Stockkeeping Units） — Page 5701 · 角色：PUR, WHS, MFG, PP, IM, PA*, SSC*, SSF*, MO*
- 标准成本工作表（Standard Costs Worksheet） — Page 5841 · 又名：标准成本工作表（Standard Cost Worksheets） · 角色：PUR, MFG

**库存与成本核算（Inventory & Costing） › 日记账（Journals）**

- 定期物料日记账（Recurring Item Journals） — Page 286 · 角色：PUR

**库存与成本核算（Inventory & Costing） › 报表（Reports）**

- 物料库龄构成 - 数量（已过时）（Item Age Composition - Qty. (Obsolete)） — Report 5807 （已过时） · 角色：PUR
- 物料到期 - 数量（Item Expiration - Quantity） — Report 5809 · 角色：PUR, WHS

**设置（Setup）**

- 标准采购代码（Standard Purchase Codes） — Page 177 · 角色：PUR, PSB
- 采购代码（Purchasing Codes） — Page 5727 · 角色：PUR
- 报表选择 采购（Report Selections Purchase） — Page 347 · 角色：PUR, ADM
- 请购工作表模板（Requisition Worksheet Templates） — Page 293 · 角色：PUR
- 计量单位（Units of Measure） — Page 209 · 角色：PUR, RES
- 制造商（Manufacturers） — Page 5728 · 角色：PUR
- 物料日记账模板（Item Journal Templates） — Page 102 · 角色：PUR, WHS
- 物料跟踪代码（Item Tracking Codes） — Page 6502 · 角色：PUR, WHS

**设置（Setup） › 采购分析（Purchase Analysis）**

- 采购分析列模板（Purch. Analysis Column Templates） — Report 7118 · 角色：PUR
- 采购分析行模板（Purch. Analysis Line Templates） — Report 7115 · 角色：PUR

**销售与采购（Sales & Purchases）**

- 已下达（Released） — Page 9307 · 视图：`where (Status = filter (Released))` · 角色：IM, SRW
- 部分已收货（Partially Received） — Page 9307 · 视图：`where (Status = filter (Released), "Completely Received" = filter (false))` · 角色：IM, SRW
- 采购退货单（Purchase Return Orders） — Page 9311 · 视图：`where ("Document Type" = filter ("Return Order"))` · 角色：IM

**已过账单据（Posted Documents）**

- 采购框架订单归档（Blanket Purchase Order Archives） — Page 6625 · 角色：IM

**采购单据（Purchase Documents）**

- 采购订单（Purchase Orders） — Page 56 · 角色：APA

**（仅在首页导航栏出现 / Embedding）**

- 余额（Balance） — Page 27 · 视图：`where ("Balance (LCY)" = filter (<> 0))` · 角色：ACC*, ACM*, BK*, PSB*, APC*
- 付款暂缓（Payment on Hold） — Page 27 · 视图：`where (Blocked = filter (Payment))` · 角色：BK*
- 待确认（Pending Confirmation） — Page 9307 · 视图：`where (Status = filter (Open))` · 角色：PA*
- 部分已交付（Partially Delivered） — Page 9307 · 视图：`where (Status = filter (Released), Receive = filter (true), "Completely Received" = filter (false))` · 角色：PA*
- 采购分析报表（Purchase Analysis Reports） — Page 9375 · 视图：`where ("Analysis Area" = filter (Purchase))` · 角色：PA*
- 采购退货单（Purchase Return Orders） — Page 6643 · 角色：APA*

### 成本会计（Cost Accounting）

- 成本中心表（Chart of Cost Centers） — Page 1122 · 又名：成本中心（Cost Centers） · 角色：FIN, ACC, ACM
- 成本对象表（Chart of Cost Objects） — Page 1123 · 又名：成本对象（Cost Objects） · 角色：FIN, ACC, ACM
- 成本类型表（Chart of Cost Types） — Page 1100 · 又名：成本类型（Cost Types） · 角色：FIN, ACC, ACM
- 成本分摊（Cost Allocations） — Page 1102 · 角色：FIN, ACC, ACM
- 成本预算（Cost Budgets） — Page 1116 · 角色：FIN, ACC, ACM
- 成本日记账（Cost Journals） — Page 1108 · 角色：FIN

**登记簿（Registers）**

- 成本登记簿（Cost Registers） — Page 1104 · 又名：成本会计登记簿（Cost Accounting Registers） · 角色：FIN, ACC, ACM
- 成本预算登记簿（Cost Budget Registers） — Page 1121 · 又名：成本会计预算登记簿（Cost Accounting Budget Registers） · 角色：FIN, ACC, ACM

**报表（Reports） › 设置信息（Setup Information）**

- 成本分摊（Cost Allocations） — Report 1129 · 角色：FIN

**报表（Reports） › 分录（Entries）**

- 成本会计日记账（Cost Acctg. Journal） — Report 1128 · 角色：FIN
- 成本类型明细（Cost Types Details） — Report 1125 · 角色：FIN

**报表（Reports） › 成本与收入（Cost & Revenue）**

- 成本会计报表（Cost Acctg. Statement） — Report 1126 · 角色：FIN
- 成本会计报表（按期间）（Cost Acctg. Stmt. per Period） — Report 1123 · 角色：FIN
- 成本会计分析（Cost Acctg. Analysis） — Report 1127 · 角色：FIN

**报表（Reports） › 成本预算（Cost Budget）**

- 成本会计报表/预算（Cost Acctg. Statement/Budget） — Report 1133 · 角色：FIN
- 成本会计余额/预算（Cost Acctg. Balance/Budget） — Report 1138 · 角色：FIN

**设置（Setup）**

- 成本会计设置（Cost Accounting Setup） — Page 1113 · 角色：FIN
- 成本日记账模板（Cost Journal Templates） — Page 1107 · 角色：FIN

### 固定资产（Fixed Assets）

- 保险（Insurance） — Page 5645 · 角色：FIN, ACC, ACM
- 计算折旧...（Calculate Depreciation...） — Report 5692 · 角色：FIN
- 固定资产指数调整...（Index Fixed Assets...） — Report 5690 · 角色：FIN
- 保险指数调整...（Index Insurance...） — Report 5691 · 角色：FIN
- 固定资产总账日记账（Fixed Assets G/L Journals） — Page 251 · 视图：`where ("Template Type" = const (Assets), Recurring = const (false))` · 角色：ACC, ACM
- 固定资产日记账（Fixed Assets Journals） — Page 5633 · 视图：`where (Recurring = const (false))` · 又名：固定资产日记账（FA Journals） · 角色：ACC, ACM, PSB
- 固定资产重分类日记账（Fixed Assets Reclass. Journals） — Page 5640 · 角色：ACC, ACM
- 保险日记账（Insurance Journals） — Page 5655 · 角色：ACC, ACM
- 定期固定资产日记账（Recurring Fixed Asset Journals） — Page 5633 · 视图：`where (Recurring = const (true))` · 角色：ACC, ACM

**日记账（Journals）**

- 固定资产总账日记账（FA G/L Journals） — Page 5628 · 角色：FIN
- 固定资产日记账（FA Journals） — Page 5629 · 角色：FIN
- 固定资产重分类日记账（FA Reclassification Journals） — Page 5636 · 角色：FIN
- 保险日记账（Insurance Journals） — Page 5651 · 角色：FIN
- 定期固定资产日记账（Recurring Fixed Asset Journals） — Page 5634 · 角色：FIN

**报表（Reports） › 固定资产（Fixed Assets）**

- 分析固定资产（Analyze Fixed Assets） — Query “Fixed Assets Analysis” · 角色：FIN
- 固定资产过账组 - 净变动（FA Posting Group - Net Change） — Report 5611 · 角色：FIN
- 固定资产登记簿（FA Register） — Report 5603 · 角色：FIN
- 固定资产购置列表（FA Acquisition List） — Report 5608 · 角色：FIN
- 固定资产分析（Excel）（Fixed Asset Analysis (Excel)） — Report 4412 ［应用：ExcelReports］ · 角色：FIN
- 固定资产分析（已过时）（FA Analysis (Obsolete)） — Report 5600 （已过时） · 角色：FIN
- 固定资产账面价值 01（FA Book Value 01） — Report 5605 · 角色：FIN
- 固定资产账面价值 02（FA Book Value 02） — Report 5606 · 角色：FIN
- 固定资产明细（Excel）（Fixed Asset Details (Excel)） — Report 4411 ［应用：ExcelReports］ · 角色：FIN
- 固定资产明细（已过时）（FA Details (Obsolete)） — Report 5604 （已过时） · 角色：FIN
- 固定资产总账分析（FA G/L Analysis） — Report 5610 · 角色：FIN
- 固定资产列表（FA List） — Report 5601 · 角色：FIN
- 固定资产预计价值（Excel）（Fixed Asset Projected Value (Excel)） — Report 4413 ［应用：ExcelReports］ · 角色：FIN
- 固定资产预计价值（已过时）（FA Projected Value (Obsolete)） — Report 5607 （已过时） · 角色：FIN

**报表（Reports） › 保险（Insurance）**

- 未投保固定资产（Uninsured FAs） — Report 5626 · 角色：FIN
- 保险登记簿（Insurance Register） — Report 5623 · 角色：FIN
- 保险分析（Insurance Analysis） — Report 5620 · 角色：FIN
- 保险承保明细（Insurance Coverage Details） — Report 5624 · 角色：FIN
- 保险列表（Insurance List） — Report 5621 · 角色：FIN
- 固定资产投保总价值（FA Total Value Insured） — Report 5625 · 角色：FIN

**报表（Reports） › 维护（Maintenance）**

- 维护登记簿（Maintenance Register） — Report 5633 · 角色：FIN
- 维护分析（Maintenance Analysis） — Report 5630 · 角色：FIN
- 维护明细（Maintenance Details） — Report 5634 · 角色：FIN
- 维护下次服务（Maintenance Next Service） — Report 5635 · 角色：FIN

**登记簿/分录（Registers/Entries）**

- 固定资产登记簿（FA Registers） — Page 5627 · 角色：FIN
- 保险登记簿（Insurance Registers） — Page 5656 · 角色：FIN
- 固定资产分类账分录（FA Ledger Entries） — Page 5604 · 角色：FIN
- 维护分类账分录（Maintenance Ledger Entries） — Page 5641 · 角色：FIN
- 保险承保分类账分录（Insurance Coverage Ledger Entries） — Page 5647 · 角色：FIN

**设置（Setup）**

- 固定资产设置（FA Setup） — Page 5607 · 角色：FIN
- 固定资产类别（FA Classes） — Page 5615 · 角色：FIN
- 固定资产子类别（FA Subclasses） — Page 5616 · 角色：FIN
- 固定资产地点（FA Locations） — Page 5617 · 角色：FIN
- 保险类型（Insurance Types） — Page 5648 · 角色：FIN
- 维护（Maintenance） — Page 5642 · 角色：FIN
- 折旧账簿（Depreciation Books） — Page 5611 · 角色：FIN
- 折旧表（Depreciation Tables） — Page 5663 · 角色：FIN
- 固定资产日记账模板（FA Journal Templates） — Page 5630 · 角色：FIN
- 固定资产重分类日记账模板（FA Reclassification Journal Template） — Page 5637 · 角色：FIN
- 保险日记账模板（Insurance Journal Templates） — Page 5652 · 角色：FIN

### 库存（Inventory）

- 库存期间（Inventory Periods） — Page 5828 · 角色：FIN
- 实物盘点期间（Physical Inventory Counting Periods） — Page 7381 · 角色：FIN, WHS
- 核销工作表（Application Worksheet） — Page 521 · 角色：FIN
- 物料跟踪（Item Tracking） — Page 6503 · 角色：SOP
- 物料重分类日记账（Item Reclassification Journals） — Page 262 · 视图：`where ("Template Type" = const (Transfer), Recurring = const (false))` · 又名：物料重分类日记账（Item Reclass. Journals） · 角色：SOP, PP, IM, SRW
- 直运发货（Drop Shipments） — Page 516 · 视图：`where ("Drop Shipment" = const (true))` · 角色：SOP

**成本核算（Costing）**

- 调整物料成本/价格（Adjust Item Costs/Prices） — Report 794 · 角色：FIN, SLM, PUR
- 调整成本 - 物料分录...（Adjust Cost - Item Entries...） — Report 795 · 又名：调整成本物料分录（Adjust Cost Item Entries） · 角色：FIN, PUR
- 更新单位成本...（Update Unit Costs...） — Report 99001014 ［应用：BaseApp］ · 角色：FIN, MFG
- 库存成本过账到总账（Post Inventory Cost to G/L） — Report 1002 · 角色：FIN

**日记账（Journals）**

- 物料日记账（Item Journals） — Page 40 · 角色：FIN, PUR, WHS
- 物料重分类日记账（Item Reclassification Journals） — Page 393 · 角色：FIN, PUR, WHS
- 实物盘点日记账（Physical Inventory Journals） — Page 392 · 角色：FIN, WHS
- 重估日记账（Revaluation Journals） — Page 5803 · 角色：FIN, WHS, MFG
- 物料日记账（Item Journals） — Page 262 · 视图：`where ("Template Type" = const (Item), Recurring = const (false))` · 角色：PSB, SOP, PM, PP, IM, SRW, PA*, SD*
- 实物盘点日记账（Physical Inventory Journals） — Page 262 · 视图：`where ("Template Type" = const ("Phys. Inventory"), Recurring = const (false))` · 又名：实物盘点日记账（Phys. Inventory Journals） · 角色：PSB, SOP, IM, SRW
- 重估日记账（Revaluation Journals） — Page 262 · 视图：`where ("Template Type" = const (Revaluation), Recurring = const (false))` · 角色：PSB, PP, SSF
- 定期物料日记账（Recurring Item Journals） — Page 262 · 视图：`where ("Template Type" = const (Item), Recurring = const (true))` · 角色：PM
- 消耗日记账（Consumption Journals） — Page 262 · 视图：`where ("Template Type" = const (Consumption), Recurring = const (false))` · 角色：PP, SSC, SSF, MO*
- 产出日记账（Output Journals） — Page 262 · 视图：`where ("Template Type" = const (Output), Recurring = const (false))` · 角色：PP, SSC, SSF, MO*
- 定期消耗日记账（Recurring Consumption Journals） — Page 262 · 视图：`where ("Template Type" = const (Consumption), Recurring = const (true))` · 角色：PP, SSF
- 定期产出日记账（Recurring Output Journals） — Page 262 · 视图：`where ("Template Type" = const (Output), Recurring = const (true))` · 角色：PP, SSF
- 产能日记账（Capacity Journals） — Page 262 · 视图：`where ("Template Type" = const (Capacity), Recurring = const (false))` · 角色：PP, SSC, MO*
- 定期产能日记账（Recurring Capacity Journals） — Page 262 · 视图：`where ("Template Type" = const (Capacity), Recurring = const (true))` · 角色：PP, SSC, MO*

**报表（Reports）**

- 按地点分析库存（Analyze Inventory by Location） — Query “Inventory by Location” · 角色：FIN, WHS
- 库存计价（Inventory Valuation） — Report 1001 · 角色：FIN
- 生产订单 - 在制品（Production Order - WIP） — Report 5802 ［应用：BaseApp］ · 角色：FIN, MFG
- 库存 - 列表（Inventory - List） — Report 701 · 角色：FIN, PUR
- 库存计价 - 成本明细（Invt. Valuation - Cost Spec.） — Report 5801 · 角色：FIN, PUR
- 物料库龄构成 - 金额（Item Age Composition - Value） — Report 5808 · 角色：FIN, PUR
- 物料登记簿 - 金额（Item Register - Value） — Report 5805 · 角色：FIN, PUR
- 实物盘点清单（Physical Inventory List） — Report 722 · 角色：FIN
- 状态（Status） — Report 706 · 角色：FIN, MFG
- 成本份额明细（Cost Shares Breakdown） — Report 5848 ［应用：BaseApp］ · 角色：FIN, MFG
- 物料登记簿 - 数量（Item Register - Quantity） — Report 703 · 角色：FIN, PUR, MFG
- 物料维度 - 明细（Item Dimensions - Detail） — Report 7150 · 角色：FIN, SLM, PUR
- 物料维度 - 合计（Item Dimensions - Total） — Report 7151 · 角色：FIN, SLM, PUR
- 库存 - 总账对账（Inventory - G/L Reconciliation） — Page 5845 · 角色：FIN

**设置（Setup）**

- 库存过账设置（Inventory Posting Setup） — Page 5826 · 角色：FIN
- 库存设置（Inventory Setup） — Page 461 · 角色：FIN, SLM, PUR, WHS
- 物料类别（Item Categories） — Page 5730 · 角色：FIN
- 舍入方法（Rounding Methods） — Page 65 · 角色：FIN, RES
- 分析类型（Analysis Types） — Page 7110 · 角色：FIN, SLM, PUR
- 按维度库存分析（Inventory Analysis by Dimensions） — Page 9372 · 又名：库存分析视图列表（Inventory Analysis View List） · 角色：FIN, IT
- 库存分析列模板（Invt. Analysis Column Templates） — Report 7119 · 角色：FIN
- 库存分析行模板（Invt. Analysis Line Templates） — Report 7116 · 角色：FIN
- 组装设置（Assembly Setup） — Page 905 · 角色：WHS
- ABC 分析设置（ABC Analysis Setup） — Page 7160 · 角色：WHS
- 仓位地点（Locations） — Page 15 · 角色：WHS, SOP, IM, SRW
- 调拨路线（Transfer Routes） — Page 5747 · 角色：WHS
- 创建库存单位(SKU)（Create Stockkeeping Unit） — Report 5706 · 角色：WHS
- 报表选择 库存（Report Selections Inventory） — Page 5754 · 角色：WHS, ADM

**工作表（Worksheets）**

- 请购工作表（Requisition Worksheets） — Page 295 · 视图：`where ("Template Type" = const ("Req."), Recurring = const (false))` · 角色：PSB, PP, PA*, SSC*, SSF*, SD*
- 计划工作表（Planning Worksheets） — Page 295 · 视图：`where ("Template Type" = const (Planning), Recurring = const (false))` · 角色：PP
- 外协工作表（已过时）（Subcontracting Worksheets (Obsolete)） — Page 295 · 视图：`where ("Template Type" = const ("For. Labor"), Recurring = const (false))` （已过时） · 角色：PP, PA*, SSC*, SSF*
- 标准成本工作表（Standard Cost Worksheet） — Page 5840 · 又名：标准成本工作表（Standard Cost Worksheets） · 角色：PP, PA*, SSF*

**已过账单据（Posted Documents）**

- 已过账实物盘点单（Posted Phys. Invt. Orders） — Page 5884 · 角色：IM, SRW
- 已过账实物盘点记录（Posted Phys. Invt. Recordings） — Page 5888 · 角色：IM, SRW

**（仅在首页导航栏出现 / Embedding）**

- 库存分析报表（Inventory Analysis Reports） — Page 9377 · 视图：`where ("Analysis Area" = filter (Inventory))` · 角色：PA*
- 原材料（Raw Materials） — Page 31 · 视图：`where ("Low-Level Code" = filter (> 0), "Replenishment System" = const (Purchase), "Production BOM No." = filter (= ''))` · 角色：SSC*, SSF*, MO*
- 实物盘点单（Physical Inventory Orders） — Page 5876 · 角色：IM*, SRW*
- 实物盘点记录（Physical Inventory Recordings） — Page 5880 · 角色：IM*, SRW*
- 销售预算（Sales Budgets） — Page 7132 · 视图：`where ("Analysis Area" = filter (Sales))` · 角色：PRES*

### 营销（Marketing）

- 营销活动（Campaigns） — Page 5087 · 角色：SLM, SRM, SM*
- 细分（Segments） — Page 5093 · 又名：活动细分（Active Segments） · 角色：SLM, SRM, SM*
- 已记录细分（Logged Segments） — Page 5139 · 角色：SLM, SRM*
- 营销活动 - 明细（Campaign - Details） — Report 5060 · 角色：SLM
- 任务（Tasks） — Page 5096 · 角色：PSB, SM*

**登记簿/分录（Registers/Entries）**

- 营销活动分录（Campaign Entries） — Page 5089 · 角色：SLM
- 商机分录（Opportunity Entries） — Page 5130 · 角色：SLM
- 互动日志分录（Interaction Log Entries） — Page 5076 · 角色：SLM

### 仓库（Warehouse）

**订单与联系人（Orders & Contacts）**

- 已下达生产订单（Released Prod. Orders） — Page 9326 · 又名：已下达生产订单（Released Production Orders） ［应用：BaseApp］ · 角色：WHS, MFG, PP, SSC*, SSF*, MO*, IM*, SRW*

**订单与联系人（Orders & Contacts） › 报表（Reports）**

- 退货单确认（Return Order Confirmation） — Report 6631 · 角色：WHS

**计划与运营（Planning & Operations）**

- 库位内容（Bin Contents） — Page 7374 · 角色：WHS
- 创建库存上架/拣货（Create Invt. Put-away/Pick） — Report 7323 · 角色：WHS
- 拣货工作表（Pick Worksheets） — Page 7345 · 角色：WHS
- 上架工作表（Put-away Worksheets） — Page 7352 · 角色：WHS
- 移动工作表（Movement Worksheets） — Page 7351 · 角色：WHS
- 内部移动（Internal Movements） — Page 7400 · 角色：WHS, IM*
- 库存收货单（Inventory Receipts） — Page 6563 · 角色：WHS
- 库存发货单（Inventory Shipments） — Page 6566 · 角色：WHS

**计划与运营（Planning & Operations） › 仓库单据（Warehouse Documents）**

- 仓库收货单（Warehouse Receipts） — Page 7332 · 角色：WHS, SRW*, WW*
- 仓库发货单（Warehouse Shipments） — Page 7339 · 角色：WHS, SRW*, WW*

**计划与运营（Planning & Operations） › 已过账单据（Posted Documents）**

- 已过账组装订单（Posted Assembly Orders） — Page 922 · 角色：WHS, PA, IM, SRW
- 已过账调拨收货单（Posted Transfer Receipts） — Page 5753 · 角色：WHS, SOP, IM, SRW
- 已过账调拨发货单（Posted Transfer Shipments） — Page 5752 · 角色：WHS, SOP, IM, SRW
- 已过账直接调拨（Posted Direct Transfers） — Page 6783 · 角色：WHS
- 已过账仓库收货单（Posted Whse. Receipts） — Page 7333 · 又名：已过账仓库收货单（Posted Whse Receipts） · 角色：WHS, IM, SRW, WW
- 已过账仓库发货单（Posted Whse. Shipments） — Page 7340 · 又名：已过账仓库发货单（Posted Whse Shipments） · 角色：WHS, IM, SRW
- 已过账库存上架（Posted Invt. Put-away） — Page 7394 · 又名：已过账库存上架（Posted Invt. Put-aways） · 角色：WHS, IM
- 已过账库存拣货（Posted Invt. Pick） — Page 7395 · 又名：已过账库存拣货（Posted Invt. Picks） · 角色：WHS, IM
- 已过账库存收货单（Posted Inventory Receipts） — Page 6569 · 角色：WHS
- 已过账库存发货单（Posted Inventory Shipments） — Page 6572 · 角色：WHS

**计划与运营（Planning & Operations） › 登记簿/分录（Registers/Entries）**

- 已登记上架（Registered Put-aways） — Page 9343 · 角色：WHS, IM, SRW, WW
- 已登记拣货（Registered Picks） — Page 9344 · 角色：WHS, IM, SRW, WW
- 已登记移动（Registered Movements） — Page 9345 · 角色：WHS, IM, SRW, WW
- 已登记库存移动（Registered Invt. Movement） — Page 7386 · 又名：已登记库存移动（Registered Invt. Movements） · 角色：WHS, IM
- 仓库登记簿（Warehouse Registers） — Page 7325 · 角色：WHS
- 物料登记簿（Item Registers） — Page 117 · 角色：WHS, MFG, PM
- 物料分类账分录（Item Ledger Entries） — Page 38 · 角色：WHS
- 实物盘点分类账分录（Physical Inventory Ledger Entries） — Page 390 · 角色：WHS
- 仓库分录（Warehouse Entries） — Page 7318 · 角色：WHS

**计划与运营（Planning & Operations） › 报表（Reports）**

- 仓库发货状态（Whse. Shipment Status） — Report 7313 · 角色：WHS
- 生产订单拣货清单（Prod. Order Picking List） — Report 99000766 ［应用：BaseApp］ · 角色：WHS, MFG
- 外协商派工单（Subcontractor Dispatch List） — Report 99000789 ［应用：BaseApp］ · 角色：WHS, MFG
- 库存拣货清单（Inventory Picking List） — Report 813 · 角色：WHS

**货物处理（Goods Handling） › 逐单（Order by Order）**

- 库存上架（Inventory Put-aways） — Page 9315 · 角色：WHS, SSC*, SSF*, MO*, IM*
- 库存拣货（Inventory Picks） — Page 9316 · 角色：WHS, SSC*, SSF*, MO*, IM*
- 库存移动（Inventory Movements） — Page 9330 · 角色：WHS, IM*

**货物处理（Goods Handling） › 多个订单（Multiple Orders）**

- 上架（Put-aways） — Page 9312 · 又名：上架（Put-away） · 角色：WHS, SRW*, WW*
- 拣货（Picks） — Page 9313 · 角色：WHS, SRW*, WW*
- 移动（Movements） — Page 9314 · 角色：WHS, SRW*, WW*
- 仓库内部拣货（Whse. Internal Picks） — Page 7359 · 又名：内部拣货（Internal Picks） · 角色：WHS, IM, SRW
- 仓库内部上架（Whse. Internal Put-aways） — Page 7356 · 又名：内部上架（Internal Put-aways） · 角色：WHS, IM, SRW

**货物处理（Goods Handling） › 库位（Bins）**

- 库位创建工作表（Bin Creation Worksheet） — Page 7372 · 角色：WHS
- 库位内容创建工作表（Bin Content Creation Worksheet） — Page 7371 · 角色：WHS

**货物处理（Goods Handling） › 日记账（Journals）**

- 仓库物料日记账（Whse. Item Journals） — Page 7324 · 角色：WHS
- 仓库重分类日记账（Whse. Reclass. Journals） — Page 7365 · 角色：WHS
- 仓库实物盘点日记账（Whse. Phys. Invt. Journals） — Page 7326 · 角色：WHS

**货物处理（Goods Handling） › 报表（Reports）**

- 仓库实物盘点清单（Whse. Phys. Inventory List） — Report 7307 · 角色：WHS
- 仓库登记簿 - 数量（Warehouse Register - Quantity） — Report 7303 · 角色：WHS
- 仓库库位清单（Warehouse Bin List） — Report 7319 · 角色：WHS
- 仓库调整库位（Whse. Adjustment Bin） — Report 7320 · 角色：WHS
- 库存上架清单（Inventory Put-away List） — Report 7322 · 角色：WHS
- 仓库移动（Warehouse Movement） — Report 7301 · 角色：WHS
- 仓库已过账收货单（Whse. Posted Receipt） — Report 7308 · 角色：WHS
- 仓库已过账发货单（Whse. Posted Shipment） — Report 7309 · 角色：WHS
- 仓库收货单（Whse. Receipt） — Report 7316 · 角色：WHS
- 仓库发货单（Whse. Shipment） — Report 7317 · 角色：WHS

- 库位类型（Bin Types） — Page 7306 · 角色：WHS
- 仓库类别（Warehouse Classes） — Page 7308 · 角色：WHS
- 特殊设备（Special Equipment） — Page 7309 · 角色：WHS
- 仓库员工（Warehouse Employees） — Page 7328 · 角色：WHS
- 仓库设置（Warehouse Setup） — Page 5775 · 角色：WHS

**模板（Templates）**

- 库位模板（Bin Templates） — Page 7367 · 角色：WHS
- 上架模板（Put-away Templates） — Page 7314 · 角色：WHS
- 库位创建工作表模板（Bin Creation Worksheet Templates） — Page 7370 · 角色：WHS
- 仓库日记账模板（Whse. Journal Templates） — Page 7321 · 角色：WHS
- 仓库工作表模板（Whse. Worksheet Templates） — Page 7353 · 角色：WHS

**ADCS**

- ADCS 用户（ADCS Users） — Page 7710 · 角色：WHS
- 迷你表单（Miniforms） — Page 7703 · 角色：WHS
- 迷你表单功能组（Miniform Functions Group） — Page 7704 · 角色：WHS

**参考数据（Reference Data）**

- 库位内容（Bin Contents） — Page 7305 · 角色：IM, SRW*, WW*

**日记账（Journals）**

- 仓库物料日记账（Warehouse Item Journals） — Page 7329 · 视图：`where ("Template Type" = const (Item))` · 角色：IM, SRW, WW
- 仓库重分类日记账（Warehouse Reclassification Journals） — Page 7329 · 视图：`where ("Template Type" = const (Reclassification))` · 角色：IM, SRW
- 仓库实物盘点日记账（Warehouse Physical Inventory Journals） — Page 7329 · 视图：`where ("Template Type" = const ("Physical Inventory"))` · 角色：IM, SRW, WW

**工作表（Worksheet）**

- 上架工作表（Put-away Worksheets） — Page 7346 · 视图：`where ("Template Type" = const ("Put-away"))` · 角色：IM, SRW, WW
- 拣货工作表（Pick Worksheets） — Page 7346 · 视图：`where ("Template Type" = const (Pick))` · 角色：IM, SRW, WW
- 移动工作表（Movement Worksheets） — Page 7346 · 视图：`where ("Template Type" = const (Movement))` · 角色：IM, SRW, WW

**（仅在首页导航栏出现 / Embedding）**

- 已下达（Released） — Page 7339 · 视图：`sorting ("No.") where (Status = filter (Released))` · 角色：SRW*, WW*
- 部分已拣货（Partially Picked） — Page 7339 · 视图：`where ("Document Status" = filter ("Partially Picked"))` · 角色：SRW*, WW*
- 已全部拣货（Completely Picked） — Page 7339 · 视图：`where ("Document Status" = filter ("Completely Picked"))` · 角色：SRW*, WW*
- 部分已发货（Partially Shipped） — Page 7339 · 视图：`where ("Document Status" = filter ("Partially Shipped"))` · 角色：SRW*, WW*
- 部分已收货（Partially Received） — Page 7332 · 视图：`where ("Document Status" = filter ("Partially Received"))` · 角色：SRW*, WW*
- 未分配（Unassigned） — Page 9313 · 视图：`where ("Assigned User ID" = filter (''))` · 角色：SRW*
- 未分配（Unassigned） — Page 9312 · 视图：`where ("Assigned User ID" = filter (''))` · 角色：SRW*
- 未分配（Unassigned） — Page 9314 · 视图：`where ("Assigned User ID" = filter (''))` · 角色：SRW*

### 组装（Assembly）

- 资源（Resources） — Page 77 · 角色：WHS, RES, PSB, PM, RM*
- 计划工作表（Planning Worksheets） — Page 99000852 · 角色：WHS, MFG

**报表（Reports）**

- 物料 - 可生产量（时间线）（Item - Able to Make (Timeline)） — Report 5871 · 角色：WHS, MFG
- 物料清单(BOM)成本份额分布（BOM Cost Share Distribution） — Report 5872 · 角色：WHS, MFG

**报表（Reports） › 组装物料清单(BOM)（Assembly BOM）**

- 用途清单（Where-Used List） — Report 809 · 角色：WHS
- 组装物料清单(BOM)（Assembly BOMs） — Report 801 · 角色：WHS
- 组装物料清单(BOM) - 原材料（Assembly BOM - Raw Materials） — Report 810 · 角色：WHS
- 组装物料清单(BOM) - 子组件（Assembly BOM - Subassemblies） — Report 811 · 角色：WHS
- 组装物料清单(BOM) - 成品（Assembly BOM - End Items） — Report 812 · 角色：WHS

### 生产（Manufacturing）

**产品定义（Product Definitions）**

- 生产物料清单(BOM)（Production BOM） — Page 99000787 · 角色：MFG, PP, SSF*
- 工艺路线（Routings） — Page 99000764 · 角色：MFG, PP, SSC*, SSF*
- 产品族（Families） — Page 99000791 · 角色：MFG, PP
- 计算低层代码（Calculate Low-Level Code） — Report 152 · 角色：MFG

**产品定义（Product Definitions） › 报表（Reports）**

- 物料清单(BOM)数量展开（Quantity Explosion of BOM） — Report 99000753 · 角色：MFG
- 工艺路线单（Routing Sheet） — Report 99000787 · 角色：MFG
- 用途查询（顶层）（Where-Used (Top Level)） — Report 99000757 · 角色：MFG

**产能（Capacities）**

- 机器中心（Machine Centers） — Page 99000761 · 角色：MFG, PP, SSC*
- 工作中心（Work Centers） — Page 99000755 · 角色：MFG, PP, SSC*, SSF*
- 内部（Internal） — Page 99000755 · 视图：`where ("Subcontractor No." = filter (= ''))` · 角色：PP
- 已外协（Subcontracted） — Page 99000755 · 视图：`where ("Subcontractor No." = filter (<> ''))` · 角色：PP

**产能（Capacities） › 缺勤（Absence）**

- 已登记缺勤（Registered Absences） — Page 99000920 · 又名：已登记缺勤（Registered Absence） · 角色：MFG, PP, SSC*
- 实施已登记缺勤（Implement Registered Absence） — Report 99003801 · 角色：MFG
- 登记缺勤（按机器中心）（Reg. Abs. (from Machine Ctr.)） — Report 99003800 · 角色：MFG
- 登记缺勤（按工作中心）（Reg. Abs. (from Work Center)） — Report 99003805 · 角色：MFG

**产能（Capacities） › 分录/登记簿（Entries/Registers）**

- 资源产能分录（Resource Capacity Entries） — Page 224 · 角色：MFG, PRJ, RES
- 产能分类账分录（Capacity Ledger Entries） — Page 5832 · 角色：MFG, MO*

**产能（Capacities） › 日记账（Journals）**

- 产能日记账（Capacity Journals） — Page 99000773 · 角色：MFG
- 定期产能日记账（Recurring Capacity Journals） — Page 99000778 · 角色：MFG

**产能（Capacities） › 报表（Reports）**

- 产能任务列表（Capacity Task List） — Report 99000780 （隐藏） （已过时） · 角色：MFG

**计划（Planning）**

- 模拟生产订单（Simulated Prod. Orders） — Page 9323 · 又名：模拟生产订单（Simulated Production Orders） · 角色：MFG, PP, SSC*, SSF*

**计划（Planning） › 报表（Reports）**

- 计划可用性（已过时）（Planning Availability (Obsolete)） — Report 99001048 （已过时） · 角色：MFG
- 需求预测（已过时）（Demand Forecast (Obsolete)） — Report 99003804 （已过时） · 角色：MFG

**运营（Operations）**

- 已完工生产订单（Finished Prod. Orders） — Page 9327 · 又名：已完工生产订单（Finished Production Orders） · 角色：MFG, PP, SSC*, SSF*, MO*
- 更改生产订单状态（Change Production Order Status） — Page 99000914 · 角色：MFG

**运营（Operations） › 日记账（Journals）**

- 消耗日记账（Consumption Journals） — Page 99000846 · 角色：MFG
- 产出日记账（Output Journals） — Page 99000823 · 角色：MFG
- 定期消耗日记账（Recurring Consumption Journals） — Page 99000850 · 角色：MFG
- 定期产出日记账（Recurring Output Journals） — Page 99000827 · 角色：MFG

**运营（Operations） › 报表（Reports）**

- 机器中心负荷/条形图（Machine Center Load/Bar） — Report 99000786 （已过时） · 角色：MFG
- 工作中心负荷/柱状图（Work Center Load/Bar） — Report 99000785 （已过时） · 角色：MFG
- 机器中心负荷（Machine Center Load） — Report 99000784 （已过时） · 角色：MFG
- 工作中心负荷（Work Center Load） — Report 99000783 （已过时） · 角色：MFG
- 工作/机器中心负荷（Work/Machine Center Load） — Report 99000792 · 角色：MFG

**运营（Operations） › 报表（Reports） › 生产订单（Prod. Order）**

- 生产订单 - 工艺路线清单（Prod. Order - Routing List） — Report 99000761 · 角色：MFG
- 生产订单 - 列表（Production Order - List） — Report 99000763 · 角色：MFG
- 生产订单 - 工作卡（Prod. Order - Job Card） — Report 99000762 · 角色：MFG
- 生产订单组件与工艺路线（Prod. Order Comp. and Routing） — Report 5500 · 角色：MFG
- 生产订单 - 预计算时间（Prod. Order - Precalc. Time） — Report 99000764 · 角色：MFG

**成本（Cost） › 报表（Reports）**

- 对比生产成本份额（Compare Production Cost Shares） — Report 99000794 · 角色：MFG
- 生产订单统计（Production Order Statistics） — Report 99000791 · 角色：MFG
- 对比列表（已过时）（Compare List (Obsolete)） — Report 99000758 · 又名：物料 BOM 比较列表（已过时）（Item BOM Compare List (Obsolete)） （隐藏） （已过时） · 角色：MFG

**设置（Setup）**

- 制造设置（Manufacturing Setup） — Page 99000768 · 角色：MFG
- 报表选择 生产订单（Report Selections Prod. Order） — Page 99000917 · 角色：MFG, ADM
- 报废代码（Scrap Codes） — Page 99000780 · 角色：MFG, PP, SSC, SSF
- 工作班次（Work Shifts） — Page 99000750 · 角色：MFG, PP, SSC, SSF
- 产能受限资源（Capacity Constrained Resources） — Page 99000866 · 角色：MFG, SSC
- 工艺路线链接（Routing Links） — Page 99000798 · 角色：MFG, PP
- 产能计量单位（Capacity Units of Measure） — Page 99000802 · 角色：MFG
- 车间日历（Shop Calendars） — Page 99000751 · 角色：MFG, PP, SSC, SSF
- 标准任务（Standard Tasks） — Page 99000799 · 角色：MFG, PP, SSC, SSF
- 停止代码（Stop Codes） — Page 99000779 · 角色：MFG, PP, SSC, SSF
- 工作中心组（Work Center Groups） — Page 99000758 · 角色：MFG, PP, SSC, SSF

**旧版报表（Legacy Reports） › 报表（Reports）**

- 累计成本构成（Rolled-up Cost Shares） — Report 99000754 （已过时） · 角色：MFG
- 单层成本构成（Single-Level Cost Shares） — Report 99000755 （已过时） · 角色：MFG
- 详细计算（Detailed Calculation） — Report 99000756 （已过时） · 角色：MFG
- 生产订单 - 计算（Prod. Order - Calculation） — Report 99000767 （已过时） · 角色：MFG
- 生产订单 - 详细计算（Prod. Order - Detailed Calc.） — Report 99000768 （已过时） · 角色：MFG

**外协（Subcontracting）**

- 外协商价格（Subcontractor Prices） — Page 20500 ［应用：Subcontracting］ · 角色：MFG
- 外协工作表（Subcontracting Worksheets） — Page 295 · 视图：`where ("Template Type" = const (Subcontracting), Recurring = const (false))` ［应用：Subcontracting］ · 角色：PP, PA*, SSC*, SSF*
- 外协采购订单（Subcontracting Purchase Orders） — Page 9307 · 视图：`where ("Document Type" = const (Order), "Subc. Order" = const (true))` ［应用：Subcontracting］ · 角色：PP
- 外协调拨（Subcontracting Transfers） — Page 5742 · 视图：`where ("Subc. Source Type" = const (Subcontracting), "Subc. Return Order" = const (false))` ［应用：Subcontracting］ · 角色：PP

**产品设计（Product Design）**

- 已认证（Certified） — Page 99000787 · 视图：`where (Status = const (Certified))` · 角色：PP, SSF*
- 开发中（Under Development） — Page 99000787 · 视图：`where (Status = const ("Under Development"))` · 角色：PP, SSF*
- 已生产（Produced） — Page 31 · 视图：`where ("Replenishment System" = const ("Prod. Order"))` · 角色：PP, SSC*, SSF*, MO*
- 原材料（Raw Materials） — Page 31 · 视图：`where ("Low-Level Code" = filter (> 0), "Replenishment System" = const (Purchase))` · 角色：PP

### 项目（Projects）

- 项目在制品驾驶舱（Project WIP Cockpit） — Page 1027 · 角色：PRJ
- 经理按项目工时表（Manager Time Sheet by Project） — Page 954 · 角色：PRJ
- 项目计算在制品（Project Calculate WIP） — Report 1086 · 角色：PRJ
- 项目在制品过账到总账（Project Post WIP to G/L） — Report 1085 · 角色：PRJ
- 项目创建销售发票（Project Create Sales Invoice） — Report 1093 · 角色：PRJ
- 未结（Open） — Page 89 · 视图：`where (Status = filter (Open))` · 角色：PM
- 已计划与已报价（Planned and Quoted） — Page 89 · 视图：`where (Status = filter (Quote | Planning))` · 角色：PM
- 已完成（Completed） — Page 89 · 视图：`where (Status = filter (Completed))` · 角色：PM
- 未分配（Unassigned） — Page 89 · 视图：`where ("Person Responsible" = filter (''))` · 角色：PM
- 项目任务（Project Tasks） — Page 1004 · 角色：PM
- 项目计划行（Project Planning Lines） — Page 1007 · 角色：PM
- 项目日记账（Project Journals） — Page 276 · 视图：`where (Recurring = const (false))` · 角色：PM
- 项目总账日记账（Project G/L Journals） — Page 251 · 视图：`where ("Template Type" = const (Jobs), Recurring = const (false))` · 角色：PM
- 定期项目日记账（Recurring Project Journals） — Page 276 · 视图：`where (Recurring = const (true))` · 角色：PM

**日记账（Journals）**

- 项目日记账（Project Journals） — Page 201 · 角色：PRJ
- 项目总账日记账（Project G/L Journals） — Page 1020 · 角色：PRJ
- 定期项目日记账（Recurring Project Journals） — Page 289 · 角色：PRJ

**登记簿/分录（Register/Entries）**

- 项目登记簿（Project Registers） — Page 278 · 角色：PRJ, PM
- 项目分类账分录（Project Ledger Entries） — Page 92 · 角色：PRJ
- 项目在制品分录（Project WIP Entries） — Page 1008 · 角色：PRJ
- 项目在制品总账分录（Project WIP G/L Entries） — Page 1009 · 角色：PRJ

**报表（Reports）**

- 项目分析（Project Analysis） — Report 1008 · 角色：PRJ
- 项目 - 计划行（Project - Planning Lines） — Report 1006 · 角色：PRJ
- 项目 - 交易明细（Project - Transaction Detail） — Report 1007 · 角色：PRJ
- 项目登记簿（Project Register） — Report 1015 · 角色：PRJ
- 项目实际与预算对比（Project Actual To Budget） — Report 1009 · 角色：PRJ
- 项目在制品到总账（Project WIP To G/L） — Report 1010 · 角色：PRJ
- 项目建议开票（Project Suggested Billing） — Report 1011 · 角色：PRJ
- 按客户项目（Projects per Customer） — Report 1012 · 角色：PRJ
- 按项目物料（Items per Project） — Report 1013 · 角色：PRJ
- 按物料项目（Projects per Item） — Report 1014 · 角色：PRJ

**设置（Setup）**

- 项目设置（Projects Setup） — Page 463 · 角色：PRJ
- 项目过账组（Project Posting Groups） — Page 211 · 角色：PRJ
- 项目日记账模板（Project Journal Templates） — Page 200 · 角色：PRJ
- 项目在制品方法（Project WIP Methods） — Page 1010 · 角色：PRJ

**已过账单据（Posted Documents）**

- 归档项目（Archive Projects） — Page 5176 · 角色：PM

### 资源（Resources）

- 资源组（Resource Groups） — Page 72 · 角色：RES, PSB, PM, RM*
- 资源价格变更（Resource Price Changes） — Page 9079 · 视图：`where ("Object Type" = const (Page), "Object ID" = const (493))` · 角色：RES, PSB
- 调整资源成本/价格（Adjust Resource Costs/Prices） — Report 1195 · 角色：RES
- 定期资源日记账（Recurring Resource Journals） — Page 272 · 视图：`where (Recurring = const (true))` · 角色：PM, RM*

**产能（Capacity）**

- 资源产能（Resource Capacity） — Page 213 · 角色：RES
- 资源组产能（Resource Group Capacity） — Page 214 · 角色：RES

**日记账（Journals）**

- 资源日记账（Resource Journals） — Page 207 · 角色：RES
- 定期资源日记账（Recurring Resource Journals） — Page 290 · 角色：RES
- 资源日记账（Resource Journals） — Page 272 · 视图：`where (Recurring = const (false))` · 角色：PSB, PM, RM*

**分录/登记簿（Entries/Registers）**

- 资源登记簿（Resource Registers） — Page 274 · 角色：RES, PSB, PM
- 资源分类账分录（Resource Ledger Entries） — Page 202 · 角色：RES

**报表（Reports）**

- 资源登记簿（Resource Register） — Report 1103 · 角色：RES
- 资源统计（Resource Statistics） — Report 1105 · 角色：RES
- 资源使用（Resource Usage） — Report 1106 · 角色：RES
- 资源 - 成本明细（Resource - Cost Breakdown） — Report 1107 · 角色：RES
- 资源 - 清单（Resource - List） — Report 1101 · 角色：RES
- 资源 - 价目表（Resource - Price List） — Page 9079 · 视图：`where ("Object Type" = const (Report), "Object ID" = const (1115))` · 角色：RES

**设置（Setup）**

- 资源设置（Resources Setup） — Page 462 · 角色：RES
- 工作类型（Work Types） — Page 208 · 角色：RES, RM
- 资源成本（Resource Costs） — Page 9079 · 视图：`where ("Object Type" = const (Page), "Object ID" = const (203))` · 角色：RES, RM
- 资源价格（Resource Prices） — Page 9079 · 视图：`where ("Object Type" = const (Page), "Object ID" = const (204))` · 角色：RES, RM
- 资源日记账模板（Resource Journal Templates） — Page 206 · 角色：RES

**工时表（Time Sheets）**

- 工时表（Time Sheets） — Page 951 · 角色：RES, RM*
- 经理工时表（Manager Time Sheets） — Page 953 · 角色：RES, RM*
- 创建工时表（Create Time Sheets） — Report 950 · 角色：RES

**工时表（Time Sheets） › 分录/登记簿（Entries/Registers）**

- 工时表存档（Time Sheet Archives） — Page 960 · 角色：RES
- 经理工时表存档（Manager Time Sheet Archives） — Page 962 · 角色：RES

**（仅在首页导航栏出现 / Embedding）**

- 人员（People） — Page 77 · 视图：`where (Type = filter (Person))` · 角色：RM*
- 机器（Machines） — Page 77 · 视图：`where (Type = filter (Machine))` · 角色：RM*
- 未结（Open） — Page 951 · 视图：`where ("Open Exists" = const (true))` · 角色：RM*
- 已提交（Submitted） — Page 951 · 视图：`where ("Submitted Exists" = const (true))` · 角色：RM*
- 已拒绝（Rejected） — Page 951 · 视图：`where ("Rejected Exists" = const (true))` · 角色：RM*
- 已批准（Approved） — Page 951 · 视图：`where ("Approved Exists" = const (true))` · 角色：RM*

### 服务（Service）

**合同（Contracts）**

- 服务项目（Service Items） — Page 5981 · 角色：SRV, SD*, ST*
- 服务合同（Service Contracts） — Page 9321 · 角色：SRV, SD
- 服务合同报价单（Service Contract Quotes） — Page 9322 · 角色：SRV, SD
- 服务发票（Service Invoices） — Page 9319 · 角色：SRV, SD
- 服务贷项通知单（Service Credit Memos） — Page 9320 · 角色：SRV, SD
- 创建合同服务订单（Create Contract Service Orders） — Report 6036 · 角色：SRV
- 创建服务合同发票（Create Service Contract Invoices） — Report 6030 · 角色：SRV

**合同（Contracts） › 合同损益分类（Contract Gain/Loss by）**

- 合同损益（按组）（Contract Gain/Loss (Groups)） — Page 6066 · 角色：SRV
- 合同损益（按合同）（Contract Gain/Loss (Contracts)） — Page 6071 · 角色：SRV
- 合同损益（按客户）（Contract Gain/Loss (Customers)） — Page 6067 · 角色：SRV
- 合同损益（按原因）（Contract Gain/Loss (Reasons)） — Page 6068 · 角色：SRV
- 合同损益（按责任中心）（Contract Gain/Loss (Resp.Ctr)） — Page 6069 · 角色：SRV

**合同（Contracts） › 报表（Reports）**

- 服务合同 - 销售员（Serv. Contract - Salesperson） — Report 5978 · 角色：SRV
- 合同损益 - 责任中心（Contr. Gain/Loss - Resp. Ctr.） — Report 5981 · 角色：SRV
- 服务合同 - 客户（Service Contract - Customer） — Report 5977 · 角色：SRV
- 维护访问 - 计划（Maintenance Visit - Planning） — Report 5980 · 角色：SRV
- 维护绩效（Maintenance Performance） — Report 5982 · 角色：SRV
- 合同损益分录（Contract Gain/Loss Entries） — Report 5983 · 角色：SRV
- 待签署合同报价单（Contract Quotes to Be Signed） — Report 5974 · 角色：SRV
- 服务利润（合同）（Service Profit (Contracts)） — Report 5976 · 角色：SRV
- 服务项目（Service Items） — Report 5935 · 角色：SRV
- 过保服务项目（Service Items Out of Warranty） — Report 5937 · 角色：SRV
- 服务项目行标签（Service Item Line Labels） — Report 5901 · 角色：SRV

**计划与调度（Planning & Dispatching）**

- 服务任务（Service Tasks） — Page 5915 · 角色：SRV
- 调度看板（Dispatch Board） — Page 6000 · 角色：SRV
- 需求概览（Demand Overview） — Page 5830 · 角色：SRV

**计划与调度（Planning & Dispatching） › 报表（Reports）**

- 服务任务（Service Tasks） — Report 5904 · 角色：SRV
- 调度看板（Dispatch Board） — Report 5955 · 角色：SRV
- 服务负荷水平（Service Load Level） — Report 5956 · 角色：SRV

**订单处理（Order Processing）**

- 借用品（Loaners） — Page 5923 · 角色：SRV, SD*, ST*
- 服务报价单（Service Quotes） — Page 9317 · 角色：SRV, SD

**订单处理（Order Processing） › 已过账单据（Posted Documents）**

- 已过账服务贷项通知单（Posted Service Credit Memos） — Page 5971 · 角色：SRV, SD
- 已过账服务发票（Posted Service Invoices） — Page 5977 · 角色：SRV, SD
- 已过账服务发货单（Posted Service Shipments） — Page 5974 · 角色：SRV, SD

**订单处理（Order Processing） › 登记簿/分录（Register/Entries）**

- 服务登记簿（Service Registers） — Page 5931 · 角色：SRV
- 服务分类账分录（Service Ledger Entries） — Page 5912 · 角色：SRV
- 保修分类账分录（Warranty Ledger Entries） — Page 5913 · 角色：SRV
- 借用品分录（Loaner Entries） — Page 5924 · 角色：SRV

**订单处理（Order Processing） › 日志（Logs）**

- 服务单据日志（Service Document Log） — Page 5920 · 角色：SRV
- 服务项目日志（Service Item Log） — Page 5989 · 角色：SRV
- 查看邮件队列（View Email Queue） — Page 5961 · 角色：SRV

**订单处理（Order Processing） › 报表（Reports）**

- 服务利润（服务订单）（Service Profit (Serv. Orders)） — Report 5910 · 角色：SRV
- 服务利润（责任中心）（Service Profit (Resp. Centers)） — Report 5909 · 角色：SRV
- 服务订单 - 响应时间（Service Order - Response Time） — Report 5908 · 角色：SRV
- 服务定价盈利能力（Service Pricing Profitability） — Report 6080 · 角色：SRV
- 服务利润（服务项目）（Service Profit (Service Items)） — Report 5938 · 角色：SRV
- 服务项目 - 资源使用（Service Item - Resource Usage） — Report 5939 · 角色：SRV
- 服务项目工作表（Service Item Worksheet） — Report 5936 · 角色：SRV

**设置（Setup）**

- 服务设置（Service Setup） — Page 5919 · 角色：SRV
- 技能代码（Skill Codes） — Page 6018 · 角色：SRV
- 故障原因代码（Fault Reason Codes） — Page 5929 · 角色：SRV
- 服务成本（Service Costs） — Page 5910 · 角色：SRV
- 服务区域（Service Zones） — Page 6020 · 角色：SRV
- 服务订单类型（Service Order Types） — Page 5908 · 角色：SRV
- 服务项目组（Service Item Groups） — Page 5909 · 角色：SRV
- 服务货架（Service Shelves） — Page 5944 · 角色：SRV
- 标准服务代码（Standard Service Codes） — Page 5958 · 角色：SRV, SD
- 报表选择 - 服务（Report Selection - Service） — Page 5932 · 又名：报表选择 服务（Report Selections Service） · 角色：SRV, ADM

**设置（Setup） › 服务作业（Service Operations）**

- 默认服务时间（Default Service Hours） — Page 5957 · 角色：SRV
- 工时模板（Work-Hour Templates） — Page 6017 · 角色：SRV
- 资源服务区域（Resource Service Zones） — Page 6021 · 角色：SRV, RM
- 故障排除（Troubleshooting） — Page 5991 · 角色：SRV

**设置（Setup） › 状态（Status）**

- 服务订单状态设置（Service Order Status Setup） — Page 5943 · 角色：SRV
- 维修状态设置（Repair Status Setup） — Page 5941 · 角色：SRV

**设置（Setup） › 定价（Pricing）**

- 服务价格调整组（Service Price Adjustment Groups） — Page 6082 · 角色：SRV
- 服务价格组（Service Price Groups） — Page 6080 · 角色：SRV

**设置（Setup） › 故障报告（Fault Reporting）**

- 解决代码（Resolution Codes） — Page 5928 · 角色：SRV
- 故障区域（Fault Areas） — Page 5925 · 角色：SRV
- 故障现象代码（Symptom Codes） — Page 5926 · 角色：SRV
- 故障代码（Fault Codes） — Page 5927 · 角色：SRV
- 故障/解决代码关系（Fault/Resol. Codes Relationships） — Page 5930 · 角色：SRV
- 导入 IRIS 到区域/症状代码（Imp. IRIS to Area/Symptom Code） — XMLport “Imp. IRIS to Area/Symptom Code” · 角色：SRV
- 导入 IRIS 到故障代码（Import IRIS to Fault Codes） — XMLport “Import IRIS to Fault Codes” · 角色：SRV
- 导入 IRIS 到解决代码（Import IRIS to Resol. Codes） — XMLport “Import IRIS to Resol. Codes” · 角色：SRV

**设置（Setup） › 合同（Contracts）**

- 服务合同账户组（Serv. Contract Account Groups） — Page 6070 · 角色：SRV
- 服务合同模板（Service Contract Templates） — Page 6056 · 角色：SRV
- 服务合同组（Service Contract Groups） — Page 6062 · 角色：SRV

**Dynamics 365 Field Service**

- 可预订资源 - Dynamics 365 Field Service（Bookable Resources - Dynamics 365 Field Service） — Page 6610 ［应用：FieldServiceIntegration］ · 角色：SRV, PM
- 客户资产 - Dynamics 365 Field Service（Customer Assets - Dynamics 365 Field Service） — Page 6611 ［应用：FieldServiceIntegration］ · 角色：SRV, PM

**（仅在首页导航栏出现 / Embedding）**

- 处理中（In Process） — Page 9318 · 视图：`where (Status = filter ("In Process"))` · 角色：ST*
- 服务项目行（Service Item Lines） — Page 5903 · 角色：ST*

### 人力资源（Human Resources）

**员工（Employees）**

- 缺勤登记（Absence Registration） — Page 5212 · 角色：HR

**员工（Employees） › 报表（Reports）**

- 员工按原因缺勤（Employee Absences by Causes） — Report 5205 · 角色：HR
- 员工地址（Employee Addresses） — Report 5207 · 角色：HR
- 员工备用地址（Employee Alt. Addresses） — Report 5213 · 角色：HR
- 员工生日（Employee Birthdays） — Report 5209 · 角色：HR
- 员工保密信息（Employee Confidential Info.） — Report 5203 · 角色：HR
- 员工合同（Employee Contracts） — Report 5212 · 角色：HR
- 员工标签（Employee Labels） — Report 5200 · 角色：HR
- 员工列表（Employee List） — Report 5201 · 角色：HR
- 员工杂项物品信息（Employee Misc. Article Info.） — Report 5202 · 角色：HR
- 员工资质（Employee Qualifications） — Report 5206 · 角色：HR
- 员工亲属（Employee Relatives） — Report 5208 · 角色：HR
- 员工缺勤（Staff Absences） — Report 5204 · 角色：HR
- 员工工会（Employee Unions） — Report 5211 · 角色：HR

**设置（Setup）**

- 人力资源设置（Human Resources Setup） — Page 5233 · 角色：HR
- 人力资源计量单位（Human Resources Units of Measure） — Page 5236 · 角色：HR
- 停用原因（Causes of Inactivity） — Page 5214 · 角色：HR
- 终止原因（Grounds for Termination） — Page 5215 · 角色：HR
- 工会（Unions） — Page 5213 · 角色：HR
- 劳动合同（Employment Contracts） — Page 5217 · 角色：HR
- 亲属（Relatives） — Page 5208 · 角色：HR
- 员工杂项物品（Employee Misc. Articles） — Page 5218 · 角色：HR
- 保密（Confidential） — Page 5220 · 角色：HR
- 资质（Qualifications） — Page 5205 · 角色：HR
- 员工统计组（Employee Statistics Groups） — Page 5216 · 角色：HR

### 管理（Administration）

**常规（General） › 系统（System）**

- 系统信息（System Information） — Page 9180 · 角色：ADM
- 表信息（Table Information） — Page 8700 · 角色：ADM
- 扩展管理（Extension Management） — Page 2500 · 角色：ADM
- 配置文件（角色）（Profiles (Roles)） — Page 9171 · 角色：ADM
- 设备（Devices） — Page 9813 · 角色：ADM
- 控件加载项（Control Add-ins） — Page 9820 · 角色：ADM
- 移动设备激活与应用（Mobile device activation and app） — Page 1308 · 角色：ADM
- 打印机管理（Printer Management） — Page 2616 · 角色：ADM

**常规（General） › 应用程序（Application）**

- 在线地图设置（Online Map Setup） — Page 800 · 角色：ADM
- 银行导出/导入设置（Bank Export/Import Setup） — Page 1200 · 角色：ADM
- 提示卡设置（Cue Setup） — Page 9701 · 角色：ADM
- 单据发送配置文件（Document Sending Profiles） — Page 359 · 角色：ADM
- 打印机选择（Printer Selections） — Page 64 · 角色：ADM
- 电子单据格式（Electronic Document Formats） — Page 363 · 角色：ADM
- 辅助设置（Assisted Setup） — Page 1801 · 角色：ADM
- 应用范围（Application Area） — Page 9179 · 角色：ADM
- 客户/供应商/物料模板（Customer/Vendor/Item Templates） — Page 1340 · 角色：ADM
- 转换规则（Transformation Rules） — Page 1237 · 角色：ADM
- 手动设置（Manual Setup） — Page 1875 · 角色：ADM
- 图像分析设置（Image Analysis Setup） — Page 2020 · 角色：ADM

**常规（General） › 作业队列（Job Queue）**

- 作业队列分录（Job Queue Entries） — Page 672 · 角色：ADM, IT
- 作业队列日志分录（Job Queue Log Entries） — Page 674 · 角色：ADM, IT
- 作业队列类别列表（Job Queue Category List） — Page 671 · 角色：ADM, IT
- 计划任务（Scheduled Tasks） — Page 3845 · 角色：ADM, IT

**常规（General） › 变更日志（Change Log）**

- 变更日志设置（Change Log Setup） — Page 592 · 角色：ADM
- 变更日志分录（Change Log Entries） — Page 595 · 角色：ADM, SEC, IT

**常规（General） › 报表（Reporting）**

- 报表版式选择（Report Layout Selection） — Page 9652 · 角色：ADM
- 报表设置（Report Settings） — Page 1560 · 角色：ADM
- 报表收件箱（Report Inbox） — Page 680 · 角色：ADM
- 自定义报表布局（Custom Report Layouts） — Page 9650 （已过时） · 角色：ADM

**常规（General） › 开发人员（Developer）**

- 测试工具（Test Tool） — Page 130401 · 角色：ADM
- 代码覆盖率（Code Coverage） — Page 9990 · 角色：ADM

**常规（General）**

- 功能管理（Feature Management） — Page 2610 · 角色：ADM

**数据（Data） › 参考数据（Reference Data）**

- 公司信息（Company Information） — Page 1 · 角色：ADM
- 公司（Companies） — Page 357 · 角色：ADM
- 邮政编码（Post Codes） — Page 367 · 角色：ADM, PSB, IT*
- 区域（Territories） — Page 429 · 角色：ADM
- 语言（Languages） — Page 9 · 角色：ADM
- 国家/地区（Countries/Regions） — Page 10 · 角色：ADM
- 基础日历（Base Calendar） — Page 7601 · 又名：基础日历列表（Base Calendar List） · 角色：ADM, PSB, IT*
- 责任中心（Responsibility Centers） — Page 5715 · 角色：ADM

**数据（Data） › 数据管理（Data Management）**

- 数据加密管理（Data Encryption Management） — Page 9905 · 角色：ADM
- 数据分类工作表（Data Classification Worksheet） — Page 1751 · 又名：数据分类（Data Classifications） · 角色：ADM, SEC, IT
- 应用集成隐私（Privacy for App Integrations） — Page 1565 · 角色：ADM
- XML 架构（XML Schemas） — Page 9600 · 角色：ADM
- SEPA 架构查看器（SEPA Schema Viewer） — Page 9610 · 角色：ADM

**数据（Data） › 数据迁移（Data Migration）**

- 数据迁移概览（Data Migration Overview） — Page 1799 · 角色：ADM
- 数据迁移（Data Migration） — Page 1808 · 角色：ADM
- 数据迁移设置（Data Migration Settings） — Page 1807 · 角色：ADM

**数据（Data） › 数据交换（Data Exchange）**

- 从数据文件导入（Import from a Data File） — Page 9900 · 角色：ADM
- 导出到数据文件（Export to a Data File） — Page 9901 · 角色：ADM
- 数据交换类型（Data Exchange Types） — Page 1213 · 角色：ADM
- 数据交换定义（Data Exchange Definitions） — Page 1211 · 角色：ADM

**数据（Data） › 数据创建（Data Creation） › 联系人创建（Contact Creation）**

- 从客户创建联系人...（Create Contacts from Customers...） — Report 5195 · 角色：ADM
- 从供应商创建联系人...（Create Contacts from Vendors...） — Report 5194 · 角色：ADM
- 从银行账户创建联系人...（Create Contacts from Bank Accounts...） — Report 5193 · 角色：ADM

**数据（Data） › 数据删除（Data Deletion） › 日期压缩（Date Compression）**

- 日期压缩登记簿（Date Compr. Registers） — Page 107 · 角色：ADM

**数据（Data） › 数据删除（Data Deletion） › 记录链接（Record Links）**

- 删除孤立记录链接（Delete Orphaned Record Links） — Codeunit “Remove Orphaned Record Links” · 角色：ADM

**数据（Data） › 数据删除（Data Deletion） › 自定义和个性化（Customizations and Personalization）**

- 配置文件自定义（Profile Customizations） — Page 9190 · 角色：ADM
- 用户页面个性化（User Page Personalizations） — Page 9200 · 角色：ADM

**用户（Users）**

- 用户（Users） — Page 9800 · 角色：ADM, SEC
- 用户设置（User Setup） — Page 119 · 角色：ADM, PSB, IT*
- 用户安全状态（User Security Status） — Page 9818 · 角色：ADM
- 用户任务（User Tasks） — Page 1170 · 角色：ADM
- 用户设置（User Settings） — Page 9206 · 角色：ADM
- 工时登记簿（Time Registers） — Page 71 · 角色：ADM

**权限（Permissions）**

- 安全组（Security Groups） — Page 9871 · 角色：ADM, SEC
- 权限集（Permission Sets） — Page 9802 · 角色：ADM, SEC
- 按用户权限集（Permission Set by User） — Page 9816 · 角色：ADM, SEC
- 按安全组权限集（Permission Set by Security Group） — Page 9874 · 角色：ADM, SEC

**工作流（Workflow）**

- 工作流（Workflows） — Page 1500 · 角色：ADM, IT
- 工作流用户组（Workflow User Groups） — Page 1533 · 角色：ADM, IT
- 审批用户设置（Approval User Setup） — Page 663 · 角色：ADM, IT
- 发送逾期审批通知（Send Overdue Approval Notifications） — Report 1509 · 角色：ADM

**工作流（Workflow） › 模板（Templates）**

- 工作流模板（Workflow Templates） — Page 1505 · 角色：ADM, IT
- 工作流类别（Workflow Categories） — Page 1508 · 角色：ADM

**工作流（Workflow） › 工作流事件（Workflow Events）**

- 工作流事件层级（Workflow Event Hierarchies） — Page 1506 · 角色：ADM
- 工作流事件/响应组合（Workflow Event/Response Combinations） — Page 1507 · 角色：ADM
- 工作流 - 表关系（Workflow - Table Relations） — Page 1509 · 角色：ADM

**工作流（Workflow） › 通知（Notifications）**

- 通知设置（Notification Setup） — Page 1512 · 角色：ADM
- 通知分录（Notification Entries） — Page 1511 · 角色：ADM
- 已发送通知分录（Sent Notification Entries） — Page 1514 · 角色：ADM

**工作流（Workflow） › 分录/已归档（Entries/Archived）**

- 审批分录（Approval Entries） — Page 658 · 角色：ADM
- 已过账审批分录（Posted Approval Entries） — Page 659 · 角色：ADM
- 逾期审批分录（Overdue Approval Entries） — Page 666 · 角色：ADM
- 受限记录（Restricted Records） — Page 1550 · 角色：ADM
- 工作流步骤实例（Workflow Step Instances） — Page 1504 · 角色：ADM
- 已归档工作流步骤实例（Archived Workflow Step Instances） — Page 1530 · 角色：ADM

**工作流（Workflow） › 动态请求页（Dynamic Request Pages）**

- 动态请求页实体（Dynamic Request page Entities） — Page 1535 · 角色：ADM
- 动态请求页字段（Dynamic Request page Fields） — Page 1536 · 角色：ADM

**服务（Services）**

- Web 服务（Web Services） — Page 810 · 角色：ADM
- Microsoft Dynamics 365 连接设置（Microsoft Dynamics 365 Connection Setup） — Page 5330 · 角色：ADM
- 电子邮件账户设置（Email Account Setup） — Page 8887 · 角色：ADM
- OCR 服务设置（OCR Service Setup） — Page 1270 · 角色：ADM
- 汇率服务（Currency Exchange Rate Services） — Page 1650 · 角色：ADM
- 服务连接（Service Connections） — Page 1279 · 角色：ADM
- 单据交换服务设置（Document Exchange Service Setup） — Page 1275 · 角色：ADM
- 集成表映射（Integration Table Mappings） — Page 5335 · 角色：ADM
- 集成同步作业（Integration Synchronization Jobs） — Page 5338 · 角色：ADM
- 集成同步错误（Integration Synchronization Errors） — Page 5339 · 角色：ADM
- 付款服务（Payment Services） — Page 1060 · 角色：ADM
- 增值税(VAT)登记服务(VIES)设置（VAT Registration Service (VIES) Setting） — Page 248 · 角色：ADM
- API 设置（API Setup） — Page 5469 · 角色：ADM
- 账户计划 KPI 网络服务设置（Account Schedule KPI Web Service Setup） — Page 195 · 角色：ADM
- 账户计划 KPI 网络服务（Account Schedule KPI Web Service） — Page 197 · 角色：ADM

**Microsoft 365 › 团队（Teams）**

- Teams 应用集中部署（Teams App Centralized Deployment） — Page 1833 · 角色：ADM
- 卡片设置（Card settings） — Page 2718 · 角色：ADM
- Microsoft 365 许可证访问（Microsoft 365 license access） — Page 1978 · 角色：ADM

**Microsoft 365 › Excel**

- 加载项集中部署（Add-in Centralized Deployment） — Page 1480 · 角色：ADM

**Microsoft 365 › Outlook 与 Exchange（Outlook and Exchange）**

- 加载项集中部署（Add-in Centralized Deployment） — Page 1831 · 角色：ADM
- Outlook 加载项管理（Outlook Add-in Management） — Page 1610 · 角色：ADM
- Exchange 同步设置（Exchange Sync. Setup） — Page 6700 （隐藏） （已过时） · 角色：ADM

**Microsoft 365 › OneDrive for Business**

- OneDrive 设置（OneDrive Setup） — Page 9553 · 角色：ADM

**Copilot**

- Copilot 与代理功能（Copilot & agent capabilities） — Page 7775 · 角色：ADM
- 模型上下文协议（MCP）服务器配置（Model Context Protocol (MCP) Server Configurations） — Page 8350 · 角色：ADM

**RapidStart 快速配置（RapidStart）**

- 配置问卷（Configuration Questionnaire） — Page 8610 · 又名：问卷（Questionnaires） · 角色：ADM, RS*
- 配置包（Configuration Packages） — Page 8615 · 又名：包裹（Packages） · 角色：ADM, RS*
- 配置模板（Configuration Templates） — Page 8620 · 又名：数据模板列表（Data Templates List）、模板（Templates） · 角色：ADM, PSB, IT*, RS*
- 创建总账科目日记账行（Create G/L Acc. Journal Lines） — Report 8610 · 角色：ADM
- 创建客户日记账行（Create Customer Journal Lines） — Report 8611 · 角色：ADM
- 创建供应商日记账行（Create Vendor Journal Lines） — Report 8612 · 角色：ADM
- 创建物料日记账行（Create Item Journal Lines） — Report 8613 · 角色：ADM
- 配置工作表（Configuration Worksheet） — Page 8632 · 又名：工作表（Worksheet） · 角色：ADM, RS*

- 资源仓位地点（Resource Locations） — Page 6015 ［应用：BaseApp］ · 角色：RM

**用户管理（User Management）**

- 计划（Plans） — Page 9824 · 角色：SEC
- 用户审核日志（User Review Log） — Page 710 · 视图：`where ("Table No Filter" = filter (9062))` · 角色：SEC

**应用管理（App Management）**

- 应用（Apps） — Page 9860 · 角色：SEC

**业务事件（Business Events）**

- 订阅（Subscriptions） — Page 3300 · 角色：SEC

**数据隐私（Data Privacy）**

- 已分类字段（Classified Fields） — Page 1751 · 视图：`where ("Data Sensitivity" = filter (<> Unclassified))` · 角色：SEC, IT
- 未分类字段（Unclassified Fields） — Page 1751 · 视图：`where ("Data Sensitivity" = const (Unclassified))` · 角色：SEC, IT
- 数据主体（Data Subjects） — Page 1754 · 角色：SEC, IT

**（仅在首页导航栏出现 / Embedding）**

- 分析销售订单（Analyze Sales Orders） — Query “Sales Order Analysis” · 角色：SM*
- 审批用户概览（Approval User Overview） — Page 30441 · 角色：IT*
- 银行存款（Bank Deposits） — Codeunit “Open Deposit List Page” · 角色：ARA*
- 表（Tables） — Page 8630 · 角色：RS*

### 审批（Approvals）

- 已送审批的请求（Requests Sent for Approval） — Page 658 · 视图：`where (Status = filter (Open))` · 角色：BK
- 待审批的请求（Requests to Approve） — Page 654 · 又名：审批（Approvals） · 角色：BK

### 质量管理（Quality Management）

- 质检（Quality Inspections） — Page 20408 ［应用：Quality Management］ · 角色：BM, PA, SSC, MO, IM
- 质检行（Quality Inspection Lines） — Page 20413 ［应用：Quality Management］ · 角色：BM, PA, SSC, MO, IM

### 订阅计费（Subscription Billing）

- 订阅（Subscriptions） — Page 8059 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 客户订阅合同（Customer Sub. Contracts） — Page 8053 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 供应商订阅合同（Vendor Sub. Contracts） — Page 8071 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 定期开票（Recurring Billing） — Page 8067 ［应用：SubscriptionBilling］ · 角色：SLM
- 使用数据供应商（Usage Data Suppliers） — Page 8044 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 使用数据导入（Usage Data Imports） — Page 8041 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 使用数据供应商订阅（Usage Data Supp. Subscriptions） — Page 8042 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 使用数据供应商参考（Usage Data Supplier References） — Page 8043 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 订阅合同设置（Subscription Contract Setup） — Page 8051 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 订阅合同类型（Subscription Contract Types） — Page 8054 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 订阅套餐行模板（Sub. Package Line Templates） — Page 8055 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 订阅套餐（Subscription Packages） — Page 8057 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 逾期订阅行（Overdue Subscription Lines） — Page 8007 ［应用：SubscriptionBilling］ · 角色：SRM

**报表（Reports）**

- 订阅合同组件概览（Overview of Subscription Contract components） — Report 8004 ［应用：SubscriptionBilling］ · 角色：SLM
- 客户订阅合同递延分析（Customer Sub. Contract Deferrals Analysis） — Report 8052 ［应用：SubscriptionBilling］ · 角色：SLM
- 供应商订阅合同递延分析（Vendor Sub. Contract Deferrals Analysis） — Report 8053 ［应用：SubscriptionBilling］ · 角色：SLM

**Power BI 报表（Power BI Reports）**

- 订阅计费报表（Power BI）（Subscription Billing Report (Power BI)） — Page 8109 · 又名：订阅计费（Power BI）（Subscription Billing (Power BI)） ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 订阅概览（Power BI）（Subscription Overview (Power BI)） — Page 8110 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 收入同比（Power BI）（Revenue YoY (Power BI)） — Page 8107 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 收入分析（Power BI）（Revenue Analysis (Power BI)） — Page 8103 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 收入发展趋势（Power BI）（Revenue Development (Power BI)） — Page 8106 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 客户流失分析（Power BI）（Churn Analysis (Power BI)） — Page 8098 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 按物料收入（Power BI）（Revenue by Item (Power BI)） — Page 8105 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 按客户收入（Power BI）（Revenue by Customer (Power BI)） — Page 8104 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 按销售员收入（Power BI）（Revenue by Salesperson (Power BI)） — Page 8102 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 合同总价值同比（Power BI）（Total Contract Value YoY (Power BI)） — Page 8100 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 合同总价值分析（Power BI）（Total Contract Value Analysis (Power BI)） — Page 8099 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 客户递延（Power BI）（Customer Deferrals (Power BI)） — Page 8112 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 供应商递延（Power BI）（Vendor Deferrals (Power BI)） — Page 8111 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 销售与成本预测（Power BI）（Sales and Cost forecast (Power BI)） — Page 8108 ［应用：SubscriptionBilling］ · 角色：SLM, SRM
- 开票计划（Power BI）（Billing Schedule (Power BI)） — Page 8097 ［应用：SubscriptionBilling］ · 角色：SLM, SRM

### Power BI 报表（Power BI Reports）

- 财务报表（Power BI）（Finance Report (Power BI)） — Page 37059 ［应用：PowerBIReports］ · 角色：FIN
- 财务概览（Power BI）（Financial Overview (Power BI)） — Page 36984 ［应用：PowerBIReports］ · 角色：FIN
- 按月利润表（Power BI）（Income Statement by Month (Power BI)） — Page 36985 ［应用：PowerBIReports］ · 角色：FIN
- 资产负债表（按月）（Power BI）（Balance Sheet by Month (Power BI)） — Page 36986 ［应用：PowerBIReports］ · 角色：FIN
- 预算对比（Power BI）（Budget Comparison (Power BI)） — Page 36987 ［应用：PowerBIReports］ · 角色：FIN
- 流动性 KPI（Power BI）（Liquidity KPIs (Power BI)） — Page 36988 ［应用：PowerBIReports］ · 角色：FIN
- 盈利能力（Power BI）（Profitability (Power BI)） — Page 36989 ［应用：PowerBIReports］ · 角色：FIN
- 负债（Power BI）（Liabilities (Power BI)） — Page 36990 ［应用：PowerBIReports］ · 角色：FIN
- EBITDA（Power BI）（EBITDA (Power BI)） — Page 36991 ［应用：PowerBIReports］ · 角色：FIN
- 平均收款期（Power BI）（Average Collection Period (Power BI)） — Page 36992 ［应用：PowerBIReports］ · 角色：FIN
- 应收账款账龄（回溯日期）（Power BI）（Aged Receivables (Back Dating) (Power BI)） — Page 36993 ［应用：PowerBIReports］ · 角色：FIN
- 应付账款账龄（回溯日期）（Power BI）（Aged Payables (Back Dating) (Power BI)） — Page 36994 ［应用：PowerBIReports］ · 角色：FIN
- 总账分录（Power BI）（General Ledger Entries (Power BI)） — Page 36995 ［应用：PowerBIReports］ · 角色：FIN
- 供应商明细分类账分录（Power BI）（Detailed Vendor Ledger Entries (Power BI)） — Page 36996 ［应用：PowerBIReports］ · 角色：FIN
- 客户明细分类账分录（Power BI）（Detailed Cust. Ledger Entries (Power BI)） — Page 36997 ［应用：PowerBIReports］ · 角色：FIN
- 库存计价报表（Power BI）（Inventory Valuation Report (Power BI)） — Page 37065 ［应用：PowerBIReports］ （隐藏） （已过时） · 角色：FIN
- 库存计价概览（Power BI）（Inventory Valuation Overview (Power BI)） — Page 37056 ［应用：PowerBIReports］ （隐藏） （已过时） · 角色：FIN
- 按物料库存计价（Power BI）（Inventory Valuation by Item (Power BI)） — Page 37057 ［应用：PowerBIReports］ （隐藏） （已过时） · 角色：FIN
- 按仓位地点库存计价（Power BI）（Inventory Valuation by Loc. (Power BI)） — Page 37058 ［应用：PowerBIReports］ （隐藏） （已过时） · 角色：FIN
- 逾期付款（应收款）（Power BI）（Late Payments (Receivables) (Power BI)） — Page 37113 ［应用：PowerBIReports］ · 角色：FIN
- 销售报表（Power BI）（Sales Report (Power BI)） — Page 37060 ［应用：PowerBIReports］ · 角色：SLM, SRM
- 销售概览（Power BI）（Sales Overview (Power BI)） — Page 36998 ［应用：PowerBIReports］ · 角色：SLM, SRM
- 每日销售（Power BI）（Daily Sales (Power BI)） — Page 36999 ［应用：PowerBIReports］ · 角色：SLM, SRM
- 销售移动平均（Power BI）（Sales Moving Average (Power BI)） — Page 37000 ［应用：PowerBIReports］ · 角色：SLM, SRM
- 销售滚动年度合计（Power BI）（Sales Moving Annual Total (Power BI)） — Page 37001 ［应用：PowerBIReports］ · 角色：SLM, SRM
- 销售同期对比（Power BI）（Sales Period-Over-Period (Power BI)） — Page 37002 ［应用：PowerBIReports］ · 角色：SLM, SRM
- 销售本月累计（Power BI）（Sales Month-To-Date (Power BI)） — Page 37003 ［应用：PowerBIReports］ · 角色：SLM, SRM
- 按物料销售（Power BI）（Sales by Item (Power BI)） — Page 37004 ［应用：PowerBIReports］ · 角色：SLM, SRM
- 按客户销售（Power BI）（Sales by Customer (Power BI)） — Page 37005 ［应用：PowerBIReports］ · 角色：SLM, SRM
- 按销售员销售（Power BI）（Sales by Salesperson (Power BI)） — Page 37006 ［应用：PowerBIReports］ · 角色：SLM, SRM
- 销售实际与预算对比（Power BI）（Sales Actual vs. Budget (Power BI)） — Page 37007 ［应用：PowerBIReports］ · 角色：SLM, SRM
- 销售实际与预算金额对比（Power BI）（Sales Actual vs. Budget Amt. (Power BI)） — Page 37008 ［应用：PowerBIReports］ （隐藏） （已过时） · 角色：SLM
- 销售人口统计（Power BI）（Sales Demographics (Power BI)） — Page 37100 ［应用：PowerBIReports］ · 角色：SLM, SRM
- 销售分解（Power BI）（Sales Decomposition (Power BI)） — Page 37101 ［应用：PowerBIReports］ · 角色：SLM, SRM
- 关键销售影响因素（Power BI）（Key Sales Influencers (Power BI)） — Page 37102 ［应用：PowerBIReports］ · 角色：SLM, SRM
- 商机概览（Power BI）（Opportunity Overview (Power BI)） — Page 37103 ［应用：PowerBIReports］ · 角色：SLM, SRM
- 销售报价单概览（Power BI）（Sales Quote Overview (Power BI)） — Page 37104 ［应用：PowerBIReports］ · 角色：SLM, SRM
- 退货单概览（Power BI）（Return Order Overview (Power BI)） — Page 37105 ［应用：PowerBIReports］ · 角色：SLM, PUR, SRM
- 销售预测（Power BI）（Sales Forecasting (Power BI)） — Page 37109 ［应用：PowerBIReports］ · 角色：SLM, SRM
- 按项目销售（Power BI）（Sales by Projects (Power BI)） — Page 37119 ［应用：PowerBIReports］ · 角色：SLM, SRM
- 客户留存概览（Power BI）（Customer Retention Overview (Power BI)） — Page 36983 ［应用：PowerBIReports］ · 角色：SLM, SRM
- 客户留存历史（Power BI）（Customer Retention History (Power BI)） — Page 37114 ［应用：PowerBIReports］ · 角色：SLM, SRM
- 采购报表（Power BI）（Purchases Report (Power BI)） — Page 37061 ［应用：PowerBIReports］ · 角色：PUR
- 采购概览（Power BI）（Purchases Overview (Power BI)） — Page 37009 ［应用：PowerBIReports］ · 角色：PUR
- 采购分解（Power BI）（Purchases Decomposition (Power BI)） — Page 37010 ［应用：PowerBIReports］ · 角色：PUR
- 每日采购（Power BI）（Daily Purchases (Power BI)） — Page 37011 ［应用：PowerBIReports］ · 角色：PUR
- 采购移动平均（Power BI）（Purchases Moving Averages (Power BI)） — Page 37012 ［应用：PowerBIReports］ · 角色：PUR
- 采购滚动年度合计（Power BI）（Purchases Moving Annual Total (Power BI)） — Page 37013 ［应用：PowerBIReports］ · 角色：PUR
- 采购同期对比（Power BI）（Purchases Period-Over-Period (Power BI)） — Page 37014 ［应用：PowerBIReports］ · 角色：PUR
- 采购同比（Power BI）（Purchases Year-Over-Year (Power BI)） — Page 37015 ［应用：PowerBIReports］ · 角色：PUR
- 按物料采购（Power BI）（Purchases by Item (Power BI)） — Page 37016 ［应用：PowerBIReports］ · 角色：PUR
- 按采购员采购（Power BI）（Purchases by Purchaser (Power BI)） — Page 37017 ［应用：PowerBIReports］ · 角色：PUR
- 按供应商采购（Power BI）（Purchases by Vendor (Power BI)） — Page 37018 ［应用：PowerBIReports］ · 角色：PUR
- 按仓位地点采购（Power BI）（Purchases by Location (Power BI)） — Page 37019 ［应用：PowerBIReports］ · 角色：PUR
- 采购实际与预算数量对比（Power BI）（Purch. Actual vs. Budget Qty. (Power BI)） — Page 37020 ［应用：PowerBIReports］ · 角色：PUR
- 采购实际与预算金额对比（Power BI）（Purch. Actual vs. Budget Amt. (Power BI)） — Page 37021 ［应用：PowerBIReports］ · 角色：PUR
- 采购预测（Power BI）（Purchase Forecasting (Power BI)） — Page 37112 ［应用：PowerBIReports］ · 角色：PUR
- 供应商质量分析（Power BI）（Vendor Quality Analysis (Power BI)） — Page 37115 ［应用：PowerBIReports］ · 角色：PUR
- 关键采购影响因素（Power BI）（Key Purchase Influencers (Power BI)） — Page 37117 ［应用：PowerBIReports］ · 角色：PUR
- 采购报价单概览（Power BI）（Purchase Quote Overview (Power BI)） — Page 37118 ［应用：PowerBIReports］ · 角色：PUR
- 库存报表（Power BI）（Inventory Report (Power BI)） — Page 37064 ［应用：PowerBIReports］ · 角色：WHS
- 库存概览（Power BI）（Inventory Overview (Power BI)） — Page 37022 ［应用：PowerBIReports］ · 角色：WHS
- 按物料库存（Power BI）（Inventory by Item (Power BI)） — Page 37023 ［应用：PowerBIReports］ · 角色：WHS
- 按仓位地点库存（Power BI）（Inventory by Location (Power BI)） — Page 37024 ［应用：PowerBIReports］ · 角色：WHS
- 采购与销售数量（Power BI）（Purchase and Sales Quantity (Power BI)） — Page 37025 ［应用：PowerBIReports］ · 角色：WHS
- 物料可用性（Power BI）（Item Availability (Power BI)） — Page 37026 ［应用：PowerBIReports］ · 角色：WHS
- 毛需求（Power BI）（Gross Requirement (Power BI)） — Page 37027 ［应用：PowerBIReports］ · 角色：WHS
- 计划收货（Power BI）（Scheduled Receipt (Power BI)） — Page 37028 ［应用：PowerBIReports］ · 角色：WHS
- 按批号库存（Power BI）（Inventory by Lot (Power BI)） — Page 37029 ［应用：PowerBIReports］ · 角色：WHS
- 按序列号库存（Power BI）（Inventory by Serial No. (Power BI)） — Page 37030 ［应用：PowerBIReports］ · 角色：WHS
- 库位内容（Power BI）（Bin Contents (Power BI)） — Page 37031 ［应用：PowerBIReports］ · 角色：WHS
- 按物料跟踪的库位内容（Power BI）（Bin Contents by Item Tracking (Power BI)） — Page 37032 ［应用：PowerBIReports］ · 角色：WHS
- 库存预测（Power BI）（Inventory Forecasting (Power BI)） — Page 37110 ［应用：PowerBIReports］ · 角色：WHS
- ABC 分析（Power BI）（ABC Analysis (Power BI)） — Page 37111 ［应用：PowerBIReports］ · 角色：WHS
- 工作中心统计（Power BI）（Work Center Statistics (Power BI)） — Page 37094 ［应用：PowerBIReports］ · 角色：MFG
- 机器中心统计（Power BI）（Machine Center Statistics (Power BI)） — Page 37095 ［应用：PowerBIReports］ · 角色：MFG
- 机器中心负荷（Power BI）（Machine Center Load (Power BI)） — Page 37096 ［应用：PowerBIReports］ · 角色：MFG
- 生产订单 - 列表（Power BI）（Production Order - List (Power BI)） — Page 37097 ［应用：PowerBIReports］ · 角色：MFG
- 生产订单概览（Power BI）（Production Order Overview (Power BI)） — Page 37098 ［应用：PowerBIReports］ · 角色：MFG
- 生产订单工艺路线甘特图（Power BI）（Production Order Routings Gantt (Power BI)） — Page 37099 ［应用：PowerBIReports］ · 角色：MFG
- 生产订单在制品（Power BI）（Production Order WIP (Power BI)） — Page 37107 ［应用：PowerBIReports］ · 角色：MFG
- 项目报表（Power BI）（Projects Report (Power BI)） — Page 37062 ［应用：PowerBIReports］ · 角色：PRJ
- 项目概览（Power BI）（Projects Overview (Power BI)） — Page 37033 ［应用：PowerBIReports］ · 角色：PRJ
- 项目任务（Power BI）（Project Tasks (Power BI)） — Page 37034 ［应用：PowerBIReports］ · 角色：PRJ
- 项目盈利能力（Power BI）（Project Profitability (Power BI)） — Page 37035 ［应用：PowerBIReports］ · 角色：PRJ
- 项目实现（Power BI）（Project Realization (Power BI)） — Page 37036 ［应用：PowerBIReports］ · 角色：PRJ
- 项目预算绩效（Power BI）（Project Performance to Budget (Power BI)） — Page 37037 ［应用：PowerBIReports］ · 角色：PRJ
- 项目按类型已开票销售（Power BI）（Project Invoiced Sales by Type (Power BI)） — Page 37038 ［应用：PowerBIReports］ · 角色：PRJ
- 项目按客户已开票销售（Power BI）（Project Invd. Sales by Cust. (Power BI)） — Page 37039 ［应用：PowerBIReports］ · 角色：PRJ

**计划（Planning） › 报表（Reports）**

- 预期产能需求（Power BI）（Expected Capacity Need (Power BI)） — Page 37044 ［应用：PowerBIReports］ · 角色：MFG

**运营（Operations） › 报表（Reports）**

- 制造报表（Power BI）（Manufacturing Report (Power BI)） — Page 37063 ［应用：PowerBIReports］ · 角色：MFG
- 已完工生产订单明细（Power BI）（Finished Production Order Breakdown (Power BI)） — Page 37045 ［应用：PowerBIReports］ · 角色：MFG
- 平均生产时间（Power BI）（Average Productions Times (Power BI)） — Page 37048 ［应用：PowerBIReports］ · 角色：MFG
- 已下达生产订单（Power BI）（Released Production Orders (Power BI)） — Page 37049 ［应用：PowerBIReports］ · 角色：MFG

**成本（Cost） › 报表（Reports）**

- 当前利用率（Power BI）（Current Utilization (Power BI)） — Page 37040 ［应用：PowerBIReports］ （隐藏） （已过时） · 角色：MFG
- 历史利用率（Power BI）（Historical Utilization (Power BI)） — Page 37041 ［应用：PowerBIReports］ （隐藏） （已过时） · 角色：MFG
- 工作中心负荷（Power BI）（Work Center Load (Power BI)） — Page 37042 ［应用：PowerBIReports］ · 角色：MFG
- 已分配工时（Power BI）（Allocated Hours (Power BI)） — Page 37043 ［应用：PowerBIReports］ · 角色：MFG
- 消耗差异（Power BI）（Consumption Variance (Power BI)） — Page 37046 ［应用：PowerBIReports］ · 角色：MFG
- 产能差异（Power BI）（Capacity Variance (Power BI)） — Page 37047 ［应用：PowerBIReports］ · 角色：MFG
- 生产报废（Power BI）（Production Scrap (Power BI)） — Page 37055 ［应用：PowerBIReports］ · 角色：MFG

**常规（General） › 应用程序（Application）**

- Power BI 连接器设置（Power BI Connector Setup） — Page 36951 ［应用：PowerBIReports］ · 角色：ADM

## 第 3 部分：各角色中心的报表与任务（area(reporting) / area(processing)）

左侧菜单之外，BC 在首页操作栏放“报表”和“任务”。下面按角色列出：`reporting` 区全部条目，以及 `processing` 区中运行 Report/Codeunit 的条目（含期末任务）。方括号内是该角色里的分组名。打开单据卡片的“新建”类操作（area(creation)）此处略。

### BM 业务经理（Business Manager，9022）

- 报表区（reporting）：
  - [Excel 报表（Excel Reports）] 试算平衡表/预算（Excel）（Trial Balance/Budget (Excel)） — Report 4406 ［应用：ExcelReports］
  - [Excel 报表（Excel Reports）] 试算平衡表（Excel）（Trial Balance (Excel)） — Report 4405 ［应用：ExcelReports］
  - [Excel 报表（Excel Reports）] 按期间试算平衡表（Excel）（Trial Balance by Period (Excel)） — Report 4408 ［应用：ExcelReports］
  - [Excel 报表（Excel Reports）] 试算平衡表/上年（Excel）（Trial Balance/Previous Year (Excel)） — Report 4407 ［应用：ExcelReports］
  - [Excel 报表（Excel Reports）] 应收账款账龄（Excel）（Aged Accounts Receivable (Excel)） — Report 4402 ［应用：ExcelReports］
  - [Excel 报表（Excel Reports）] 客户 - 排名列表（Excel）（Customer - Top List (Excel)） — Report 4409 ［应用：ExcelReports］
  - [Excel 报表（Excel Reports）] 供应商 - 排名清单（Excel）（Vendor - Top List (Excel)） — Report 4404 ［应用：ExcelReports］
  - [Excel 报表（Excel Reports）] 应付账款账龄（Excel）（Aged Accounts Payable (Excel)） — Report 4403 ［应用：ExcelReports］
  - [Excel 报表（Excel Reports）] 合并试算平衡表（Excel）（Consolidated Trial Balance (Excel)） — Report 4410 ［应用：ExcelReports］
  - [Excel 报表（Excel Reports）] 固定资产分析（Excel）（Fixed Asset Analysis (Excel)） — Report 4412 ［应用：ExcelReports］
  - [Excel 报表（Excel Reports）] 固定资产明细（Excel）（Fixed Asset Details (Excel)） — Report 4411 ［应用：ExcelReports］
  - [Excel 报表（Excel Reports）] 固定资产预计价值（Excel）（Fixed Asset Projected Value (Excel)） — Report 4413 ［应用：ExcelReports］
  - [Power BI 报表（Power BI Reports） › 订阅计费（Subscription Billing）] 订阅计费报表（Subscription Billing Report） — Page 8109 ［应用：SubscriptionBilling］
  - [Power BI 报表（Power BI Reports） › 订阅计费（Subscription Billing）] 订阅概览（Subscription Overview） — Page 8110 ［应用：SubscriptionBilling］
  - [Power BI 报表（Power BI Reports） › 订阅计费（Subscription Billing）] 收入同比（Revenue YoY） — Page 8107 ［应用：SubscriptionBilling］
  - [Power BI 报表（Power BI Reports） › 订阅计费（Subscription Billing）] 收入分析（Revenue Analysis） — Page 8103 ［应用：SubscriptionBilling］
  - [Power BI 报表（Power BI Reports） › 订阅计费（Subscription Billing）] 收入发展趋势（Revenue Development） — Page 8106 ［应用：SubscriptionBilling］
  - [Power BI 报表（Power BI Reports） › 订阅计费（Subscription Billing）] 客户流失分析（Churn Analysis） — Page 8098 ［应用：SubscriptionBilling］
  - [Power BI 报表（Power BI Reports） › 订阅计费（Subscription Billing）] 按物料收入（Revenue by Item） — Page 8105 ［应用：SubscriptionBilling］
  - [Power BI 报表（Power BI Reports） › 订阅计费（Subscription Billing）] 按客户收入（Revenue by Customer） — Page 8104 ［应用：SubscriptionBilling］
  - [Power BI 报表（Power BI Reports） › 订阅计费（Subscription Billing）] 按销售员收入（Revenue by Salesperson） — Page 8102 ［应用：SubscriptionBilling］
  - [Power BI 报表（Power BI Reports） › 订阅计费（Subscription Billing）] 合同总价值同比（Total Contract Value YoY） — Page 8100 ［应用：SubscriptionBilling］
  - [Power BI 报表（Power BI Reports） › 订阅计费（Subscription Billing）] 合同总价值分析（Total Contract Value Analysis） — Page 8099 ［应用：SubscriptionBilling］
  - [Power BI 报表（Power BI Reports） › 订阅计费（Subscription Billing）] 客户递延（Customer Deferrals） — Page 8112 ［应用：SubscriptionBilling］
  - [Power BI 报表（Power BI Reports） › 订阅计费（Subscription Billing）] 供应商递延（Vendor Deferrals） — Page 8111 ［应用：SubscriptionBilling］
  - [Power BI 报表（Power BI Reports） › 订阅计费（Subscription Billing）] 销售与成本预测（Sales and Cost forecast） — Page 8108 ［应用：SubscriptionBilling］
  - [Power BI 报表（Power BI Reports） › 订阅计费（Subscription Billing）] 开票计划（Billing Schedule） — Page 8097 ［应用：SubscriptionBilling］
  - [Power BI 报表（Power BI Reports） › 可持续发展（Sustainability）] 可持续发展报表（Sustainability Report） — Page 6316 ［应用：Sustainability］
  - [Power BI 报表（Power BI Reports） › 可持续发展（Sustainability）] 可持续发展概览（Sustainability Overview） — Page 6279 ［应用：Sustainability］
  - [Power BI 报表（Power BI Reports） › 可持续发展（Sustainability）] 实际排放与目标对比（Realized Emissions vs. Target） — Page 6277 ［应用：Sustainability］
  - [Power BI 报表（Power BI Reports） › 可持续发展（Sustainability）] 实际排放与基线对比（Realized Emissions vs. Baseline） — Page 6306 ［应用：Sustainability］
  - [Power BI 报表（Power BI Reports） › 可持续发展（Sustainability）] 水与废弃物分析（Water and Waste Analysis） — Page 6319 ［应用：Sustainability］
  - [Power BI 报表（Power BI Reports） › 可持续发展（Sustainability）] 按类别和范围的排放量（Emissions by Category and Scope） — Page 6305 ［应用：Sustainability］
  - [Power BI 报表（Power BI Reports） › 可持续发展（Sustainability）] CO2e 分析（CO2e Analysis） — Page 6299 ［应用：Sustainability］
  - [Power BI 报表（Power BI Reports） › 可持续发展（Sustainability）] 净零碳之旅（Journey to Net Zero Carbon） — Page 6317 ［应用：Sustainability］
  - [Power BI 报表（Power BI Reports） › 可持续发展（Sustainability）] 社交分析（Social Analysis） — Page 6278 ［应用：Sustainability］
  - [Power BI 报表（Power BI Reports） › 可持续发展（Sustainability）] CO2e 关键影响因素（CO2e Key Influences） — Page 6304 ［应用：Sustainability］
  - [Power BI 报表（Power BI Reports） › 可持续发展（Sustainability）] CO2e 分解树（CO2e Decomposition Tree） — Page 6303 ［应用：Sustainability］
  - ［应用：PowerBIReports］Power BI 报表共 103 项（明细见第 2 部分“Power BI 报表”模块）
- 操作区（processing）中的报表/任务：
  - [付款（Payments）] 核对已导入付款（Reconcile Imported Payments） — Codeunit “Pmt. Rec. Journals Launcher”
  - [付款（Payments）] 导入银行交易...（Import Bank Transactions...） — Codeunit “Pmt. Rec. Jnl. Import Trans.”
  - [报表（Reports） › 财务报表（Financial Statements）] 资产负债表（Balance Sheet） — Report 151
  - [报表（Reports） › 财务报表（Financial Statements）] 利润表（Income Statement） — Report 154
  - [报表（Reports） › 财务报表（Financial Statements）] 现金流量表（Statement of Cash Flows） — Report 155
  - [报表（Reports） › 财务报表（Financial Statements）] 留存收益表（Statement of Retained Earnings） — Report 156
  - [报表（Reports） › 财务报表（Financial Statements）] 已收销售税（Sales Taxes Collected） — Report 24
  - [质量管理（Quality Management）] 分析证书（Certificate of Analysis） — Report 20401 ［应用：Quality Management］

### PUR 采购（部门）（Purchasing Manager Role Center，8905）

- 报表区（reporting）：
  - 供应商 - 排名清单（Excel）（Vendor - Top List (Excel)） — Report 4404 ［应用：ExcelReports］

### ACC 会计（Accountant，9027）

- 报表区（reporting）：
  - [总账报表（G/L Reports）] 总账试算平衡表（已过时）（G/L Trial Balance (Obsolete)） — Report 6 （已过时）
  - [总账报表（G/L Reports）] 银行明细试算平衡表（Bank Detail Trial Balance） — Report 1404
  - [总账报表（G/L Reports）] 账户计划（Account Schedule） — Report 25
  - [总账报表（G/L Reports）] 预算（Budget） — Report 8
  - [总账报表（G/L Reports）] 试算平衡表/预算（已过时）（Trial Balance/Budget (Obsolete)） — Report 9 （已过时）
  - [总账报表（G/L Reports）] 按期间试算平衡表（Trial Balance by Period） — Report 38
  - [总账报表（G/L Reports）] 会计年度余额（Fiscal Year Balance） — Report 36
  - [总账报表（G/L Reports）] 余额对比 - 上年（Balance Comp. - Prev. Year） — Report 37
  - [总账报表（G/L Reports）] 期末试算平衡表（Closing Trial Balance） — Report 10
  - [总账报表（G/L Reports）] 维度 - 合计（Dimensions - Total） — Report 27
  - [现金流量（Cash Flow）] 现金流量日期列表（Cash Flow Date List） — Report 846
  - [客户和供应商（Customers and Vendors）] 应收账款账龄（已过时）（Aged Accounts Receivable (Obsolete)） — Report 120 （已过时）
  - [客户和供应商（Customers and Vendors）] 应付账款账龄（已过时）（Aged Accounts Payable (Obsolete)） — Report 322 （已过时）
  - [客户和供应商（Customers and Vendors）] 客户与供应商账户对账（Reconcile Cust. and Vend. Accs） — Report 33
  - [增值税(VAT)报告（VAT Reports）] 增值税(VAT)登记号检查（VAT Registration No. Check） — Report 32
  - [增值税(VAT)报告（VAT Reports）] 增值税(VAT)例外（VAT Exceptions） — Report 31
  - [增值税(VAT)报告（VAT Reports）] 增值税(VAT)报表（VAT Statement） — Report 12
  - [增值税(VAT)报告（VAT Reports）] 增值税(VAT) - VIES 申报税务机关（VAT - VIES Declaration Tax Auth） — Report 19
  - [增值税(VAT)报告（VAT Reports）] 增值税(VAT) - VIES 申报磁盘（VAT - VIES Declaration Disk） — Report 88
  - [增值税(VAT)报告（VAT Reports）] EC 销售列表（EC Sales List） — Report 130
  - [成本会计（Cost Accounting）] 成本会计损益表（Cost Accounting P/L Statement） — Report 1126
  - [成本会计（Cost Accounting）] 成本会计损益表（按期间）（CA P/L Statement per Period） — Report 1123
  - [成本会计（Cost Accounting）] 成本会计损益表（含预算）（CA P/L Statement with Budget） — Report 1133
  - [成本会计（Cost Accounting）] 成本会计分析（Cost Accounting Analysis） — Report 1127
  - 试算平衡表（Excel）（Trial Balance (Excel)） — Report 4405 ［应用：ExcelReports］
  - 试算平衡表/预算（Excel）（Trial Balance/Budget (Excel)） — Report 4406 ［应用：ExcelReports］
  - 应收账款账龄（Excel）（Aged Accounts Receivable (Excel)） — Report 4402 ［应用：ExcelReports］
  - 应付账款账龄（Excel）（Aged Accounts Payable (Excel)） — Report 4403 ［应用：ExcelReports］
- 操作区（processing）中的报表/任务：
  - [任务（Tasks）] 计算折旧（Calculate Depreciation） — Report 5692
  - [任务（Tasks）] 从数据库导入合并数据（Import Consolidation from Database） — Report 90
  - [任务（Tasks）] 调整汇率（Adjust Exchange Rates） — Codeunit “Exch. Rate Adjmt. Run Handler”
  - [任务（Tasks）] 库存成本过账到总账（Post Inventory Cost to G/L） — Report 1002
  - [任务（Tasks）] 计算并过账增值税(VAT)结算（Calc. and Post VAT Settlement） — Report 20
  - [创建（Create）] 创建催款单（Create Reminders） — Report 188
  - [创建（Create）] 创建财务费用通知单（Create Finance Charge Memos） — Report 191
  - [报表（Reports） › 财务报表（Financial Statements）] 资产负债表（Balance Sheet） — Report 151
  - [报表（Reports） › 财务报表（Financial Statements）] 利润表（Income Statement） — Report 154
  - [报表（Reports） › 财务报表（Financial Statements）] 现金流量表（Statement of Cash Flows） — Report 155
  - [报表（Reports） › 财务报表（Financial Statements）] 留存收益表（Statement of Retained Earnings） — Report 156
  - [报表（Reports） › Excel 报表（Excel Reports）] 按期间试算平衡表（Excel）（Trial Balance by Period (Excel)） — Report 4408 ［应用：ExcelReports］
  - [报表（Reports） › Excel 报表（Excel Reports）] 试算平衡表/上年（Excel）（Trial Balance/Previous Year (Excel)） — Report 4407 ［应用：ExcelReports］
  - [报表（Reports） › Excel 报表（Excel Reports）] 客户 - 排名列表（Excel）（Customer - Top List (Excel)） — Report 4409 ［应用：ExcelReports］
  - [报表（Reports） › Excel 报表（Excel Reports）] 供应商 - 排名清单（Excel）（Vendor - Top List (Excel)） — Report 4404 ［应用：ExcelReports］
  - [报表（Reports） › Excel 报表（Excel Reports）] 合并试算平衡表（Excel）（Consolidated Trial Balance (Excel)） — Report 4410 ［应用：ExcelReports］
  - [报表（Reports） › Excel 报表（Excel Reports）] 固定资产分析（Excel）（Fixed Asset Analysis (Excel)） — Report 4412 ［应用：ExcelReports］
  - [报表（Reports） › Excel 报表（Excel Reports）] 固定资产明细（Excel）（Fixed Asset Details (Excel)） — Report 4411 ［应用：ExcelReports］
  - [报表（Reports） › Excel 报表（Excel Reports）] 固定资产预计价值（Excel）（Fixed Asset Projected Value (Excel)） — Report 4413 ［应用：ExcelReports］
  - [报表（Reports）] 运行合并（Run Consolidation） — Report 90

### ACM 会计经理（Accounting Manager，9001）

- 报表区（reporting）：
  - 总账试算平衡表（已过时）（G/L Trial Balance (Obsolete)） — Report 6 （已过时）
  - 银行明细试算平衡表（Bank Detail Trial Balance） — Report 1404
  - 账户计划（Account Schedule） — Report 25
  - 预算（Budget） — Report 8
  - 试算平衡表/预算（已过时）（Trial Balance/Budget (Obsolete)） — Report 9 （已过时）
  - 按期间试算平衡表（Trial Balance by Period） — Report 38
  - 会计年度余额（Fiscal Year Balance） — Report 36
  - 余额对比 - 上年（Balance Comp. - Prev. Year） — Report 37
  - 期末试算平衡表（Closing Trial Balance） — Report 10
  - 现金流量日期列表（Cash Flow Date List） — Report 846
  - 应收账款账龄（已过时）（Aged Accounts Receivable (Obsolete)） — Report 120 （已过时）
  - 应付账款账龄（已过时）（Aged Accounts Payable (Obsolete)） — Report 322 （已过时）
  - 客户与供应商账户对账（Reconcile Cust. and Vend. Accs） — Report 33
  - 增值税(VAT)登记号检查（VAT Registration No. Check） — Report 32
  - 增值税(VAT)例外（VAT Exceptions） — Report 31
  - 增值税(VAT)报表（VAT Statement） — Report 12
  - 总账 - 增值税(VAT)对账（G/L - VAT Reconciliation） — Report 11
  - 增值税(VAT) - VIES 申报税务机关（VAT - VIES Declaration Tax Auth） — Report 19
  - 增值税(VAT) - VIES 申报磁盘（VAT - VIES Declaration Disk） — Report 88
  - EC 销售列表（EC Sales List） — Report 130
  - 成本会计损益表（Cost Accounting P/L Statement） — Report 1126
  - 成本会计损益表（按期间）（CA P/L Statement per Period） — Report 1123
  - 成本会计损益表（含预算）（CA P/L Statement with Budget） — Report 1133
  - 成本会计分析（Cost Accounting Analysis） — Report 1127
  - 总账试算平衡表（Excel）（G/L Trial Balance (Excel)） — Report 4405 ［应用：ExcelReports］
  - 试算平衡表/预算（Excel）（Trial Balance/Budget (Excel)） — Report 4406 ［应用：ExcelReports］
  - 应收账款账龄（Excel）（Aged Accounts Receivable (Excel)） — Report 4402 ［应用：ExcelReports］
  - 应付账款账龄（Excel）（Aged Accounts Payable (Excel)） — Report 4403 ［应用：ExcelReports］
- 操作区（processing）中的报表/任务：
  - 计算折旧（Calculate Depreciation） — Report 5692
  - 从数据库导入合并数据（Import Consolidation from Database） — Report 90
  - 调整汇率（Adjust Exchange Rates） — Codeunit “Exch. Rate Adjmt. Run Handler”
  - 库存成本过账到总账（Post Inventory Cost to G/L） — Report 1002
  - 创建催款单（Create Reminders） — Report 188
  - 创建财务费用通知单（Create Finance Charge Memos） — Report 191
  - 计算并过账增值税(VAT)结算（Calc. and Post VAT Settlement） — Report 20

### BK 簿记员（Bookkeeper，9004）

- 报表区（reporting）：
  - 账户计划（Account Schedule） — Report 25
  - [试算平衡表（Trial Balance）] 总账试算平衡表（已过时）（G/L Trial Balance (Obsolete)） — Report 6 （已过时）
  - [试算平衡表（Trial Balance）] 银行明细试算平衡表（Bank Detail Trial Balance） — Report 1404
  - [试算平衡表（Trial Balance）] 试算平衡表/预算（已过时）（Trial Balance/Budget (Obsolete)） — Report 9 （已过时）
  - [试算平衡表（Trial Balance）] 按期间试算平衡表（Trial Balance by Period） — Report 38
  - [试算平衡表（Trial Balance）] 期末试算平衡表（Closing Trial Balance） — Report 10
  - 会计年度余额（Fiscal Year Balance） — Report 36
  - 余额对比 - 上年（Balance Comp. . Prev. Year） — Report 37
  - 应收账款账龄（已过时）（Aged Accounts Receivable (Obsolete)） — Report 120 （已过时）
  - 应付账款账龄（已过时）（Aged Accounts Payable (Obsolete)） — Report 322 （已过时）
  - 客户与供应商账户对账（Reconcile Customer and Vendor Accounts） — Report 33
  - 增值税(VAT)登记号检查（VAT Registration No. Check） — Report 32
  - 增值税(VAT)例外（VAT Exceptions） — Report 31
  - 增值税(VAT)报表（VAT Statement） — Report 12
  - 总账 - 增值税(VAT)对账（G/L - VAT Reconciliation） — Report 11
  - 增值税(VAT) - VIES 申报税务机关（VAT - VIES Declaration Tax Auth） — Report 19
  - 增值税(VAT) - VIES 申报磁盘（VAT - VIES Declaration Disk） — Report 88
  - EC 销售列表（EC Sales List） — Report 130
  - 总账试算平衡表（Excel）（G/L Trial Balance (Excel)） — Report 4405 ［应用：ExcelReports］
  - 试算平衡表/预算（Excel）（Trial Balance/Budget (Excel)） — Report 4406 ［应用：ExcelReports］
  - 应收账款账龄（Excel）（Aged Accounts Receivable (Excel)） — Report 4402 ［应用：ExcelReports］
  - 应付账款账龄（Excel）（Aged Accounts Payable (Excel)） — Report 4403 ［应用：ExcelReports］
- 操作区（processing）中的报表/任务：
  - 调整汇率（Adjust Exchange Rates） — Codeunit “Exch. Rate Adjmt. Run Handler”
  - 库存成本过账到总账（Post Inventory Cost to G/L） — Report 1002
  - 计算并过账增值税(VAT)结算（Calc. and Post VAT Settlement） — Report 20

### PSB 总裁 - 小型企业（President - Small Business，9020）

- 报表区（reporting）：
  - 对账单（Statement） — Report 153
  - 客户 - 订单汇总（Customer - Order Summary） — Report 107
  - 客户 - 排名列表（Excel）（Customer - Top List (Excel)） — Report 4409 ［应用：ExcelReports］
  - 客户 - 前 10 名列表（已过时）（Customer - Top 10 List (Obsolete)） — Report 111 （已过时）
  - 客户/物料销售（Customer/Item Sales） — Report 113
  - 销售员 - 销售统计（Salesperson - Sales Statistics） — Report 114
  - 价格表（Price List） — Page 9079
  - 库存 - 销售欠交订单（Inventory - Sales Back Orders） — Report 718
  - 总账试算平衡表（Excel）（G/L Trial Balance (Excel)） — Report 4405 ［应用：ExcelReports］
  - 总账试算平衡表（已过时）（G/L Trial Balance (Obsolete)） — Report 6 （已过时）
  - 按期间试算平衡表（Trial Balance by Period） — Report 38
  - 期末试算平衡表（Closing Trial Balance） — Report 10
  - 应收账款账龄（Excel）（Aged Accounts Receivable (Excel)） — Report 4402 ［应用：ExcelReports］
  - 应付账款账龄（Excel）（Aged Accounts Payable (Excel)） — Report 4403 ［应用：ExcelReports］
  - 应收账款账龄（已过时）（Aged Accounts Receivable (Obsolete)） — Report 120 （已过时）
  - 应付账款账龄（已过时）（Aged Accounts Payable (Obsolete)） — Report 322 （已过时）
  - 客户与供应商账户对账（Reconcile Cust. and Vend. Accs） — Report 33
  - 增值税(VAT)登记号检查（VAT Registration No. Check） — Report 32
  - 增值税(VAT)例外（VAT Exceptions） — Report 31
  - 增值税(VAT)报表（VAT Statement） — Report 12
  - 总账 - 增值税(VAT)对账（G/L - VAT Reconciliation） — Report 11
  - 增值税(VAT) - VIES 申报税务机关（VAT-VIES Declaration Tax Auth） — Report 19
  - 增值税(VAT) - VIES 申报磁盘（VAT - VIES Declaration Disk） — Report 88
  - EC 销售列表（EC Sales List） — Report 130
- 操作区（processing）中的报表/任务：
  - 付款登记（Payment Registration） — Codeunit “Payment Registration Mgt.”
  - 调整汇率（Adjust Exchange Rates） — Codeunit “Exch. Rate Adjmt. Run Handler”
  - 调整物料成本/价格（Adjust Item Costs/Prices） — Report 794
  - 调整成本 - 物料分录（Adjust Cost - Item Entries） — Report 795
  - 库存成本过账到总账（Post Inventory Cost to G/L） — Report 1002
  - 计算并过账增值税(VAT)结算（Calc. and Post VAT Settlement） — Report 20

### SOP 销售订单处理员（Sales Order Processor，9006）

- 报表区（reporting）：
  - ［应用：PowerBIReports］Power BI 报表共 17 项（明细见第 2 部分“Power BI 报表”模块）
- 操作区（processing）中的报表/任务：
  - [报表（Reports） › 客户（Customer）] 客户 - 订单汇总（Customer - Order Summary） — Report 107
  - [报表（Reports） › 客户（Customer）] 客户 - 排名列表（Excel）（Customer - Top List (Excel)） — Report 4409 ［应用：ExcelReports］
  - [报表（Reports） › 客户（Customer）] 客户 - 前 10 名列表（已过时）（Customer - Top 10 List (Obsolete)） — Report 111 （已过时）
  - [报表（Reports） › 客户（Customer）] 客户/物料销售（Customer/Item Sales） — Report 113
  - [报表（Reports） › 销售（Sales）] 销售员 - 销售统计（Salesperson - Sales Statistics） — Report 114
  - [报表（Reports） › 销售（Sales）] 库存 - 销售欠交订单（Inventory - Sales Back Orders） — Report 718

### PA 采购代理（Purchasing Agent，9007）

- 报表区（reporting）：
  - 供应商 - 排名清单（Excel）（Vendor - Top List (Excel)） — Report 4404 ［应用：ExcelReports］
  - 供应商 - 前10名清单（已过时）（Vendor - Top 10 List (Obsolete)） — Report 311 （已过时）
  - 供应商/物料采购（Vendor/Item Purchases） — Report 313
  - 库存 - 可用性计划（已过时）（Inventory - Availability Plan (Obsolete)） — Report 707 （已过时）
  - 库存 - 可用性计划（Excel）（Inventory - Availability Plan (Excel)） — Report 719
  - 库存采购订单（Inventory Purchase Orders） — Report 709
  - 库存 - 供应商采购（Inventory - Vendor Purchases） — Report 714
  - 库存成本与价格表（Inventory Cost and Price List） — Report 716
  - ［应用：PowerBIReports］Power BI 报表共 19 项（明细见第 2 部分“Power BI 报表”模块）
- 操作区（processing）中的报表/任务：
  - [质量管理（Quality Management）] 分析证书（Certificate of Analysis） — Report 20401 ［应用：Quality Management］

### SRM 销售与关系经理（Sales and Relationship Manager，9026）

- 报表区（reporting）：
  - 客户 - 订单汇总（Customer - Order Summary） — Report 107
  - 客户 - 排名列表（Excel）（Customer - Top List (Excel)） — Report 4409 ［应用：ExcelReports］
  - 客户 - 前 10 名列表（已过时）（Customer - Top 10 List (Obsolete)） — Report 111 （已过时）
  - 销售统计（Sales Statistics） — Report 112 （已过时）
  - 销售员 - 销售统计（Salesperson - Sales Statistics） — Report 114
  - 销售员 - 佣金（Salesperson - Commission） — Report 115
  - 营销活动 - 明细（Campaign - Details） — Report 5060
- 操作区（processing）中的报表/任务：
  - 合同递延释放（Contract Deferrals Release） — Report 8051 ［应用：SubscriptionBilling］
  - [订阅计费报表（Subscription Billing Reports）] 订阅合同组件概览（Overview of Subscription Contract components） — Report 8004 ［应用：SubscriptionBilling］
  - [订阅计费报表（Subscription Billing Reports）] 客户订阅合同递延分析（Customer Subscription Contract Deferrals Analysis） — Report 8052 ［应用：SubscriptionBilling］
  - [订阅计费报表（Subscription Billing Reports）] 供应商订阅合同递延分析（Vendor Subscription Contract Deferrals Analysis） — Report 8053 ［应用：SubscriptionBilling］

### SM 销售经理（Sales Manager，9005）

- 报表区（reporting）：
  - 客户 - 订单汇总（Customer - Order Summary） — Report 107
  - 客户 - 排名列表（Excel）（Customer - Top List (Excel)） — Report 4409 ［应用：ExcelReports］
  - 客户 - 前 10 名列表（已过时）（Customer - Top 10 List (Obsolete)） — Report 111 （已过时）
  - 销售统计（Sales Statistics） — Report 112 （已过时）
  - 销售员 - 销售统计（Salesperson - Sales Statistics） — Report 114
  - 销售员 - 佣金（Salesperson - Commission） — Report 115
  - 营销活动 - 明细（Campaign - Details） — Report 5060

### PM 项目经理（Project Manager，9015）

- 报表区（reporting）：
  - ［应用：PowerBIReports］Power BI 报表共 8 项（明细见第 2 部分“Power BI 报表”模块）
- 操作区（processing）中的报表/任务：
  - [新建（New）] 项目创建销售发票（Project Create Sales Invoice） — Report 1093
  - [新建（New）] 更新项目物料成本（Update Project Item Cost） — Report 1095
  - [报表（Reports） › 项目报表（Project Reports）] 项目分析（Project Analysis） — Report 1008
  - [报表（Reports） › 项目报表（Project Reports）] 项目实际与预算对比（Project Actual To Budget） — Report 1009
  - [报表（Reports） › 项目报表（Project Reports）] 项目 - 计划行（Project - Planning Line） — Report 1006
  - [报表（Reports） › 项目报表（Project Reports）] 项目建议开票（Project Suggested Billing） — Report 1011
  - [报表（Reports） › 项目报表（Project Reports）] 按客户项目（Projects per Customer） — Report 1012
  - [报表（Reports） › 项目报表（Project Reports）] 按项目物料（Items per Project） — Report 1013
  - [报表（Reports） › 项目报表（Project Reports）] 按物料项目（Projects per Item） — Report 1014
  - [报表（Reports） › 缺勤报表（Absence Reports）] 员工 - 员工缺勤（Employee - Staff Absences） — Report 5204
  - [报表（Reports） › 缺勤报表（Absence Reports）] 员工 - 按原因缺勤（Employee - Absences by Causes） — Report 5205
  - [管理（Manage） › 工时表（Time Sheet）] 创建工时表（Create Time Sheets） — Report 950
  - [管理（Manage） › 项目关闭（Project Closing）] 项目计算在制品（Project Calculate WIP） — Report 1086
  - [管理（Manage） › 项目关闭（Project Closing）] 项目在制品过账到总账（Job Post WIP to G/L） — Report 1085

### RM 资源经理（Resource Manager，9014）

- 报表区（reporting）：
  - 资源统计（Resource Statistics） — Report 1105
  - 资源利用率（Resource Utilization） — Report 1106
  - 资源 - 价目表（Resource - Price List） — Report 1101
  - 资源 - 成本明细（Resource - Cost Breakdown） — Report 1107
- 操作区（processing）中的报表/任务：
  - 调整资源成本/价格（Adjust Resource Costs/Prices） — Report 1195
  - 创建工时表（Create Time Sheets） — Report 950

### PP 生产经理（生产计划员）（Manufacturing Manager，9010）

- 报表区（reporting）：
  - [产能（Capacity）] 工艺路线单（Routing Sheet） — Report 99000787
  - [产能（Capacity）] 库存 - 可用性计划（已过时）（Inventory - Availability Plan (Obsolete)） — Report 707 （已过时）
  - [产能（Capacity）] 库存 - 可用性计划（Excel）（Inventory - Availability Plan (Excel)） — Report 719
  - [产能（Capacity）] 计划可用性（已过时）（Planning Availability (Obsolete)） — Report 99001048 （已过时）
  - [产能（Capacity）] 产能任务列表（Capacity Task List） — Report 99000780
  - [产能（Capacity）] 外协商 - 派工单（Subcontractor - Dispatch List） — Report 99000789
  - [生产（Production）] 生产订单 - 缺料清单（Production Order - Shortage List） — Report 99000788
  - [生产（Production）] 详细计算（Detailed Calculation） — Report 99000756
  - [生产（Production）] 生产订单 - 计算（已过时）（Production Order - Calculation (Obsolete)） — Report 99000767 （已过时）
  - [生产（Production）] 生产订单统计（Production Order Statistics） — Report 99000791
  - [生产（Production）] 状态（Status） — Report 706
  - [生产（Production）] 库存计价 - 在制品（Inventory Valuation WIP） — Report 5802
  - [生产（Production）] 生产订单 - 工作卡（Prod. Order - Job Card） — Report 99000762
  - ［应用：PowerBIReports］Power BI 报表共 12 项（明细见第 2 部分“Power BI 报表”模块）

### SSC 车间主管 - 综合制造（Shop Supervisor - Manufacturing Comprehensive，9012）

- 报表区（reporting）：
  - 工艺路线单（Routing Sheet） — Report 99000787
  - 库存 - 可用性计划（已过时）（Inventory - Availability Plan (Obsolete)） — Report 707 （已过时）
  - 库存 - 可用性计划（Excel）（Inventory - Availability Plan (Excel)） — Report 719
  - 产能任务列表（Capacity Task List） — Report 99000780
  - 外协商 - 派工单（Subcontractor - Dispatch List） — Report 99000789
  - 生产订单计算（已过时）（Production Order Calculation (Obsolete)） — Report 99000767 （已过时）
  - 生产订单统计（Production Order Statistics） — Report 99000791
  - 状态（Status） — Report 706
- 操作区（processing）中的报表/任务：
  - 更新单位成本（Update Unit Cost） — Report 99001014
  - [质量管理（Quality Management）] 分析证书（Certificate of Analysis） — Report 20401 ［应用：Quality Management］

### SSF 车间主管 - 基础制造（Shop Supervisor - Manufacturing Foundation，9011）

- 报表区（reporting）：
  - 生产订单 - 缺料清单（Production Order - Shortage List） — Report 99000788
  - 外协商 - 派工单（Subcontractor - Dispatch List） — Report 99000789
  - 生产订单计算（已过时）（Production Order Calculation (Obsolete)） — Report 99000767 （已过时）
  - 生产订单统计（Production Order Statistics） — Report 99000791
  - 状态（Status） — Report 706
  - 物料登记簿 - 数量（Item Registers - Quantity） — Report 703
  - 库存计价 - 在制品（Inventory Valuation WIP） — Report 5802

### MO 机器操作员 - 综合制造（Machine Operator - Manufacturing Comprehensive，9013）

- 报表区（reporting）：
  - 产能任务列表（Capacity Task List） — Report 99000780
  - 生产订单 - 工作卡（Prod. Order - Job Card） — Report 99000762
- 操作区（processing）中的报表/任务：
  - 登记缺勤 - 机器中心（Register Absence - Machine Center） — Report 99003800
  - 登记缺勤 - 工作中心（Register Absence - Work Center） — Report 99003805
  - [质量管理（Quality Management）] 分析证书（Certificate of Analysis） — Report 20401 ［应用：Quality Management］

### SD 服务经理（服务调度员）（Service Manager，9016）

- 报表区（reporting）：
  - [服务（Service）] 服务任务（Service Tasks） — Report 5904
  - [服务（Service）] 服务负荷水平（Service Load Level） — Report 5956
  - [服务（Service）] 资源使用（Resource Usage） — Report 5939
  - [服务（Service）] 过保服务项目（Service Items Out of Warranty） — Report 5937
  - [利润（Profit）] 服务合同利润（Profit Service Contracts） — Report 5976
  - [利润（Profit）] 服务订单利润（Profit Service Orders） — Report 5910
  - [利润（Profit）] 服务项目利润（Profit Service Items） — Report 5938
- 操作区（processing）中的报表/任务：
  - [任务（Tasks）] 创建合同服务订单（Create Contract Service Orders） — Report 6036
  - [任务（Tasks）] 创建合同发票（Create Contract Invoices） — Report 6030
  - [任务（Tasks）] 过账预付合同分录（Post Prepaid Contract Entries） — Report 6032

### ST 外勤技术员 - 客户服务（Outbound Technician - Customer Service，9017）

- 报表区（reporting）：
  - 服务订单（Service Order） — Report 5900
  - 过保服务项目（Service Items Out of Warranty） — Report 5937
  - 服务项目行标签（Service Item Line Labels） — Report 5901
  - 服务项目工作表（Service Item Worksheet） — Report 5936

### IM 库存经理（基础仓储）（Inventory Manager，9008）

- 报表区（reporting）：
  - 仓库库位清单（Warehouse Bin List） — Report 7319
  - 实物盘点清单（Physical Inventory List） — Report 722
  - 客户标签（Customer Labels） — Report 110
  - ［应用：PowerBIReports］Power BI 报表共 14 项（明细见第 2 部分“Power BI 报表”模块）
- 操作区（processing）中的报表/任务：
  - [质量管理（Quality Management）] 分析证书（Certificate of Analysis） — Report 20401 ［应用：Quality Management］

### SRW 收发货 - WMS（Shipping and Receiving - Warehouse Management System，9000）

- 报表区（reporting）：
  - 拣货清单（Picking List） — Report 5752
  - 上架清单（Put-away List） — Report 5751
  - 移动清单（Movement List） — Report 7301
  - 仓库发货状态（Whse. Shipment Status） — Report 7313
  - 仓库库位清单（Warehouse Bin List） — Report 7319
  - 仓库调整库位（Whse. Adjustment Bin） — Report 7320
  - 仓库实物盘点清单（Warehouse Physical Inventory List） — Report 7307
  - 实物盘点清单（Phys. Inventory List） — Report 722
  - 客户 - 标签（Customer - Labels） — Report 110

### WW 仓库工人 - WMS（Warehouse Worker - Warehouse Management System，9009）

- 报表区（reporting）：
  - 仓库库位清单（Warehouse Bin List） — Report 7319
  - 仓库调整库位（Warehouse Adjustment Bin） — Report 7320
  - 仓库实物盘点清单（Whse. Phys. Inventory List） — Report 7307
  - 生产订单拣货清单（Prod. Order Picking List） — Report 99000766 ［应用：BaseApp］
  - 客户标签（Customer Labels） — Report 110

### IT IT 经理（IT Manager，9018）

- 报表区（reporting）：
  - 负库存检查（已过时）（Check on Negative Inventory (Obsolete)） — Report 5757 （已过时）
- 操作区（processing）中的报表/任务：
  - 迁移附件（Relocate Attachments） — Report 5181
  - 创建仓库地点（Create Warehouse Location） — Report 5756
  - [日期压缩（Date Compression）] 日期压缩总账分录（Date Compress G/L Entries） — Report 98
  - [日期压缩（Date Compression）] 日期压缩增值税(VAT)分录（Date Compress VAT Entries） — Report 95
  - [日期压缩（Date Compression）] 日期压缩银行账户分类账分录（Date Compress Bank Account Ledger Entries） — Report 1498
  - [日期压缩（Date Compression）] 日期压缩总账预算分录（Date Compress G/L Budget Entries） — Report 97
  - [日期压缩（Date Compression）] 日期压缩客户分类账分录（Date Compress Customer Ledger Entries） — Report 198
  - [日期压缩（Date Compression）] 日期压缩供应商分类账分录（Date Compress Vendor Ledger Entries） — Report 398
  - [日期压缩（Date Compression）] 日期压缩资源分类账分录（Date Compress Resource Ledger Entries） — Report 1198
  - [日期压缩（Date Compression）] 日期压缩固定资产分类账分录（Date Compress FA Ledger Entries） — Report 5696
  - [日期压缩（Date Compression）] 日期压缩维护分类账分录（Date Compress Maintenance Ledger Entries） — Report 5698
  - [日期压缩（Date Compression）] 日期压缩保险分类账分录（Date Compress Insurance Ledger Entries） — Report 5697
  - [日期压缩（Date Compression）] 日期压缩仓库分录（Date Compress Warehouse Entries） — Report 7398
  - [联系人（Contacts）] 从客户创建联系人（Create Contacts from Customer） — Report 5195
  - [联系人（Contacts）] 从供应商创建联系人（Create Contacts from Vendor） — Report 5194
  - [联系人（Contacts）] 从银行账户创建联系人（Create Contacts from Bank Account） — Report 5193

### ARA 应收账款管理员（Accounts Receivable Administrator，9003）

- 报表区（reporting）：
  - 客户 - 列表（Customer - List） — Report 101 （已过时）
  - 客户 - 截至日期余额（Customer - Balance to Date） — Report 121
  - 应收账款账龄（Excel）（Aged Accounts Receivable (Excel)） — Report 4402 ［应用：ExcelReports］
  - 应收账款账龄（已过时）（Aged Accounts Receivable (Obsolete)） — Report 120 （已过时）
  - 客户 - 账龄汇总（简化）（Customer - Summary Aging Simp.） — Report 109
  - 客户 - 试算平衡表（Customer - Trial Balance） — Report 129
  - 客户/物料销售（Customer/Item Sales） — Report 113
- 操作区（processing）中的报表/任务：
  - 银行存款（Bank Deposit） — Codeunit “Open Deposit Page”
  - 合并发货单（Combine Shipments） — Report 295
  - 合并退货发货单（Combine Return Shipments） — Report 6653
  - 创建定期发票（Create Recurring Invoices） — Report 172

### AR 应收账款（AR 管理员概要文件所用）（Account Receivables，9077）

- 报表区（reporting）：
  - [Excel 报表（Excel Reports）] 试算平衡表/预算（Excel）（Trial Balance/Budget (Excel)） — Report 4406 ［应用：ExcelReports］
  - [Excel 报表（Excel Reports）] 试算平衡表（Excel）（Trial Balance (Excel)） — Report 4405 ［应用：ExcelReports］
  - [Excel 报表（Excel Reports）] 按期间试算平衡表（Excel）（Trial Balance by Period (Excel)） — Report 4408 ［应用：ExcelReports］
  - [Excel 报表（Excel Reports）] 试算平衡表/上年（Excel）（Trial Balance/Previous Year (Excel)） — Report 4407 ［应用：ExcelReports］
  - [Excel 报表（Excel Reports）] 客户 - 排名列表（Excel）（Customer - Top List (Excel)） — Report 4409 ［应用：ExcelReports］

### APA 应付账款管理员（Accounts Payable Administrator，9045）

- 报表区（reporting）：
  - ［应用：PowerBIReports］Power BI 报表共 14 项（明细见第 2 部分“Power BI 报表”模块）
- 操作区（processing）中的报表/任务：
  - [报表（Reports）] 应付账款账龄（已过时）（Aged Accounts Payable (Obsolete)） — Report 322 （已过时）
  - [报表（Reports）] 暂缓付款（已过时）（Payments on Hold (Obsolete)） — Report 319 （已过时）
  - [报表（Reports）] 采购统计（Purchase Statistics） — Report 312
  - [报表（Reports）] 供应商物料目录（Vendor Item Catalog） — Report 320
  - [报表（Reports）] 供应商登记簿（Vendor Register） — Report 303
  - [报表（Reports）] 供应商截至日期余额（Vendor Balance to Date） — Report 321
  - [报表（Reports）] 供应商明细试算平衡表（Vendor Detail Trial Balance） — Report 304
  - [报表（Reports）] 供应商标签（Vendor Labels） — Report 310
  - [报表（Reports）] 供应商清单（已过时）（Vendor List (Obsolete)） — Report 301 （已过时）
  - [报表（Reports）] 供应商订单明细（Vendor Order Detail） — Report 308
  - [报表（Reports）] 供应商订单汇总（Vendor Order Summary） — Report 307
  - [报表（Reports）] 供应商采购清单（Vendor Purchase List） — Report 309
  - [报表（Reports）] 供应商账龄汇总（已过时）（Vendor Summary Aging (Obsolete)） — Report 305 （已过时）
  - [报表（Reports）] 供应商前10名清单（已过时）（Vendor Top 10 List (Obsolete)） — Report 311 （已过时）
  - [报表（Reports）] 供应商试算平衡表（Vendor Trial Balance） — Report 329
  - [报表（Reports）] 供应商物料采购（Vendor Item Purchases） — Report 313

### APC 应付账款协调员（Accounts Payable Coordinator，9002）

- 报表区（reporting）：
  - 供应商 - 清单（已过时）（Vendor - List (Obsolete)） — Report 301 （已过时）
  - 供应商 - 截至日期余额（Vendor - Balance to date） — Report 321
  - 应付账款账龄（Excel）（Aged Accounts Payable (Excel)） — Report 4403 ［应用：ExcelReports］
  - 供应商 - 账龄汇总（已过时）（Vendor - Summary Aging (Obsolete)） — Report 305 （已过时）
  - 应付账款账龄（已过时）（Aged Accounts Payable (Obsolete)） — Report 322 （已过时）
  - 供应商 - 采购清单（Vendor - Purchase List） — Report 309
  - 暂缓付款（已过时）（Payments on Hold (Obsolete)） — Report 319 （已过时）
  - 采购统计（Purchase Statistics） — Report 312

### PRES 总裁（President，9019）

- 报表区（reporting）：
  - 应收应付（Receivables-Payables） — Report 5
  - 试算平衡表/预算（Excel）（Trial Balance/Budget (Excel)） — Report 4406 ［应用：ExcelReports］
  - 试算平衡表/预算（已过时）（Trial Balance/Budget (Obsolete)） — Report 9 （已过时）
  - 期末试算平衡表（Closing Trial Balance） — Report 10
  - 会计年度余额（Fiscal Year Balance） — Report 36
  - 客户 - 余额（Customer - Balance） — Report 121
  - 客户 - 排名列表（Excel）（Customer - Top List (Excel)） — Report 4409 ［应用：ExcelReports］
  - 客户 - 前 10 名列表（已过时）（Customer - Top 10 List (Obsolete)） — Report 111 （已过时）
  - 客户 - 销售列表（Customer - Sales List） — Report 119 （已过时）
  - 销售统计（Sales Statistics） — Report 112 （已过时）
  - 供应商 - 采购清单（Vendor - Purchase List） — Report 309

## 第 4 部分：说明、歧义、国别差异、不在角色中心里的常用页面

### 4.1 合并方法（可复核）

1. **范围**：BaseApp 中 `PageType = RoleCenter` 的页面共 40 个；只取 `actions` 下的 `area(sections)`（左侧分节菜单）和 `area(embedding)`（首页顶部导航栏）进入第 2 部分；`area(reporting)` 与 `area(processing)` 中的报表/任务放第 3 部分；`area(creation)`（新建单据）未列。
2. **条件编译**：`#if not CLEANxx` 内的代码按“已发布版本”保留（即仍可见但标“已过时”），`#if CLEANxx` 分支丢弃。
3. **扩展**：BaseApp 自带的 `Mfg*/Serv*/Asm*/DF*` pageextension 视为基础功能；其他第一方应用的 pageextension 按 `addafter/addbefore/addfirst/addlast` 插入原位置并标“［应用：X］”。
4. **去重键**：对象类型 + 对象 ID + 规范化后的 RunPageView。同一页面不同筛选（如 Page 251 普通日记账批次的“普通/收款/付款/采购/销售日记账”）视为不同条目。
5. **归属（放在哪个模块）**：按优先级 BM → 部门角色中心（FIN、SLM、PUR、WHS、MFG、PRJ、RES、SRV、HR、ADM）→ 其余角色，取第一个出现位置：
   - 分节名本身就是模块名（Finance、Cash Management、Sales、Purchasing、Cost Accounting、Fixed Assets、Inventory、Assembly、Warehouse、Projects、Resources、Human Resources、Marketing、Approvals…）→ 进该模块；
   - 少量同义分节名并入：Cash Flow→资金管理；Receivables→销售；Payables→采购；Service Management、Dynamics 365 Field Service→服务；Production Orders、Product Design、Product Definitions、Capacities、Subcontracting→生产；Time Sheets→资源；Quality Inspection→质量管理；
   - 部门角色中心里其余分节（如 FIN 的 General Ledger/Setup、PUR 的 Planning、SLM 的 Order Processing）→ 进该部门对应模块，并保留原分节名作子组；
   - 其他角色里的通用分节（Journals、Posted Documents、Worksheets、Reference Data…）→ 按目标对象在 BC 源码中的目录（Sales/Purchases/Finance/Bank/Inventory/Warehouse/…）归到模块，保留原分节名作子组。
   - 这一步是本文唯一的“归类”动作，归类依据都是 BC 自己的分节名或源码目录，未新造分组名。“应收款/应付款”并入销售/采购是为了少一层模块，如需按 BC 部门原样保留可拆回。
6. **模块顺序**：BM 的四个分节（财务、资金管理、销售、采购）在前，其余按首次出现顺序；只来自扩展应用的模块放最后。

### 4.2 歧义与需要注意的地方

- **“Business Manager”本身菜单很短**：BaseApp 里 BM 左侧只有 4 个分节共 62 项（财务 19〔含 Intrastat 应用加的 1 项〕、资金管理 13、销售 17、采购 13；另有质量管理应用加的 1 个分节），没有“库存/仓库/项目/设置”分节；BC 客户端里看到的“设置与扩展”“审批”等来自系统应用或扩展（不在 BaseApp 源码里），BM 的大部分“设置”页需靠搜索（Tell Me）进入。
- **两套角色中心并存**：`89xx` 是“部门型”角色中心（FIN/SLM/PUR/WHS/MFG/PRJ/RES/SRV/HR/ADM，概要文件 FIN、SALES、PURCH 等），分节按职能且极全（含大量报表和设置）；`90xx` 是“岗位型”角色中心（会计、簿记员、订单处理员…），分节按岗位动作（Journals、Posted Documents）。第 2 部分以部门型的结构为骨架。
- **概要文件与页面名不一致**：Page 9010 “Production Planner Role Center” 的 Caption 是 “Manufacturing Manager”；Page 9016 “Service Dispatcher” 的 Caption 是 “Service Manager”；Page 9008 “Whse. Basic” 的 Caption 是 “Inventory Manager”；AR ADMINISTRATOR 概要文件指向 Page 9077（Account Receivables），而 Page 9003 “Acc. Receivables Adm. RC” 没有概要文件引用。
- **BUSINESS MANAGER / O365 SALES / Business Manager Evaluation** 三个概要文件共用 Page 9022；EMPLOYEE 概要文件用 Blank Role Center（无菜单）。
- **Codeunit 入口**：银行存款（Bank Deposits）、已过账银行存款、调整汇率（Exch. Rate Adjmt. Run Handler）、资产负债表/利润表等财务报表（FIN 中 4 项）、导入银行交易/核对已导入付款，源码通过 Codeunit 打开对应页面或报表，故未列 Page/Report ID。
- **Page 9079 “Role Center Page Dispatcher”**：价格相关条目（Price List、Sales Price Worksheet、Resource Prices、Resource Price Changes 等）都指向它，由它按“新定价体验”功能开关再跳到新/旧价格页面（新版为 Page 7015 Sales Price Lists、7017 Purchase Price Lists、7001 Price List Lines）。
- **“（已过时）”共 88 处**：主要是旧版试算平衡表、账龄报表（被 Excel 版替代）、Subcontracting Worksheets（被 Subcontracting 应用替代）等；建模时应以替代品为准。
- **“（隐藏）”共 11 处**：`Visible = false` 或按条件显示（如 BM 首页的部分导航项、按功能开关显示的项）。
- **Power BI 报表**共 102 项，全部来自 PowerBIReports 应用，本质是嵌入报表页，不是业务功能；SME 产品可整体忽略或替换为自有分析。
- **分支版本**：源码为 `w1-29`（BC 2026 年第 2 波，版本 29）；任务说明里提到的 w1-26 菜单与此大体相同，但 29 版多了 Quality Management、Subcontracting、Sustainability 等新应用的扩展。

### 4.3 国别差异（W1 与美国/加拿大等本地化）

- **增值税(VAT)类**（ApplicationArea = VAT）：VAT Returns、VAT Statements、Calc. and Post VAT Settlement、VAT Exceptions、VAT Registration No. Check/Formats、G/L - VAT Reconciliation 等——在美国/加拿大（销售税体系）租户中隐藏。
- **欧盟专用**（ApplicationArea = BasicEU）：EC Sales List、VAT-VIES 申报、Intrastat（Tariff Numbers、Transaction Types/Specifications、Transport Methods、Entry/Exit Points、Areas）以及 Intrastat 应用的 Intrastat Reports。
- **销售税**（ApplicationArea = SalesTax）：BM 报表组里的 Sales Taxes Collected（Report 24）仅销售税国家可见。
- **美国/加拿大版本（us-29、ca-29 分支）对比 W1**：BM 菜单完全相同，仅在报表组多了 Customer Statements；Accountant 和 Bookkeeper 的报表区换成 NA 报表（Aged Accounts Receivable/Payable NA、Trial Balance Detail/Summary、Trial Balance Spread Periods、Projected Cash Receipts、Bank Account - Reconcile，加拿大另有 Account Balances by GIFI Code），并去掉 VAT 报表。美国 1099（IRS 1099）功能在美国版的独立应用里，W1 源码不含。
- **Bank Deposits（银行存款）**来自 BankDeposits 应用，原为北美功能，现 W1 也提供。
- **Day Book（日记簿）类报表**（Day Book VAT Entry / Cust. Ledger Entry / Vendor Ledger Entry）源自部分欧洲国家需求，在 FIN 的 VAT 报表组中。

### 4.4 不在任何角色中心菜单里、但常用（通常靠搜索/卡片动作进入）

- 公司信息（Company Information）— Page 1：只在系统管理（ADM）菜单里，BM/会计类菜单里没有，靠搜索。
- 结转损益（Close Income Statement）— Report 94：年结必用，任何角色中心都没有，靠“会计期间”页面动作或搜索。
- 关闭会计年度（Close Year）：是“会计期间（Accounting Periods, Page 100）”页面上的动作。
- 币种汇率（Currency Exchange Rates）— Page 483：从“币种”页面的动作进入。
- 增值税设置（VAT Setup）— Page 187：无菜单项。
- 客户对账单（Statement）— Report 116：W1 菜单里没有（北美版 BM 有 Customer Statements）。
- 复制公司（Copy Company）— Report 357：无菜单项。
- 价格清单（Sales Price Lists 7015 / Purchase Price Lists 7017 / Price List Lines 7001）：经 Page 9079 分发，或从客户/物料卡片进入。
- 供应商模板（Vendor Templ. List）— Page 1385、物料模板（Item Templ. List）— Page 1383：菜单只在 SLM 收了客户模板（Customer Templ. List, Page 1381）。
- 冲销/取消核销（Reverse、Unapply）：分类账分录页面上的动作，不是菜单项。
- 统计账户（Statistical Accounts）、电子单据（E-Documents）、付款实务（Payment Practices）等：在各自应用里，角色中心无菜单（E-Documents 只在 BM/ACC 首页加了提示卡片）。
- 用户设置（User Setup, Page 119）、报表选择（Report Selection - Sales, Page 306）等虽在部分角色菜单中，但 BM 没有，BM 用户靠搜索。
