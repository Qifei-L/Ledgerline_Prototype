# Business Central 学习原型 API

本地用，不登录。地址：`http://localhost:5187/api`（下面写成 `$B`）。

- 请求和返回都是 JSON。出错时返回 `400` 和 `{ "error": "中文说明" }`。
- 能用名字的地方都用名字或代码：商品名（可以只写一部分，如"钢板"）、科目代码、过账组代码、仓库名、往来方名。
- 写入以后，页面右上角点刷新就能看到。
- **数据会保存**：每次写入后整本账存到 `Ledgerline.Prototypes/data/book.json`；重启时先读这个文件，没有才载入演示账簿。
- **Windows 上的中文**：在 Git Bash 里直接把中文写进 `-d '…'` 会变成 `???`。中文请求体先存成 UTF-8 文件，再用 `--data-binary @文件` 发；URL 里的中文要先编码（例如 `计提` 写成 `%E8%AE%A1%E6%8F%90`）。下面的例子为了好读直接写中文。

## 重置

```bash
curl -X POST $B/reset -H 'Content-Type: application/json' -d '{}'               # 演示账簿（Demo/DemoBook.cs，2024–2026 三年）
curl -X POST $B/reset -H 'Content-Type: application/json' -d '{"empty":true}'   # 只有科目表、来源代码、原因代码、银行账户
```

## 主数据（字段名照 BC）

```bash
curl -X POST $B/accounts  -H 'Content-Type: application/json' -d '{"code":"6700","name":"其他费用","type":"posting","dept":"管理部"}'
curl -X PUT  $B/accounts/6700 -H 'Content-Type: application/json' -d '{"name":"其他费用—杂项"}'
curl -X POST $B/locations -H 'Content-Type: application/json' -d '{"name":"主仓库"}'
curl -X POST $B/item-categories -H 'Content-Type: application/json' -d '{"code":"钢材","parent":"原材料"}'
curl -X POST $B/item-templates  -H 'Content-Type: application/json' -d '{"code":"钢材","category":"钢材","costingMethod":"average","genProdPostingGroup":"钢材","inventoryPostingGroup":"原材料","vatProdPostingGroup":"13%"}'

# 商品：给 template 就先按模板填，请求里的字段再覆盖
curl -X POST $B/items -H 'Content-Type: application/json' -d '{"name":"热轧钢板","unit":"吨","template":"钢材"}'
curl -X PUT  $B/items/热轧钢板 -H 'Content-Type: application/json' -d '{"inventoryPostingGroup":"库存商品"}'   # 只影响以后过账
curl $B/items/热轧钢板                                                          # 商品卡片：成本、价格、冻结、追踪、库存
# 商品卡片的其他字段：
#   type = inventory / service / non-inventory（只有 inventory 有库存、商品分类账和销售成本）
#   costingMethod = average / fifo / standard / specific（specific = 个别计价，成本跟着批号/序列号走）
#   trackingCode = none / lot / serial / lot-expiry
#   unitPrice, profitPercent, priceProfitCalc = profit=price-cost / price=cost+profit / none
#   standardCost, indirectCostPercent（这两个只显示）
#   blocked, salesBlocked, purchaseBlocked, baseUnit
curl -X POST $B/items -H 'Content-Type: application/json' -d '{"name":"安装服务","baseUnit":"次","type":"service","genProdPostingGroup":"服务","vatProdPostingGroup":"6%","unitPrice":2000}'
curl -X POST $B/items -H 'Content-Type: application/json' -d '{"name":"精密仪器","baseUnit":"台","template":"成品","costingMethod":"specific","trackingCode":"serial","unitPrice":18000}'
curl -X PUT  $B/items/白银锭 -H 'Content-Type: application/json' -d '{"salesBlocked":true}'     # 之后开销售发票：商品 白银锭 已冻结销售

# 客户 / 供应商
curl -X POST $B/contacts -H 'Content-Type: application/json' -d '{"name":"华东机械","genBusPostingGroup":"国内","vatBusPostingGroup":"国内一般","customerPostingGroup":"国内客户"}'
curl -X PUT  $B/contacts/华东机械 -H 'Content-Type: application/json' -d '{"vatBusPostingGroup":"出口"}'
```

## 过账设置（每个组合一行，精确匹配；空组也是一行；缺了过账时报错）

```bash
curl -X PUT $B/setup/general   -H 'Content-Type: application/json' -d '{"genBusPostingGroup":"国内","genProdPostingGroup":"钢材","sales":"600103","cogs":"640103","purchase":"1401","inventoryAdjustment":"1901"}'
curl -X PUT $B/setup/inventory -H 'Content-Type: application/json' -d '{"location":"寄售仓","inventoryPostingGroup":"原材料","inventory":"1406"}'
curl -X PUT $B/setup/vat       -H 'Content-Type: application/json' -d '{"vatBusPostingGroup":"出口","vatProdPostingGroup":"13%","percent":0,"salesVat":"222101","purchaseVat":"222102"}'
curl -X PUT $B/setup/customer-groups -H 'Content-Type: application/json' -d '{"code":"国内客户","account":"1122"}'
curl -X PUT $B/setup/vendor-groups   -H 'Content-Type: application/json' -d '{"code":"国内供应商","account":"2202"}'
```

## 单据（过账后不能改）

