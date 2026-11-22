# 桌面页面描述

网页界面（`Web/`）的每个页面都是一份 JSON 描述：`Ledgerline.Prototypes/UiPages/pages/{id}.json`。界面按描述画列表、卡片、单据、日记账、报表、矩阵和磁贴，数据、写入和动作都走 `/api/ui/*`（`docs/api.md`）。改描述文件就改页面，不用重新编译后端，也不用重新发布界面。

公司和数据：只有一家公司 KH（金边贸易有限公司（柬埔寨），本位币 USD，申报币种 KHR）。新建账簿只有主数据和设置（`Demo/`），没有业务数据；下文提到的商品、供应商、单据号只是举例。

写法的范例：`ap.entries.json`（列表）、`ar.customer.card.json`（卡片）、`ap.order.json`（可录入的单据）、`doc.trade.json`（只读单据）。第 1 节是描述的写法，第 2 节是内容规则，第 3 节是页面 id 和 path，第 4 节起每个模块一节：页面清单（从页面描述生成）和这个模块的要点。

## 1. 页面描述的写法

共有的字段：`type`（List / Card / Document / Journal / Report / Matrix / Navigate / Cues）、`path`、`title`、`bcName`、`description`（标题旁 ⓘ 里的说明）、`source`（`{ "name": 数据源, "params": { 键: 模板 }, "paging": "client" }`，模板里的 `{字段}` 从页面参数、筛选和记录取值，`{@user}` 是桌面选的当前用户）、`filters`、`columns`、`open`（双击打开的页面）、`actions`、`factboxes`、`tabs`（卡片和单据的分组）、`lines`（单据行）、`footer`。下面各小节是其余的写法。

### 1.1 菜单位置 `"menu"`

```json
"menu": { "module": "应付", "group": "单据", "groupOrder": 20, "order": 30 }
```

- 只有出现在左侧菜单里的页面写 `menu`；卡片页、单据页（从列表双击打开的）不写，写 `parent` 指向它的列表。
- 桌面菜单**只按 `menu` 生成**：模块按 `UiPages.cs` 的 `Modules` 排（总账、应收、应付、银行、存货、税务、设置，别的模块排在后面），分组按 `groupOrder`，组内按 `order`。没写 `menu` 的页面不进菜单，没有页面的模块不显示。
- 「首页」是代码里搭的：第一项是 AI 助手（原生，桌面启动时打开它），后面是写了 `"module": "首页"` 的页面（按 `order`；现在没有）。AI 助手页像聊天软件，但没有自己的一栏：在「首页」模块时，桌面左边的菜单栏里 AI 助手这一项换成首页的入口——最上面「角色中心」（第 1.7 节），一条分隔线，下面是「+ 新对话」和 AI 对话列表（样子和别的模块的菜单项一样）；右边整个页面区显示选中的那一项（角色中心的磁贴，或一个对话），标题行跟着变：「角色中心 Role Center」（描述的 `title` / `bcName`）或「AI 助手 Copilot」。角色中心不再单独进菜单。别的模块的菜单不变。

### 1.2 骨架页 `"skeleton": true`

```json
{ "type": "List", "skeleton": true, "path": "/ap/orders", "title": "采购订单", "bcName": "Purchase Orders", ... }
```

- 不取数据，不写 `source`（写了也不用）。
- 列表 / 报表 / 日记账：显示筛选栏和表头，表格里显示「示例页，暂无数据」。
- 卡片 / 单据：显示所有分组（FastTab）和字段名，值为空；单据行显示表头；FactBox 显示标题和行名。
- 筛选框照常显示（可以点，不发请求）。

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

### 1.4 BC 字段名 `hint`

骨架页的每个列 / 字段都写 `hint`，格式 `"BC：<英文字段名>。<一句话说明>"`，例如：

```json
{ "key": "buyFromVendorNo", "title": "购货供应商编号", "kind": "code", "hint": "BC：Buy-from Vendor No.。向哪家供应商采购。" }
```

鼠标放在列名 / 字段名上就能看到 BC 的英文名，方便对照学习。

### 1.5 日记账页 `"type": "Journal"`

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

### 1.8 标签页表格 `"tabTables"`（一页几张表，每张一个标签）

照 BC「查找分录」（Find Entries）：页面自己的 `source` 只给记录（例如表格上面那一行说明），表格放在一排标签页里，每个标签是一张表，各有自己的数据源、列和双击打开的页面。

```json
"source": { "name": "navigate", "paging": "client" },
"tabTables": { "hideEmpty": true, "default": "gl", "tabs": [
  { "key": "gl", "title": "总账",
    "source": { "name": "navigate-entries", "params": { "doc": "{doc}", "date": "{date}", "ledger": "gl" } },
    "open": { "page": "{page}", "paramsFrom": "params", "if": "page" },
    "columns": [ { "key": "entryNo", "title": "分录号", "kind": "int", "width": "xs" }, ... ] },
  { "key": "vend", "title": "供应商", "source": { ... "ledger": "vend" }, "open": { ... }, "columns": [ ... ] } ] }
```

- 页面的记录一到（筛选改了也一样），桌面同时向每个标签的 `source` 要**全部**行（参数是模板，从筛选和页面参数取值）。标签上显示表名和行数；`hideEmpty` 时没有行的标签不显示。
- 先显示 `default` 那个标签（它没有行时显示第一个有行的）；点标签换表，不重新取数。返回 / 前进时回到离开时的标签。都没有行时表格显示页面的 `empty`。
- 每个标签的表和列表页的表一样：列宽、排序、搜索、选列（按标签记住）、复制、合计（`sum`）、`hideIfEmpty`；双击一行打开这个标签的 `open`（标签可写自己的 `empty`）。
- 现在用在 `gl.navigate`（查找分录）：数据源 `navigate-entries?doc=&date=&ledger=gl|cust|custDtl|vend|vendDtl|bank|vat|wht|item|value`（`GeneralLedger/UiDataNavigate.cs`），每个账一个标签，列是各账最要紧的几列；每行带 `page` / `params`，双击打开那个账的标准列表页（筛选到这张单据）。

### 1.9 多选动作 `"multi": true`

列表 / 工作表上按 Ctrl 点选、Shift 连选几行。动作写 `"row": true, "multi": true` 时作用于所有选中的行：`params` 先按第一行填好，另外加一个 `rows` 数组，每个选中的行一份按这一行填好的 `params`；`if` 要每个选中的行都满足，按钮才可用。服务器的动作看到 `rows` 就逐行做（现在：`purchase-get-receipt-lines` / `purchase-get-return-shipment-lines`，「获取收货行」「获取退货发货行」的「获取」）。

### 1.10 标题行放不下的按钮

窗口不够宽时，标题行右边放不下的按钮（整个下拉组一起，从右往左）收进最后一个「更多 ▾」，里面的组内按钮写成「组 · 按钮」。不用在描述里写什么。

### 1.11 树形列表 `"rowStyle": { "tree": true }`

按 `indent` 字段的层级，标题行（`bold` 为真的行）前面有 ▸/▾，点它展开或收起下级；按钮栏可放 `"kind": "expandAll"` / `"collapseAll"` 两个动作（真按钮，不是占位）。用于「科目表概览」。

### 1.12 矩阵页 `"type": "Matrix"`

BC 的预算、科目余额这类「行 × 期间」的页面。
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

### 1.13 处理作业 `"type": "Report", "processing": true`

BC 里只有请求页、运行后直接过账或修改数据的「报表」（例如结转损益、汇率调整）。只显示筛选（请求页的选项），表格位置显示「这是处理作业：运行后直接生成分录，不出报表」，按钮栏一个占位按钮「确定」（bcName: OK）。不写 `columns`。

### 1.14 可录入的页面（`"editable": true`）

草稿随便改，过账以前先预览、确认；过账后不改，只能冲销。
- 页面加 `"editable": true`（日记账、单据、卡片）。可录入的列 / 字段写 `"edit"`：`text`、`code`、`number`、`date`、`choice`（带 `options`）、`lookup`（带 `lookup`，和筛选框同一写法）。没写 `edit` 的只读。
- 写入数据源：`"write": { "name": "<写入名>", "key": ["<主键字段>", ...] }`。
- 按钮新增三种 `kind`：
  - `"run"`：直接执行的动作（发布、重新打开、生成订单、发送审批……），可加 `"confirm": "确认提示文字"`；
  - `"post"`：过账类动作。桌面先调用预览，弹出将要生成的分录（总账、供应商、商品……按表分组），用户点「确认过账」后才真正执行；
  - 已有的 `"preview"` 保持只预览。
  - 按钮可写 `"if": "<记录字段>"`，字段为假时变灰（例如状态不是未结时不能改）。

- 删除行：桌面先问「删除这一行？」；服务器要再确认时（删除在用的过账组、附加费、查找代码，照 BC 的警告）返回 `400 { "error": 警告, "confirm": true }`，桌面用这段文字再问一次，确认后带 `values: { "confirmed": true }` 重发同一个删除。接口见 `docs/api.md`。

## 2. 内容规则

- **照 BC 默认显示的字段和列**，「显示更多」里的不放。中文名用 BC 简体中文版的叫法；拿不准的在 hint 里写英文原名。
- 每页 `description` 写这一页在 BC 里干什么（一两句），显示在标题旁的 ⓘ 里。
- 每页写 BC 这一页主要的操作按钮；原型做了的是真按钮（`open` / `run` / `post` …），没做的写 `placeholder: true`。目标页面已经有的不写占位，直接写 `"kind": "open"` 和 `link`。
- 列表页写 `open`：双击打开对应的卡片 / 单据页（参数 `{"no": "{no}"}`）。
- `importance`：BC 默认显示的写 `promoted` 或 `standard`；不写 `additional` 以外的隐藏列。

- 原型没有的 BC 字段照样放（值为空），在 `hint` 里写「原型未实现」；做了的就去掉这句。

## 3. 页面 id 和 path

- 页面 id = `<模块>.<名称>`，模块前缀：`gl` 总账、`ar` 应收、`ap` 应付、`bank` 银行、`inv` 存货、`tax` 税务、`setup` 设置（各模块的设置页也用 `setup`，例如 `setup.purchases-payables`、`setup.inventory`）、`approvals` 审批、`home` 首页。卡片页以 `.card` 结尾（`ar.customer.card`、`ap.vendor.card`、`inv.item.card`、`gl.account.card`、`bank.account.card`）。
- `path` = `/` + id，点换成斜杠：`gl.entries` → `/gl/entries`，`inv.item-ledger` → `/inv/item-ledger`。只有列表和报表这类能从菜单或链接直接打开的页面写 `path`；卡片和单据页靠 id 和参数打开，一般不写。
- path 的用处：后端用 path 指向列表页（`DocNav.cs` 的查找分录各行是 `"/inv/item-ledger?doc=…"` 这样的 href），`UiPages.PageOfHref` 把它换成页面 id 和参数。页面之间的链接（`open`、`link`）都直接写页面 id。
- `doc.trade` 和 `doc.journal` 不属于哪个模块：已过账单据里没有自己专用已过账页面的（销售以外的调整、直接调拨、成本调整……，和日记账过的单据）都用这两个通用页打开——`doc.trade` 显示带商品行的单据，`doc.journal` 显示借贷行。哪种单据去哪一页只在 `UiDataNavigate.cs` 的 `DocPage` 一处定。所以前缀是 `doc`，不是某个模块。

## 4. 总账（BC：财务）

菜单（模块「总账」）：

| 分组 | 页面 id | 标题 | BC | 类型 | path |
|---|---|---|---|---|---|
| 科目 | gl.chart | 科目表 | Chart of Accounts | List | /gl/chart |
| 科目 | gl.chart-overview | 科目表概览 | Chart of Accounts Overview | List | /gl/chart-overview |
| 日记账 | gl.general-journal | 一般日记账 | General Journals | Journal，可录入 | /gl/general-journal |
| 日记账 | gl.recurring-journal | 定期一般日记账 | Recurring General Journals | Journal，骨架 | /gl/recurring-journal |
| 日记账 | gl.posted-journals | 已过账一般日记账 | Posted General Journals | List，骨架 | /gl/posted-journals |
| 账簿 | gl.entries | 总账分录 | General Ledger Entries | List | /gl/entries |
| 账簿 | gl.registers | 总账登记 | G/L Registers | List，骨架 | /gl/registers |
| 账簿 | gl.documents | 已过账单据（临时） | Posted Documents | List | /gl/documents |
| 账簿 | gl.navigate | 查找分录 | Find Entries | Navigate | /gl/navigate |
| 账簿 | gl.exch-rate-adjmt-registers | 汇率调整登记 | Exch. Rate Adjmt. Registers | List | /gl/exch-rate-adjmt-registers |
| 账簿 | gl.change-log | 变更日志分录 | Change Log Entries | List | /gl/change-log |
| 预算和分析 | gl.budgets | 总账预算 | G/L Budgets | List，骨架 | /gl/budgets |
| 预算和分析 | gl.account-balance | 总账科目余额 | G/L Account Balance | List，骨架 | /gl/account-balance |
| 预算和分析 | gl.balance-budget | 余额/预算 | G/L Balance/Budget | List，骨架 | /gl/balance-budget |
| 预算和分析 | gl.balance-by-dimension | 按维度看余额 | G/L Balance by Dimension | Matrix，骨架 | /gl/balance-by-dimension |
| 财务报表 | gl.fin-reports | 财务报表 | Financial Reports | List，可录入 | /gl/fin-reports |
| 财务报表 | gl.row-definitions | 行定义 | Row Definitions | List，可录入 | /gl/row-definitions |
| 财务报表 | gl.column-definitions | 列定义 | Column Definitions | List，可录入 | /gl/column-definitions |
| 报表 | gl.tb | 试算平衡 | Trial Balance | Report | /gl/tb |
| 报表 | gl.detail-trial-balance | 明细试算平衡 | Detail Trial Balance | Report，骨架 | /gl/detail-trial-balance |
| 报表 | gl.income-statement | 利润表 | Income Statement | Report，骨架 | /gl/income-statement |
| 报表 | gl.balance-sheet | 资产负债表 | Balance Sheet | Report | /gl/balance-sheet |
| 报表 | gl.cash-flow | 现金流量表 | Statement of Cash Flows | Report，骨架 | /gl/cash-flow |
| 报表 | gl.register-report | 总账登记报表 | G/L Register | Report，骨架 | /gl/register-report |
| 期末 | gl.accounting-periods | 会计期间 | Accounting Periods | List，骨架 | /gl/accounting-periods |
| 期末 | gl.close-income-statement | 结转损益 | Close Income Statement | Report，骨架，处理作业 | /gl/close-income-statement |
| 期末 | gl.currencies | 币种 | Currencies | List | /gl/currencies |
| 期末 | gl.adjust-exchange-rates | 汇率调整 | Adjust Exchange Rates | Report，处理作业 | /gl/adjust-exchange-rates |
| 期末 | gl.adjust-add-reporting-currency | 调整附加报告币种 | Adjust Add. Reporting Currency | Report，处理作业 | /gl/adjust-add-reporting-currency |

不进菜单的（从别的页面链接过去；`parent` 是返回时的列表）：

