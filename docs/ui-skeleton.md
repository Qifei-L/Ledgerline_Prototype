# 桌面页面骨架规范

目的：先照 BC 把各模块的页面搭出来，学 BC 的页面长什么样。**后端不管**：骨架页不取数据，只显示结构。以后一页一页接数据。已搭：采购和应付（第 3 节）、总账（第 4 节）。

所有页面描述在 `Ledgerline.Prototypes/UiPages/pages/`，写法沿用现有描述（`ap.entries.json`、`customer.card.json`、`doc.trade.json` 是范例），下面只写新增的部分。

## 1. 新增的写法

### 1.1 骨架页 `"skeleton": true`

```json
{ "type": "List", "skeleton": true, "path": "/ap/orders", "title": "采购订单", "bcName": "Purchase Orders", ... }
```

- 不取数据，不写 `source`（写了也不用）。
- 列表 / 报表 / 日记账：显示筛选栏和表头，表格里显示「示例页，暂无数据」。
- 卡片 / 单据：显示所有分组（FastTab）和字段名，值为空；单据行显示表头；FactBox 显示标题和行名。
- 筛选框照常显示（可以点，不发请求）。

### 1.2 菜单位置 `"menu"`

```json
"menu": { "module": "应付", "group": "单据", "groupOrder": 20, "order": 30 }
```

- 只有出现在左侧菜单里的页面写 `menu`；卡片页、单据页（从列表双击打开的）不写，写 `parent` 指向它的列表。
- 一个模块里只要有页面写了 `menu`，这个模块的桌面菜单就**只按 `menu` 生成**：分组按 `groupOrder`，组内按 `order`。网页版菜单不受影响。
- 例外「设置」（`UiPages.cs` 的 `KeepPageMap`）：先照网页版菜单（PageMap）列出它原有的分组和页面（准备中的也列），写了 `menu` 的页面放进同名分组的末尾，或按 `groupOrder` 排在后面成新分组。
- 「首页」是代码里搭的：第一项是 AI 助手（原生，桌面启动时打开它），后面是写了 `"module": "首页"` 的页面（按 `order`；现在没有）。AI 助手页像聊天软件，但没有自己的一栏：在「首页」模块时，桌面左边的菜单栏里 AI 助手这一项换成首页的入口——最上面「角色中心」（第 1.7 节），一条分隔线，下面是「+ 新对话」和 AI 对话列表（样子和别的模块的菜单项一样）；右边整个页面区显示选中的那一项（角色中心的磁贴，或一个对话），标题行跟着变：「角色中心 Role Center」（描述的 `title` / `bcName`）或「AI 助手 Copilot」。角色中心不再单独进菜单。别的模块的菜单不变。

### 1.7 磁贴页 `"type": "Cues"`（BC 角色中心的 cue）

```json
{ "type": "Cues", "path": "/home/role-center", "title": "角色中心", "bcName": "Role Center",
  "groups": [ { "title": "审批", "tiles": [
    { "title": "请求待我审批", "source": { "name": "approval-requests", "params": { "user": "{@user}" } }, "count": "total",
      "badge": true, "open": { "page": "approvals.requests", "params": {} }, "hint": "BC：Requests to Approve。…" } ] } ] }
```

- 每组一个标题，下面一排磁贴（宽度不够自动换行）：数字大字，标题在下面；鼠标放上去显示 `hint`，点磁贴打开 `open`（参数是模板）。
- 数字：`source` 的数据（参数是模板，可写 `{@user}`）；`count` 为 `"total"`（默认）= 行数，写字段名 = 这个字段的合计。
- 每次显示这一页都重新取数（换用户、从列表返回后都是新的）。数据源参数用到 `{@user}` 而还没选用户时，显示「—」和「选择用户后显示」。
- **角色中心在首页**：页面 id 为 `home.role-center` 的 Cues 描述（不写 `menu`）是「首页」菜单栏最上面的一项入口（文字是它的 `title`，标题行显示 `title` 和 `bcName`）；选中它，右边页面区按这一节的样子画出整页磁贴（同一段代码：取数、点击打开都一样），点磁贴打开的页面仍在「首页」模块里、菜单栏仍高亮角色中心（再点它也回到磁贴），「返回」时回到首页、仍选着角色中心。每次回到首页、换用户、换公司时重新取数。磁贴写 `"badge": true` 时，它的数字（不为 0 时）也显示在入口旁边的小圆标上（现在是「请求待我审批」）。没有这个描述时没有这一项，页面区只显示对话。
- 角色中心下面是 AI 对话列表（同在菜单栏里）：「+ 新对话」，下面按最后修改分「今天 / 昨天 / 更早」，标题是第一句提问；点一项右边页面区显示这个对话，右键或 × 删除（先确认）。首页的入口总是只有一项高亮（角色中心，或当前对话 /「+ 新对话」）；选的是哪一项在桌面开着时一直记着（去别的页面再回来不变）。对话存在本机、按公司分开：`%LOCALAPPDATA%\Ledgerline\chats\<公司>\<id>.json`（Linux `~/.config/ledgerline/chats/…`，和 ui-prefs.json 同一个文件夹）；发出第一句时才保存，打开桌面（或换公司）时显示最近的那个，一个对话都没有时选中角色中心。

### 1.3 占位按钮 `"placeholder": true`

```json
"actions": [
  { "key": "post", "title": "过账", "placeholder": true, "bcName": "Post" },
  { "key": "agedAp", "title": "账龄应付款", "group": "报表", "placeholder": true, "bcName": "Aged Accounts Payable" }
]
```

- 占位按钮一直是灰的，点不了；鼠标放上去显示「BC：<bcName>，原型还没实现」。
- `group`：同一个 `group` 的按钮合成一个下拉按钮（例如「报表 ▾」）。没有 `group` 的单独显示。
- 所有页面类型的按钮都在标题行右边（单据页原来放在页面中间的按钮也挪上来）。

### 1.4 日记账页 `"type": "Journal"`

BC 的日记账页：顶部选批名，中间是可编辑的行，底部是余额。骨架只显示结构：

```json
{
  "type": "Journal", "skeleton": true,
  "filters": [ { "key": "batch", "kind": "choice", "title": "批名", "options": [ { "value": "DEFAULT", "label": "默认" } ] } ],
  "columns": [ ...日记账行的列... ],
  "footer": [ { "key": "balance", "title": "余额", "kind": "money" }, { "key": "totalBalance", "title": "总余额", "kind": "money" } ]
}
```

- `columns` 和列表一样；`footer` 是表格下面一排只读的合计字段。

### 1.5 BC 字段名 `hint`

骨架页的每个列 / 字段都写 `hint`，格式 `"BC：<英文字段名>。<一句话说明>"`，例如：

```json
{ "key": "buyFromVendorNo", "title": "购货供应商编号", "kind": "code", "hint": "BC：Buy-from Vendor No.。向哪家供应商采购。" }
```

鼠标放在列名 / 字段名上就能看到 BC 的英文名，方便对照学习。

### 1.6 排版 `"layouts"`（一张报表多种排版）

照 BC「一张报表多份布局」：同一页、同一份数据，可以有几种排版，标题行出现「排版 ▾」让用户切换（不重新取数）；用户的选择按页面记住（重启后仍在），没选过用 `defaultLayout`。

```json
"layouts": [
  { "key": "report",  "title": "报告式" },
  { "key": "account", "title": "左右式", "layout": { "kind": "sideBySide", "key": "rowNo", "splitAt": "L00", "leftTitle": "资产", "rightTitle": "权益和负债", "pinBottom": ["A90", "L90"], "below": ["L99"] } }
],
"defaultLayout": "report"
```

- 没有 `layout` 的一项 = 普通表格。
- `sideBySide`：`key` 字段等于 `splitAt` 的那一行起放右边；`pinBottom` 的两行拿出来放在最底下同一行左右对齐；`below` 的行放在两栏下面占满整行。两边用同一套列。
- 只有一种特殊排版的页面也可以直接写单个 `"layout": {...}`。

## 2. 内容规则

- **照 BC 默认显示的字段和列**，「显示更多」里的不放。中文名用 BC 简体中文版的叫法；拿不准的在 hint 里写英文原名。
- 每页 `description` 写这一页在 BC 里干什么（一两句），显示在标题旁的 ⓘ 里。
- 每页写 BC 这一页主要的操作按钮，全部 `placeholder: true`。
- 列表页写 `open`：双击打开对应的卡片 / 单据页（参数 `{"no": "{no}"}`）。
- `importance`：BC 默认显示的写 `promoted` 或 `standard`；不写 `additional` 以外的隐藏列。

## 3. 页面清单

菜单（模块「应付」）：

