# 桌面页面骨架规范（采购和应付）

目的：先照 BC 把「采购和应付」模块的页面搭出来，学 BC 的页面长什么样。**后端不管**：骨架页不取数据，只显示结构。以后一页一页接数据。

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