| 页面 id | 标题 | BC | 类型 | parent |
|---|---|---|---|---|
| doc.journal | 已过账日记账 | Posted General Journal | Document | gl.documents |
| doc.trade | 已过账单据 | Posted Document | Document | gl.documents |
| gl.account.card | 总账科目卡片 | G/L Account Card | Card，骨架 | gl.chart |
| gl.budget | 总账预算 | G/L Budget | Matrix，骨架 | gl.budgets |
| gl.column-definition | 编辑列定义 | Column Definition | List，可录入 | gl.column-definitions |
| gl.currency-exch-rates | 货币汇率 | Currency Exchange Rates | List，可录入 | gl.currencies |
| gl.exch-rate-adjmt-entries | 汇率调整分录 | Exch. Rate Adjmt. Ledger Entries | List | gl.exch-rate-adjmt-registers |
| gl.fin-report | 财务报表（查看） | Financial Report | Report | gl.fin-reports |
| gl.fin-report-drill | 财务报表单元格明细 | G/L Entries (drill-down) | List | gl.fin-report |
| gl.row-definition | 编辑行定义 | Row Definition | List，可录入 | gl.row-definitions |

- 已过账单据（`gl.documents`）列出所有已过账单据，双击按单据类型打开它的已过账页面（见第 3 节的 `doc.trade` / `doc.journal`）。
- 查找分录（`gl.navigate`）是标签页表格（第 1.8 节），数据源 `navigate` 和 `navigate-entries`（`UiDataNavigate.cs`）。
- 财务报表（`gl.fin-reports`、`gl.row-definitions`、`gl.column-definitions`）的定义在桌面上编辑（`UiWriteFinReport.cs`），查看和钻取用 `fin-report-view`、`fin-report-drill`（`UiDataFinReport.cs`）。
- 变更日志（`gl.change-log`）和汇率调整登记（`gl.exch-rate-adjmt-registers`）是只读的历史页（`UiDataGlHistory.cs`）。

## 5. 应收和销售

菜单（模块「应收」）：

| 分组 | 页面 id | 标题 | BC | 类型 | path |
|---|---|---|---|---|---|
| 客户 | ar.customers | 客户 | Customers | List | /ar/customers |
| 单据 | ar.sales-quotes | 销售报价 | Sales Quotes | List | /ar/sales-quotes |
| 单据 | ar.sales-orders | 销售订单 | Sales Orders | List | /ar/sales-orders |
| 单据 | ar.sales-invoices | 销售发票 | Sales Invoices | List | /ar/sales-invoices |
| 单据 | ar.sales-credit-memos | 销售贷项通知单 | Sales Credit Memos | List | /ar/sales-credit-memos |
| 单据 | ar.sales-return-orders | 销售退货订单 | Sales Return Orders | List | /ar/sales-return-orders |
| 已过账单据 | ar.posted-shipments | 已过账销售发货 | Posted Sales Shipments | List | /ar/posted-shipments |
| 已过账单据 | ar.posted-sales-invoices | 已过账销售发票 | Posted Sales Invoices | List | /ar/posted-sales-invoices |
| 已过账单据 | ar.posted-sales-credit-memos | 已过账销售贷项通知单 | Posted Sales Credit Memos | List | /ar/posted-sales-credit-memos |
| 已过账单据 | ar.posted-return-receipts | 已过账退货收货 | Posted Return Receipts | List | /ar/posted-return-receipts |
| 日记账 | ar.cash-receipt-journal | 收款日记账 | Cash Receipt Journal | Journal，可录入 | /ar/cash-receipt-journal |
| 催款 | ar.reminders | 催款单 | Reminders | List | /ar/reminders |
| 催款 | ar.issued-reminders | 已发出催款单 | Issued Reminders | List | /ar/issued-reminders |
| 催款 | ar.fin-charge-memos | 财务费用通知单 | Finance Charge Memos | List | /ar/fin-charge-memos |
| 催款 | ar.issued-fin-charge-memos | 已发出财务费用通知单 | Issued Fin. Charge Memos | List | /ar/issued-fin-charge-memos |
| 账簿 | ar.entries | 客户分类账分录 | Customer Ledger Entries | List | /ar/entries |
| 账簿 | ar.detailed-entries | 明细客户分类账分录 | Detailed Cust. Ledg. Entries | List | /ar/detailed-entries |
| 报表 | ar.aging | 应收账龄 | Aged Accounts Receivable | Report | /ar/aging |
| 报表 | ar.customer-statement | 客户对账单 | Customer Statement | Report | /ar/customer-statement |

不进菜单的（从别的页面链接过去；`parent` 是返回时的列表）：

| 页面 id | 标题 | BC | 类型 | parent |
|---|---|---|---|---|
| ar.apply-entries | 核销客户分录 | Apply Customer Entries | Journal，可录入 | ar.entries |
| ar.create-fin-charge-memos | 创建财务费用通知单 | Create Finance Charge Memos | Report，处理作业 | ar.fin-charge-memos |
| ar.create-reminders | 创建催款单 | Create Reminders | Report，处理作业 | ar.reminders |
| ar.customer.card | 客户卡片 | Customer Card | Card | ar.customers |
| ar.fin-charge-memo | 财务费用通知单 | Finance Charge Memo | Document | ar.fin-charge-memos |
| ar.issued-fin-charge-memo | 已发出财务费用通知单 | Issued Finance Charge Memo | Document | ar.issued-fin-charge-memos |
| ar.issued-reminder | 已发出催款单 | Issued Reminder | Document | ar.issued-reminders |
| ar.item-tracking-lines | 商品追踪行 | Item Tracking Lines | Journal，可录入 | ar.sales-orders |
| ar.item-tracking-select | 商品追踪摘要 | Item Tracking Summary | List | ar.sales-orders |
| ar.posted-return-receipt | 已过账退货收货 | Posted Return Receipt | Document | ar.posted-return-receipts |
| ar.posted-sales-credit-memo | 已过账销售贷项通知单 | Posted Sales Credit Memo | Document | ar.posted-sales-credit-memos |
| ar.posted-sales-invoice | 已过账销售发票 | Posted Sales Invoice | Document | ar.posted-sales-invoices |
| ar.posted-shipment | 已过账销售发货 | Posted Sales Shipment | Document | ar.posted-shipments |
| ar.reminder | 催款单 | Reminder | Document | ar.reminders |
| ar.sales-credit-memo | 销售贷项通知单 | Sales Credit Memo | Document，可录入 | ar.sales-credit-memos |
| ar.sales-invoice | 销售发票 | Sales Invoice | Document，可录入 | ar.sales-invoices |
| ar.sales-order | 销售订单 | Sales Order | Document，可录入 | ar.sales-orders |
| ar.sales-quote | 销售报价 | Sales Quote | Document，可录入 | ar.sales-quotes |
| ar.sales-return-order | 销售退货订单 | Sales Return Order | Document，可录入 | ar.sales-return-orders |

- 销售单据（报价、订单、发票、贷项通知单、退货订单）是可保存的草稿，和采购单据同一个框架（`SalesDocs.cs`、`SalesPosting.cs`、`UiDataSalesDrafts.cs`、`UiWriteSales.cs`）：订单按「发货」「开票」分别过账，发票可以从已过账发货开票，退货订单「收货」「开票」。
- 收款日记账（`ar.cash-receipt-journal`）是一般日记账框架加模板「收款」，核销客户分录在 `ar.apply-entries`（`CashReceipts.cs`、`UiDataCashReceipts.cs`、`UiWriteCashReceipts.cs`）。
- 客户分类账分录可「撤销核销」，明细客户分类账分录、对账单、催款单和财务费用通知单的数据源和动作在 `UiDataReceivables.cs`、`UiWriteReceivables.cs`。

## 6. 应付和采购

菜单（模块「应付」）：

| 分组 | 页面 id | 标题 | BC | 类型 | path |
|---|---|---|---|---|---|
| 供应商 | ap.vendors | Vendors | Vendors | List | /ap/vendors |
| 价格和折扣 | ap.price-lists | 采购价格列表 | Purchase Price Lists | List | /ap/price-lists |
| 单据 | ap.quotes | 采购报价 | Purchase Quotes | List | /ap/quotes |
| 单据 | ap.blanket-orders | 一揽子采购订单 | Blanket Purchase Orders | List | /ap/blanket-orders |
| 单据 | ap.orders | 采购订单 | Purchase Orders | List | /ap/orders |
| 单据 | ap.invoices | 采购发票 | Purchase Invoices | List | /ap/invoices |
| 单据 | ap.credit-memos | 采购贷项通知单 | Purchase Credit Memos | List | /ap/credit-memos |
| 单据 | ap.return-orders | 采购退货订单 | Purchase Return Orders | List | /ap/return-orders |
| 已过账单据 | ap.posted-receipts | 已过账采购收货 | Posted Purchase Receipts | List | /ap/posted-receipts |
| 已过账单据 | ap.posted-invoices | 已过账采购发票 | Posted Purchase Invoices | List | /ap/posted-invoices |
| 已过账单据 | ap.posted-credit-memos | 已过账采购贷项通知单 | Posted Purchase Credit Memos | List | /ap/posted-credit-memos |
| 已过账单据 | ap.posted-return-shipments | 已过账退货发货 | Posted Return Shipments | List | /ap/posted-return-shipments |
| 日记账 | ap.payment-journal | 付款日记账 | Payment Journal | Journal，可录入 | /ap/payment-journal |
| 日记账 | ap.purchase-journal | 采购日记账 | Purchase Journal | Journal，可录入 | /ap/purchase-journal |
| 账簿 | ap.entries | Vendor Ledger Entries | Vendor Ledger Entries | List，可录入 | /ap/entries |
| 账簿 | ap.detailed-entries | Detailed Vendor Ledg. Entries | Detailed Vendor Ledg. Entries | List | /ap/detailed-entries |
| 报表 | ap.aging | 账龄应付款 | Aged Accounts Payable | Report | /ap/aging |
| 报表 | ap.balance-to-date | 供应商 - 截至日期余额 | Vendor - Balance to Date | Report | /ap/balance-to-date |
| 报表 | ap.trial-balance | 供应商 - 试算平衡 | Vendor - Trial Balance | Report | /ap/trial-balance |
| 报表 | ap.detail-trial-balance | 供应商 - 明细试算平衡 | Vendor - Detail Trial Balance | Report | /ap/detail-trial-balance |
| 报表 | ap.payments-on-hold | 暂挂付款 | Payments on Hold | Report | /ap/payments-on-hold |
| 报表 | ap.order-summary | 供应商 - 订单汇总 | Vendor - Order Summary | Report | /ap/order-summary |
| 报表 | ap.purchase-list | 供应商 - 采购清单 | Vendor - Purchase List | Report | /ap/purchase-list |
| 报表 | ap.vendor-item-purchases | 供应商/商品采购 | Vendor/Item Purchases | Report | /ap/vendor-item-purchases |
| 报表 | ap.vendor-statement | 供应商对账单 | Vendor Statement | Report | /ap/vendor-statement |

不进菜单的（从别的页面链接过去；`parent` 是返回时的列表）：

| 页面 id | 标题 | BC | 类型 | parent |
|---|---|---|---|---|
| ap.applied-entries | 已核销供应商分录 | Applied Vendor Entries | List | ap.entries |
| ap.apply-entries | 核销供应商分录 | Apply Vendor Entries | Journal，可录入 | ap.entries |
| ap.blanket-order | 一揽子采购订单 | Blanket Purchase Order | Document，可录入 | ap.blanket-orders |
| ap.credit-memo | 采购贷项通知单 | Purchase Credit Memo | Document，可录入 | ap.credit-memos |
| ap.get-receipt-lines | 获取收货行 | Get Receipt Lines | List | ap.invoices |
| ap.get-return-shipment-lines | 获取退货发货行 | Get Return Shipment Lines | List | ap.credit-memos |
| ap.invoice | 采购发票 | Purchase Invoice | Document，可录入 | ap.invoices |
| ap.item-tracking-lines | 商品追踪行 | Item Tracking Lines | Journal，可录入 | ap.orders |
| ap.item-tracking-select | 商品追踪摘要 | Item Tracking Summary | List | ap.return-orders |
| ap.item-vendors | 商品供应商目录 | Item Vendor Catalog | List，可录入 | ap.vendors |
| ap.order | 采购订单 | Purchase Order | Document，可录入 | ap.orders |
| ap.order-address | 订单地址 | Order Address | Card，可录入 | ap.order-addresses |
| ap.order-addresses | 订单地址 | Order Address List | List，可录入 | ap.vendors |
| ap.posted-credit-memo | 已过账采购贷项通知单 | Posted Purchase Credit Memo | Document | ap.posted-credit-memos |
| ap.posted-invoice | 已过账采购发票 | Posted Purchase Invoice | Document | ap.posted-invoices |
| ap.posted-receipt | 已过账采购收货 | Posted Purchase Receipt | Document | ap.posted-receipts |
| ap.posted-return-shipment | 已过账退货发货 | Posted Return Shipment | Document | ap.posted-return-shipments |
| ap.price-list | 采购价格列表 | Purchase Price List | Document，可录入 | ap.price-lists |
| ap.purchase-prices | 采购价格 | Purchase Prices (Price List Line Review) | List | ap.price-lists |
| ap.quote | 采购报价 | Purchase Quote | Document，可录入 | ap.quotes |
| ap.return-order | 采购退货订单 | Purchase Return Order | Document，可录入 | ap.return-orders |
| ap.vendor-bank-account | 供应商银行账户卡片 | Vendor Bank Account Card | Card，可录入 | ap.vendor-bank-accounts |
| ap.vendor-bank-accounts | 供应商银行账户 | Vendor Bank Account List | List，可录入 | ap.vendors |
| ap.vendor-invoice-discounts | 供应商发票折扣 | Vendor Invoice Discounts | List，可录入 | ap.vendors |
| ap.vendor.card | Vendor Card | Vendor Card | Card，可录入 | ap.vendors |

**审批（照 BC 的采购单据审批工作流，审批人类型「审批人」、限额类型「审批人链」）**：没有登录，桌面右上角公司旁边选「当前用户」（列表来自数据源 `users`，按公司记在本机），每次写入和动作都带 `params.user`，页面模板里写 `{@user}`。「审批用户设置」定每个用户的审批人、采购金额审批限额（本位币含税；照 BC，0 且没勾无限制 = 不能单独批准）、替代者；账簿第一次用时（新建的 KH 账簿在起始数据里）补上用户 BUYER → MANAGER（5 万）→ CFO（无限制），并启用订单、发票的工作流。六种采购单据（报价、一揽子订单、订单、发票、贷项通知单、退货订单）都有审批工作流，「工作流」页逐个启用 / 停用（报价、一揽子订单、贷项通知单、退货订单默认停用）；六种单据页和列表都有真按钮（发送 / 取消审批请求；单据页另有批准、拒绝、委托、「审批」和审批 FactBox）。启用后单据不能直接发布或过账：「发送审批请求」→ 待审批（不能改、发布、过账、生成订单），按审批人链生成审批分录（第一步未结，后面已创建）；审批人在「请求待我审批」或单据上批准，最后一步批准后自动发布；拒绝或发送者取消请求 → 回到未结；委托转给替代者。启用了工作流的报价、一揽子订单要审批通过（已发布）才能「生成订单」（BC：Purch.-Quote to Order / Blanket Purch. Order to Order 先做审批检查）。