| groupOrder | 分组 | order | 页面 id | 标题 | BC | 类型 |
|---|---|---|---|---|---|---|
| 10 | 供应商 | 10 | ap.vendors | 供应商 | Vendors | List（已有） |
| 20 | 单据 | 10 | ap.quotes | 采购报价 | Purchase Quotes | List |
| 20 | 单据 | 20 | ap.blanket-orders | 一揽子采购订单 | Blanket Purchase Orders | List |
| 20 | 单据 | 30 | ap.orders | 采购订单 | Purchase Orders | List |
| 20 | 单据 | 40 | ap.invoices | 采购发票 | Purchase Invoices | List |
| 20 | 单据 | 50 | ap.credit-memos | 采购贷项通知单 | Purchase Credit Memos | List |
| 20 | 单据 | 60 | ap.return-orders | 采购退货订单 | Purchase Return Orders | List |
| 30 | 已过账单据 | 10 | ap.posted-receipts | 已过账采购收货 | Posted Purchase Receipts | List |
| 30 | 已过账单据 | 20 | ap.posted-invoices | 已过账采购发票 | Posted Purchase Invoices | List |
| 30 | 已过账单据 | 30 | ap.posted-credit-memos | 已过账采购贷项通知单 | Posted Purchase Credit Memos | List |
| 30 | 已过账单据 | 40 | ap.posted-return-shipments | 已过账退货发货 | Posted Return Shipments | List |
| 40 | 日记账 | 10 | ap.payment-journal | 付款日记账 | Payment Journal | Journal |
| 40 | 日记账 | 20 | ap.purchase-journal | 采购日记账 | Purchase Journal | Journal |
| 50 | 账簿 | 10 | ap.entries | 供应商分类账分录 | Vendor Ledger Entries | List（已有） |
| 50 | 账簿 | 20 | ap.detailed-entries | 明细供应商分类账分录 | Detailed Vendor Ledg. Entries | List |
| 60 | 报表 | 10 | ap.aging | 账龄应付款 | Aged Accounts Payable | Report（已有） |
| 60 | 报表 | 20 | ap.balance-to-date | 供应商 - 截至日期余额 | Vendor - Balance to Date | Report |
| 60 | 报表 | 30 | ap.trial-balance | 供应商 - 试算平衡 | Vendor - Trial Balance | Report |
| 60 | 报表 | 40 | ap.detail-trial-balance | 供应商 - 明细试算平衡 | Vendor - Detail Trial Balance | Report |
| 60 | 报表 | 50 | ap.payments-on-hold | 暂挂付款 | Payments on Hold | Report |
| 60 | 报表 | 60 | ap.order-summary | 供应商 - 订单汇总 | Vendor - Order Summary | Report |
| 60 | 报表 | 70 | ap.purchase-list | 供应商 - 采购清单 | Vendor - Purchase List | Report |
| 60 | 报表 | 80 | ap.vendor-item-purchases | 供应商/商品采购 | Vendor/Item Purchases | Report |

不进菜单的（`parent` 指向列表）：

| 页面 id | 标题 | BC | 类型 | parent |
|---|---|---|---|---|
| ap.vendor.card | 供应商卡片 | Vendor Card | Card | ap.vendors |
| ap.vendor-bank-accounts | 供应商银行账户 | Vendor Bank Account List | List | ap.vendors |
| ap.vendor-bank-account | 供应商银行账户卡片 | Vendor Bank Account Card | Card | ap.vendor-bank-accounts |
| ap.order-addresses | 订单地址 | Order Address List | List | ap.vendors |
| ap.order-address | 订单地址 | Order Address | Card | ap.order-addresses |
| ap.quote | 采购报价 | Purchase Quote | Document | ap.quotes |
| ap.blanket-order | 一揽子采购订单 | Blanket Purchase Order | Document | ap.blanket-orders |
| ap.order | 采购订单 | Purchase Order | Document | ap.orders |
| ap.invoice | 采购发票 | Purchase Invoice | Document | ap.invoices |
| ap.credit-memo | 采购贷项通知单 | Purchase Credit Memo | Document | ap.credit-memos |
| ap.return-order | 采购退货订单 | Purchase Return Order | Document | ap.return-orders |
| ap.posted-receipt | 已过账采购收货 | Posted Purchase Receipt | Document | ap.posted-receipts |
| ap.posted-invoice | 已过账采购发票 | Posted Purchase Invoice | Document | ap.posted-invoices |
| ap.posted-credit-memo | 已过账采购贷项通知单 | Posted Purchase Credit Memo | Document | ap.posted-credit-memos |
| ap.posted-return-shipment | 已过账退货发货 | Posted Return Shipment | Document | ap.posted-return-shipments |

已有页面的调整：

- `ap.vendors`：加 `menu`；双击改成打开 `ap.vendor.card`（BC 的做法）；余额链接保留；按钮栏加「报表 ▾」占位组（账龄应付款、截至日期余额、试算平衡、明细试算平衡）。
- `ap.entries`：加 `menu`；按钮栏在「查找分录」后加占位按钮：已核销分录、明细分录、核销、撤销核销、冲销交易。「未结清金额」两列改回 BC 的「剩余金额」。
- `ap.aging`：加 `menu`；标题改为「账龄应付款」。
- 「供应商对账单」不是 BC 标准页面，不进新菜单。

## 4. 总账（BC：财务）

### 4.1 本节新增的写法

**树形列表 `"rowStyle": { "tree": true, "indent": "indent", ... }`**：按 `indent` 字段的层级，标题行（`bold` 为真的行）前面有 ▸/▾，点它展开或收起下级；按钮栏可放 `"kind": "expandAll"` / `"collapseAll"` 两个动作（真按钮，不是占位）。用于「科目表概览」。

**矩阵页 `"type": "Matrix"`**：BC 的预算、科目余额这类「行 × 期间」的页面。
```json
{
  "type": "Matrix",
  "filters": [
    { "key": "from", "kind": "date", "title": "起始日期", "default": "2026-01-01" },
    { "key": "periodType", "kind": "choice", "title": "查看方式", "default": "month",
      "options": [ { "value": "day", "label": "日" }, { "value": "week", "label": "周" }, { "value": "month", "label": "月" }, { "value": "quarter", "label": "季" }, { "value": "year", "label": "年" } ] }
  ],
  "columns": [ ...左边的行标题列，例如科目编号、名称... ],
  "matrix": { "periods": 12, "kind": "money", "hint": "BC：…。…" }
}
```
- 桌面按 `from` 和 `periodType` 生成 `periods` 个期间列，标题如「2026-01」「2026 Q1」「2026」；改筛选，列标题跟着变。
- 骨架页没有行；有数据源时，每行的期间值放在 `values` 数组里（以后接数据再定）。

**处理作业 `"type": "Report", "processing": true`**：BC 里只有请求页、运行后直接过账或修改数据的「报表」（例如结转损益、汇率调整）。只显示筛选（请求页的选项），表格位置显示「这是处理作业：运行后直接生成分录，不出报表」，按钮栏一个占位按钮「确定」（bcName: OK）。不写 `columns`。

### 4.2 页面清单

菜单（模块「总账」）：

| groupOrder | 分组 | order | 页面 id | 标题 | BC | 类型 |
|---|---|---|---|---|---|---|
| 10 | 科目 | 10 | gl.chart | 科目表 | Chart of Accounts | List（已有，path /gl/coa） |
| 10 | 科目 | 20 | gl.chart-overview | 科目表概览 | Chart of Accounts Overview | List，树形，数据源 chart（真数据） |
| 20 | 日记账 | 10 | gl.general-journal | 一般日记账 | General Journals | Journal |
| 20 | 日记账 | 20 | gl.recurring-journal | 定期一般日记账 | Recurring General Journals | Journal |
| 20 | 日记账 | 30 | gl.posted-journals | 已过账一般日记账 | Posted General Journals | List |
| 30 | 账簿 | 10 | gl.entries | 总账分录 | General Ledger Entries | List（已有） |
| 30 | 账簿 | 20 | gl.registers | 总账登记 | G/L Registers | List |
| 30 | 账簿 | 30 | gl.documents | 已过账单据（临时） | Posted Documents | List（已有；BC 没有这一页，等应收、应付的已过账单据都接上数据后从菜单拿掉） |
| 30 | 账簿 | 40 | gl.navigate | 查找分录 | Find Entries | Navigate（已有） |
| 40 | 预算和分析 | 10 | gl.budgets | 总账预算 | G/L Budgets | List |
| 40 | 预算和分析 | 20 | gl.account-balance | 总账科目余额 | G/L Account Balance | List（BC 是一个科目、期间为行） |
| 40 | 预算和分析 | 30 | gl.balance-budget | 余额/预算 | G/L Balance/Budget | List（BC 是科目为行、一个期间的固定列） |
| 40 | 预算和分析 | 40 | gl.balance-by-dimension | 按维度看余额 | G/L Balance by Dimension | Matrix |
| 50 | 财务报表 | 10 | gl.fin-reports | 财务报表 | Financial Reports | List |
| 50 | 财务报表 | 20 | gl.row-definitions | 行定义 | Row Definitions | List |
| 50 | 财务报表 | 30 | gl.column-definitions | 列定义 | Column Definitions | List |
| 60 | 报表 | 10 | gl.tb | 试算平衡 | Trial Balance | Report（已有） |
| 60 | 报表 | 20 | gl.detail-trial-balance | 明细试算平衡 | Detail Trial Balance | Report |
| 60 | 报表 | 30 | gl.income-statement | 利润表 | Income Statement | Report |
| 60 | 报表 | 40 | gl.balance-sheet | 资产负债表 | Balance Sheet | Report |
| 60 | 报表 | 50 | gl.cash-flow | 现金流量表 | Statement of Cash Flows | Report |
| 60 | 报表 | 60 | gl.register-report | 总账登记报表 | G/L Register | Report |
| 70 | 期末 | 10 | gl.accounting-periods | 会计期间 | Accounting Periods | List |
| 70 | 期末 | 20 | gl.close-income-statement | 结转损益 | Close Income Statement | Report，processing |
| 70 | 期末 | 30 | gl.currencies | 币种 | Currencies | List |
| 70 | 期末 | 40 | gl.adjust-exchange-rates | 汇率调整 | Adjust Exchange Rates | Report，processing |

不进菜单的（`parent` 指向列表）：

| 页面 id | 标题 | BC | 类型 | parent |
|---|---|---|---|---|
| gl.account.card | 总账科目卡片 | G/L Account Card | Card | gl.chart |
| gl.budget | 总账预算 | G/L Budget | Matrix | gl.budgets |
| gl.fin-report | 财务报表（查看） | Financial Report | Matrix | gl.fin-reports |

