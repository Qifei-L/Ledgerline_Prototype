# 网页界面开发指南

给做新页面的开发者和 AI 代理看。代码在 `Web/src/`，页面描述在 `Ledgerline.Prototypes/UiPages/pages/*.json`。
样板页：`ar.cash-receipt-journal`（录入）和 `bank.ledger-entries`（列表）。

## 1. 原则

- **先搜库。** 做任何新东西前，先查成熟的库，再查已有组件：本库 `Web/src`、Ledgerline Core 的 `web/src/components/shared`。能用就用。
- **只手写会计的胶水和规则。** 手写的部分要在代码注释里说明为什么库不够用。
- **页面由 JSON 描述驱动。** 新页面 = 一份新描述 + `pages/registry.ts` 里加一行 id，不写新的界面代码。描述缺字段，先补字段，再让组件读它。
- **一次一页。** 先出样品（截图或可点的页面）给所有者看，所有者说"做"才动手。

## 2. 已选定的库

- 这是一张持续更新的清单：每次引入、升级或换掉一个库，同一次提交里更新这张表（库、版本、用途、用在哪）。
- 做新功能之前先扫一遍这张表和「需要时优先考虑」的候选：表里有的直接拿来用；没有的先搜成熟的库，选定后加进表里；都不合适才自己写，并写明理由。
- 用什么拿什么：只引入这次真正用到的库，不预先装一堆。

| 用途 | 库 | 版本 | 用在哪 |
|---|---|---|---|
| 界面框架 | React / react-dom | 18.3.1 | 全部 |
| 类型 | TypeScript | 5.9.3 | 全部 |
| 构建、开发服务器 | Vite（@vitejs/plugin-react 4.7.0） | 6.4.6 | `vite.config.ts` |
| 控件、主题 | Fluent UI v9 `@fluentui/react-components` | 9.75.2 | 外壳、按钮、对话框、Picker、FactBox |
| 图标 | `@fluentui/react-icons` | 2.0.347 | 全部 |
| 列模型（宽度、拖宽、显示、顺序） | `@tanstack/react-table` | 8.21.3 | `columns.tsx` |
| 只画看得见的行 | `@tanstack/react-virtual` | 3.14.26 | `columns.tsx` `useRowWindow` |
| 拖动排序 | `@dnd-kit/core` 6.3.1、`sortable` 10.0.0、`modifiers` 9.0.0、`utilities` 3.2.2 | 见左 | 表头拖动、「列…」 |
| 细滚动条 | `overlayscrollbars` | 2.17.0 | `scrollbars.ts` |
| 金额精确计算 | `decimal.js` | 10.6.0 | `desc.ts`、录入表格、核销 |

**需要时优先考虑**（还没用上，做到这类功能时先评估它们）：

| 需要 | 候选 |
|---|---|
| 校验规则 | Zod |
| 写入排队、重试、缓存 | TanStack Query |
| 撤销 / 重做 | zundo + immer |
| 粘贴 Excel 内容解析 | PapaParse |
| 拼音首字母搜索 | pinyin-pro |
| 无外观的交互（组合框、列表键盘） | React Aria 或 Downshift |
| 日期计算 | date-fns |

## 3. 外观

- **主题**：Fluent `webLightTheme`，字号压到桌面密度（正文 12px），见 `theme.ts`。颜色、间距一律用 Fluent 的 `tokens`，不写死色值（顶栏海军蓝 `NAVY` 除外）。
- **行高**：录入表格行 23px、表头 25px；列表行、表头、合计行 24px。
- **表头**：灰底（`colorNeutralBackground3`），半粗体，一行，超长"…"。表头和合计行固定不动。
- **滚动条**：OverlayScrollbars 细条，浮在内容上，鼠标离开后淡出。新的滚动区域用 `.scroll` 类就会自动挂上。
- **错误**：单元格下方 2px 红线（`td.missing`），不填底色。
- **必填**：表头标题后红色 `*`。
- **只读格**：灰字（`td.ro`）。
- **状态色**：用 Fluent 的状态色——红 = 错误，黄 = 警告（「N 个问题」），灰点 = 已改未存，绿勾 = 已保存（渐隐）。
- **布局**（`App.tsx`）：顶部深色栏（模块标签、用户、公司）、左侧 180px 菜单、右侧页面、底部 24px 状态栏（页名、公司 · 本位币 · 小数位）。
- **页头**（`PageHead.tsx`）：后退 / 前进、中文标题、BC 英文名（灰）、ⓘ 说明，右边是操作。
- **主按钮**：只有「过账」（`kind: "post"` 且 `promoted`）是蓝色主按钮。