**已过账审批分录（照 BC 的 Posted Approval Entries；代码 `Approvals.cs` 的 `PostApprovalEntries` / `DeleteApprovalEntries`）**：发票、贷项通知单过账时，订单、退货订单每次开票时，把单据的全部审批分录（每次发送算一次迭代，带注释）复制成已过账审批分录，链接到已过账采购发票 / 贷项通知单的编号；单据全部过账（删除）或被手工删除时，审批分录和注释从「审批分录」里去掉。报价「生成订单」时报价的审批分录移成已过账审批分录，链接到生成的订单。只收货不开票不复制（BC 也只在开票时）。页面「已过账审批分录」（`approvals.posted-entries`，数据源 `posted-approval-entries?postedNo=&no=&approver=`，只读，双击打开已过账单据）在「设置 › 审批」审批分录之后；「审批分录」页的「已过账审批分录」按钮打开它；已过账采购发票 / 贷项通知单的「审批」按钮（有已过账审批分录时可点）和「审批」FactBox（批准人、发送者、批准时间、已过账审批分录数，点数字打开）显示它们（`posted-purchase-doc` 加 `postedApprovalEntries`、`approvedBy`、`approvalSender`、`approvedAt`、`hasPostedApprovals`）。

和 BC 的差别（审批）：委托时旧分录标「已委托」再新建一条（BC 直接改审批人），到期日固定为工作日期 + 2 天，没有通知和审批管理员；已过账审批分录的注释是分录上的一段文字（BC 是单独的 Posted Approval Comment Line 表）；报价的审批分录移成已过账审批分录并链接到订单（BC 把它们复制到订单的审批分录上，订单过账时再过账）。

**审批放在哪里（照 BC）**：「请求待我审批」和「我发送的请求」是首页角色中心（「首页」菜单栏里的「角色中心」）上的两个磁贴（第 1.7 节），点数字打开列表：前者开「请求待我审批」（`approvals.requests`，不进菜单，BC 也是从角色中心或搜索进去）；后者开「审批分录」并带 `sender={@user}&status=open`（BC 的 Requests Sent for Approval）。「审批用户设置」「工作流」「审批分录」「已过账审批分录」在「设置 › 审批」（BC 从搜索打开这几页，原型没有搜索，放在设置里）。应付菜单不再有审批分组。

**供应商报表**：四张报表的请求页（筛选）和列照骨架，金额按「我们欠供应商」为正（数据源保持 BC 的符号，页面 `sign: negate`；借方 / 贷方列是正数）。报表渲染没有分组，分组的报表用行表示：每行带 `rowType`（heading 供应商标题 / opening 期初余额 / entry 分录 / detail 分录下的核销 / closing 供应商合计或期末余额 / total 总计）和 `bold`、`indent`，页面写 `rowStyle: { bold, indent, indentColumn: "description" }`。
- 供应商 - 截至日期余额（`vendor-balance-to-date?endingDate=&vendor=&amountsInLcy=&includeUnapplied=&showZeroBalance=`）：每家供应商截至那天过账、那天还没结清的分录（原始金额、那天的剩余金额、到期日），分录下面是到那天为止的核销 / 折扣 / 汇兑损益行（「包括未核销的分录」时也列已撤销的核销），供应商合计行、末尾按币种的总计行（「显示金额（本位币）」时一个本位币总计）；因为有合计行，剩余金额列不再自动求和。`totals.remainingLcy` 是本位币余额合计。
- 供应商 - 试算平衡（`vendor-trial-balance?from=&to=&vendor=&postingGroup=`）：每家供应商期间期初余额、期间借方 / 贷方、期末余额，本财年（期间所在年的 1 月 1 日起）的同样四列，本位币，按明细分录算、不算核销（核销只是在同一供应商的分录之间转）。「供应商过账组」筛选改成查找（数据源 `vendor-posting-groups`）。双击打开这家供应商同期间的明细试算平衡。
- 供应商 - 明细试算平衡（`vendor-detail-trial-balance?from=&to=&vendor=&amountsInLcy=&excludeBalanceOnly=`）：每家供应商标题行、期初余额、期间内每条分类账分录和对它们记的付款折扣 / 付款容差 / 汇兑损益（逐笔累计本位币余额）、期末余额，最后一行是各供应商期末余额合计；金额按分录币种（或本位币），余额总是本位币。
- 暂挂付款（`vendor-payments-on-hold?from=&to=&vendor=`，按到期日筛选）：暂挂有值的未结清供应商分录，按到期日排序。
- 和 BC 的差别：试算平衡不按过账组分组小计（用筛选）；截至日期余额、明细试算平衡的「每家供应商另起一页」只影响打印；本财年按日历年（原型没有会计期间表的财年起点）。

**暂挂**：供应商分类账分录加「暂挂」。「供应商分类账分录」页可录入（`editable`，写入 `vendor-entry`，键 `entryNo`，只能改 `onHold`；只有未结清的分录能暂挂，清空即放行）。暂挂的分录不会被建议付款，列在「暂挂付款」报表里。

**建议供应商付款（照 BC 报表 393；代码 `Payments.cs`）**：付款日记账的「建议供应商付款」是真动作（`run vendor-suggest-payments`，参数 batch 和请求页的选项，选项放在付款日记账的筛选栏、不筛选行）：最后付款日期（到期日不晚于它）、发现付款折扣（付款折扣日期在过账日期到最后付款日期之间的也建议）、过账日期（空 = 工作日期）、起始单据号（每行一个单据号，从它起加 1；空 = 批的编号系列）、供应商、对方账户（银行账户；外币账户只建议同币种分录）、汇总每个供应商。跳过：暂挂的分录、已被未过账日记账行核销的分录（核销 ID 或核销单据编号）、过账日期之后过账的分录、付款冻结的供应商。每行按分录币种（美元供应商就是美元行），金额 = 剩余金额 − 过账日期还能享受的付款折扣，对方账户是银行，按核销单据编号核销；汇总时每家供应商（每个币种）一行，按核销 ID 核销到这些分录和它未核销的付款 / 贷项（冲减）。按供应商编号、再按到期日排行。之后照常「预览过账」/「过账」（同一段过账代码）把分录核销结清。和 BC 的差别：没有「每行新单据号」开关（总是每行一个号）、没有可用金额以外的优先级、没有按付款方式 / 收款人银行账户填行、没有支票 / 电子付款字段。

**供应商卡片录入（照 BC 的 Vendor Card；代码 `UiDataVendorCard.cs / UiWriteVendorCard.cs`）**：
- 新建：供应商列表的「新建」是真动作（`run vendor-new`）：按供应商编号系列取下一个编号（V00010 起，每次加 10），照 BC 的 Vendor.OnInsert 把发票折扣代码设成编号、核销方法「手动」，其余空白（BC 没有供应商模板时也是空白卡片），然后打开卡片。名称、过账组、付款条件在卡片上填；没填供应商过账组时过账会报错（BC 也是）。原型按名称识别往来方，所以名称必填、不能和别的客户 / 供应商重复。
- 卡片可录入（`editable`，写入 `vendor-card`，键 `no`，离开字段即保存）：名称、冻结（空白 / 付款 / 全部）、隐私冻结、采购员、责任中心、地址 / 地址 2 / 城市 / 邮编 / 省 / 国家、电话、手机、电子邮件、主页、语言、主要联系人（从这家的联系人里选）、增值税登记号、GLN、发票折扣代码、价格含增值税、一般业务 / 增值税业务 / 供应商过账组、币种、预付款 %（0 ~ 100）、核销方法、合作伙伴类型、付款条件、付款方式、优先级、现金流付款条件、冻结付款容差、首选银行账户（只能选这家自己的银行账户）、债权人编号、仓库、运输方式、提前期（日期公式，存大写）、基础日历。代码字段用查找（数据源 `setup-codes?table=salespeople|countries|languages|responsibility-centers|gen-bus-posting-groups|vat-bus-posting-groups|currencies|payment-terms|payment-methods|shipment-methods|base-calendars`，`vendor-posting-groups`、`locations`、`vendor-bank-accounts`、`vendor-contacts`），校验照 BC：代码必须存在；还有未结清分类账分录时不能改币种（原型的往来方只有一个币种，既是客户又是供应商时客户那边有未结清分录也不能改）；供应商过账组改了只影响以后的过账（分录记着过账时的组）。卡片的 `vendor` 数据源包了一层：可录入字段给代码（不再是「代码 名称」），FactBox 的未结订单 / 未结发票（BC：Outstanding Orders / Invoices (LCY)，含税，金额 × 未收货数量 / 数量，按单据过账日期的汇率）和总计（余额 + 未结订单 + 已收货未开票 + 未结发票）接上未过账单据，购货供应商历史的报价 / 一揽子订单 / 订单 / 发票 / 退货订单 / 贷项通知单张数也接上（单据列表还不能按供应商筛选，数字不能点开）；采购额（本位币）和「供应商 - 采购清单」同一个算法（`PurchaseLcy`：反向征收的增值税不扣，以前扣了）。「付款供应商编号」也可录入（查找供应商；要存在、不能是自己，空 = 付给自己），由付款供应商那一项工作登记在 `UiWriteVendorCard.Fields`（`VendorApply.cs`）；别的模块也可以这样登记卡片字段。
- 卡片按钮：「新建单据 ▾」六种采购单据是真动作（`run vendor-new-purchase-doc { vendor, type }`）：新建草稿、填上购货供应商（带出币种、付款条件、仓库），打开单据页；冻结「全部」的供应商不能新建（BC：CheckBlockedVendOnDocs）。「供应商 ▾ › 银行账户 / 订单地址」打开下面两组页面；报表组的截至日期余额、明细试算平衡和三张新报表打开时带上这家供应商。供应商列表加了行按钮：新建单据 ▾、银行账户、订单地址，报表组全部接上真报表。仍是占位：统计、联系人（BC 打开 CRM 联系人卡片，原型没有联系人表，只有卡片上的联系人人员）、维度、商品供应商目录、应用模板。
- 供应商银行账户（BC：Vendor Bank Account List / Card）：列表 `ap.vendor-bank-accounts?vendor=`（不选供应商列出全部），表格里可改，「新建」插一行代码 NEW 的账户（币种、国家取供应商的），在表格里改成自己的代码；双击打开卡片 `ap.vendor-bank-account?vendor=&code=` 填开户行、账号、SWIFT（存大写）、IBAN（去空格，两位字母开头、至少 15 位）、币种、国家。写入 `vendor-bank-account`（键 `vendorNo, code`），改代码时首选银行账户跟着改，删除首选账户时首选银行账户清空。
- 订单地址（BC：Order Address List / Order Address）：`ap.order-addresses` / `ap.order-address`，同样的做法，写入 `vendor-order-address`。原型的采购单据还没有「订单地址代码」字段，只维护地址。
- 和 BC 的差别：没有供应商模板（新建总是空白卡片）、没有删除供应商、没有「我方账号」「IC 合作伙伴代码」；银行账户只有原型存的字段（没有地址、电话、清算标准）。

**供应商采购报表（代码 `UiDataVendorReports.cs`，数据源在 `RegisterVendorCard` 里登记）**：
- 供应商 - 订单汇总（BC 307，`vendor-order-summary?startingDate=&amountsInLcy=&vendor=&postingGroup=`）：每家供应商（按币种）采购订单的未收货金额（不含税：行净额 × 未收货数量 / 数量），按行的预计收货日期（空 = 单头的预计收货日期，再空 = 订单日期）分成起始日期之前、三个一个月的期间、之后，和合计；末尾每个币种（「显示金额（本位币）」时一个）合计行。列标题是日期，由 `record` 里的 `beforeTitle`、`period1Title` … 给（列写 `titleFrom`）。
- 供应商 - 采购清单（BC 309，`vendor-purchase-list?from=&to=&vendor=&postingGroup=&minAmount=&hideAddresses=`）：期间内有采购的供应商一行：地址（可隐藏）、增值税登记号、金额（本位币）= 期间内发票减贷项通知单的供应商分类账分录金额减去过账写的增值税（BC 的 Purchase (LCY)），低于最小金额的不列。BC 报表没有折扣列，原型也不加；多了发票数、贷项通知单数两列（hint 写明是原型补充）。
- 供应商/商品采购（BC 313，`vendor-item-purchases?from=&to=&vendor=&postingGroup=`）：从价值分录取（不是预期成本、不是成本调整的直接成本分录，单据是已过账采购发票 / 贷项通知单），按单据的购货供应商、商品汇总已开票数量、金额（本位币，已扣折扣）；附加费分摊到商品的金额也在开附加费发票的供应商名下（数量 0）。折扣金额 = 单据行的行折扣（本位币）：为此已过账采购行加了可空字段 `GlLine.DirectUnitCost`。原型没有发票折扣。

**付款供应商（照 BC 的 Pay-to Vendor；代码 `PurchaseDocs.cs`）**：
- 供应商卡片「付款供应商编号」（BC：Pay-to Vendor No.）可录入。采购草稿抬头有购货供应商和付款供应商（`payToVendorNo`，「装运和付款」里可改，查找供应商）：填购货供应商时付款供应商默认取它卡片上的付款供应商编号（空 = 它自己），币种、付款条件（和到期日）、订单的预付款 % 跟着付款供应商；仓库跟着购货供应商。已经过账过（收货、开票、预付款）的单据不能再改付款供应商；有行时换成币种不同的付款供应商被拒绝（BC 会按新币种重算行）。
- 过账：已过账单据的往来方（`GlDoc.ContactId`）= 付款供应商：供应商分类账分录、明细分录、应付科目、一般业务 / 增值税业务 / 供应商过账组、增值税分录的账单 / 付款方都是它；购货供应商记在 `GlDoc.BuyFromId`。商品分类账分录 / 价值分录的来源仍是购货供应商：商品分类账分录页加了「来源类型 / 来源编号」（BC：Source Type / Source No.），已收货未开票按购货供应商列。供应商发票号 / 贷项通知单号查重按付款供应商（同一个经纪人名下不能重复，不同付款供应商可以同号）。已过账收货 / 发票 / 贷项通知单 / 退货发货的单据页和列表显示购货供应商和付款供应商（列表的供应商筛选两者都算）；供应商分类账分录加「购货供应商编号」列（BC：Buy-from Vendor No.）。复制单据、获取要冲销的已过账单据行按购货供应商对，并带上付款供应商；贷项通知单的核销到单据编号要是付款供应商的发票。
- 冻结（照 BC）：冻结「全部」的供应商（购货或付款供应商）不能做采购单据、不能过账；冻结「付款」的供应商照常做单据和过账，只是付款日记账里不能过账给它的付款 / 退款行（`GlBook.PostJournal`，BC：You cannot post this type of document when Vendor … is blocked with type Payment），建议供应商付款也跳过它。
- 和 BC 的差别：地址、联系人取供应商卡片现在的值（单据不存一份）；没有「订单地址」；

**您的参考和过账说明**：采购草稿抬头加「您的参考」（BC：Your Reference）和「过账说明」（BC：Posting Description，新建草稿时默认「单据类型 编号」，例如「采购发票 PDI-002」），发布后也能改。过账时两者记到已过账单据上（`GlDoc.YourReference`、`GlDoc.PostingDescription`，空就不写），过账说明成为供应商分类账分录的「说明」。经纪人一张借项通知单对应多张第三方发票时：把通知单号写进过账说明（和您的参考），在「供应商分类账分录」搜索（查单据号、供应商发票号和说明）就一次找出这些发票，再用一笔付款核销。已过账采购单据列表也按您的参考搜索。原型：总账分录的说明仍按行（例如「精密轴承 进项税」），不是过账说明。