已有页面的调整：`gl.chart`、`gl.entries`、`gl.documents`、`gl.navigate`、`gl.tb` 加 `menu`；`gl.chart` 双击改成打开 `gl.account.card`（BC 的做法），净变动/余额链接保留；各页按钮栏补 BC 的主要按钮（占位）。新页 path 用 `/gl/<id 去掉 gl. 前缀>`。

## 5. 存货（BC：Inventory）

分期：第一期把后端已有的功能做成真实数据页面，并实现先进先出；第二期多计量单位、库存日记账和盘点、桌面录入和过账；第三期标准成本和重估、补货、预留、库位、组装。还没做的功能先做骨架页。

菜单（模块「存货」）：

| groupOrder | 分组 | order | 页面 id | 标题 | BC | 类型 | 第几期 |
|---|---|---|---|---|---|---|---|
| 10 | 商品 | 10 | （原生）/gl/items | 商品 | Items | 原生页（已有） | 已有 |
| 10 | 商品 | 20 | inv.categories | 商品类别 | Item Categories | List | 一 |
| 10 | 商品 | 30 | inv.templates | 商品模板 | Item Templates | List | 一 |
| 10 | 商品 | 40 | inv.charges | 商品附加费 | Item Charges | List | 一 |
| 10 | 商品 | 50 | inv.locations | 地点 | Locations | List（库位强制、默认库位可录入） | 一（三d 可录入） |
| 10 | 商品 | 60 | inv.uoms | 计量单位 | Units of Measure | List，可录入 | 二b（已实现） |
| 20 | 日记账 | 10 | inv.item-journal | 商品日记账 | Item Journals | Journal，可录入 | 二a（已实现） |
| 20 | 日记账 | 20 | inv.phys-journal | 实物库存日记账 | Physical Inventory Journals | Journal，可录入 | 二a（已实现） |
| 20 | 日记账 | 30 | inv.reclass-journal | 商品重分类日记账 | Item Reclassification Journals | Journal，可录入 | 二a（已实现） |
| 20 | 日记账 | 40 | inv.reval-journal | 重估日记账 | Revaluation Journals | Journal，可录入 | 三a（已实现） |
| 30 | 单据 | 10 | inv.transfer-orders | 调拨单 | Transfer Orders | List | 二a（已实现） |
| 30 | 单据 | 20 | inv.posted-transfer-shipments | 已过账调拨发货 | Posted Transfer Shipments | List | 二a（已实现） |
| 30 | 单据 | 30 | inv.posted-transfer-receipts | 已过账调拨收货 | Posted Transfer Receipts | List | 二a（已实现） |
| 35 | 组装 | 10 | inv.assembly-orders | 组装单 | Assembly Orders | List | 三c（已实现） |
| 35 | 组装 | 20 | inv.posted-assembly-orders | 已过账组装单 | Posted Assembly Orders | List | 三c（已实现） |
| 45 | 仓库 | 10 | inv.bins | 库位 | Bins | List，可录入，按地点筛选 | 三d（已实现） |
| 45 | 仓库 | 20 | inv.bin-contents | 库位内容 | Bin Contents | List，可录入 | 三d（已实现） |
| 45 | 仓库 | 30 | inv.warehouse-entries | 仓库分录 | Warehouse Entries | List | 三d（已实现） |
| 40 | 账簿 | 10 | inv.item-ledger | 商品分类账分录 | Item Ledger Entries | List | 一 |
| 40 | 账簿 | 20 | inv.value-entries | 价值分录 | Value Entries | List | 一 |
| 40 | 账簿 | 30 | inv.reservations | 预留分录 | Reservation Entries | List | 三d（已实现） |
| 50 | 计划 | 10 | inv.requisition | 申请工作表 | Requisition Worksheets | Journal，可录入 | 三b（已实现） |
| 50 | 计划 | 20 | inv.availability | 商品可用量 | Item Availability by Period | List，只读 | 三b（已实现，简化：一个日期、每个商品一行） |
| 60 | 报表 | 10 | inv.valuation | 存货估价 | Inventory Valuation | Report | 一 |
| 60 | 报表 | 20 | inv.received-not-invoiced | 收货未开票 | Received Not Invoiced | Report | 一 |
| 60 | 报表 | 30 | inv.landed-cost | 到岸成本明细 | Landed cost (supplement) | Report | 一 |
| 70 | 期末 | 10 | inv.adjust-cost | 调整成本 - 商品分录 | Adjust Cost - Item Entries | Report，processing | 一（只读说明，运行在第二期） |

不进菜单：`inv.item.card` 商品卡片 Item Card（Card，parent 原生商品页，第一期真实数据；二b 加「商品计量单位」行和采购 / 销售计量单位，只读）；`inv.item-uoms` 商品计量单位 Item Units of Measure（List，可录入，按商品筛选，从商品卡片的「计量单位」打开）；`inv.transfer-order` 调拨单 Transfer Order（Document，可录入，parent inv.transfer-orders）；`inv.posted-transfer-shipment` / `inv.posted-transfer-receipt` 已过账调拨发货 / 收货（Document，只读）；`inv.item-planning` 商品补货和计划参数（List，可录入，一个库存商品一行，从商品卡片的「补货和计划参数」打开；三b）；`inv.skus` 库存单位 Stockkeeping Units（List，可录入，按商品筛选，从商品卡片的「库存单位」打开；三b）；`inv.assembly-boms` 组装物料清单 Assembly BOM（List，可录入，按商品筛选，从商品卡片的「组装物料清单」打开；三c）；`inv.assembly-order` 组装单 Assembly Order（Document，可录入，parent inv.assembly-orders；三c）；`inv.posted-assembly-order` 已过账组装单 Posted Assembly Order（Document，只读；三c）。三d 的库位、库位内容也从地点列表的「库位」「库位内容」打开；预留分录也从调拨单、组装单的「预留分录」打开。

第二期分两步：二a = 商品日记账、实物库存日记账（计算库存）、商品重分类日记账、调拨单（发货 / 收货经在途地点）、商品分类账分录的剩余数量 / 未结，录入和过账按第 7 节；二b = 多计量单位。

**二b 多计量单位（已做，照 BC）**：每个商品有基本计量单位（每单位数量 1，库存和成本都按它记）和其他商品计量单位（如 精密轴承 箱 = 50 件、热轧钢板 千克 = 0.001 吨、白银锭 千克 = 1000 克，演示账簿新建时种上；旧账簿打开时每个商品只补上基本单位，「计量单位」表由在用的单位生成）。商品上的采购 / 销售计量单位是采购行 / 销售行的默认单位（不填 = 基本单位）。采购单据行（默认采购计量单位）、商品日记账和重分类日记账行、调拨单行（默认基本单位）有「单位代码」（查找数据源 `item-uoms?item={编号}`）和只读的「单位数量」「数量（基本）」；数量、待收货 / 待开票 / 已收货 / 已开票数量、直接单位成本 / 单位金额都按行上的单位，换单位时成本按单位成本 × 单位数量重算，过账过的行不能换单位。过账换算成基本单位：数量（基本）= 数量 × 单位数量，舍入到 0.00001；商品分类账分录总是基本单位，每基本单位成本 = 行金额 ÷ 数量（基本）；已过账行记下单位代码、单位数量和按单位的数量（显示在已过账单据上）。实物库存日记账只按基本单位。REST `POST /api/documents` 的行可写 `unit`（不写 = 基本单位，销售行 = 销售计量单位）。商品计量单位用在未过账单据、日记账或已过账行上后不能改每单位数量、不能删除；基本单位、采购 / 销售计量单位不能删除。和 BC 的差别：没有按计量单位的重量 / 体积、单位舍入精度和条码；采购 / 销售计量单位在「商品计量单位」页上勾（商品卡片原型只读）；实物库存日记账不能换单位。

**三a 标准成本和重估（已做，照 BC；代码 `StandardCost.cs`、`Revaluation.cs`、`UiWriteRevaluation.cs`）**：
- 标准成本：计价方法「标准」的商品，入库（采购发票、收货、正调整）按标准成本 × 数量（基本）记存货；实际直接成本照常过账（价值分录类型「直接成本」：发票、收货的发票、附加费），和标准成本的差额是同一条商品分类账分录上的「差异」价值分录，借 / 贷存货科目、对方记存货过账设置上的**采购差异科目**（BC：Purch. Variance Account，地点 × 存货过账组）。收货的预期成本就是标准成本，开票时冲预期、记实际、差额记差异；附加费分配到标准成本商品全部转差异；正调整按标准成本入库（日记账不能改单位金额，没有差异）。出库按库存的成本（标准成本商品就是标准成本，重估后是重估后的成本）。商品卡片的单位成本 = 标准成本。标准成本为 0 的标准成本商品不能入库；有库存时不能直接改标准成本（REST `PUT /api/items` 拒绝并指向重估日记账），也不能改成或改掉标准计价。
- 采购差异科目：CN 账簿的科目表加 640105 采购差异，新建和打开（旧账簿）时补到每一行存货过账设置上（只加设置，不动分录）；其他国家的科目表没有合适的科目，不填，过账标准成本商品时报「存货过账设置 … 没有填采购差异科目」。设置用 REST `PUT /api/setup/inventory` 的 `purchVariance`（`GET /api/setup/inventory` 看）；桌面没有存货过账设置页（网页版「存货过账设置」加了这一列）。
- 重估日记账 `inv.reval-journal`（数据源 `reval-journal-lines?batch=`、`reval-journal-batches`；写入 `reval-journal-lines`，键 `lineNo`，参数 batch）：「计算存货价值」（`run reval-calculate-inventory-value`，参数 batch、postingDate、calcBase = item / entry、byLocation、item、location，来自筛选栏）按过账日期的库存和成本重放算出的价值填「数量」「单位成本（计算）」「存货价值（计算）」；平均、标准成本商品总是按商品一行，先进先出、个别计价可按地点或按商品分类账分录（每条未结入库分录一行）；已在批里的商品 / 地点 / 分录不重复加。行可改过账日期、单据号（REV-001 …）、商品（手工新建行按过账日期计算）、地点 / 应用到分录（只限先进先出、个别计价）、单位成本（已重估）、存货价值（已重估）、金额、原因代码、维度。「过账」/「预览过账」（`run reval-journal-post`，同一段过账代码）：每行重新计算，库存数量变了就报错；这一行覆盖的每条未结入库分录记一条「重估」价值分录，使它的剩余数量值剩余数量 × 重估后的单位成本（最后一条吃舍入），借 / 贷存货科目、对方记存货调整科目（一般过账设置：空业务组 × 商品的产品组）；标准成本商品的标准成本改成重估后的单位成本；同一单据号 + 过账日期一个过账记录（来源代码 REVALJNL）。成本重放按日期放进重估：先进先出的那一层、平均 / 标准的那个存货科目池、个别计价的那个批号 / 序列号加上重估金额，之后的出库按新成本（已过账的、日期在重估之后的出库由「调整成本」调整），之前的出库不变。
- 价值分录页「分录类型」显示直接成本 / 差异 / 重估（筛选「显示」加差异、重估）；预览过账的价值分录表加分录类型；商品卡片去掉「按移动平均计算」的说明，加「采购差异科目」。
- 和 BC 的差别：没有标准成本工作表（改标准成本走重估日记账）、没有间接成本 % / 间接费用率（舍入、间接成本类型只是枚举）、只有采购差异（没有生产的材料 / 产能 / 间接费用差异）；采购贷项、退货发货不记差异（按标准成本出、差额照旧记销售成本）；只重估已全部开票的库存（有收货未开票的分录就报错）；平均成本商品按存货科目池重估（原型的平均成本本来就按存货科目分池），不能按地点；重估不检查以后有没有按旧成本应用过的分录（BC 会限制），由调整成本把差额带到之后的出库。