## 4. 录入表格规则

所有者认可的手感，`pages/EntryPage.tsx` 已实现，新录入页照此：

1. 每格都是普通输入框，一直可编辑；没有"选中再编辑"，没有选中高亮、焦点框。
2. Tab 右移，Enter 下移，Shift+Enter 上移。
3. 末尾永远有一行空行；最后一行录了内容按 Enter，加一行，光标到新行第一格。
4. 新行：`carry` 列沿用上一行，没有上一行用 `default`；日期默认工作日期。
5. 离开单元格就检查：格式、下拉值对不上、必填为空。
6. 离开一行时，改过且必填齐了，就保存这一行（一行一次写入）。
7. 问题三层显示：格子上方的提示、行首状态图标、页头「N 个问题」（点一条跳到那一格）。
8. 删行：鼠标移到行首出现删除按钮，点两次才删（3 秒内）。
9. 长文本：平时一行，超出显示"…"；编辑时向下展开，最多 5 行。
10. 录入过程中不弹确认框。
11. 金额精确（decimal.js，绝不走浮点）；录正数，正负由描述的 `sign` 处理。
12. 核销：一列（`edit: "apply"`），点开对话框（`ApplyDialog.tsx`）勾选单据。

## 5. 下拉（Picker）

`picker/` 里只有一个下拉，两种用法：

| 模式 | 组件 | 用在 |
|---|---|---|
| 字段 | `Picker` | 筛选栏、表单 |
| 格子 | `CellPicker` | 录入表格的格子（格子仍是普通输入框，列表挂在下面） |

- 多种类型（客户 / 供应商 / 科目 / 银行）分标签页，每页显示个数；打的字本页没有、别页有时自动换页。
- 按编号或名称的任意部分搜索，不分大小写，中文可搜。
- 可以输入列表里没有的字。
- 选中后不再自动打开，再打字才打开。
- 不抢格子的焦点；Enter / Tab 选中，Esc 关闭，PgUp / PgDn 换页。
- 列表逻辑在 `picker/rows.ts`（从 Core 的 `pickerRows.ts` 搬来）。

## 6. 列

逻辑在 `columns.tsx`：

- 默认宽度取描述的 `w`（px）；没有 `w` 的那一列（通常是描述 / 说明）占剩下的宽度，至少 160px。
- 拖表头右边缘改宽，双击恢复默认宽度。
- 拖表头换顺序；或用「列…」：拖把手、点上下箭头、搜索列名、勾选显示；必填列锁定，不能隐藏。
- 宽度、显示、顺序按页面记住（`localStorage`）；「恢复默认」全部还原。
- 默认显示：`importance` 不是 `additional` 的列，加上必填列。
- 放不下就横向滚动，**绝不按宽度自动隐藏列**。

## 7. 页面描述字段速查

类型定义见 `desc.ts`。

| 字段 | 作用 | 例子 |
|---|---|---|
| `type` | 页面种类 | `"Journal"`、`"List"` |
| `entry` + `write` | 有这两个就画成录入表格 | `"entry": "simple"`，`write.key: ["lineNo"]` |
| `source` | 读数据的来源和参数 | `{ "name": "cash-receipt-lines", "params": { "batch": "{batch}" } }` |
| `columns[].importance` | 默认是否显示 | `promoted` / `standard` 显示，`additional` 隐藏 |
| `columns[].w` | 默认宽度 px；不给 = 占剩余宽度 | `"w": 100` |
| `columns[].required` | 必填，表头 `*`，不能隐藏 | `"required": true` |
| `columns[].carry` | 新行沿用上一行 | 过账日期 |
| `columns[].default` | 新行默认值（来自描述，不写死） | `"default": "客户"` |
| `columns[].edit` | 怎么编辑 | `date` / `number` / `code` / `text` / `choice` / `lookup` / `apply`；没有 = 只读 |
| `columns[].sign` | 显示和录入的正负 | `"negate"`：录正数，存负数 |
| `columns[].showLabel` | 格子显示"编号 名称"，写入编号 | 账户列 |
| `lookup.source/value/label` | 下拉的数据和取哪两个字段 | `journal-accounts`、`no`、`name` |
| `lookup.types` + `typeTo` | 一个下拉多种类型，分标签页；选中后写类型列 | `types: [{ "value": "客户", "tag": "客户" }…]`，`typeTo: "accountType"` |
| `lookup.labelTo` | 选中后名称写到哪列 | `"labelTo": "accountName"` |
| `lookup.needs` + `needsText` | 先要有这个值才列选项 | `"needs": "accountNo"`，`"先选账户"` |
| `filters[].rowField` | 筛选决定表格属于谁：只显示这个值的行，新行带上它 | 收款银行 → `balAccountNo` |
| `filters[].labelAside` | 选项只显示编号，名称灰字放旁边 | 批名 |
| `filters[].kind` | 筛选类型 | `lookup` / `period` / `date` / `text` / `choice` / `search` |
| `actions[].group` | 同组合成一个下拉菜单 | `"group": "过账"` |
| `actions[].promoted` | 另外单独放一个按钮 | 过账 |
| `actions[].placeholder` | 显示但禁用，提示"原型还没实现" | 测试报告 |
| `actions[].if` / `row` | 何时可用 / 针对当前行 | `"if": "lineCount"` |
| `factboxes[].source` + `when` | 右侧信息框跟随当前行，满足条件才读 | `when: { "accountType": "客户" }` |
| `factboxes[].empty` | 没东西时显示的话 | "当前行不是客户收款…" |
| `factboxes[].rows[].strong/link/hideIfEmpty` | 加粗 / 点开某页 / 为空不显示 | 余额链接到 `ar.entries` |
| `footer` | 日记账页脚字段 | 账户名称、余额、总余额 |
| `rowStyle.muted` | 某字段为真时整行变灰 | `"isReversed"` |
| `blankText` / `blankZero` / `sum` | 空值显示文字 / 0 显示为空 / 合计行 | `"本位币"` |
| `hint` / `bcName` | 鼠标提示 / BC 英文名 | `"BC：Posting Date。…"` |