**核销、撤销核销、冲销交易（照 BC；代码 `VendorApply.cs`，后端用 `GlBook.PostApplication` / `Unapply` / `ReverseEntries`）**：
- 「供应商分类账分录」的「处理 ▾」：核销分录（选中一条未结清分录，打开「核销供应商分录」`ap.apply-entries?entry=`）、撤销核销（`run vendor-unapply { entryNo }`，撤销这条分录最近一次核销，先预览）、冲销交易（`run vendor-reverse-transaction { entryNo }`，先预览）；「分录 ▾ › 已核销分录」打开 `ap.applied-entries?entry=`（数据源 `vendor-applied-entries`：和它核销过、没撤销的分录，核销金额和日期）。行上的 `canApply`、`canUnapply`、`canReverse` 控制按钮。
- 核销供应商分录（BC：Apply Vendor Entries，页面类型 Journal，数据源 `vendor-apply-entries?entry=` 或 `?template=&batch=&lineNo=`）：列出同一（付款）供应商、同一币种的其他未结清分录。行按钮「设置核销 ID」（`run vendor-apply-set-id`，再点取消）把分录标上核销 ID（从分类账分录打开 = 当前用户，BC 的 USERID；从日记账行打开 = 行的单据编号），核销金额默认是剩余金额；「核销金额」可直接填（写入 `vendor-apply-entry`，正数、不超过剩余金额，填了就标记、填 0 取消）。核销 ID 和核销金额照 BC 存在供应商分类账分录上（`CvEntry.AppliesToId` / `AmountToApply`，空时不写）。页脚：核销中的分录、核销币种、可用金额、核销金额、付款折扣金额、余额（可用 − 核销 + 折扣，按核销中的分录的方向为正）。从分类账分录打开时「过账核销」（`run vendor-post-application`，预览里有明细分录；过账日期取这些分录最晚的过账日期，BC 的默认），过账后清掉标记、打开已核销分录。
- 付款日记账「核销分录」（行按钮，供应商行）打开同一页：标记的分录记在行上（核销 ID = 单据编号，核销单据编号清空）；行金额为 0（或等于上次标记的合计）时跟着填成核销合计（BC 在行金额为空时填入）。日记账过账时每条标记的分录按它的核销金额核销，然后清掉标记。
- 「明细供应商分类账分录」的「撤销核销」撤销选中的核销明细所属的那次核销（`application` = 核销号，要是这些分录最近的一次，`GlBook.Unapply` 检查），「已核销分录」打开它所属分录的已核销分录。预览过账的对话框加了「明细供应商/客户分类账分录」一页（核销只写明细分录，常常没有总账分录）。
- 冲销交易：只有日记账过账的分录（付款、日记账里的发票）；从采购单据过账的分录被拒绝，提示开贷项通知单更正（BC 一样）。已核销的要先撤销核销。冲销按原过账日期写反向的总账、供应商、银行、增值税分录，原分录和冲销分录互相核销结清（`GlBook.ReverseEntries`，「冲销」源代码）。
- 和 BC 的差别：核销中的分录的核销金额不能改（总是用它的剩余金额，部分核销靠对方分录的核销金额）；跨币种核销和核销舍入见下面「外币」；页面不在一个页上同时显示核销中的分录（在页脚）；撤销核销的过账日期用核销日期，没有「撤销核销分录」那一页（用预览对话框）。

**预付款（照 BC 的采购预付款；代码 `PurchaseDocs.cs` 的「预付款」一节）**：
- 设置：一般过账设置加「采购预付款科目」；新建的 KH 账簿有科目 1123 预付账款，填在「国内」「境外」× 商品 / 农产品。供应商卡片的预付款 % 带到订单抬头（按付款供应商），抬头的预付款 % 带到商品 / 附加费行，行上可改（订单行加「预付款 %」「预付款行金额」「已开票预付款金额」「已扣除预付款金额」）。订单「预付款」页签：预付款 %、压缩预付款（默认是）、预付款付款条件代码（默认同付款条件）、预付款到期日（单据日期 + 预付款付款条件，可改）、预付款付款折扣、供应商贷项通知单编号。
- 「过账预付款发票」（`run purchase-post-prepayment { no, option: invoice }`，先预览）：一张已过账采购发票（`GlDoc.PrepaymentOrderNo` = 订单号），给付款供应商；每行 = 采购预付款科目（付款供应商一般业务组 × 行的一般产品组）× 行的增值税组，金额 = 预付款行金额 − 已开票预付款（压缩时同科目同增值税合并成一行）；借预付款科目、借进项税、贷应付；分类账分录到期日 = 预付款到期日，说明「预付款发票 PO-…」。要填供应商发票编号（查重）；订单被发布。「过账预付款贷项通知单」（`option: creditMemo`）冲回已开票、还没扣除的预付款，要填供应商贷项通知单编号；不自动核销到预付款发票（用核销分录）。已过账发票 / 贷项通知单列表和单据页有「预付款」「预付款订单编号」。
- 开票扣回：订单开票时，每行按待开票数量 ÷ 剩余未开票数量扣回「已开票 − 已扣除」的预付款（最后一次扣完），在发票上加负数行（采购预付款科目、行的增值税组，压缩规则同上），所以贷预付款科目、贷进项税（增值税分录仍是「采购」类型、基数和金额为负，`TaxPart.Negated`）、应付只记差额。外币订单的扣回按预付款发票入账的本位币（见下面「外币」），不按这张发票的汇率。
- 规则：订单状态「待预付」（BC：Pending Prepayment）是算出来的：已发布、预付款还没全部开票或预付款发票还没付清；列表筛选「待预付」可用。已开预付款发票的行不能把数量、成本、折扣或预付款 % 改到预付款行金额小于已开票预付款（BC：Prepmt. Line Amount Excl. VAT cannot be less than Prepmt. Amt. Inv.），不能删行；有未扣除预付款的订单不能删除。
- 和 BC 的差别（简化）：总账科目行没有预付款（原型的科目没有一般产品过账组）；没有「采购预付款百分比」表（按商品 / 供应商的预付款 %）；预付款付款折扣只算日期和比例；没有「过账时检查预付款」（Check Prepmt. when Posting）设置，也没有自动把订单从待预付改成已发布的作业队列（状态是算出来的）；同一张发票上的扣回行和普通行的增值税分录合并成一条（原型按单据合并增值税分录）。

**外币（照 BC；代码 `CvLedger.cs` 核销、`ExchAdjust.cs` 汇率调整、`AddCurrency.cs` 附加报告币种、`PurchaseDocs.cs` 预付款、`UiWriteFx.cs` 桌面动作）**：
- 币种卡片：汇率（工作日期那天生效的）和调整汇率、未实现收益 / 已实现收益 / 未实现损失 / 已实现损失科目、金额舍入精度、核销舍入精度（BC：Appln. Rounding Precision）、欧洲货币联盟货币（EMU Currency）、残差收益 / 残差损失科目（Residual Gains / Losses Account）、是不是附加报告币种、上次调整日期。
- 汇率调整：按结束日期的调整汇率重估外币客户、供应商未结清分录（未实现收益 / 未实现损失明细分录）和外币银行账户余额（金额 0 的银行分类账分录）。**三者的差额都记币种卡片上的未实现收益 / 未实现损失科目**（BC 报表 595 / 596；以前银行记已实现科目，是错的，已改；已过账的分录不动）。没有「下期初冲回」：调整一直留着，下次调整只补差额。
- 付款核销（BC codeunit 12）：核销时先按核销金额 ÷ 核销前剩余金额冲回这条分录上已有的未实现收益 / 损失（未实现收益 / 未实现损失明细分录、金额相反，总账：应收 / 应付 ↔ 未实现科目；结清时冲回全部），付款和被付分录都这样做。核销明细分录的本位币按付款（新分录）的原始汇率；已实现收益 / 已实现损失明细分录记在被付分录（旧分录）上 = 付款给的本位币 − 被付分录按它原始汇率的本位币（结清时按它剩下的本位币），记币种的已实现科目。以前已实现记在付款分录上，总账金额一样，只是明细分录的位置改成 BC 的。
- 币种间核销：「无」只能同币种核销；「欧洲货币联盟」两边都是 EMU 币种（本位币看总账设置的「欧洲货币联盟货币」）；「全部」任何币种。不同币种时，被付分录的剩余金额按核销日期的汇率换成付款的币种（BC ExchangeAmount），付得够就全部结清，否则按付款金额换回去；核销明细分录各记各的币种金额，本位币相同。被付分录是外币时已实现损益记在它上面；被付分录是本位币（例如美元付款付人民币发票）时本位币分录没有汇兑损益，差额是付款分录的已实现收益 / 损失。核销分录页（`ap.apply-entries`）按设置列出其他币种的分录，页脚的核销金额换成核销币种。
- 核销舍入（BC：Appln. Rounding，明细分录类型「核销舍入」）：付款 / 退款核销到别的币种的分录时，两边换算后的差额不超过核销舍入精度（付款的币种的；本位币付款用总账设置的）就把差额记在付款分录上（金额 = 差额，本位币按付款的调整汇率），总账记客户 / 供应商过账组的「币种核销舍入借方 / 贷方科目」，两边都结清。撤销核销照常反过来。
- 存货成本的汇率：收货的预期成本按收货过账日期的汇率；开票时实际成本按发票的汇率，替换预期成本（价值分录：成本金额（预期）= −收货的预期成本，成本金额（实际）= 发票金额）；附加费按它自己的发票的汇率。修正：商品卡片的「最近直接成本」和「统计」的销售额以前把外币单价 / 金额当本位币用（Lone Star 的 Model X 最近直接成本显示 40,000，应为 284,800），现在按单据汇率折成本位币；外币采购单据的商品行默认直接单位成本（商品的平均成本，本位币）按过账日期的汇率折成单据币种。
- 预付款：订单行记「已开票预付款金额（本位币）」（BC：Prepmt. Amount Inv. (LCY)，`PurchDraftLine.PrepmtAmtInvLcy`）= 预付款发票为它入账的本位币（压缩成一行时按金额分摊）。外币订单开票扣回、过账预付款贷项通知单都按它（部分扣回按比例），不按当天汇率，所以采购预付款科目最后正好是 0；差额留在最终发票的供应商分录本位币里，付款时成为已实现损益。这个字段之前开过预付款发票的行没有，仍按发票汇率扣回。
现在和桌面一样在 `GlBook.DryRun` 里真过一遍（多返回 `detailedEntries`），有错误时才退回只列行的分录。
- 日记账借贷平衡按本位币检查（BC：Balance (LCY)，按单据号和过账日期）：每行按它的币种在过账日期的汇率折成本位币再加，美元行和人民币行可以互相平衡；错误提示写「差额（本位币）」。
- 附加报告币种（BC：总账设置 Additional Reporting Currency）：用处理作业「调整附加报告币种」设置：以前的每条总账分录按过账日期的汇率填附加币种金额，已结转的损益科目附加币种余额一并结平，每个过账日期折算不平的差额（金额 0）记残差收益 / 残差损失科目。之后过账时每条总账分录同时写附加币种金额：这个币种的销售 / 采购单据用单据自己的金额（BC 的来源币种金额），其他按过账日期的汇率；冲销取原分录的相反数；结转损益同时结平附加币种余额；一笔交易（同一日期）附加币种不平的差额自动记残差科目（BC HandleAddCurrResidualGLEntry）。试算平衡（`gl.tb`）加「以附加报告币种显示金额」；总账分录页加「附加币种金额」列（有附加报告币种时才有值）；预览表加一列。预览这个作业时另有一张「试算平衡（附加报告币种）」表。设好以后不能换（原型）。
- 和 BC 的差别（简化）：没有「汇率调整」的开始日期、过账说明、员工、按分录调整、维度过账和「调整总账科目以计算报告币种」（G/L 科目的 Exchange Rate Adjustment 字段）；没有「更正剩余金额」（Correction of Remaining Amount）明细分录（原型结清时按剩下的本位币算，不会留尾差）；币种间核销不算付款折扣和付款容差、币种间的换算用核销日期的汇率；建议供应商付款和付款对账日记账仍只按同币种找分录；附加报告币种不写增值税分录、价值分录、银行分类账分录的附加币种金额，存货没有附加币种成本；没有币种卡片的「转换本位币舍入」科目（Conv. LCY Rndg. Acc.，多币种单据本位币尾差）。

**商品追踪行（照 BC 的 Item Tracking Lines，页面 6510；代码 `PurchTracking.cs`、`UiWritePurchTracking.cs`）**：
现在订单、发票、贷项通知单、退货订单的商品行（商品有商品跟踪代码、是库存商品）选中后点「行 › 商品追踪行」（`run purchase-tracking-open { no, lineNo }`，行上有 `isTracked`）打开 `ap.item-tracking-lines?no=&lineNo=`（数据源 `purchase-tracking-lines`，写入 `purchase-tracking-line`，键 `entryNo`，参数 `no`、`lineNo`）。行上新列「商品追踪」显示已分配数量 / 行数量（基本）。
- 一行可以有多个序列号或批号（`PurchDraftLine.Tracking`，每个 `PurchTrackLine`：序列号、批号、到期日期、数量（基本）、待处理数量（基本）、待开票数量（基本）、已处理 / 已开票数量（基本）、应用到商品分录；旧草稿没有，存档时空就不写）。数量都按商品的基本计量单位（行用别的单位时 × 每单位数量）。序列号的数量只能是 0 或 1；追踪行合计不能超过行的数量（基本）；已过账的追踪行不能删、数量不能小于已过账的。页脚是 BC 页头的三行：行、已定义、未定义的数量 / 待处理 / 待开票。
- 收货的单据（订单、发票）写新的序列号 / 批号：直接输入（不能是已在库的序列号、不能在同一张单据上重复；「批号+到期日」要填到期日期）；「分配序列号」（`run purchase-tracking-assign-serial`，BC：Assign Serial No.）按商品卡片的「序列号编号系列」每件取一个号；「分配批号」（`run purchase-tracking-assign-lot`）按「批号编号系列」给未定义的数量取一个批号；「创建自定义序列号」（`run purchase-tracking-create-customized-sn { customizedSn, increment, qtyToCreate }`，BC：Create Customized SN）从筛选栏的第一个号起按增量递增最后一段数字（BC 的 IncStr），用来录车架号这类有规律的号。筛选栏的三个框只给这些动作用，不筛选行。
- 编号系列：数据源 `no-series`；商品卡片「商品跟踪」里「序列号编号系列」「批号编号系列」（`Item.SerialNos` / `LotNos`）现在可录入（写入 `item-tracking-nos`，键 `no`，只有这两个字段；商品卡片其余仍只读）。新建的 KH 账簿有 SN（SN000001 起）、LOT（LOT000001 起），序列号商品「柴油发电机」（个别计价，单位 台）用 SN。没设编号系列时「分配」照 BC 报错（Serial Nos. must have a value）。
- 退货的单据（贷项通知单、退货订单）从库存选：「选择分录」打开 `ap.item-tracking-select?no=&lineNo=`（BC：Item Tracking Summary，数据源 `purchase-tracking-available`），列出单据位置上有库存的序列号 / 批号、其他未过账退货已选的、还可选的，行按钮「选择」（`run purchase-tracking-select { no, lineNo, serialNo, lotNo }`）放到追踪行上。也可以直接输入序列号 / 批号（检查这个位置还有、减去其他退货已选的）或「应用到商品分录」（带出它的序列号 / 批号）。「获取要冲销的已过账单据行」「创建更正贷项通知单」照 BC 把原来那条分录的序列号 / 批号连同应用到商品分录复制过来。
- 过账（照 BC 的检查）：收货 / 退货发货时，有追踪的行的待处理数量（基本）合计必须等于行上的待收货（待退货发货）数量换成基本单位，开票时待开票数量（基本）合计必须等于待开票数量，发票 / 贷项通知单要追踪行的数量合计等于行数量；不等就拒绝，提示照 BC（Qty. to Handle (Base) in the item tracking assigned to the document line for item … is currently …. It must be ….）。每个序列号 / 批号一条单据行、一条商品分类账分录。订单分次开票时按待开票数量取那几个序列号 / 批号的收货分录（不再按最早的收货）。过账后已处理 / 已开票数量增加，待处理 / 待开票数量回到剩下的。预览过账的商品分类账分录表加了「序列号 / 批号」列。