**三b 补货计划（已做，照 BC 的申请工作表；代码 `Planning.cs`、`UiWritePlanning.cs`、`UiDataPlanning.cs`）**：
- 参数：商品卡片「补货」「计划」快速选项卡的补货系统（采购；调拨只在库存单位上）、供应商编号、提前期计算（日期公式，空 = 采购时取供应商卡片的）、再订购策略（固定再订购数量 / 最大数量 / 批对批 / 订单 / 空 = 不计划）、安全库存数量、再订购点、再订购数量、最大库存、最小 / 最大订单数量、订单倍数；数量都按基本计量单位。商品卡片原型只读，所以照 `inv.item-uoms` 的做法放在可录入的 `inv.item-planning`（写入 `item-planning`，键 `itemNo`），改动记变更日志；卡片上这些字段和「采购订单数量」显示真实数据。库存单位（`inv.skus`，写入 `sku`，键 `itemNo` + `locationCode`；「新建」从商品卡片复制到还没有库存单位的地点）按地点替代商品卡片的参数，可选调拨和调出地点代码；没有变体。
- 计划单元：每个有策略的库存单位（它的地点），每个有策略的商品（没有库存单位的地点合在一起；新订单放在供应商卡片的地点，不在其中就取第一个）。
- 「计算计划」（`run req-calculate-plan`，参数 batch、startingDate、endingDate（空 = 开始日期 + 3 个月）、item、location）：预计可用量 = 库存 + 到结束日期为止的未收货采购订单（按行的预计收货日期）+ 调入（含在途）+ 其他批的工作表行 − 未发货的调出 − 未发货的采购退货订单 − 同一次计划里建议的调拨（调出地点的需求；调拨单元先算）。原型没有销售订单，所以没有销售需求。这个批里被计划的商品原来的行先删掉再生成。新建：固定再订购数量 = 不高于再订购点或低于安全库存时订再订购数量，不够高于再订购点就订它的倍数；最大数量 = 同样触发，补到最大库存；批对批 = 低于安全库存时补到安全库存（没有需求）；订单 = 只补负数。再按最小订单数量、订单倍数向上取整，超过最大订单数量拆成几行。订单日期 = 开始日期，到期日 = 订单日期 + 提前期；采购行用商品的采购计量单位（大于基本单位时取整到整单位），直接单位成本 = 当前平均成本；没有供应商的行不勾接受。多余供应：预计可用量超过溢出水平（最大库存；固定 = 再订购点 + 再订购数量；批对批 = 安全库存；订单 = 0）时，从最晚的未结采购订单行开始减（按订单倍数取整、不低于最小订单数量），整行多余且没收过货 = 取消，否则更改数量；只改状态「未结」的订单。
- 行可改：接受操作消息、编号（手工新建行带出补货系统、供应商、单位、成本和到期日）、说明、地点、数量（更改数量的行改成 0 = 取消）、单位、直接单位成本、到期日 / 订单日期（只限新建）、供应商、补货系统、调出地点。「计划说明」列（原型补充）写为什么这样建议。
- 「执行操作消息」（`run req-carry-out`，参数 batch，先确认）：勾了接受的新建采购行每个供应商 + 地点一张采购订单草稿（`NewDraft` / `SetVendor` / `SetLineNo` / `SetLineUom` / `SetQuantity`，订单日期取最早、预计收货日期取各行到期日），新建调拨行每个调出 + 调入地点一张调拨单（`NewTransferOrder`），更改数量改采购订单行的数量，取消删掉行（订单没行了就删订单）；处理过的行从工作表删除，打开生成的单据（多张时打开采购订单 / 调拨单列表）。一步出错全部回滚。计划和执行都不过账、不动总账。
- 「商品可用量」（数据源 `item-availability?endingDate=&location=&item=&all=`）：每个商品的库存、计划收货、计划中的收货、总需求、预计可用余额、再订购点和「需要补货」。
- 演示：新建的 CN 演示账簿给精密轴承（固定再订购数量 300 / 200，安全库存 50，上海钢材供应）、镀锌钢管（最大数量 20 → 50，倍数 5，10D）、进口不锈钢板（批对批，安全库存 20，Overseas Steel Mill，1M）设参数，精密轴承在寄售仓有库存单位（调拨自主仓库，最大数量 20 → 40，2D）。旧账簿打开时不加任何计划参数；没有计划数据时账簿文件和以前一样。
- 和 BC 的差别：没有销售 / 生产 / 装配需求和预测，只按到结束日期的总量算（不按日期逐笔排，没有重新计划、订单跟踪、抑制期间 / 数量、计划灵活性、时间段）；不改已发布或待审批的采购订单；调拨的提前期只用库存单位的提前期计算（没有调拨路线、运输时间）；商品卡片没有调拨（BC 也是），库存单位没有变体；采购行的单价取平均成本（BC 取采购价格 / 上次直接成本），外币供应商也是本位币单价；一个工作表模板（申请），没有计划工作表。

**三c 组装（已做，照 BC 的按库存组装；代码 `Assembly.cs`、`UiWriteAssembly.cs`、`UiDataAssembly.cs`）**：
- 组装物料清单（`inv.assembly-boms`，数据源 `assembly-bom?item=`，写入 `assembly-bom`，键 `lineNo`，参数 item）：商品组件的编号、说明、每单位数量（组装 1 个基本单位要多少）、单位代码（组件的商品计量单位，如 冷轧钢板 8 千克 = 0.008 吨）、位置；组件只能是库存商品，不能循环（组件不能直接或间接由这个商品组装，按物料清单和已过账的组装查）。「计算标准成本」（`run assembly-calc-std-cost`，参数 item）= Σ 每单位数量（基本）× 组件的单位成本（标准成本商品取标准成本，其他取平均成本 / 最近直接成本；本身是组装商品、有物料清单、没有库存的取它自己的卷积 = 多层），写到商品卡片的标准成本（标准成本商品有库存时拒绝，用重估日记账）；「计算单位成本」（`run assembly-calc-unit-cost`）只报卷积结果（原型的单位成本按库存算，不存）。物料清单改动记变更日志；用在物料清单或组装单行上的商品计量单位不能改每单位数量。
- 商品卡片：补货系统加「组装」（在「补货和计划参数」或库存单位上选），组装策略固定「按库存组装」，「组装物料清单」「组装单数量」「组装组件数量」显示真实数据；按钮「组装物料清单」「组装单」。
- 组装单（`inv.assembly-orders` / `inv.assembly-order`，数据源 `assembly-orders?status=`、`assembly-order?no=`；写入 `assembly-order` 键 `no`、`assembly-order-line` 键 `lineNo` 参数 no；动作 `assembly-new`、`assembly-release`、`assembly-reopen`、`assembly-refresh-lines`、`assembly-post`（预览走同一段过账代码））：表头商品、数量、待组装数量、已组装 / 剩余数量、地点、过账日期、到期日、开始 / 结束日期、状态（未结 / 已发布）、产出的批号 / 序列号 / 到期日期；选商品时按物料清单展开行（「刷新行」重新展开），行数量 = 表头数量 × 每单位数量，待消耗数量 = 待组装数量 × 每单位数量（可改）；行可改编号、地点、单位代码、每单位数量、待消耗数量、批号 / 序列号（不写批号按到期日先出）。发布后只能改过账日期、待组装 / 待消耗数量和追踪。编号系列 AO。
- 过账：一张「组装单」单据（GlKind.Assembly，编号 PAO，来源代码 ASSEMBLY），走过账引擎：每个组件（和批号 / 序列号）一条负的「组装消耗」商品分类账分录，按组件自己的计价方法出库（先进先出成本层、平均成本池、标准成本、个别计价的批号 / 序列号）；成品一条正的「组装产出」分录，成本 = 这次消耗的成本合计（成本重放先算组件、再算成品）。总账（照 BC）：消耗 贷 组件存货科目 / 借 存货调整科目（一般过账设置：空业务组 × 组件的产品组），产出 借 成品存货科目 / 贷 存货调整科目；存货调整科目相同时净额为 0，只在存货科目之间转、不进损益。标准成本的成品按标准成本入库：直接成本 = 消耗成本，差额是「差异」价值分录，借 / 贷存货、对方记**材料差异科目**（存货过账设置 Material Variance Account；CN 账簿加 640106 材料差异，新建和打开旧账簿时补到每一行；REST `PUT /api/setup/inventory` 的 `materialVariance`，`GET` 也返回它；网页版「存货过账设置」加了这一列）。可以分批过账；过账后待组装数量 = 剩余数量，全部组装后组装单删除。已过账组装单（`posted-assembly-orders`、`posted-assembly-order?no=`）显示成品数量和成本（组件成本、直接成本、材料差异、调整后）和每个组件的出库成本。商品分类账分录页「分录类型」加组装消耗 / 组装产出。
- 成本以后变（组件发票和收货的预期成本不同、附加费、重估、组件自己的调整）：成本重放让组装产出跟着消耗变，「调整成本」把差额记到消耗、产出和之后卖出 / 调走的成品（一次运行逐层传到底）；标准成本的成品不改存货价值，记一对价值分录：直接成本（对存货调整科目）+ 材料差异（对材料差异科目）。
- 计划：补货系统「组装」的商品，申请工作表「计算计划」照常按再订购策略建议新建行（单位成本 = 现在的单位成本，没库存时取卷积），没有物料清单的行不勾接受；「执行操作消息」每行建一张组装单（开始日期 = 订单日期，到期日 = 到期日，按物料清单展开）。预计可用量加上组装单的产出（按到期日）、减去组装单行要消耗的组件（按行的到期日）。
- 旧账簿打开时不变（没有组装单时账簿文件不写这一项，没有物料清单的商品不写，存货过账设置只补材料差异科目）。
- 和 BC 的差别：只有按库存组装（没有按订单组装和销售行上的组装）；组件只有商品（没有资源、文本行，也就没有资源 / 间接费用成本和产能差异，只有材料差异）；表头数量固定为成品的基本计量单位；没有撤销组装（已过账组装单不能冲销，用商品日记账调整）、没有组装可用量检查和警告（库存不够的非追踪组件照样过账，按负库存的规则计成本）、没有库位和仓库拣货；一次过账的成品只能一个批号或一个序列号；「计算单位成本」不改商品卡片（原型的单位成本按库存算）；计划只有补货（没有按组装需求逐日排的计划）。

