# 桌面端 API（`/api/ui/*`）

网页界面（`Web/`）是唯一的界面，它只调用 `/api/ui/*`。本地用，不登录。地址默认 `http://localhost:5187`（下面写成 `$B`）。

- 请求体是 JSON。返回 JSON；请求头 `Accept: application/msgpack` 时返回 MessagePack（金额是字符串，桌面端精确解析）。
- 出错时返回 `400` 和 `{ "error": "中文说明", "field": "出错的字段或 null" }`（写入和动作还带 `"confirm": false`）；没有这个页面 / 数据 / 写入 / 动作时返回 `404`。
- 所有接口都作用于当前打开的公司。每次写入和动作之后，整本账存到 `data/` 下当前公司的文件（`book-<公司>.json`，如 `book-KH.json`；`company.txt` 记打开的是哪家，没有时打开默认公司 KH）。启动时先读这个文件，没有才载入这家公司的起始数据（`Demo/`，只有主数据和设置）。

## 页面和菜单

```bash
curl $B/api/ui/nav              # 菜单：modules → groups → items（page、title、bcName），pages = 每个页面描述的 version
curl $B/api/ui/pages/ap.vendors # 一个页面描述（UiPages/pages/{id}.json）；带 ETag，If-None-Match 相同时返回 304
```

菜单只来自页面描述里的 `"menu": { "module", "group", "groupOrder", "order" }`；没有 `menu` 的页面只能从别的页面链接过去。页面描述的写法见 `docs/ui-skeleton.md`。

## 读数据

```bash
curl "$B/api/ui/data/vendors?search=钢&sort=balance&desc=true&page=1&pageSize=50"
curl "$B/api/ui/data/item?no=10001"
curl "$B/api/ui/gl-entries?from=2026-11-01&to=2026-11-30&account=1000..1999&pageSize=200"
```

- `GET /api/ui/data/{source}`：页面描述的 `source` 指向这里。每个模块在自己的 `GeneralLedger/UiData<模块>.cs` 里登记（`UiData.Register<模块>`），登记顺序是 `GeneralLedger/UiModules.cs` 里的一张表。列表返回 `{ total, rows, totals, ms }`，都接受 `search`、`sort`、`desc`、`page`、`pageSize`（不给 `page` 时一次最多 20000 行）；卡片返回 `{ record, lines, ms }`。其他参数照各数据源，例如 `trial-balance?asOf=`、`chart?from=&to=`、`vat-statement-lines?template=&name=&from=&to=`。
- `companies`：所有公司（code、name、country、currency、amountDecimals、open、created）。`vat-returns`：增值税申报单和各栏金额（AI 助手用）。`setup-codes?table=`：设置页查找框的代码表。
- `GET /api/ui/gl-entries`：总账分录分页（服务器端筛选和排序），带整个筛选的借贷合计。

## 写入和动作

```bash
# 写入：op = insert / update / delete；key 定位记录，values 是要改的字段，params 是页面参数
curl -X POST $B/api/ui/write/purchase-draft-line -H 'Content-Type: application/json' \
  -d '{"op":"insert","key":{},"values":{"type":"item","no":"10001","quantity":5,"directUnitCost":100},"params":{"no":"PDI-037"}}'

# 动作：preview=true 时在 GlBook.DryRun 里跑同一段代码，返回会生成的分录表，什么都不留下
curl -X POST $B/api/ui/run/purchase-post -H 'Content-Type: application/json' -d '{"params":{"no":"PDI-037","option":"invoice"},"preview":true}'
curl -X POST $B/api/ui/run/company-open  -H 'Content-Type: application/json' -d '{"params":{"code":"KH"}}'
```

- `POST /api/ui/write/{name}` → `{ record }` 或 `{ rows }`（照对应数据源的样子）。
- `POST /api/ui/run/{action}` → `{ result: { message, open? } }`；`preview: true` 时 → `{ preview: { tables } }`。`open` 是动作完成后要打开的页面（`page`、`params`）。
- 写入和动作按名字登记（`UiWrite.Writes`、`UiWrite.Runs`）：每个模块在 `GeneralLedger/UiWrite<模块>.cs` 里（`UiWrite<模块>.Register`，或处理程序要用数据源的行辅助方法时 `UiData.Register<模块>Writes`），全部从 `UiModules.cs` 的那一张表按顺序调用。设置页的可编辑列表（`SetupTable`）同名的数据源和写入一起登记。
- 写入：`insert` 不带 values 时是「新建」一个空行（设置列表里它先只在列表中，填了决定字段才写进去）；`update` 一次改一个或几个字段，按字段校验，拒绝时 `field` 是那个字段；`delete` 删除一行。
- 动作：`preview: true` 和真正执行是同一段代码（`GlBook.DryRun` 里跑完再全部回滚），返回将要生成的各账分录表（总账、增值税、预扣税、供应商 / 客户、明细、银行、商品、价值、仓库……）。
- 需要确认的删除（照 BC：删除在用的过账组、商品附加费、付款方式等查找代码时先警告）：返回 `400 { "error": "警告文字", "field": null, "confirm": true }`；用户确认后发同一个删除，`values` 带 `{ "confirmed": true }`。过账设置行（一般 / 增值税 / 存货过账设置）在用时照 BC 直接拒绝。

## 界面语言

```bash
curl $B/api/ui/i18n                 # 默认语言、当前语言、有哪些语言文件
curl $B/api/ui/i18n/en-US/missing   # 语言文件缺哪些条目
```

请求的语言：`?lang=xx-XX`，否则 `Accept-Language`，否则 `appsettings` 的 `Ui:DefaultLanguage`（`GeneralLedger/UiI18n.cs`）。