**获取收货行 / 获取退货发货行（照 BC 的 Get Receipt Lines / Get Return Shipment Lines）**：
- 采购发票「准备 › 获取收货行」打开 `ap.get-receipt-lines?no=`（数据源 `purchase-lines-to-get?no=`）：同一付款供应商、同一币种的已过账采购收货里还没开票的行（减去已在别的未过账发票上的数量；撤销过的行不列）。行按钮「获取」（`run purchase-get-receipt-lines { no, receiptNo, receiptLineNo }`）放一行到发票上，留在列表接着选；「全部获取」（`all=true`）放全部并回到发票。每张收货单的行前面加一行说明行「收货 RCPT-xxx：」（新的行类型「（空）」= 说明行，`PurchLineType.Comment`，只能改说明；发票行记「收货编号 / 收货行号」（BC：Receipt No. / Receipt Line No.），数量 = 未开票数量，单位和成本取收货行（成本和行折扣能对上时取订单行的直接单位成本和行折扣 %），不能改类型、编号和单位。
- 过账：这些行不再收货（没有新的商品分类账分录），像订单开票一样开那条收货分录（`GlLine.ReceiptIleNo`：冲回预期成本、记实际成本），序列号 / 批号就是那条分录的；来源订单那一行的已开票数量（和追踪行的已开票数量）跟着增加，全部收货并开票的订单删除（BC 要另跑「删除已开票采购订单」，原型过账时删）。行上分配到本发票的附加费分配到收货分录。
- 采购贷项通知单「准备 › 获取退货发货行」同样（`ap.get-return-shipment-lines`，`run purchase-get-return-shipment-lines`，说明行「退货发货 RSHP-xxx：」，`GlLine.ShipmentIleNo`），来源退货订单的已开票数量跟着增加。
- 和 BC 的差别：订单行有还没扣除的预付款时不能用获取收货行（在订单上开票）；一张发票只用一个位置；列表不列已在别的未过账发票上的数量（BC 列出、过账时才拒绝）。

**撤销收货 / 撤销退货发货（照 BC 的 Undo Purchase Receipt Line / Undo Return Shipment Line）**：
- 已过账采购收货的行「行 › 撤销收货」（`run purchase-undo-receipt { no, lineNo }`，先预览，行上 `canUndo`）；已过账退货发货「行 › 撤销退货发货」（`run purchase-undo-return-shipment`）。行加了「行号」「序列号」「批号」列和 `docNo`、`lineNo`、`orderNo`。
- 检查（BC 的）：这一行没开票（已收货未开票数量 = 数量）、没撤销过、不是更正行、没分配附加费、没重估 / 调整过、分录没有预留；收货的分录还没被出库、退货或消耗（剩余数量 = 数量：先进先出看商品应用，其他看这个位置这个批号 / 序列号的库存）；按原过账日期，要在允许过账期间；从订单收的要订单那一行还在。
- 过账（来源代码 PURCHASES，过账记录「撤销收货 RCPT-xxx 第 n 行」）：在原收货单上加一行负数的更正行；一条反向的商品分类账分录，应用到原来那条（同一批号 / 序列号，退货发货的撤销是正数入库），按原来的成本（成本重放里就是那条分录的成本，不产生调整）；价值分录：新分录 成本金额（预期）= −原来的预期成本、已开票数量 = 数量；原来那条加一条金额为 0、已开票数量 = 数量的价值分录（BC 把两条都标成「已全部开票」），收货未开票报表不再列它们；预期成本过账到总账时用红字冲回 存货（暂估）/ 存货应计（暂估）。仓库分录从原来的库位出（入）。订单的已收货数量（退货订单的已退货发货数量）、一揽子订单的已收货数量和追踪行的已处理数量回来，待收货数量 = 剩下的。
- 「获取要冲销的已过账单据行」「复制单据」「获取收货行」不取撤销过的行和更正行；`ReturnableQty`（还能退的数量）把撤销了的退货加回来。

**已过账采购发票：更正、取消、创建更正贷项通知单（照 BC codeunit 1313 Correct Posted Purch. Invoice）**：
- `ap.posted-invoice` 的「更正 ▾」：「取消」（`run purchase-invoice-cancel { no }`，先预览）建一张更正贷项通知单并马上过账；「更正」（`run purchase-invoice-correct`）取消后再新建一张从这张发票复制的采购发票（复制单据，不填供应商发票编号）打开给你改；「创建更正贷项通知单」（`run purchase-invoice-create-corrective-cm`）只建草稿打开。记录上 `canCorrectInvoice` / `correctRefusal` 控制按钮。
- 更正贷项通知单：同一购货 / 付款供应商、币种、位置、付款条件，核销到单据编号 = 这张发票（过账时和发票互相核销结清），过账说明「采购贷项通知单 PDC-xxx（更正 PI-xxx）」；每行照发票的单位、成本、增值税组，商品行的应用到商品分录 = 它入库的那条分录（发票自己收的，或获取收货行 / 订单开票时那张收货的），带那条分录的序列号 / 批号，所以货按原成本退出；「取消」时供应商贷项通知单编号填贷项通知单自己的编号（BC 一样）。过账日期 = 工作日期。过账后发票「已取消：是」、贷项通知单「更正：是」（`CorrectedBy` / `AppliesToDocId`，和以前一样）。
- 检查（BC 的）：没被取消 / 更正过；不是预付款发票；供应商分类账分录全额未结（没有付款或核销，否则先撤销核销）；供应商、商品没冻结；工作日期在允许过账期间；贷项通知单启用审批工作流时照样要审批。原型另外不做：有附加费行、扣过预付款的发票（提示手工开贷项通知单）。货已经卖掉的按库存检查（序列号 / 批号的在库检查在过账时）。

**贷项通知单 / 退货订单的核销分录（照 BC 采购单据上的 Apply Entries）**：「准备 › 核销分录」打开 `ap.apply-entries?doc=`（核销供应商分录页的第三种打开方式，`GlBook.ApplyContext` 的 `doc`）：列出付款供应商同币种的未结清分录，「设置核销 ID」/ 填核销金额把它们标上核销 ID = 单据编号（存在供应商分类账分录上，BC 一样）；页脚的可用金额 = 单据含税金额。单据过账后它的供应商分类账分录按每条标记分录的核销金额核销（`PostApplication`，过账日期），然后清掉标记。已填「核销到单据编号」时不能用（BC 两者只能用一个）。记录上 `canApplyEntries`、`appliesToId`。

**退货订单的「移动负数行」「创建退货相关单据」（不做，保持占位）**：BC 的移动负数行把数量为负的行搬到相反类型的新单据，原型的采购行不允许负数量（「数量不能是负数」），没有可搬的行；「创建退货相关单据」在 BC 里是销售退货订单的动作（给供应商建采购退货订单 / 采购订单、给客户建销售订单），原型没有销售单据，采购退货订单上也就不做。

**采购价格和折扣（照 BC 的新版价格体验 Price Lists；代码 `PurchPricing.cs`、`UiDataPurchPricing.cs / UiWritePurchPricing.cs`）**：
- 采购价格列表（`ap.price-lists`，菜单「应付 › 价格和折扣」，数据源 `price-lists?status=`；「新建」= `run price-list-new`，编号 P00001 起）和价格列表卡片（`ap.price-list`，数据源 `price-list?code=`，写入 `price-list` 键 `code`、行 `price-list-line` 键 `lineNo` 参数 code）：表头 分配给类型（所有供应商 / 供应商）、分配给编号、币种、开始 / 结束日期、定义（价格和折扣 / 价格 / 折扣）、允许更新默认值、状态（草稿 / 有效 / 无效）；行 资产类型「商品」、产品编号、变体、计量单位、最小数量、开始 / 结束日期、币种、直接单位成本、行折扣 %、定义。没勾允许更新默认值时行的来源、币种和日期跟着表头。改成「有效」时检查表头来源和每行产品编号；有效的列表不能改（先改回草稿）。只有有效的行参与计算。「采购价格」（`ap.purchase-prices`，数据源 `purchase-prices?item=&vendor=`，只读，双击打开价格列表）从商品卡片「价格和折扣 › 采购价格」、供应商卡片「价格」打开。
- 采购行取价（BC：Price Calculation - V16 / Purchase Line Price）：填编号、数量、单位代码、变体、商品参考编号，或改表头的订单日期（发票 / 贷项通知单是过账日期）、币种时，找有效的行：所有供应商或购货供应商、币种为空或等于单据币种、日期包含价格日期、变体为空或等于行的变体、单位为空或等于行的单位、最小数量 ≤ 行的数量。价格取最低的直接单位成本（单位为空的行乘每单位数量；本位币价格用在外币单据上按价格日期的汇率换算，舍入到 0.00001），折扣取最高的行折扣 %；照 BC：有币种（或有变体）的行优于没有的行，即使更贵。没有价格时取商品卡片的上次直接成本（× 每单位数量，换算成单据币种）。已经过账过的行、来自一揽子订单的行、有应用到商品分录的退货行不重新取价。
- 发票折扣：供应商发票折扣（`ap.vendor-invoice-discounts`，从供应商卡片「发票折扣」打开，数据源 `vendor-invoice-discs?code=`，写入 `vendor-invoice-disc` 键 `id`）：代码（供应商卡片的发票折扣代码）、币种、最小金额、折扣 %、服务费。采购单据「准备 › 计算发票折扣」（`run purchase-calc-inv-discount`，BC 的 Purch.-Calc.Discount）：基数 = 允许发票折扣的行的行金额之和；付款供应商的发票折扣代码、单据币种的条件里取不超过基数的最大最小金额（没有这个币种的条件时用本位币的按汇率换算）；折扣 = 基数 × %，按行金额分到行上（最后一行取尾差，`PurchDraftLine.InvDiscAmount`）；服务费加一行系统创建的总账科目行。表头记计算方式，改行后照它重新分摊。单据合计显示小计、发票折扣金额、发票折扣 %、扣折扣后的合计和增值税。
- 采购和应付设置（`setup.purchases-payables`，菜单「设置 › 采购和应付」，写入 `purchases-setup`、行 `purchases-setup-line` 键 genBus + genProd）：折扣过账（无折扣 / 发票折扣 / 行折扣 / 所有折扣）、计算发票折扣（勾上后改行、发布、过账时自动重算，手工输入了金额或已开过票的单据除外）；行是一般过账设置的采购发票折扣科目 / 采购行折扣科目。
- 过账：行的发票折扣从行金额里扣（增值税基数、存货成本、费用都按扣后的金额；收货的预期成本也扣这一行的份额，BC 的 Unit Cost 扣两种折扣）；订单分次开票时每张发票按待开票数量分摊，最后一次取余额（`InvDiscInvoiced`），一行拆成几个批号 / 收货时按数量再分。已过账行记 `GlLine.InvDiscAmount`，已过账发票 / 贷项通知单的「发票折扣金额」和行上的发票折扣金额是它。折扣过账含发票折扣（或行折扣）时，每个商品 / 附加费行另记一对分录：借 采购科目（一般过账设置）、贷 采购发票折扣科目（行折扣：采购行折扣科目，金额 = 数量 × (直接单位成本 − 折后单价)），贷项通知单反过来。BC 里采购科目借毛额、直接成本应用科目贷净额，两者之差就是这笔借方；原型的库存商品行不记这一对科目（直接借存货），所以只记差额。新建的 KH 账簿加科目 640107 采购折扣—发票折扣、640108 采购折扣—行折扣（填在 国内 / 出口 / 境外 × 商品 / 农产品），640109 采购费用—供应商服务费（两个供应商过账组的服务费科目）；设置保持「无折扣」（折扣直接冲减成本）。
- 起始数据（新建 KH 账簿）：Golden Cement 的价目表（水泥 160、满 50 吨 155、每袋 8.2；满 100 吨折扣 3%；瓷砖 60X60 8.5、80X80 10.5），所有供应商（水泥 165、2026-12-01 ~ 12-31 促销 158；瓷砖 9），Siam Steel Coil（进口钢卷 500，满 50 吨折扣 2%）；Golden Cement 的发票折扣：2 万起 2%、5 万起 3%。

**商品参考和商品供应商目录（照 BC 的 Item References / Item Vendor Catalog）**：
- 商品参考（`inv.item-references`，商品卡片「商品 › 商品参考」，数据源 `item-references?item=`，写入 `item-reference` 键 `id`）：参考类型（供应商 / 条码）、参考类型编号（供应商编号）、参考编号、变体、计量单位、说明。商品供应商目录（`ap.item-vendors`，商品卡片「商品 › 供应商」、供应商卡片「商品供应商目录」，数据源 `item-vendors?item=&vendor=`，写入 `item-vendor` 键 `id`）：供应商、商品、变体、提前期计算（新建时取供应商卡片的）、供应商商品编号；供应商商品编号同时保存为这家供应商的商品参考（改了跟着改，删了跟着删，BC 的 Item Reference Mgt.）。
- 采购行「商品参考编号」（`itemReferenceNo`，查找 `purchase-line-references?no=`：购货供应商的参考和所有条码）：输入后带出商品、变体、单位代码（参考上有单位时）和说明（参考上有说明时），再取价；选商品 / 变体 / 单位时自动填上这家供应商对应的参考（先找同一单位的，再找单位为空的）和「供应商商品编号」（商品供应商目录）。已过账采购单据的行显示过账时的商品参考编号（`GlLine.ItemRefNo`）。
- 起始数据：Golden Cement 的水泥 GC-OPC-42.5（商品供应商目录，提前期 7D）、GC-OPC-42.5-B50（袋）、条码 8846001234567，瓷砖 GC-TILE-6060 / GC-TILE-8080（带变体）。
- 和 BC 的差别（价格、折扣、参考）：价格列表只有采购、只有资产类型「商品」（没有商品折扣组、总账科目、资源），没有价格工作表、「建议行 / 复制行 / 验证行」、价格含增值税和「允许行折扣 / 允许发票折扣」开关；有效的价格列表不能直接编辑（BC 的默认）；改订单日期时原型重新取价（BC 只提示要手工更新行）；总账科目行的折扣不单独过账（原型的科目没有一般产品过账组，留在行金额里）；服务费行的增值税产品过账组取单据第一行的（BC 取科目的）；单据合计里的发票折扣金额桌面不能直接改；已过账行不记「允许发票折扣」；商品参考没有客户类型和参考类型为空的「通用」参考，多个商品用同一参考编号时取第一个（BC 弹出列表选）。