**三d 库位和预留（已做，照 BC 的基础仓库和预留；代码 `Warehouse.cs`、`Reservations.cs`、`UiWarehouse.cs`）**：
- 库位：地点上「库位强制」（Bin Mandatory）和「默认库位」（`inv.locations` 可录入，写入 `location` 键 `code`；地点有库存时不能改库位强制，BC 是有未结商品分类账分录时不能改）。库位（`inv.bins`，数据源 `bins?location=`，也是各行库位查找的数据源；写入 `bin` 键 `locationCode` + `code`，参数 location）：代码、说明、空、冻结移动、默认库位；「新建」按上一个代码续号（A-03 → A-04），没用过的库位可以改代码，有库存的、是默认库位的不能删。库位内容（`inv.bin-contents`，数据源 `bin-contents?location=&bin=&item=`，写入 `bin-content` 键 `locationCode` + `binCode` + `itemNo`）：数量 = 仓库分录之和，加上手工建的行（固定、默认；每个商品在一个地点一个默认）；数量为 0 又不固定 / 默认的行不显示，有数量的行不能删、不能改库位或商品。
- 仓库分录（`inv.warehouse-entries`，数据源 `warehouse-entries?location=&bin=&item=&doc=`）：库位强制的地点上每条商品分类账分录同时写一条（同一段过账代码 `PostCore → PostWhse`，只追加；分录类型 正调整 / 负调整 / 移动 = 同一地点内库位之间的重分类）；预览过账多一张「仓库分录」表。所以每个库位强制地点的仓库分录合计 = 它的商品分类账数量。
- 行上的库位代码：采购订单 / 发票 / 退货订单的商品行（`binCode`）、商品日记账和实物库存日记账（`binCode`）、重分类日记账（`binCode` 调出、`newBinCode` 调入；新地点留空 = 同一地点，只改库位就是移库）、调拨单行（`transferFromBinCode` / `transferToBinCode`）、组装单表头（`binCode` 产出）和行（`binCode` 消耗）、REST `POST /api/documents` 的行（`bin`、`newBin`）。查找数据源 `bins?location={行的地点}`。填商品或改地点时带出默认库位：商品在这个地点的默认库位内容，否则地点的默认库位；过账时行上还是空的也这样取，再没有就报错。库位代码只能是行的地点的库位；不要求库位的地点写了库位代码就报错。出库让库位（按批号 / 序列号）的数量变负就拒绝（BC 只在要求的地点检查，原型总是检查）；冻结移动的库位不能进出。实物库存日记账「计算库存」在库位强制的地点按仓库分录每个库位（和批号 / 序列号）一行。冲销单据回到原来的库位（调拨的冲销调换两个库位）。
- 预留：原型没有销售订单，可预留的需求是调拨单行（从调出地点发货）和组装单行（消耗组件）；供应是同一地点的库存（还有剩余数量的商品分类账分录）和那个地点的未收货采购订单行。行上「预留」（`run reserve`，参数 demandType = transfer / assembly、no、lineNo，可选 entryNo 只从这条分录预留、source = inventory / purchase；BC 的自动预留）：先库存（最早的入库分录，批号按到期日），不够再采购订单行（预计收货日期最早的）；「取消预留」（`run reserve-cancel`；预留分录页上的 `run reservation-cancel` 参数 entryNo）。行显示「预留数量」，采购订单行显示被预留的数量。预留分录（`inv.reservations`，数据源 `reservation-entries?item=&location=&demandNo=&supplyNo=`）一行一对需求 ↔ 供应，状态总是「预留」。
- 预留的效果：预留的库存不再给别的需求——别的出库（任何单据、日记账）让这个商品在这个地点的库存低于已预留的库存就被拒绝。过账需求时先出预留的部分：先进先出商品应用到预留的商品分类账分录（出库取那一层的成本，BC 预留形成的固定应用），批号 / 序列号商品出那个批号 / 序列号；预留随之用掉。采购订单行收货后，预留转到收货的商品分类账分录上（收得少就拆开）。需求或供应删掉、减少、换地点后，多出的预留自动取消（每次桌面写入 / 动作后同步，从最新的预留减起）。商品可用量加「库存预留数量」「可用库存」（库存 − 库存预留数量）「采购订单预留数量」；预留只是把已有的供应和需求配对，两边已经各算一次，所以预计可用余额和申请工作表的建议不变（不重复扣）。
- 演示：新建的 CN 演示账簿加一个地点「立体仓」（库位强制，库位 A-01 / A-02 / A-03，默认库位 A-01，存货过账设置抄主仓库），没有库存，所以原有的演示过账都不变。旧账簿打开时不变：没有库位、库位内容、仓库分录和预留时账簿文件不写这一项，旧的地点没有库位强制。
- 和 BC 的差别：只有基础仓库的库位（没有区域、库位类型、库位排名、最大数量 / 体积、仓库收货 / 发货 / 拣货 / 上架单据、移库工作表；同一地点内移库用重分类日记账）；组装的消耗 / 产出库位取默认库位（BC 取地点的「到组装库位」/「从组装库位」）；库位内容没有计量单位和最小 / 最大数量；新建地点用 REST（地点列表上只改库位字段）。预留只有调拨单行和组装单行的需求（没有销售订单、生产、服务、作业），供应只有库存和采购订单行（没有调入、组装产出作为供应）；不检查供应日期是否早于需求日期；只有「预留」状态（没有订单跟踪、剩余量、预留优先级、需求时自动预留）；平均 / 标准成本商品的预留只保证数量（出库仍按平均成本，不形成成本应用）；别的出库要动用预留的库存时直接拒绝（BC 会让未预留的出库避开预留的分录）；计划「多余供应」可能取消被预留的采购订单行，预留随之取消（BC 不动被预留的供应）。

原生页进菜单：在 JSON 里写一个只有 `"native": true`、`path`、`title`、`bcName`、`menu` 的描述，菜单就把原生页放到指定位置。

## 6. 采购和应付：实现分期

第 3 节的骨架页按期接上真实数据和功能：

- **第一期（后端已有数据，只加只读数据源）**：供应商卡片；已过账采购收货、已过账采购发票、已过账采购贷项通知单（列表 + 单据页）；明细供应商分类账分录；付款日记账、采购日记账（显示后端日记账批里未过账的行，只读）；供应商列表上「分类账分录」以外的报表按钮接到已有报表。已过账退货发货后端没有，保持骨架。
- **第二期（后端新功能，等存货先进先出完成后做，因为都改过账引擎）**：未过账采购单据（报价、一揽子订单、订单、发票、贷项通知单、退货订单）作为可保存的草稿，带状态（未结 / 已发布）；订单按「待收货数量 / 待开票数量」分次收货、开票；报价和一揽子订单生成订单；退货订单发货 + 开票；复制单据、获取已过账单据行以冲销。
- **第三期（桌面录入和过账，和存货第二期共用一个框架）**：单据和日记账在桌面上录入、预览过账、过账；审批流程（发送审批、批准、拒绝）。