## 8. 组件清单

| 组件 | 文件 | 做什么 |
|---|---|---|
| `App` | `App.tsx` | 外壳：顶栏、左菜单、页面、状态栏；按路径找页面 |
| 注册表 | `pages/registry.ts` | 网页版显示哪些页（`PAGES`），每种页用哪个组件 |
| `EntryPage` | `pages/EntryPage.tsx` | 录入表格（日记账） |
| `ListPage` | `pages/ListPage.tsx` | 只读列表、合计行、行数 |
| `PageHead` | `PageHead.tsx` | 页头 |
| `Actions` | `Actions.tsx` | 操作按钮、分组菜单、提升按钮、禁用提示 |
| `Filters` | `Filters.tsx` | 筛选栏（期间、下拉、文字、搜索） |
| `useGrid` / `ColumnsMenu` / `HeaderCell` / `useRowWindow` | `columns.tsx` | 列宽、拖动、「列…」、虚拟行 |
| `Picker` / `CellPicker` | `picker/` | 唯一的下拉 |
| `FactBoxPane` | `FactBoxes.tsx` | 右侧信息框，可收起（记住开关） |
| `ProblemsButton` / `RowStatus` / `CellTip` | `Problems.tsx` | 问题三层显示 |
| `ApplyDialog` | `ApplyDialog.tsx` | 核销对话框 |
| `PreviewDialog` | `PreviewDialog.tsx` | 预览过账 / 确认过账 / 拒绝原因（可跳到行） |
| 滚动条 | `scrollbars.ts` | 给所有滚动区域挂细滚动条 |
| 主题 | `theme.ts` | Fluent 主题、字体、顶栏色 |
| 描述类型、格式化 | `desc.ts` | 描述的类型、金额 / 日期解析和格式化、期间 |
| 接口 | `api.ts` | 读数据、写入、运行；金额以文字保存，不变成浮点 |
| 样式 | `styles.css` | Fluent 不画的部分：页面布局、录入表格 |

## 9. 不要做的

- 不要做 Excel 式"先选中、再进编辑"的两种模式。
- 不要按宽度自动隐藏列。
- 打字时不要自己弹出窗口（下拉只在格子里打字时出现，选完不再弹）。
- 不要每改一格就写服务器；一行离开时写一次。
- 表格不要换成大型组件库（AG Grid 之类）；用 TanStack 加我们自己的输入格。
- 库能做的不要手写。
- 不要写死默认值；默认值来自页面描述或初始数据。
- 不要引入第二种下拉、第二套主题或色值。

## 10. 交付前检查

1. 用测试账套：`test-books` 分支的 `tools/seed_kh.py`。
2. 在自己的端口上跑（API 和 Vite 都换端口）；**测试绝不用 5187 / 8788**。
3. 逐条走这一页的验收清单。
4. 截图：1920 宽和 1280 宽各一张。
5. `npm run build` 通过（类型检查 + 构建）。
6. 新引入的库已经写进第 2 节的表。
7. 交付时说清楚哪些没验证。