## 7. 银行

菜单（模块「银行」）：

| 分组 | 页面 id | 标题 | BC | 类型 | path |
|---|---|---|---|---|---|
| 银行账户 | bank.accounts | 银行账户 | Bank Accounts | List，可录入 | /bank/accounts |
| 银行账户 | bank.ledger-entries | 银行账户分类账分录 | Bank Account Ledger Entries | List | /bank/ledger-entries |
| 对账 | bank.reconciliations | 银行对账 | Bank Account Reconciliations | List | /bank/reconciliations |
| 对账 | bank.payment-reconciliation-journals | 付款对账日记账 | Payment Reconciliation Journals | List | /bank/payment-reconciliation-journals |
| 对账 | bank.statements | 银行对账单 | Bank Account Statement List | List | /bank/statements |

不进菜单的（从别的页面链接过去；`parent` 是返回时的列表）：

| 页面 id | 标题 | BC | 类型 | parent |
|---|---|---|---|---|
| bank.account.card | 银行账户卡片 | Bank Account Card | Card，可录入 | bank.accounts |
| bank.payment-reconciliation-journal | 付款对账日记账 | Payment Reconciliation Journal | Document，可录入 | bank.payment-reconciliation-journals |
| bank.reconciliation | 银行账户对账 | Bank Acc. Reconciliation | Document，可录入 | bank.reconciliations |
| bank.statement | 银行对账单 | Bank Account Statement | Document | bank.statements |

- 银行账户、银行账户对账、付款对账日记账（`Bank.cs`、`BankReconciliation.cs`、`UiDataBank.cs`、`UiWriteBank.cs`）：建议行、导入对账单、自动匹配、转到一般日记账、过账（可预览）。

## 8. 存货（BC：Inventory）

菜单（模块「存货」）：

| 分组 | 页面 id | 标题 | BC | 类型 | path |
|---|---|---|---|---|---|
| 商品 | inv.items | 商品 | Items | List | /inv/items |
| 商品 | inv.categories | 商品类别 | Item Categories | List | /inv/categories |
| 商品 | inv.templates | 商品模板 | Item Templates | List | /inv/templates |
| 商品 | inv.charges | 商品附加费 | Item Charges | List，可录入 | /inv/charges |
| 商品 | inv.locations | 地点 | Locations | List，可录入 | /inv/locations |
| 商品 | inv.uoms | 计量单位 | Units of Measure | List，可录入 | /inv/uoms |
| 日记账 | inv.item-journal | 商品日记账 | Item Journals | Journal，可录入 | /inv/item-journal |
| 日记账 | inv.phys-journal | 实物库存日记账 | Physical Inventory Journals | Journal，可录入 | /inv/phys-journal |
| 日记账 | inv.reclass-journal | 商品重分类日记账 | Item Reclassification Journals | Journal，可录入 | /inv/reclass-journal |
| 日记账 | inv.reval-journal | 重估日记账 | Revaluation Journals | Journal，可录入 | /inv/reval-journal |
| 单据 | inv.transfer-orders | 调拨单 | Transfer Orders | List | /inv/transfer-orders |
| 单据 | inv.posted-transfer-shipments | 已过账调拨发货 | Posted Transfer Shipments | List | /inv/posted-transfer-shipments |
| 单据 | inv.posted-transfer-receipts | 已过账调拨收货 | Posted Transfer Receipts | List | /inv/posted-transfer-receipts |
| 组装 | inv.assembly-orders | 组装单 | Assembly Orders | List | /inv/assembly-orders |
| 组装 | inv.posted-assembly-orders | 已过账组装单 | Posted Assembly Orders | List | /inv/posted-assembly-orders |
| 账簿 | inv.item-ledger | 商品分类账分录 | Item Ledger Entries | List | /inv/item-ledger |
| 账簿 | inv.value-entries | 价值分录 | Value Entries | List | /inv/value-entries |
| 账簿 | inv.reservations | 预留分录 | Reservation Entries | List | /inv/reservations |
| 账簿 | inv.tracking-nos | 序列号/批号信息 | Serial No. / Lot No. Information List | List | /inv/tracking-nos |
| 账簿 | inv.item-tracing | 商品追踪 | Item Tracing | List | /inv/item-tracing |
| 仓库 | inv.bins | 库位 | Bins | List，可录入 | /inv/bins |
| 仓库 | inv.bin-contents | 库位内容 | Bin Contents | List，可录入 | /inv/bin-contents |
| 仓库 | inv.warehouse-entries | 仓库分录 | Warehouse Entries | List | /inv/warehouse-entries |
| 计划 | inv.requisition | 申请工作表 | Requisition Worksheets | Journal，可录入 | /inv/requisition |
| 计划 | inv.availability | 商品可用量 | Item Availability by Period | List | /inv/availability |
| 报表 | inv.valuation | 存货估价 | Inventory Valuation | Report | /inv/valuation |
| 报表 | inv.valuation-cost-spec | 库存估价 - 成本明细 | Inventory Valuation - Cost Spec. | Report | /inv/valuation-cost-spec |
| 报表 | inv.received-not-invoiced | 收货未开票 | Received Not Invoiced | Report | /inv/received-not-invoiced |
| 报表 | inv.landed-cost | 到岸成本明细 | Landed cost (supplement) | Report | /inv/landed-cost |
| 报表 | inv.cost-composition | 成本构成 | Value Entries (by date, cumulative) | Report | /inv/cost-composition |
| 期末 | inv.adjust-cost | 调整成本 - 商品分录 | Adjust Cost - Item Entries | Report，处理作业 | /inv/adjust-cost |
| 期末 | inv.post-inventory-cost | 过账存货成本到总账 | Post Inventory Cost to G/L | Report，处理作业 | /inv/post-inventory-cost |
| 期末 | inv.post-value-entry-to-gl | 过账值分录到总账 | Post Value Entry to G/L | List | /inv/post-value-entry-to-gl |
| 期末 | inv.gl-reconciliation | 存货 - 总账对账 | Inventory - G/L Reconciliation | Report | /inv/gl-reconciliation |

不进菜单的（从别的页面链接过去；`parent` 是返回时的列表）：

| 页面 id | 标题 | BC | 类型 | parent |
|---|---|---|---|---|
| inv.assembly-boms | 组装物料清单 | Assembly BOM | List，可录入 | inv.item.card |
| inv.assembly-order | 组装单 | Assembly Order | Document，可录入 | inv.assembly-orders |
| inv.availability-by-variant | 商品可用量（按变体） | Item Availability by Variant | List | inv.item.card |
| inv.item-planning | 商品补货和计划参数 | Item Card (Replenishment / Planning) | List，可录入 | inv.item.card |
| inv.item-references | 商品参考 | Item References | List，可录入 | inv.item.card |
| inv.item-uoms | 商品计量单位 | Item Units of Measure | List，可录入 | inv.item.card |
| inv.item-variants | 商品变体 | Item Variants | List，可录入 | inv.item.card |
| inv.item.card | 商品卡片 | Item Card | Card，可录入 | inv.items |
| inv.posted-assembly-order | 已过账组装单 | Posted Assembly Order | Document | inv.posted-assembly-orders |
| inv.posted-transfer-receipt | 已过账调拨收货 | Posted Transfer Receipt | Document | inv.posted-transfer-receipts |
| inv.posted-transfer-shipment | 已过账调拨发货 | Posted Transfer Shipment | Document | inv.posted-transfer-shipments |
| inv.skus | 库存单位 | Stockkeeping Units | List，可录入 | inv.item-planning |
| inv.transfer-order | 调拨单 | Transfer Order | Document，可录入 | inv.transfer-orders |

**多计量单位（照 BC）**：每个商品有基本计量单位（每单位数量 1，库存和成本都按它记）和其他商品计量单位。商品上的采购 / 销售计量单位是采购行 / 销售行的默认单位（不填 = 基本单位）。采购单据行（默认采购计量单位）、商品日记账和重分类日记账行、调拨单行（默认基本单位）有「单位代码」（查找数据源 `item-uoms?item={编号}`）和只读的「单位数量」「数量（基本）」；数量、待收货 / 待开票 / 已收货 / 已开票数量、直接单位成本 / 单位金额都按行上的单位，换单位时成本按单位成本 × 单位数量重算，过账过的行不能换单位。过账换算成基本单位：数量（基本）= 数量 × 单位数量，舍入到 0.00001；商品分类账分录总是基本单位，每基本单位成本 = 行金额 ÷ 数量（基本）；已过账行记下单位代码、单位数量和按单位的数量（显示在已过账单据上）。实物库存日记账只按基本单位。商品计量单位用在未过账单据、日记账或已过账行上后不能改每单位数量、不能删除；基本单位、采购 / 销售计量单位不能删除。和 BC 的差别：没有按计量单位的重量 / 体积、单位舍入精度和条码；采购 / 销售计量单位在「商品计量单位」页上勾（商品卡片原型只读）；实物库存日记账不能换单位。

**标准成本和重估（照 BC；代码 `StandardCost.cs`、`Revaluation.cs`、`UiWriteRevaluation.cs`）**：
- 标准成本：计价方法「标准」的商品，入库（采购发票、收货、正调整）按标准成本 × 数量（基本）记存货；实际直接成本照常过账（价值分录类型「直接成本」：发票、收货的发票、附加费），和标准成本的差额是同一条商品分类账分录上的「差异」价值分录，借 / 贷存货科目、对方记存货过账设置上的**采购差异科目**（BC：Purch. Variance Account，地点 × 存货过账组）。收货的预期成本就是标准成本，开票时冲预期、记实际、差额记差异；附加费分配到标准成本商品全部转差异；正调整按标准成本入库（日记账不能改单位金额，没有差异）。出库按库存的成本（标准成本商品就是标准成本，重估后是重估后的成本）。商品卡片的单位成本 = 标准成本。标准成本为 0 的标准成本商品不能入库；有库存时不能直接改标准成本，也不能改成或改掉标准计价。
- 采购差异科目：新建账簿的科目表加 640105 采购差异（组装的材料差异 640106 同样），补到每一行存货过账设置上；没填时过账标准成本商品报「存货过账设置 … 没有填采购差异科目」。桌面没有存货过账设置页。
- 重估日记账 `inv.reval-journal`（数据源 `reval-journal-lines?batch=`、`reval-journal-batches`；写入 `reval-journal-lines`，键 `lineNo`，参数 batch）：「计算存货价值」（`run reval-calculate-inventory-value`，参数 batch、postingDate、calcBase = item / entry、byLocation、item、location，来自筛选栏）按过账日期的库存和成本重放算出的价值填「数量」「单位成本（计算）」「存货价值（计算）」；平均、标准成本商品总是按商品一行，先进先出、个别计价可按地点或按商品分类账分录（每条未结入库分录一行）；已在批里的商品 / 地点 / 分录不重复加。行可改过账日期、单据号（REV-001 …）、商品（手工新建行按过账日期计算）、地点 / 应用到分录（只限先进先出、个别计价）、单位成本（已重估）、存货价值（已重估）、金额、原因代码、维度。「过账」/「预览过账」（`run reval-journal-post`，同一段过账代码）：每行重新计算，库存数量变了就报错；这一行覆盖的每条未结入库分录记一条「重估」价值分录，使它的剩余数量值剩余数量 × 重估后的单位成本（最后一条吃舍入），借 / 贷存货科目、对方记存货调整科目（一般过账设置：空业务组 × 商品的产品组）；标准成本商品的标准成本改成重估后的单位成本；同一单据号 + 过账日期一个过账记录（来源代码 REVALJNL）。成本重放按日期放进重估：先进先出的那一层、平均 / 标准的那个存货科目池、个别计价的那个批号 / 序列号加上重估金额，之后的出库按新成本（已过账的、日期在重估之后的出库由「调整成本」调整），之前的出库不变。
- 价值分录页「分录类型」显示直接成本 / 差异 / 重估（筛选「显示」加差异、重估）；预览过账的价值分录表加分录类型；商品卡片去掉「按移动平均计算」的说明，加「采购差异科目」。
- 和 BC 的差别：没有标准成本工作表（改标准成本走重估日记账）、没有间接成本 % / 间接费用率（舍入、间接成本类型只是枚举）、只有采购差异（没有生产的材料 / 产能 / 间接费用差异）；采购贷项、退货发货不记差异（按标准成本出、差额照旧记销售成本）；只重估已全部开票的库存（有收货未开票的分录就报错）；平均成本商品按存货科目池重估（原型的平均成本本来就按存货科目分池），不能按地点；重估不检查以后有没有按旧成本应用过的分录（BC 会限制），由调整成本把差额带到之后的出库。