**审批（已做，照 BC 的采购单据审批工作流，审批人类型「审批人」、限额类型「审批人链」）**：没有登录，桌面右上角公司旁边选「当前用户」（列表来自数据源 `users`，按公司记在本机），每次写入和动作都带 `params.user`，页面模板里写 `{@user}`。「审批用户设置」定每个用户的审批人、采购金额审批限额（本位币含税；照 BC，0 且没勾无限制 = 不能单独批准）、替代者；CN 账簿第一次用时补上演示用户 BUYER → MANAGER（5 万）→ CFO（无限制），并启用订单、发票的工作流。六种采购单据（报价、一揽子订单、订单、发票、贷项通知单、退货订单）都有审批工作流，「工作流」页逐个启用 / 停用（报价、一揽子订单、贷项通知单、退货订单默认停用）；六种单据页和列表都有真按钮（发送 / 取消审批请求；单据页另有批准、拒绝、委托、「审批」和审批 FactBox）。启用后单据不能直接发布或过账：「发送审批请求」→ 待审批（不能改、发布、过账、生成订单），按审批人链生成审批分录（第一步未结，后面已创建）；审批人在「请求待我审批」或单据上批准，最后一步批准后自动发布；拒绝或发送者取消请求 → 回到未结；委托转给替代者。启用了工作流的报价、一揽子订单要审批通过（已发布）才能「生成订单」（BC：Purch.-Quote to Order / Blanket Purch. Order to Order 先做审批检查）。

**已过账审批分录（已做，照 BC 的 Posted Approval Entries；代码 `Approvals.cs` 的 `PostApprovalEntries` / `DeleteApprovalEntries`）**：发票、贷项通知单过账时，订单、退货订单每次开票时，把单据的全部审批分录（每次发送算一次迭代，带注释）复制成已过账审批分录，链接到已过账采购发票 / 贷项通知单的编号；单据全部过账（删除）或被手工删除时，审批分录和注释从「审批分录」里去掉。报价「生成订单」时报价的审批分录移成已过账审批分录，链接到生成的订单。只收货不开票不复制（BC 也只在开票时）。页面「已过账审批分录」（`approvals.posted-entries`，数据源 `posted-approval-entries?postedNo=&no=&approver=`，只读，双击打开已过账单据）在「设置 › 审批」审批分录之后；「审批分录」页的「已过账审批分录」按钮打开它；已过账采购发票 / 贷项通知单的「审批」按钮（有已过账审批分录时可点）和「审批」FactBox（批准人、发送者、批准时间、已过账审批分录数，点数字打开）显示它们（`posted-purchase-doc` 加 `postedApprovalEntries`、`approvedBy`、`approvalSender`、`approvedAt`、`hasPostedApprovals`）。旧账簿打开时没有已过账审批分录（以前过账的单据的审批分录仍在审批分录里）。

和 BC 的差别（审批）：委托时旧分录标「已委托」再新建一条（BC 直接改审批人），到期日固定为工作日期 + 2 天，没有通知和审批管理员；已过账审批分录的注释是分录上的一段文字（BC 是单独的 Posted Approval Comment Line 表）；报价的审批分录移成已过账审批分录并链接到订单（BC 把它们复制到订单的审批分录上，订单过账时再过账）。

**审批放在哪里（照 BC）**：「请求待我审批」和「我发送的请求」是首页角色中心（「首页」菜单栏里的「角色中心」）上的两个磁贴（第 1.7 节），点数字打开列表：前者开「请求待我审批」（`approvals.requests`，不进菜单，BC 也是从角色中心或搜索进去）；后者开「审批分录」并带 `sender={@user}&status=open`（BC 的 Requests Sent for Approval）。「审批用户设置」「工作流」「审批分录」「已过账审批分录」在「设置 › 审批」（BC 从搜索打开这几页，原型没有搜索，放在设置里）。应付菜单不再有审批分组。

**供应商报表（已做，第一期以来的骨架页接上真实数据；代码 `VendorReports.cs`）**：四张报表的请求页（筛选）和列照骨架，金额按「我们欠供应商」为正（数据源保持 BC 的符号，页面 `sign: negate`；借方 / 贷方列是正数）。报表渲染没有分组，分组的报表用行表示：每行带 `rowType`（heading 供应商标题 / opening 期初余额 / entry 分录 / detail 分录下的核销 / closing 供应商合计或期末余额 / total 总计）和 `bold`、`indent`，页面写 `rowStyle: { bold, indent, indentColumn: "description" }`。
- 供应商 - 截至日期余额（`vendor-balance-to-date?endingDate=&vendor=&amountsInLcy=&includeUnapplied=&showZeroBalance=`）：每家供应商截至那天过账、那天还没结清的分录（原始金额、那天的剩余金额、到期日），分录下面是到那天为止的核销 / 折扣 / 汇兑损益行（「包括未核销的分录」时也列已撤销的核销），供应商合计行、末尾按币种的总计行（「显示金额（本位币）」时一个本位币总计）；因为有合计行，剩余金额列不再自动求和。`totals.remainingLcy` 是本位币余额合计。
- 供应商 - 试算平衡（`vendor-trial-balance?from=&to=&vendor=&postingGroup=`）：每家供应商期间期初余额、期间借方 / 贷方、期末余额，本财年（期间所在年的 1 月 1 日起）的同样四列，本位币，按明细分录算、不算核销（核销只是在同一供应商的分录之间转）。「供应商过账组」筛选改成查找（数据源 `vendor-posting-groups`）。双击打开这家供应商同期间的明细试算平衡。
- 供应商 - 明细试算平衡（`vendor-detail-trial-balance?from=&to=&vendor=&amountsInLcy=&excludeBalanceOnly=`）：每家供应商标题行、期初余额、期间内每条分类账分录和对它们记的付款折扣 / 付款容差 / 汇兑损益（逐笔累计本位币余额）、期末余额，最后一行是各供应商期末余额合计；金额按分录币种（或本位币），余额总是本位币。
- 暂挂付款（`vendor-payments-on-hold?from=&to=&vendor=`，按到期日筛选）：暂挂有值的未结清供应商分录，按到期日排序。
- 对账（演示账簿已验证）：试算平衡的期末余额合计 = 截至日期余额的本位币总计 = 明细试算平衡的合计 = 供应商列表余额合计（同一天）= 总账 2202 应付账款余额（只要没有直接记到 2202 的总账分录）。
- 和 BC 的差别：试算平衡不按过账组分组小计（用筛选）；截至日期余额、明细试算平衡的「每家供应商另起一页」只影响打印；本财年按日历年（原型没有会计期间表的财年起点）。

**暂挂（已做）**：供应商分类账分录加「暂挂」（BC：On Hold，最多 3 个字符；`CvEntry.OnHold`，旧账簿打开时为空）。「供应商分类账分录」页可录入（`editable`，写入 `vendor-entry`，键 `entryNo`，只能改 `onHold`；只有未结清的分录能暂挂，清空即放行）。暂挂的分录不会被建议付款，列在「暂挂付款」报表里。

**建议供应商付款（已做，照 BC 报表 393；代码 `Payments.cs`）**：付款日记账的「建议供应商付款」是真动作（`run vendor-suggest-payments`，参数 batch 和请求页的选项，选项放在付款日记账的筛选栏、不筛选行）：最后付款日期（到期日不晚于它）、发现付款折扣（付款折扣日期在过账日期到最后付款日期之间的也建议）、过账日期（空 = 工作日期）、起始单据号（每行一个单据号，从它起加 1；空 = 批的编号系列）、供应商、对方账户（银行账户；外币账户只建议同币种分录）、汇总每个供应商。跳过：暂挂的分录、已被未过账日记账行核销的分录（核销 ID 或核销单据编号）、过账日期之后过账的分录、付款冻结的供应商。每行按分录币种（美元供应商就是美元行），金额 = 剩余金额 − 过账日期还能享受的付款折扣，对方账户是银行，按核销单据编号核销；汇总时每家供应商（每个币种）一行，按核销 ID 核销到这些分录和它未核销的付款 / 贷项（冲减）。按供应商编号、再按到期日排行。之后照常「预览过账」/「过账」（同一段过账代码）把分录核销结清。REST `POST /api/journals/{batch}/suggest-vendor-payments` 同一段代码，多了 `startingDocNo`。和 BC 的差别：没有「每行新单据号」开关（总是每行一个号）、没有可用金额以外的优先级、没有按付款方式 / 收款人银行账户填行、没有支票 / 电子付款字段。

