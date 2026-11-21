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
- 「首页」是代码里搭的：第一项是 AI 助手（原生，桌面启动时打开它），后面是写了 `"module": "首页"` 的页面（按 `order`；现在没有）。AI 助手页像聊天软件：左栏是入口，上面一项「角色中心」（第 1.7 节），下面是 AI 对话列表；右边主区显示左栏选中的那一项（角色中心的磁贴，或一个对话）。角色中心不再单独进菜单。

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
- **角色中心在首页**：页面 id 为 `home.role-center` 的 Cues 描述（不写 `menu`）是「首页 › AI 助手」左栏最上面的一项入口（文字是它的 `title`）；选中它，右边主区按这一节的样子画出整页磁贴（同一段代码：取数、点击打开都一样），点磁贴打开的页面「返回」时回到首页、仍选着角色中心。每次回到首页、换用户、换公司时重新取数。磁贴写 `"badge": true` 时，它的数字（不为 0 时）也显示在入口旁边的小圆标上（现在是「请求待我审批」）。没有这个描述时没有这一项，主区只显示对话。
- 角色中心下面是 AI 对话列表：「+ 新对话」，下面按最后修改分「今天 / 昨天 / 更早」，标题是第一句提问；点一项右边主区显示这个对话，右键或 × 删除（先确认）。左栏总是只有一项高亮（角色中心，或当前对话 /「+ 新对话」）；选的是哪一项在桌面开着时一直记着（去别的页面再回来不变）。对话存在本机、按公司分开：`%LOCALAPPDATA%\Ledgerline\chats\<公司>\<id>.json`（Linux `~/.config/ledgerline/chats/…`，和 ui-prefs.json 同一个文件夹）；发出第一句时才保存，打开桌面（或换公司）时显示最近的那个，一个对话都没有时选中角色中心。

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

不进菜单的（`parent` 指向列表）：

| 页面 id | 标题 | BC | 类型 | parent |
|---|---|---|---|---|
| ap.vendor.card | 供应商卡片 | Vendor Card | Card | ap.vendors |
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
| 10 | 商品 | 50 | inv.locations | 地点 | Locations | List | 一 |
| 10 | 商品 | 60 | inv.uoms | 计量单位 | Units of Measure | List，可录入 | 二b（已实现） |
| 20 | 日记账 | 10 | inv.item-journal | 商品日记账 | Item Journals | Journal，可录入 | 二a（已实现） |
| 20 | 日记账 | 20 | inv.phys-journal | 实物库存日记账 | Physical Inventory Journals | Journal，可录入 | 二a（已实现） |
| 20 | 日记账 | 30 | inv.reclass-journal | 商品重分类日记账 | Item Reclassification Journals | Journal，可录入 | 二a（已实现） |
| 20 | 日记账 | 40 | inv.reval-journal | 重估日记账 | Revaluation Journals | Journal | 三（先骨架） |
| 30 | 单据 | 10 | inv.transfer-orders | 调拨单 | Transfer Orders | List | 二a（已实现） |
| 30 | 单据 | 20 | inv.posted-transfer-shipments | 已过账调拨发货 | Posted Transfer Shipments | List | 二a（已实现） |
| 30 | 单据 | 30 | inv.posted-transfer-receipts | 已过账调拨收货 | Posted Transfer Receipts | List | 二a（已实现） |
| 40 | 账簿 | 10 | inv.item-ledger | 商品分类账分录 | Item Ledger Entries | List | 一 |
| 40 | 账簿 | 20 | inv.value-entries | 价值分录 | Value Entries | List | 一 |
| 50 | 计划 | 10 | inv.requisition | 申请工作表 | Requisition Worksheets | Journal | 三（先骨架） |
| 60 | 报表 | 10 | inv.valuation | 存货估价 | Inventory Valuation | Report | 一 |
| 60 | 报表 | 20 | inv.received-not-invoiced | 收货未开票 | Received Not Invoiced | Report | 一 |
| 60 | 报表 | 30 | inv.landed-cost | 到岸成本明细 | Landed cost (supplement) | Report | 一 |
| 70 | 期末 | 10 | inv.adjust-cost | 调整成本 - 商品分录 | Adjust Cost - Item Entries | Report，processing | 一（只读说明，运行在第二期） |

不进菜单：`inv.item.card` 商品卡片 Item Card（Card，parent 原生商品页，第一期真实数据；二b 加「商品计量单位」行和采购 / 销售计量单位，只读）；`inv.item-uoms` 商品计量单位 Item Units of Measure（List，可录入，按商品筛选，从商品卡片的「计量单位」打开）；`inv.transfer-order` 调拨单 Transfer Order（Document，可录入，parent inv.transfer-orders）；`inv.posted-transfer-shipment` / `inv.posted-transfer-receipt` 已过账调拨发货 / 收货（Document，只读）。