**补货计划（照 BC 的申请工作表；代码 `Planning.cs`、`UiWritePlanning.cs`、`UiDataPlanning.cs`）**：
- 参数：商品卡片「补货」「计划」快速选项卡的补货系统（采购；调拨只在库存单位上）、供应商编号、提前期计算（日期公式，空 = 采购时取供应商卡片的）、再订购策略（固定再订购数量 / 最大数量 / 批对批 / 订单 / 空 = 不计划）、安全库存数量、再订购点、再订购数量、最大库存、最小 / 最大订单数量、订单倍数；数量都按基本计量单位。商品卡片原型只读，所以照 `inv.item-uoms` 的做法放在可录入的 `inv.item-planning`（写入 `item-planning`，键 `itemNo`），改动记变更日志；卡片上这些字段和「采购订单数量」显示真实数据。库存单位（`inv.skus`，写入 `sku`，键 `itemNo` + `locationCode`；「新建」从商品卡片复制到还没有库存单位的地点）按地点替代商品卡片的参数，可选调拨和调出地点代码；没有变体。
- 计划单元：每个有策略的库存单位（它的地点），每个有策略的商品（没有库存单位的地点合在一起；新订单放在供应商卡片的地点，不在其中就取第一个）。
- 「计算计划」（`run req-calculate-plan`，参数 batch、startingDate、endingDate（空 = 开始日期 + 3 个月）、item、location）：预计可用量 = 库存 + 到结束日期为止的未收货采购订单（按行的预计收货日期）+ 调入（含在途）+ 其他批的工作表行 − 未发货的调出 − 未发货的采购退货订单 − 同一次计划里建议的调拨（调出地点的需求；调拨单元先算）。原型没有销售订单，所以没有销售需求。这个批里被计划的商品原来的行先删掉再生成。新建：固定再订购数量 = 不高于再订购点或低于安全库存时订再订购数量，不够高于再订购点就订它的倍数；最大数量 = 同样触发，补到最大库存；批对批 = 低于安全库存时补到安全库存（没有需求）；订单 = 只补负数。再按最小订单数量、订单倍数向上取整，超过最大订单数量拆成几行。订单日期 = 开始日期，到期日 = 订单日期 + 提前期；采购行用商品的采购计量单位（大于基本单位时取整到整单位），直接单位成本 = 当前平均成本；没有供应商的行不勾接受。多余供应：预计可用量超过溢出水平（最大库存；固定 = 再订购点 + 再订购数量；批对批 = 安全库存；订单 = 0）时，从最晚的未结采购订单行开始减（按订单倍数取整、不低于最小订单数量），整行多余且没收过货 = 取消，否则更改数量；只改状态「未结」的订单。
- 行可改：接受操作消息、编号（手工新建行带出补货系统、供应商、单位、成本和到期日）、说明、地点、数量（更改数量的行改成 0 = 取消）、单位、直接单位成本、到期日 / 订单日期（只限新建）、供应商、补货系统、调出地点。「计划说明」列（原型补充）写为什么这样建议。
- 「执行操作消息」（`run req-carry-out`，参数 batch，先确认）：勾了接受的新建采购行每个供应商 + 地点一张采购订单草稿（`NewDraft` / `SetVendor` / `SetLineNo` / `SetLineUom` / `SetQuantity`，订单日期取最早、预计收货日期取各行到期日），新建调拨行每个调出 + 调入地点一张调拨单（`NewTransferOrder`），更改数量改采购订单行的数量，取消删掉行（订单没行了就删订单）；处理过的行从工作表删除，打开生成的单据（多张时打开采购订单 / 调拨单列表）。一步出错全部回滚。计划和执行都不过账、不动总账。
- 「商品可用量」（数据源 `item-availability?endingDate=&location=&item=&all=`）：每个商品的库存、计划收货、计划中的收货、总需求、预计可用余额、再订购点和「需要补货」。
- 起始数据：新建的 KH 账簿给水泥（固定再订购数量 100 / 150，安全库存 20，Golden Cement，7D）、新鲜蔬菜（最大数量 200 → 1,000，倍数 50，2D，Kampot Farm）、进口钢卷（批对批，安全库存 10，Siam Steel Coil，1M）设参数（`Demo/PlanningDemo.cs`）。没有计划数据时账簿文件和以前一样。
- 和 BC 的差别：没有销售 / 生产 / 装配需求和预测，只按到结束日期的总量算（不按日期逐笔排，没有重新计划、订单跟踪、抑制期间 / 数量、计划灵活性、时间段）；不改已发布或待审批的采购订单；调拨的提前期只用库存单位的提前期计算（没有调拨路线、运输时间）；商品卡片没有调拨（BC 也是），库存单位没有变体；采购行的单价取平均成本（BC 取采购价格 / 上次直接成本），外币供应商也是本位币单价；一个工作表模板（申请），没有计划工作表。

**组装（照 BC 的按库存组装；代码 `Assembly.cs`、`UiWriteAssembly.cs`、`UiDataAssembly.cs`）**：
- 组装物料清单（`inv.assembly-boms`，数据源 `assembly-bom?item=`，写入 `assembly-bom`，键 `lineNo`，参数 item）：商品组件的编号、说明、每单位数量（组装 1 个基本单位要多少）、单位代码（组件的商品计量单位，如 冷轧钢板 8 千克 = 0.008 吨）、位置；组件只能是库存商品，不能循环（组件不能直接或间接由这个商品组装，按物料清单和已过账的组装查）。「计算标准成本」（`run assembly-calc-std-cost`，参数 item）= Σ 每单位数量（基本）× 组件的单位成本（标准成本商品取标准成本，其他取平均成本 / 最近直接成本；本身是组装商品、有物料清单、没有库存的取它自己的卷积 = 多层），写到商品卡片的标准成本（标准成本商品有库存时拒绝，用重估日记账）；「计算单位成本」（`run assembly-calc-unit-cost`）只报卷积结果（原型的单位成本按库存算，不存）。物料清单改动记变更日志；用在物料清单或组装单行上的商品计量单位不能改每单位数量。
- 商品卡片：补货系统加「组装」（在「补货和计划参数」或库存单位上选），组装策略固定「按库存组装」，「组装物料清单」「组装单数量」「组装组件数量」显示真实数据；按钮「组装物料清单」「组装单」。
- 组装单（`inv.assembly-orders` / `inv.assembly-order`，数据源 `assembly-orders?status=`、`assembly-order?no=`；写入 `assembly-order` 键 `no`、`assembly-order-line` 键 `lineNo` 参数 no；动作 `assembly-new`、`assembly-release`、`assembly-reopen`、`assembly-refresh-lines`、`assembly-post`（预览走同一段过账代码））：表头商品、数量、待组装数量、已组装 / 剩余数量、地点、过账日期、到期日、开始 / 结束日期、状态（未结 / 已发布）、产出的批号 / 序列号 / 到期日期；选商品时按物料清单展开行（「刷新行」重新展开），行数量 = 表头数量 × 每单位数量，待消耗数量 = 待组装数量 × 每单位数量（可改）；行可改编号、地点、单位代码、每单位数量、待消耗数量、批号 / 序列号（不写批号按到期日先出）。发布后只能改过账日期、待组装 / 待消耗数量和追踪。编号系列 AO。
- 过账：一张「组装单」单据（GlKind.Assembly，编号 PAO，来源代码 ASSEMBLY），走过账引擎：每个组件（和批号 / 序列号）一条负的「组装消耗」商品分类账分录，按组件自己的计价方法出库（先进先出成本层、平均成本池、标准成本、个别计价的批号 / 序列号）；成品一条正的「组装产出」分录，成本 = 这次消耗的成本合计（成本重放先算组件、再算成品）。总账（照 BC）：消耗 贷 组件存货科目 / 借 存货调整科目（一般过账设置：空业务组 × 组件的产品组），产出 借 成品存货科目 / 贷 存货调整科目；存货调整科目相同时净额为 0，只在存货科目之间转、不进损益。标准成本的成品按标准成本入库：直接成本 = 消耗成本，差额是「差异」价值分录，借 / 贷存货、对方记**材料差异科目**。可以分批过账；过账后待组装数量 = 剩余数量，全部组装后组装单删除。已过账组装单（`posted-assembly-orders`、`posted-assembly-order?no=`）显示成品数量和成本（组件成本、直接成本、材料差异、调整后）和每个组件的出库成本。商品分类账分录页「分录类型」加组装消耗 / 组装产出。
- 成本以后变（组件发票和收货的预期成本不同、附加费、重估、组件自己的调整）：成本重放让组装产出跟着消耗变，「调整成本」把差额记到消耗、产出和之后卖出 / 调走的成品（一次运行逐层传到底）；标准成本的成品不改存货价值，记一对价值分录：直接成本（对存货调整科目）+ 材料差异（对材料差异科目）。
- 计划：补货系统「组装」的商品，申请工作表「计算计划」照常按再订购策略建议新建行（单位成本 = 现在的单位成本，没库存时取卷积），没有物料清单的行不勾接受；「执行操作消息」每行建一张组装单（开始日期 = 订单日期，到期日 = 到期日，按物料清单展开）。预计可用量加上组装单的产出（按到期日）、减去组装单行要消耗的组件（按行的到期日）。
- 和 BC 的差别：只有按库存组装（没有按订单组装和销售行上的组装）；组件只有商品（没有资源、文本行，也就没有资源 / 间接费用成本和产能差异，只有材料差异）；表头数量固定为成品的基本计量单位；没有撤销组装（已过账组装单不能冲销，用商品日记账调整）、没有组装可用量检查和警告（库存不够的非追踪组件照样过账，按负库存的规则计成本）、没有库位和仓库拣货；一次过账的成品只能一个批号或一个序列号；「计算单位成本」不改商品卡片（原型的单位成本按库存算）；计划只有补货（没有按组装需求逐日排的计划）。

**库位和预留（照 BC 的基础仓库和预留；代码 `Warehouse.cs`、`Reservations.cs`、`UiDataWarehouse.cs / UiWriteWarehouse.cs`）**：
- 库位：地点上「库位强制」（Bin Mandatory）和「默认库位」（`inv.locations` 可录入，写入 `location` 键 `code`；地点有库存时不能改库位强制，BC 是有未结商品分类账分录时不能改）。库位（`inv.bins`，数据源 `bins?location=`，也是各行库位查找的数据源；写入 `bin` 键 `locationCode` + `code`，参数 location）：代码、说明、空、冻结移动、默认库位；「新建」按上一个代码续号（A-03 → A-04），没用过的库位可以改代码，有库存的、是默认库位的不能删。库位内容（`inv.bin-contents`，数据源 `bin-contents?location=&bin=&item=`，写入 `bin-content` 键 `locationCode` + `binCode` + `itemNo`）：数量 = 仓库分录之和，加上手工建的行（固定、默认；每个商品在一个地点一个默认）；数量为 0 又不固定 / 默认的行不显示，有数量的行不能删、不能改库位或商品。
- 仓库分录（`inv.warehouse-entries`，数据源 `warehouse-entries?location=&bin=&item=&doc=`）：库位强制的地点上每条商品分类账分录同时写一条（同一段过账代码 `PostCore → PostWhse`，只追加；分录类型 正调整 / 负调整 / 移动 = 同一地点内库位之间的重分类）；预览过账多一张「仓库分录」表。所以每个库位强制地点的仓库分录合计 = 它的商品分类账数量。
- 行上的库位代码：采购订单 / 发票 / 退货订单的商品行（`binCode`）、商品日记账和实物库存日记账（`binCode`）、重分类日记账（`binCode` 调出、`newBinCode` 调入；查找数据源 `bins?location={行的地点}`。填商品或改地点时带出默认库位：商品在这个地点的默认库位内容，否则地点的默认库位；过账时行上还是空的也这样取，再没有就报错。库位代码只能是行的地点的库位；不要求库位的地点写了库位代码就报错。出库让库位（按批号 / 序列号）的数量变负就拒绝（BC 只在要求的地点检查，原型总是检查）；冻结移动的库位不能进出。实物库存日记账「计算库存」在库位强制的地点按仓库分录每个库位（和批号 / 序列号）一行。冲销单据回到原来的库位（调拨的冲销调换两个库位）。
- 预留：原型没有销售订单，可预留的需求是调拨单行（从调出地点发货）和组装单行（消耗组件）；供应是同一地点的库存（还有剩余数量的商品分类账分录）和那个地点的未收货采购订单行。行上「预留」（`run reserve`，参数 demandType = transfer / assembly、no、lineNo，可选 entryNo 只从这条分录预留、source = inventory / purchase；BC 的自动预留）：先库存（最早的入库分录，批号按到期日），不够再采购订单行（预计收货日期最早的）；「取消预留」（`run reserve-cancel`；预留分录页上的 `run reservation-cancel` 参数 entryNo）。行显示「预留数量」，采购订单行显示被预留的数量。预留分录（`inv.reservations`，数据源 `reservation-entries?item=&location=&demandNo=&supplyNo=`）一行一对需求 ↔ 供应，状态总是「预留」。
- 预留的效果：预留的库存不再给别的需求——别的出库（任何单据、日记账）让这个商品在这个地点的库存低于已预留的库存就被拒绝。过账需求时先出预留的部分：先进先出商品应用到预留的商品分类账分录（出库取那一层的成本，BC 预留形成的固定应用），批号 / 序列号商品出那个批号 / 序列号；预留随之用掉。采购订单行收货后，预留转到收货的商品分类账分录上（收得少就拆开）。需求或供应删掉、减少、换地点后，多出的预留自动取消（每次桌面写入 / 动作后同步，从最新的预留减起）。商品可用量加「库存预留数量」「可用库存」（库存 − 库存预留数量）「采购订单预留数量」；预留只是把已有的供应和需求配对，两边已经各算一次，所以预计可用余额和申请工作表的建议不变（不重复扣）。
- 起始数据：新建的 KH 账簿加一个地点「立体仓」（库位强制，库位 A-01 / A-02 / A-03，默认库位 A-01，存货过账设置抄金边仓，`Demo/WarehouseDemo.cs`）。
- 和 BC 的差别：只有基础仓库的库位（没有区域、库位类型、库位排名、最大数量 / 体积、仓库收货 / 发货 / 拣货 / 上架单据、移库工作表；同一地点内移库用重分类日记账）；组装的消耗 / 产出库位取默认库位（BC 取地点的「到组装库位」/「从组装库位」）；库位内容没有计量单位和最小 / 最大数量；预留只有调拨单行和组装单行的需求（没有销售订单、生产、服务、作业），供应只有库存和采购订单行（没有调入、组装产出作为供应）；不检查供应日期是否早于需求日期；只有「预留」状态（没有订单跟踪、剩余量、预留优先级、需求时自动预留）；平均 / 标准成本商品的预留只保证数量（出库仍按平均成本，不形成成本应用）；别的出库要动用预留的库存时直接拒绝（BC 会让未预留的出库避开预留的分录）；计划「多余供应」可能取消被预留的采购订单行，预留随之取消（BC 不动被预留的供应）。

**商品变体（照 BC 的 Item Variants；代码 `PurchPricing.cs`、`UiDataPurchPricing.cs / UiWritePurchPricing.cs`）**：
- 商品卡片「商品 › 变体」打开 `inv.item-variants`（数据源 `item-variants?item=`，也是各行「变体代码」的查找；写入 `item-variant` 键 `code`，参数 item）：代码（最多 10 个字符，存大写）、说明、已冻结；库存、库存价值、采购订单数量是原型补充。用在分录、单据行、价格列表、商品参考或商品供应商目录上的变体不能改代码、不能删除（可以冻结）。`Item.Variants` 为空的商品和以前一样。
换商品时清空，冻结的变体不能选。过账时记到 `GlLine.VariantCode`、商品分类账分录和价值分录（`Ile.VariantCode`、`ValueEntry.VariantCode`，空就不写）；调拨的在途 / 调入分录、撤销收货的分录带同一个变体。已过账单据（采购收货 / 发票 / 贷项、调拨发货 / 收货）、商品分类账分录页（加「变体」筛选，「-」= 没有变体）、价值分录页都显示变体代码。
- 成本：成本重放（`GlBook.Replay`）把一个商品的分录按变体分成各自的成本单位（BC 的成本键：商品 + 变体 + 地点）——先进先出的成本层本来按地点，平均成本池本来按存货科目，现在都在变体之内；剩余数量、重估的价值分录也按变体。商品的分录都没有变体时就是一个单位，和以前完全一样。
- 库存：商品卡片「库存」加「按变体的库存」（原型补充，点开）；「可用量 › 按变体」打开 `inv.availability-by-variant`（数据源 `item-availability-by-variant?item=&location=`：库存、计划收货 = 未收货采购订单（选地点时加调入）、总需求 = 选地点时的调出、预计可用余额）；存货估价加「按变体细分」（`inventory-valuation?byVariant=true`，每个商品 × 变体一行，规则不变）；实物库存日记账「计算库存」每个变体一行。
- 起始数据：新建的 KH 账簿加先进先出商品 瓷砖（单位 平方米，箱 = 1.44 平方米）和变体 60X60 / 80X80，没有库存（`Demo/PurchPricingDemo.cs`）。
- 和 BC 的差别：组装、计划、预留、库位内容不看变体（组装单、申请工作表、库存单位没有变体；预留和库位按商品）；出库的批号按 FEFO 选时不看变体；重估日记账的平均成本商品仍按商品一行（各变体的池合在一起）；没有「新变体代码」（重分类日记账不能换变体，BC 也没有）；BC 的「库存」FactBox 和按变体的可用量是分期间的，原型只有一个日期。