**供应商卡片录入（已做，照 BC 的 Vendor Card；代码 `VendorCard.cs`）**：
- 新建：供应商列表的「新建」是真动作（`run vendor-new`）：按供应商编号系列取下一个编号（V00010 起，每次加 10），照 BC 的 Vendor.OnInsert 把发票折扣代码设成编号、核销方法「手动」，其余空白（BC 没有供应商模板时也是空白卡片），然后打开卡片。名称、过账组、付款条件在卡片上填；没填供应商过账组时过账会报错（BC 也是）。原型按名称识别往来方，所以名称必填、不能和别的客户 / 供应商重复。
- 卡片可录入（`editable`，写入 `vendor-card`，键 `no`，离开字段即保存）：名称、冻结（空白 / 付款 / 全部）、隐私冻结、采购员、责任中心、地址 / 地址 2 / 城市 / 邮编 / 省 / 国家、电话、手机、电子邮件、主页、语言、主要联系人（从这家的联系人里选）、增值税登记号、GLN、发票折扣代码、价格含增值税、一般业务 / 增值税业务 / 供应商过账组、币种、预付款 %（0 ~ 100）、核销方法、合作伙伴类型、付款条件、付款方式、优先级、现金流付款条件、冻结付款容差、首选银行账户（只能选这家自己的银行账户）、债权人编号、仓库、运输方式、提前期（日期公式，存大写）、基础日历。代码字段用查找（数据源 `setup-codes?table=salespeople|countries|languages|responsibility-centers|gen-bus-posting-groups|vat-bus-posting-groups|currencies|payment-terms|payment-methods|shipment-methods|base-calendars`，`vendor-posting-groups`、`locations`、`vendor-bank-accounts`、`vendor-contacts`），校验照 BC：代码必须存在；还有未结清分类账分录时不能改币种（原型的往来方只有一个币种，既是客户又是供应商时客户那边有未结清分录也不能改）；供应商过账组改了只影响以后的过账（分录记着过账时的组）。卡片的 `vendor` 数据源包了一层：可录入字段给代码（不再是「代码 名称」），FactBox 的未结订单 / 未结发票（BC：Outstanding Orders / Invoices (LCY)，含税，金额 × 未收货数量 / 数量，按单据过账日期的汇率）和总计（余额 + 未结订单 + 已收货未开票 + 未结发票）接上未过账单据，购货供应商历史的报价 / 一揽子订单 / 订单 / 发票 / 退货订单 / 贷项通知单张数也接上（单据列表还不能按供应商筛选，数字不能点开）；采购额（本位币）和「供应商 - 采购清单」同一个算法（`PurchaseLcy`：反向征收的增值税不扣，以前扣了）。「付款供应商编号」也可录入（查找供应商；要存在、不能是自己，空 = 付给自己），由付款供应商那一项工作登记在 `UiWriteVendorCard.Fields`（`VendorApply.cs`）；别的模块也可以这样登记卡片字段。
- 卡片按钮：「新建单据 ▾」六种采购单据是真动作（`run vendor-new-purchase-doc { vendor, type }`）：新建草稿、填上购货供应商（带出币种、付款条件、仓库），打开单据页；冻结「全部」的供应商不能新建（BC：CheckBlockedVendOnDocs）。「供应商 ▾ › 银行账户 / 订单地址」打开下面两组页面；报表组的截至日期余额、明细试算平衡和三张新报表打开时带上这家供应商。供应商列表加了行按钮：新建单据 ▾、银行账户、订单地址，报表组全部接上真报表。仍是占位：统计、联系人（BC 打开 CRM 联系人卡片，原型没有联系人表，只有卡片上的联系人人员）、维度、商品供应商目录、应用模板。
- 供应商银行账户（BC：Vendor Bank Account List / Card）：列表 `ap.vendor-bank-accounts?vendor=`（不选供应商列出全部），表格里可改，「新建」插一行代码 NEW 的账户（币种、国家取供应商的），在表格里改成自己的代码；双击打开卡片 `ap.vendor-bank-account?vendor=&code=` 填开户行、账号、SWIFT（存大写）、IBAN（去空格，两位字母开头、至少 15 位）、币种、国家。写入 `vendor-bank-account`（键 `vendorNo, code`），改代码时首选银行账户跟着改，删除首选账户时首选银行账户清空。
- 订单地址（BC：Order Address List / Order Address）：`ap.order-addresses` / `ap.order-address`，同样的做法，写入 `vendor-order-address`。原型的采购单据还没有「订单地址代码」字段，只维护地址。
- 和 BC 的差别：没有供应商模板（新建总是空白卡片）、没有删除供应商、没有「我方账号」「IC 合作伙伴代码」；银行账户只有原型存的字段（没有地址、电话、清算标准）。

**供应商采购报表（已做；代码 `VendorPurchReports.cs`，数据源在 `RegisterVendorCard` 里登记）**：
- 供应商 - 订单汇总（BC 307，`vendor-order-summary?startingDate=&amountsInLcy=&vendor=&postingGroup=`）：每家供应商（按币种）采购订单的未收货金额（不含税：行净额 × 未收货数量 / 数量），按行的预计收货日期（空 = 单头的预计收货日期，再空 = 订单日期）分成起始日期之前、三个一个月的期间、之后，和合计；末尾每个币种（「显示金额（本位币）」时一个）合计行。列标题是日期，由 `record` 里的 `beforeTitle`、`period1Title` … 给（列写 `titleFrom`）。
- 供应商 - 采购清单（BC 309，`vendor-purchase-list?from=&to=&vendor=&postingGroup=&minAmount=&hideAddresses=`）：期间内有采购的供应商一行：地址（可隐藏）、增值税登记号、金额（本位币）= 期间内发票减贷项通知单的供应商分类账分录金额减去过账写的增值税（BC 的 Purchase (LCY)），低于最小金额的不列。BC 报表没有折扣列，原型也不加；多了发票数、贷项通知单数两列（hint 写明是原型补充）。
- 供应商/商品采购（BC 313，`vendor-item-purchases?from=&to=&vendor=&postingGroup=`）：从价值分录取（不是预期成本、不是成本调整的直接成本分录，单据是已过账采购发票 / 贷项通知单），按单据的购货供应商、商品汇总已开票数量、金额（本位币，已扣折扣）；附加费分摊到商品的金额也在开附加费发票的供应商名下（数量 0）。折扣金额 = 单据行的行折扣（本位币）：为此已过账采购行加了可空字段 `GlLine.DirectUnitCost`（有行折扣时记折扣前的直接单位成本，旧账簿和没有折扣的行没有，折扣算 0）。原型没有发票折扣。
- 对账（演示账簿，2026 年）：采购清单合计 2,766,597.11 = 已过账采购发票减贷项通知单的不含税本位币金额 2,731,097.11 + 采购日记账 PJ00001 35,500.00；截至工作日期的采购清单合计 2,665,597.11 = 各供应商卡片「采购额（本位币）」之和；供应商/商品采购合计 2,688,222.11 = 采购清单 − 不经过商品的金额 78,375.00（上海钢材供应的总账科目行 12,875、Global Soft 的软件服务 30,000、Global Freight 的日记账 35,500）。再建两张订单（CNY 20 × 5,000 折扣 5%，收货并开票 8；USD 10 × 100 折扣 10% + 5 × 200）后：订单汇总 57,000（CNY，起始日期之前）和 USD 900 / 1,000（期间 1 / 之后），× 1.13 = 卡片的未结订单 64,410 / 15,286.64（USD 按 7.12）；供应商/商品采购多出 38,000 和折扣 2,000（8 × 5,000 × 5%）。

**付款供应商（已做，照 BC 的 Pay-to Vendor；代码 `PurchaseDocs.cs`）**：
- 供应商卡片「付款供应商编号」（BC：Pay-to Vendor No.）可录入。采购草稿抬头有购货供应商和付款供应商（`payToVendorNo`，「装运和付款」里可改，查找供应商）：填购货供应商时付款供应商默认取它卡片上的付款供应商编号（空 = 它自己），币种、付款条件（和到期日）、订单的预付款 % 跟着付款供应商；仓库跟着购货供应商。已经过账过（收货、开票、预付款）的单据不能再改付款供应商；有行时换成币种不同的付款供应商被拒绝（BC 会按新币种重算行）。
- 过账：已过账单据的往来方（`GlDoc.ContactId`）= 付款供应商：供应商分类账分录、明细分录、应付科目、一般业务 / 增值税业务 / 供应商过账组、增值税分录的账单 / 付款方都是它；购货供应商记在 `GlDoc.BuyFromId`（只在和付款供应商不同时写，空 = 同一家，旧账簿和 REST 过账的单据都是这样）。商品分类账分录 / 价值分录的来源仍是购货供应商：商品分类账分录页加了「来源类型 / 来源编号」（BC：Source Type / Source No.），已收货未开票按购货供应商列。供应商发票号 / 贷项通知单号查重按付款供应商（同一个经纪人名下不能重复，不同付款供应商可以同号）。已过账收货 / 发票 / 贷项通知单 / 退货发货的单据页和列表显示购货供应商和付款供应商（列表的供应商筛选两者都算）；供应商分类账分录加「购货供应商编号」列（BC：Buy-from Vendor No.）。复制单据、获取要冲销的已过账单据行按购货供应商对，并带上付款供应商；贷项通知单的核销到单据编号要是付款供应商的发票。
- 冻结（照 BC）：冻结「全部」的供应商（购货或付款供应商）不能做采购单据、不能过账；冻结「付款」的供应商照常做单据和过账，只是付款日记账里不能过账给它的付款 / 退款行（`GlBook.PostJournal`，BC：You cannot post this type of document when Vendor … is blocked with type Payment），建议供应商付款也跳过它。
- 和 BC 的差别：地址、联系人取供应商卡片现在的值（单据不存一份）；没有「订单地址」；REST `POST /api/documents` 没有付款供应商（= 往来方本身）。

**您的参考和过账说明（已做）**：采购草稿抬头加「您的参考」（BC：Your Reference）和「过账说明」（BC：Posting Description，新建草稿时默认「单据类型 编号」，例如「采购发票 PDI-002」），发布后也能改。过账时两者记到已过账单据上（`GlDoc.YourReference`、`GlDoc.PostingDescription`，空就不写），过账说明成为供应商分类账分录的「说明」（旧账簿的草稿没有过账说明，说明仍是「已过账单据类型 编号」）。经纪人一张借项通知单对应多张第三方发票时：把通知单号写进过账说明（和您的参考），在「供应商分类账分录」搜索（查单据号、供应商发票号和说明）就一次找出这些发票，再用一笔付款核销。已过账采购单据列表也按您的参考搜索。原型：总账分录的说明仍按行（例如「精密轴承 进项税」），不是过账说明。