```bash
# type = purchase / sale / adjustment / transfer / manual；可带 reasonCode、dept、project
curl -X POST $B/documents -H 'Content-Type: application/json' -d '{"type":"purchase","date":"2026-11-03","contact":"上海钢材供应","location":"主仓库","lines":[{"item":"钢板","qty":10,"price":3000}]}'
curl -X POST $B/documents -H 'Content-Type: application/json' -d '{"type":"sale","date":"2026-11-20","contact":"华东机械","location":"主仓库","reasonCode":"RETURN","lines":[{"item":"钢板","qty":5,"price":5000}]}'
curl -X POST $B/documents -H 'Content-Type: application/json' -d '{"type":"transfer","date":"2026-11-21","location":"主仓库","toLocation":"寄售仓","lines":[{"item":"钢板","qty":2}]}'

# 销售行不写单价（price=0）就按商品卡片带出单价
# 追踪：采购要写明批号/序列号（lot、serial、expiry，或 tracking 列表）；出库时序列号要写，批号不写就按到期日最早的出（FEFO）
curl -X POST $B/documents -H 'Content-Type: application/json' -d '{"type":"purchase","date":"2026-11-04","contact":"上海钢材供应","location":"主仓库","lines":[{"item":"白银锭","qty":2000,"price":5.8,"lot":"AG202611","expiry":"2029-11-03"}]}'
curl -X POST $B/documents -H 'Content-Type: application/json' -d '{"type":"purchase","date":"2026-11-04","contact":"上海钢材供应","location":"主仓库","lines":[{"item":"精密仪器","qty":2,"price":12000,"tracking":[{"serial":"SN-101","qty":1},{"serial":"SN-102","qty":1}]}]}'
curl -X POST $B/documents -H 'Content-Type: application/json' -d '{"type":"sale","date":"2026-11-21","contact":"华东机械","location":"主仓库","lines":[{"item":"精密仪器","qty":1,"price":18000,"serial":"SN-101"}]}'

# 冲销 / 开贷项：correction=true 记红字（同方向负数），不写就用总账设置里的默认
curl -X POST $B/documents/SI-002/reverse -H 'Content-Type: application/json' -d '{"date":"2026-11-14","correction":true,"reasonCode":"CORRECT"}'
curl -X POST $B/gl-entries/46/reverse-transaction -H 'Content-Type: application/json' -d '{"correction":false,"reasonCode":"CORRECT"}'
curl -X POST $B/registers/16/reverse -H 'Content-Type: application/json' -d '{"correction":true}'

curl -X POST $B/adjust-cost
```

## 一般日记账

```bash
# 加行（一行或一组）。不给单据号时自动编号：上一张单据还没配平就沿用它的号，否则取下一个 GJ 号
curl -X POST $B/journals/计提/lines -H 'Content-Type: application/json' -d '[
  {"date":"2026-11-30","accountType":"gl","accountNo":"6601","description":"工资计提","amount":8000,"dept":"销售部","reasonCode":"ACCRUAL"},
  {"date":"2026-11-30","accountType":"gl","accountNo":"2211","description":"工资计提","amount":-8000}]'
# 一行自己配平：给对方科目（balAccountType = gl / customer / vendor / bank）
curl -X POST $B/journals/默认/lines -H 'Content-Type: application/json' -d '{"date":"2026-11-25","accountType":"customer","accountNo":"华东机械","description":"收货款","amount":-10000,"balAccountType":"bank","balAccountNo":"工行","docType":"付款"}'
curl -X DELETE $B/journals/计提/lines/10000
curl $B/journals/计提                       # 行、合计余额、过不了账的原因
curl -X POST $B/journals/计提/preview       # 预览过账：会生成的总账分录
curl -X POST $B/journals/计提/post          # 过账：一个过账记录，然后清空这个批
curl $B/posted-journals                     # 已过账日记账
```

## 总账功能

```bash
curl -X PUT $B/dimensions/defaults -H 'Content-Type: application/json' -d '{"table":"contact","key":"华东机械","dept":"销售部","project":"项目A"}'
curl -X POST $B/recurring -H 'Content-Type: application/json' -d '{"name":"办公室租金","account":"6602","balAccount":"2241","amount":1500,"allocations":[{"account":"6602","percent":60,"dept":"销售部"},{"account":"6602","percent":40,"dept":"管理部"}]}'
curl -X POST $B/recurring/run -H 'Content-Type: application/json' -d '{"date":"2026-12-01"}'
curl -X POST $B/close-year -H 'Content-Type: application/json' -d '{"year":2026}'
curl -X PUT  $B/budget -H 'Content-Type: application/json' -d '[{"account":"6602","month":"2026-12","amount":5000},{"account":"6602","month":"2026-12","amount":3000,"dept":"销售部"}]'
curl -X PUT  $B/periods -H 'Content-Type: application/json' -d '{"from":"2026-11-01","to":"2026-12-31"}'
curl $B/settings
curl -X PUT  $B/settings -H 'Content-Type: application/json' -d '{"showReversed":false,"correctionDefault":true}'
```

## 读取

```bash
curl "$B/gl-entries?account=6000..6999&from=2026-11-01&to=2026-11-30&dept=销售部"   # 也可 doc=、project=
curl "$B/trial-balance?asOf=2026-11-30"
curl "$B/chart?from=2026-01-01&to=2026-12-31"
curl "$B/item-ledger?item=钢板"                         # 每条带 lotNo、serialNo、expiry
curl "$B/documents"; curl "$B/documents/SI-001"
curl "$B/registers"                                  # 每个过账记录带 sourceCode
curl "$B/navigate?doc=SI-001&date=2026-11-20"
curl "$B/change-log?table=一般过账设置&from=2025-01-01"
```

## 批量造数和计时

```bash
curl -X POST $B/bulk -H 'Content-Type: application/json' -d '{"items":10,"documents":10000,"from":"2026-01-01","to":"2026-11-30","seed":42}'
```

单据、冲销和调整成本的返回里带 `ms`，以及追加了多少条总账分录和价值分录。