**期末成本（照 BC；代码 `InventoryPosting.cs`、`UiDataInventoryPeriodEnd.cs / UiWriteInventoryPeriodEnd.cs`）**：
- 存货设置 `setup.inventory`（path `/setup/inventory`，进「设置 › 过账设置」；数据源 `inventory-setup`，写入 `inventory-setup`、`inventory-setup-line` 键 `genBus` + `genProd`）：自动成本过账（Automatic Cost Posting）、预期成本过账到总账、自动调整成本（Automatic Cost Adjustment：从不 / 天 / 周 / 月 / 季度 / 年 / 始终）；平均成本计算类型 / 期间只显示（固定按商品、按天）；行是一般过账设置里有销售成本或直接成本应用科目的行（采购科目、直接成本应用科目可改、存货应计（暂估）、销售成本、存货调整）。过账值分录到总账里还有分录时不能把自动成本过账改回「是」。
- 自动成本过账 = 否：商品过账（采购收货 / 发票 / 贷项、附加费、销售、商品日记账、调拨、组装、重估、调整成本、撤销收货）照常写价值分录，成本的总账行（存货 / 存货（暂估）对 销售成本、存货调整、直接成本应用、存货应计（暂估）、差异科目）不进总账，进「过账值分录到总账」（BC 表 5811，账簿文件里的 `PostValueEntryToGl`，原型把要记的总账行算好存在行上）；价值分录的「已过账到总账的成本」「已过账到总账的预期成本」是 0，商品卡片「成本已过账到总账」= 否。采购发票（开收货的发票、贷退货发货的贷项）这时照 BC：单据过账时借采购科目、贷应付账款，存货成本以后借存货、贷直接成本应用科目（一般过账设置要填直接成本应用科目，否则过账报错）；自动成本过账 = 是时原型照旧把存货直接对应付账款，不经采购 / 直接成本应用。单据预览过账多一张「待过账到总账」表。
- 过账存货成本到总账 `inv.post-inventory-cost`（BC 报表 1002，`run post-inventory-cost-to-gl`，参数 postMethod = perEntry / perPostingGroup、documentNo、itemNoFilter、postingDateTo）：按分录 = 每条价值分录一笔总账交易，单据编号、日期、说明、维度都是原来的；按过账组 = 每个过账日期一笔交易，同一科目 + 地点 + 维度的行合并，单据编号用请求页填的（必填）。调拨的两条腿一起过账（每笔交易里按科目 + 商品再合并，和过账时一样）。来源代码 INVTPCOST（第一次运行时加到来源代码表）。过账日期要在允许过账期间内。「测试报表」= 只预览（BC 不勾「过账」时的测试报表）：要记的总账分录和「过账的价值分录」表；「确定」先预览再过账。过账值分录到总账 `inv.post-value-entry-to-gl`（数据源 `post-value-entry-to-gl?item=`）列出还在等的。
- 调整成本 `inv.adjust-cost`（BC 报表 795，`run adjust-cost`，参数 itemNoFilter（多个用 | 分开）、itemCategoryFilter（含下级类别），预览走同一段代码）：请求页没有「过账到总账」——新版 BC 去掉了，调整的价值分录按自动成本过账记总账或进过账值分录到总账。商品卡片的「调整成本 - 商品分录」「成本已调整」「待调整成本」打开时商品编号筛选已填好。
- 自动调整成本：不是「从不」时，每次过账（`GlBook.Post`）后，过账日期 ≥ 工作日期减一天 / 一周 / 一个月 / 一个季度 / 一年（始终 = 不看日期）就对这次过账的商品运行调整成本（同一次过账里，失败就整个不过账）。
- 总账 - 商品分类账关系（BC 表 5823，账簿文件里的 `GlItemRelations`：总账分录编号、价值分录编号、总账登记编号）：从现在起每次为价值分录记总账（过账、调整成本、过账存货成本到总账）都写；一条总账分录为几条价值分录记的（调拨合并、按过账组）就写几条。价值分录页「总账」（`gl.entries?valueEntryNo=`）看选中价值分录的总账分录；总账分录页「价值分录」（`inv.value-entries?glEntryNo=`）反过来。
- 存货 - 总账对账 `inv.gl-reconciliation`（BC 页面 5845，数据源 `inventory-gl-reconciliation?from=&to=&item=&location=`）：行 = 存货、存货（暂估）、直接成本应用、采购差异、存货调整、存货应计（暂估）、销售成本、材料差异、合计（原型没有生产和销售发货，在制品、间接费用、产能 / 外包 / 制造费用差异、销售成本（暂估）不列）；每行的科目取自存货过账设置 / 一般过账设置，一个科目只算在第一行。列：存货 = 价值分录按科目记（或要记）的成本（实际成本记存货科目和对方科目，已过账到总账的预期成本记暂估科目），总账 = 这些科目的余额（不含年末结转损益），差额，警告（差额不为 0 时，原因：还没过账到总账的成本、不是价值分录过账的总账分录、科目同时是采购科目等）。选商品 / 地点时总账栏经总账 - 商品分类账关系取（一条分录为几条价值分录记的按各自金额分）。点存货栏看价值分录（`reconRow` 筛选），点总账栏看总账分录。存货估价的「存货 - 总账对账」按钮打开它（结束日期带过去）。
- 和 BC 的差别：总账科目在商品过账时按当时的过账设置算好存起来（BC 在运行报表 1002 时才查过账设置，中途改了过账设置会不同）；自动成本过账 = 是时采购发票不经采购 / 直接成本应用科目；对账的合计行存货栏不为 0（采购发票那一边是应付账款），直接成本应用科目和采购科目是同一个科目时这一行有差额和警告（起始账簿的附加费：采购科目 1401，直接成本应用科目 1408）；按过账组只按科目 + 地点 + 维度合并（BC 按存货过账组、一般过账组）；没有「过账到总账」请求选项、没有「按商品汇总调整」的报表打印。

原生页进菜单：在 JSON 里写一个只有 `"native": true`、`path`、`title`、`bcName`、`menu` 的描述，菜单就把原生页放到指定位置。

## 9. 税务（增值税和预扣税）

菜单（模块「税务」）：

| 分组 | 页面 id | 标题 | BC | 类型 | path |
|---|---|---|---|---|---|
| 账簿 | tax.vat-entries | 增值税分录 | VAT Entries | List | /tax/vat-entries |
| 报表 | tax.vat-statement | 增值税报表 | VAT Statement | List，可录入 | /tax/vat-statement |
| 申报 | tax.vat-returns | 增值税申报 | VAT Returns | List | /tax/vat-returns |
| 申报 | tax.vat-return-periods | 增值税申报期间 | VAT Return Periods | List | /tax/vat-return-periods |
| 期末 | tax.vat-settlement | 计算并过账增值税结算 | Calc. and Post VAT Settlement | List | /tax/vat-settlement |
| 预扣税 | tax.wht-entries | 预扣税分录 | WHT Entries | List | /tax/wht-entries |
| 预扣税 | tax.wht-report | 预扣税报表 | WHT Report | Report | /tax/wht-report |
| 预扣税 | setup.wht-posting | 预扣税过账设置 | WHT Posting Setup | List，可录入 | /setup/wht-posting |
| 预扣税 | setup.wht-bus-groups | 预扣税业务过账组 | WHT Business Posting Groups | List，可录入 | /setup/wht-bus-groups |
| 预扣税 | setup.wht-prod-groups | 预扣税产品过账组 | WHT Product Posting Groups | List，可录入 | /setup/wht-prod-groups |
| 预扣税 | tax.wht-parties | 往来方预扣税 | Vendors / Customers – WHT Bus. Posting Group | List，可录入 | /tax/wht-parties |
| 设置 | tax.vat-statement-names | 增值税报表名称 | VAT Statement Names | List，可录入 |  |

不进菜单的（从别的页面链接过去；`parent` 是返回时的列表）：

| 页面 id | 标题 | BC | 类型 | parent |
|---|---|---|---|---|
| tax.vat-return | 增值税申报 | VAT Return | Document，可录入 | tax.vat-returns |

- 增值税：增值税分录、增值税报表（行可编辑，按期间算金额，可切换申报币种）、增值税申报期间和申报（建议行、发布、提交、接受、关闭）、计算并过账增值税结算（`GlVat.cs`、`UiDataVat.cs`、`UiWriteVat.cs`）。设置照 Odoo（分配行带科目和报表标签），操作照 BC。
- 预扣税：预扣税过账设置（卡片和分配行）、业务 / 产品过账组、往来方的预扣税业务过账组、预扣税分录和月度预扣税报表（`Wht.cs`、`WhtJournal.cs`、`UiDataWht.cs`、`UiWriteWht.cs`）。付款日记账的付款行按发票的预扣税算出预扣税额和实付金额，过账付款时记预扣税分录。

## 10. 设置和审批

菜单（模块「设置」）：

| 分组 | 页面 id | 标题 | BC | 类型 | path |
|---|---|---|---|---|---|
| 常规 | setup.general-ledger | 总账设置 | General Ledger Setup | Card，可录入 | /setup/general-ledger |
| 常规 | setup.currency-application | 币种间核销 | Appln. between Currencies | Document，可录入 | /setup/currency-application |
| 常规 | setup.source-codes | 来源代码 | Source Codes | List，可录入 | /setup/source-codes |
| 常规 | setup.reason-codes | 原因代码 | Reason Codes | List，可录入 | /setup/reason-codes |
| 过账设置 | setup.general-posting | 一般过账设置 | General Posting Setup | List，可录入 | /setup/general-posting |
| 过账设置 | setup.inventory-posting | 存货过账设置 | Inventory Posting Setup | List，可录入 | /setup/inventory-posting |
| 过账设置 | setup.inventory | 存货设置 | Inventory Setup | Document，可录入 | /setup/inventory |
| 过账设置 | setup.vat-posting | 增值税过账设置 | VAT Posting Setup | List，可录入 | /setup/vat-posting |
| 过账设置 | setup.gen-bus-groups | 一般业务过账组 | Gen. Business Posting Groups | List，可录入 | /setup/gen-bus-groups |
| 过账设置 | setup.gen-prod-groups | 一般产品过账组 | Gen. Product Posting Groups | List，可录入 | /setup/gen-prod-groups |
| 过账设置 | setup.vat-bus-groups | 增值税业务过账组 | VAT Business Posting Groups | List，可录入 | /setup/vat-bus-groups |
| 过账设置 | setup.vat-prod-groups | 增值税产品过账组 | VAT Product Posting Groups | List，可录入 | /setup/vat-prod-groups |
| 过账设置 | setup.inventory-posting-groups | 存货过账组 | Inventory Posting Groups | List，可录入 | /setup/inventory-posting-groups |
| 过账设置 | setup.customer-posting-groups | 客户过账组 | Customer Posting Groups | List，可录入 | /setup/customer-posting-groups |
| 过账设置 | setup.vendor-posting-groups | 供应商过账组 | Vendor Posting Groups | List，可录入 | /setup/vendor-posting-groups |
| 过账设置 | setup.bank-posting-groups | 银行账户过账组 | Bank Account Posting Groups | List，可录入 | /setup/bank-posting-groups |
| 维度 | setup.default-dimensions | 默认维度 | Default Dimensions | List，可录入 | /setup/default-dimensions |
| 维度 | setup.dimension-values | 维度值 | Dimension Values | List | /setup/dimension-values |
| 付款和催款 | setup.payment-terms | 付款条件 | Payment Terms | List，可录入 | /setup/payment-terms |
| 付款和催款 | setup.reminder-terms | 催款条件 | Reminder Terms | List，可录入 | /setup/reminder-terms |
| 付款和催款 | setup.fin-charge-terms | 财务费用条件 | Finance Charge Terms | List，可录入 | /setup/fin-charge-terms |
| 代码表 | setup.salespeople | 销售员/采购员 | Salespeople/Purchasers | List，可录入 | /setup/salespeople |
| 代码表 | setup.payment-methods | 付款方式 | Payment Methods | List，可录入 | /setup/payment-methods |
| 代码表 | setup.shipment-methods | 运输方式 | Shipment Methods | List，可录入 | /setup/shipment-methods |
| 代码表 | setup.countries | 国家/地区 | Countries/Regions | List，可录入 | /setup/countries |
| 代码表 | setup.languages | 语言 | Languages | List，可录入 | /setup/languages |
| 存货 | setup.locations | 地点 | Locations | List，可录入 | /setup/locations |
| 采购和应付 | setup.purchases-payables | 采购和应付设置 | Purchases & Payables Setup | Document，可录入 | /setup/purchases-payables |
| 审批 | approvals.users | 审批用户设置 | Approval User Setup | List，可录入 | /approvals/users |
| 审批 | approvals.workflows | 工作流 | Workflows | List | /approvals/workflows |
| 审批 | approvals.entries | 审批分录 | Approval Entries | List | /approvals/entries |
| 审批 | approvals.posted-entries | 已过账审批分录 | Posted Approval Entries | List | /approvals/posted-entries |

不进菜单的（从别的页面链接过去；`parent` 是返回时的列表）：

| 页面 id | 标题 | BC | 类型 | parent |
|---|---|---|---|---|
| approvals.requests | 请求待我审批 | Requests to Approve | List |  |
| setup.reminder-levels | 催款级别 | Reminder Levels | List，可录入 | setup.reminder-terms |
| setup.vat-posting-card | 增值税过账设置卡片 | VAT Posting Setup Card | Document，可录入 | setup.vat-posting |
| setup.wht-posting-card | 预扣税过账设置卡片 | WHT Posting Setup Card | Document，可录入 | setup.wht-posting |

- 设置页都是可编辑的列表（SetupTable，`UiWriteSetupTable.cs`）：「新建」先加一个空行，填了决定字段（产品组、代码、编号、开始日期）才写进设置；改一个字段写一个字段；拒绝时标在那个字段上。
- 删除（照 BC）：一般 / 增值税 / 存货过账设置的行在用时拒绝删除；过账组（一般业务 / 产品、增值税业务 / 产品、存货、客户 / 供应商、银行账户、预扣税业务 / 产品）、商品附加费和查找代码（付款条件、付款方式、财务费用条件、催款条件、销售员/采购员、来源代码、原因代码、运输方式、国家/地区、语言）在用时可以删，先确认警告（第 1.14 节）。系统写的来源代码和在用的地点仍拒绝删除。在用的代码不能改名。
- 表格分在 `UiWriteSetupPosting.cs`（过账设置和过账组）、`UiWriteSetupFinance.cs`（付款条件、催款、银行账户过账组、销售员、付款方式、货币汇率）、`UiWriteSetupInventory.cs`（商品附加费、地点）、`UiWriteSetupGl.cs`（总账设置卡片、币种间核销、代码表、默认维度）；只读数据源和 `setup-codes` 查找在 `UiDataSetup.cs`。
- 审批（`approvals.*`，`Approvals.cs`、`UiDataApprovals.cs`、`UiWriteApprovals.cs`）：采购报价 / 订单 / 发票等的审批工作流、审批用户设置、审批分录和已过账审批分录；「请求待我审批」在首页角色中心。