第二期分两步：二a = 商品日记账、实物库存日记账（计算库存）、商品重分类日记账、调拨单（发货 / 收货经在途地点）、商品分类账分录的剩余数量 / 未结，录入和过账按第 7 节；二b = 多计量单位。

**二b 多计量单位（已做，照 BC）**：每个商品有基本计量单位（每单位数量 1，库存和成本都按它记）和其他商品计量单位（如 精密轴承 箱 = 50 件、热轧钢板 千克 = 0.001 吨、白银锭 千克 = 1000 克，演示账簿新建时种上；旧账簿打开时每个商品只补上基本单位，「计量单位」表由在用的单位生成）。商品上的采购 / 销售计量单位是采购行 / 销售行的默认单位（不填 = 基本单位）。采购单据行（默认采购计量单位）、商品日记账和重分类日记账行、调拨单行（默认基本单位）有「单位代码」（查找数据源 `item-uoms?item={编号}`）和只读的「单位数量」「数量（基本）」；数量、待收货 / 待开票 / 已收货 / 已开票数量、直接单位成本 / 单位金额都按行上的单位，换单位时成本按单位成本 × 单位数量重算，过账过的行不能换单位。过账换算成基本单位：数量（基本）= 数量 × 单位数量，舍入到 0.00001；商品分类账分录总是基本单位，每基本单位成本 = 行金额 ÷ 数量（基本）；已过账行记下单位代码、单位数量和按单位的数量（显示在已过账单据上）。实物库存日记账只按基本单位。REST `POST /api/documents` 的行可写 `unit`（不写 = 基本单位，销售行 = 销售计量单位）。商品计量单位用在未过账单据、日记账或已过账行上后不能改每单位数量、不能删除；基本单位、采购 / 销售计量单位不能删除。和 BC 的差别：没有按计量单位的重量 / 体积、单位舍入精度和条码；采购 / 销售计量单位在「商品计量单位」页上勾（商品卡片原型只读）；实物库存日记账不能换单位。

原生页进菜单：在 JSON 里写一个只有 `"native": true`、`path`、`title`、`bcName`、`menu` 的描述，菜单就把原生页放到指定位置。

## 6. 采购和应付：实现分期

第 3 节的骨架页按期接上真实数据和功能：

- **第一期（后端已有数据，只加只读数据源）**：供应商卡片；已过账采购收货、已过账采购发票、已过账采购贷项通知单（列表 + 单据页）；明细供应商分类账分录；付款日记账、采购日记账（显示后端日记账批里未过账的行，只读）；供应商列表上「分类账分录」以外的报表按钮接到已有报表。已过账退货发货后端没有，保持骨架。
- **第二期（后端新功能，等存货先进先出完成后做，因为都改过账引擎）**：未过账采购单据（报价、一揽子订单、订单、发票、贷项通知单、退货订单）作为可保存的草稿，带状态（未结 / 已发布）；订单按「待收货数量 / 待开票数量」分次收货、开票；报价和一揽子订单生成订单；退货订单发货 + 开票；复制单据、获取已过账单据行以冲销。
- **第三期（桌面录入和过账，和存货第二期共用一个框架）**：单据和日记账在桌面上录入、预览过账、过账；审批流程（发送审批、批准、拒绝）。

**审批（已做，照 BC 的采购订单 / 采购发票审批工作流，审批人类型「审批人」、限额类型「审批人链」）**：没有登录，桌面右上角公司旁边选「当前用户」（列表来自数据源 `users`，按公司记在本机），每次写入和动作都带 `params.user`，页面模板里写 `{@user}`。「审批用户设置」定每个用户的审批人、采购金额审批限额（本位币含税；照 BC，0 且没勾无限制 = 不能单独批准）、替代者；CN 账簿第一次用时补上演示用户 BUYER → MANAGER（5 万）→ CFO（无限制），并启用订单、发票的工作流（「工作流」页可停用）。启用后单据不能直接发布或过账：「发送审批请求」→ 待审批（不能改、发布、过账），按审批人链生成审批分录（第一步未结，后面已创建）；审批人在「请求待我审批」或单据上批准，最后一步批准后自动发布；拒绝或发送者取消请求 → 回到未结；委托转给替代者。和 BC 的差别：审批分录在单据过账后留在原表（BC 移到已过账审批分录），委托时旧分录标「已委托」再新建一条（BC 直接改审批人），到期日固定为工作日期 + 2 天，没有通知和审批管理员。

**审批放在哪里（照 BC）**：「请求待我审批」和「我发送的请求」是首页角色中心（「首页 › AI 助手」左栏的「角色中心」）上的两个磁贴（第 1.7 节），点数字打开列表：前者开「请求待我审批」（`approvals.requests`，不进菜单，BC 也是从角色中心或搜索进去）；后者开「审批分录」并带 `sender={@user}&status=open`（BC 的 Requests Sent for Approval）。「审批用户设置」「工作流」「审批分录」在「设置 › 审批」（BC 从搜索打开这几页，原型没有搜索，放在设置里）。应付菜单不再有审批分组。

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