**核销、撤销核销、冲销交易（已做，照 BC；代码 `VendorApply.cs`，后端用 `GlBook.PostApplication` / `Unapply` / `ReverseEntries`）**：
- 「供应商分类账分录」的「处理 ▾」：核销分录（选中一条未结清分录，打开「核销供应商分录」`ap.apply-entries?entry=`）、撤销核销（`run vendor-unapply { entryNo }`，撤销这条分录最近一次核销，先预览）、冲销交易（`run vendor-reverse-transaction { entryNo }`，先预览）；「分录 ▾ › 已核销分录」打开 `ap.applied-entries?entry=`（数据源 `vendor-applied-entries`：和它核销过、没撤销的分录，核销金额和日期）。行上的 `canApply`、`canUnapply`、`canReverse` 控制按钮。
- 核销供应商分录（BC：Apply Vendor Entries，页面类型 Journal，数据源 `vendor-apply-entries?entry=` 或 `?template=&batch=&lineNo=`）：列出同一（付款）供应商、同一币种的其他未结清分录。行按钮「设置核销 ID」（`run vendor-apply-set-id`，再点取消）把分录标上核销 ID（从分类账分录打开 = 当前用户，BC 的 USERID；从日记账行打开 = 行的单据编号），核销金额默认是剩余金额；「核销金额」可直接填（写入 `vendor-apply-entry`，正数、不超过剩余金额，填了就标记、填 0 取消）。核销 ID 和核销金额照 BC 存在供应商分类账分录上（`CvEntry.AppliesToId` / `AmountToApply`，空时不写）。页脚：核销中的分录、核销币种、可用金额、核销金额、付款折扣金额、余额（可用 − 核销 + 折扣，按核销中的分录的方向为正）。从分类账分录打开时「过账核销」（`run vendor-post-application`，预览里有明细分录；过账日期取这些分录最晚的过账日期，BC 的默认），过账后清掉标记、打开已核销分录。
- 付款日记账「核销分录」（行按钮，供应商行）打开同一页：标记的分录记在行上（核销 ID = 单据编号，核销单据编号清空）；行金额为 0（或等于上次标记的合计）时跟着填成核销合计（BC 在行金额为空时填入）。日记账过账时每条标记的分录按它的核销金额核销，然后清掉标记。
- 「明细供应商分类账分录」的「撤销核销」撤销选中的核销明细所属的那次核销（`application` = 核销号，要是这些分录最近的一次，`GlBook.Unapply` 检查），「已核销分录」打开它所属分录的已核销分录。预览过账的对话框加了「明细供应商/客户分类账分录」一页（核销只写明细分录，常常没有总账分录）。
- 冲销交易：只有日记账过账的分录（付款、日记账里的发票）；从采购单据过账的分录被拒绝，提示开贷项通知单更正（BC 一样）。已核销的要先撤销核销。冲销按原过账日期写反向的总账、供应商、银行、增值税分录，原分录和冲销分录互相核销结清（`GlBook.ReverseEntries`，「冲销」源代码）。
- 和 BC 的差别：核销中的分录的核销金额不能改（总是用它的剩余金额，部分核销靠对方分录的核销金额）；没有「核销舍入」和跨币种核销；页面不在一个页上同时显示核销中的分录（在页脚）；撤销核销的过账日期用核销日期（REST 可另给 `date`），没有「撤销核销分录」那一页（用预览对话框）。
- 演示核对（新建演示账簿后：经纪人 华信采购代理 V00070，三家第三方 苏州精工机械 V00080 / 无锡五金 V00090 / 常州轴承厂 V00100 的付款供应商都是它）：三张发票 1,130.00 + 9,040.00 + 508.50 都在 V00070 名下，过账说明「DN-2026-118 …」，搜索 DN-2026-118 找出这三条；一行付款日记账核销三张（行金额自动 10,678.50），撤销后从付款分录重新核销（其中一张先填 300 再改回 508.50），误付 5,000 冲销后两条分录都结清；总账 2202 余额 = 供应商分类账分录剩余金额合计，每条分录的明细分录之和 = 剩余金额。

**预付款（已做，照 BC 的采购预付款；代码 `PurchaseDocs.cs` 的「预付款」一节）**：
- 设置：一般过账设置加「采购预付款科目」（BC：Purch. Prepayments Account，`GeneralSetup.PurchPrepaymentsAccountId`，网页「一般过账设置」显示，REST `PUT /api/setup/general` 的 `purchPrepayments`）；新建的 CN 演示账簿加科目 1123 预付账款，填在「国内」× 钢材 / 贵金属 / 成品。旧账簿没有这个科目：先建科目、填设置才能过账预付款（否则报「没有填采购预付款科目」）。供应商卡片的预付款 % 带到订单抬头（按付款供应商），抬头的预付款 % 带到商品 / 附加费行，行上可改（订单行加「预付款 %」「预付款行金额」「已开票预付款金额」「已扣除预付款金额」）。订单「预付款」页签：预付款 %、压缩预付款（默认是）、预付款付款条件代码（默认同付款条件）、预付款到期日（单据日期 + 预付款付款条件，可改）、预付款付款折扣、供应商贷项通知单编号。
- 「过账预付款发票」（`run purchase-post-prepayment { no, option: invoice }`，先预览）：一张已过账采购发票（`GlDoc.PrepaymentOrderNo` = 订单号），给付款供应商；每行 = 采购预付款科目（付款供应商一般业务组 × 行的一般产品组）× 行的增值税组，金额 = 预付款行金额 − 已开票预付款（压缩时同科目同增值税合并成一行）；借预付款科目、借进项税、贷应付；分类账分录到期日 = 预付款到期日，说明「预付款发票 PO-…」。要填供应商发票编号（查重）；订单被发布。「过账预付款贷项通知单」（`option: creditMemo`）冲回已开票、还没扣除的预付款，要填供应商贷项通知单编号；不自动核销到预付款发票（用核销分录）。已过账发票 / 贷项通知单列表和单据页有「预付款」「预付款订单编号」。
- 开票扣回：订单开票时，每行按待开票数量 ÷ 剩余未开票数量扣回「已开票 − 已扣除」的预付款（最后一次扣完），在发票上加负数行（采购预付款科目、行的增值税组，压缩规则同上），所以贷预付款科目、贷进项税（增值税分录仍是「采购」类型、基数和金额为负，`TaxPart.Negated`）、应付只记差额。
- 规则：订单状态「待预付」（BC：Pending Prepayment）是算出来的：已发布、预付款还没全部开票或预付款发票还没付清；列表筛选「待预付」可用。已开预付款发票的行不能把数量、成本、折扣或预付款 % 改到预付款行金额小于已开票预付款（BC：Prepmt. Line Amount Excl. VAT cannot be less than Prepmt. Amt. Inv.），不能删行；有未扣除预付款的订单不能删除。预付款发票不能用 REST 的冲销 / 更正（用预付款贷项通知单）。
- 演示核对：宁波模具厂 V00110（预付款 30%）订单 热轧钢板 10 × 4,000 + 精密轴承 100 × 120：预付款发票 15,600 + 进项税 2,028 = 17,628（借 1123 / 222102，贷 2202），付款 17,628 核销后订单回到「已发布」；收货并开票：发票 52,000 + 6,760 − 预付款 15,600 − 2,028 = 应付 41,132；1123 余额回到 0。另一张订单（10 × 100）：预付款发票 339、预付款贷项通知单 339、再开 339，开票 4 件扣 120（不含税）、剩下 6 件扣 180，两张发票 316.40 + 474.60。
- 和 BC 的差别（简化）：总账科目行没有预付款（原型的科目没有一般产品过账组）；没有「采购预付款百分比」表（按商品 / 供应商的预付款 %）；预付款付款折扣只算日期和比例；外币订单的预付款在开预付款发票时按当天汇率入账、扣回时按开票当天汇率，预付款科目可能留下本位币差额（BC 也按发票汇率扣回，没有单独的汇兑处理）；没有「过账时检查预付款」（Check Prepmt. when Posting）设置，也没有自动把订单从待预付改成已发布的作业队列（状态是算出来的）；同一张发票上的扣回行和普通行的增值税分录合并成一条（原型按单据合并增值税分录）。

## 7. 录入和过账（桌面写入）

原则：草稿随便改，过账以前必须预览并确认；过账后不改，只能冲销。所有写入都走下面两个接口，后端每个功能照这个形状提供，桌面只认这个形状。

**页面上的写法**
- 页面加 `"editable": true`（日记账、单据、卡片）。可录入的列 / 字段写 `"edit"`：`text`、`code`、`number`、`date`、`choice`（带 `options`）、`lookup`（带 `lookup`，和筛选框同一写法）。没写 `edit` 的只读。
- 写入数据源：`"write": { "name": "<写入名>", "key": ["<主键字段>", ...] }`。
- 按钮新增三种 `kind`：
  - `"run"`：直接执行的动作（发布、重新打开、生成订单、发送审批……），可加 `"confirm": "确认提示文字"`；
  - `"post"`：过账类动作。桌面先调用预览，弹出将要生成的分录（总账、供应商、商品……按表分组），用户点「确认过账」后才真正执行；
  - 已有的 `"preview"` 保持只预览。
  - 按钮可写 `"if": "<记录字段>"`，字段为假时变灰（例如状态不是未结时不能改）。

**接口**
- 读：沿用 `GET /api/ui/data/{source}`。
- 改：`POST /api/ui/write/{name}`，请求体 `{ "op": "insert" | "update" | "delete", "key": {...}, "values": {...}, "params": {...} }`；返回 `{ "record": {...} }` 或 `{ "rows": [...] }`（更新后的数据），出错 `400 { "error": "中文说明" }`，字段级错误可带 `"field"`。
- 动作：`POST /api/ui/run/{action}`，请求体 `{ "params": {...}, "preview": true | false }`。`preview: true` 时只算不写，返回 `{ "preview": { "tables": [ { "title": "总账分录", "columns": [...], "rows": [...] }, ... ] } }`；`preview: false` 执行，返回 `{ "result": { "message": "…", "open": { "page": "…", "params": {...} } } }`（执行后要打开的页面，可选）。
- 预览和过账必须走同一段过账代码（先模拟、再回滚），保证「预览什么就过账什么」。
