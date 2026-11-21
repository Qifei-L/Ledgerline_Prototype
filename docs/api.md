# Business Central 学习原型 API

本地用，不登录。地址：`http://localhost:5187/api`（下面写成 `$B`）。

- 请求和返回都是 JSON。出错时返回 `400` 和 `{ "error": "中文说明" }`。
- 能用名字的地方都用名字或代码：商品名（可以只写一部分，如"钢板"）、科目代码、过账组代码、仓库名、往来方名。
- 写入以后，页面右上角点刷新就能看到。
- **数据会保存**：每次写入后整本账存到 `data/` 下当前公司的文件（演示公司 `book.json`，其他公司 `book-TH.json` 等；`company.txt` 记打开的是哪家）；重启时先读这个文件，没有才载入这家公司的初始数据。
- **公司**：一个库里有几家公司（BC 的做法：一个国家一家公司），各有自己的科目表、过账设置、增值税和预扣税设置、Odoo 税和单据。所有接口都作用于当前打开的公司。
- **Windows 上的中文**：在 Git Bash 里直接把中文写进 `-d '…'` 会变成 `???`。中文请求体先存成 UTF-8 文件，再用 `--data-binary @文件` 发；URL 里的中文要先编码（例如 `计提` 写成 `%E8%AE%A1%E6%8F%90`）。下面的例子为了好读直接写中文。

## 公司

```bash
curl $B/companies            # DEMO 演示公司（中国，CNY）、TH 泰国（THB）、VN 越南（VND，金额 0 位小数）、KH 柬埔寨（账用 USD，申报用 KHR）
curl $B/company              # 当前公司：code、name、country、currency、amountDecimals、vatDueDay、returnCurrency
curl -X POST $B/companies/TH/open   # 切换：先存当前公司，再打开 TH；第一次打开时写入它的初始数据（设置 + 2026-10 一个月的单据）
```

金额按公司的小数位舍入（半数远离零）：VND 是 0 位，其他 2 位。增值税申报期间的到期日按公司（TH 15 日，VN、KH 20 日）。

## 重置

```bash
curl -X POST $B/reset -H 'Content-Type: application/json' -d '{}'               # 当前公司回到初始数据（DEMO：Demo/DemoBook.cs 2024–2026 三年；TH / VN / KH：Demo/ThaiBook.cs 等）
curl -X POST $B/reset -H 'Content-Type: application/json' -d '{"empty":true}'   # 当前公司只留科目表、来源代码、原因代码、银行账户
```

## 主数据（字段名照 BC）

```bash
curl -X POST $B/accounts  -H 'Content-Type: application/json' -d '{"code":"6700","name":"其他费用","type":"posting","dept":"管理部"}'
curl -X PUT  $B/accounts/6700 -H 'Content-Type: application/json' -d '{"name":"其他费用—杂项"}'
curl -X POST $B/locations -H 'Content-Type: application/json' -d '{"name":"主仓库"}'
curl -X POST $B/item-categories -H 'Content-Type: application/json' -d '{"code":"钢材","parent":"原材料","description":"板材、型材等钢材"}'
curl $B/item-categories          # 类别树：code、description、parent、level、items（本级）、itemsIncludingChildren（含下级）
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
# 商品计量单位：基本单位总在（每单位数量 1）；可加别的单位（代码不在「计量单位」表里就新建），设采购 / 销售计量单位。
# 已有的单位不能在这里改每单位数量（桌面「商品计量单位」页会检查有没有单据在用）。商品卡片返回 unitsOfMeasure、purchUnitOfMeasure、salesUnitOfMeasure。
curl -X PUT  $B/items/精密轴承 -H 'Content-Type: application/json' -d '{"unitsOfMeasure":[{"code":"箱","qtyPerUnitOfMeasure":50}],"purchUnitOfMeasure":"箱"}'

# 客户 / 供应商
curl -X POST $B/contacts -H 'Content-Type: application/json' -d '{"name":"华东机械","genBusPostingGroup":"国内","vatBusPostingGroup":"国内一般","customerPostingGroup":"国内客户"}'
curl -X PUT  $B/contacts/华东机械 -H 'Content-Type: application/json' -d '{"vatBusPostingGroup":"出口"}'
# 预扣税业务过账组（往来方）和预扣税产品过账组（商品），见下面「预扣税」
curl -X PUT  $B/contacts/Krungthep%20Media%20Co.,%20Ltd. -H 'Content-Type: application/json' -d '{"whtBusPostingGroup":"公司"}'
curl -X PUT  $B/items/广告服务 -H 'Content-Type: application/json' -d '{"whtProdPostingGroup":"广告"}'
```

## 过账设置（每个组合一行，精确匹配；空组也是一行；缺了过账时报错）

```bash
curl -X PUT $B/setup/general   -H 'Content-Type: application/json' -d '{"genBusPostingGroup":"国内","genProdPostingGroup":"钢材","sales":"600103","cogs":"640103","purchase":"1401","inventoryAdjustment":"1901"}'
curl -X PUT $B/setup/inventory -H 'Content-Type: application/json' -d '{"location":"寄售仓","inventoryPostingGroup":"原材料","inventory":"1406"}'
# 采购差异科目（标准成本商品的差异）：purchVariance；"" 清空。CN 账簿已在每一行填 640105 采购差异
curl -X PUT $B/setup/inventory -H 'Content-Type: application/json' -d '{"location":"寄售仓","inventoryPostingGroup":"原材料","inventory":"1406","purchVariance":"640105"}'
curl $B/setup/inventory                                # 每行：location、inventoryPostingGroup、inventory、inventoryInterim、purchVariance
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
# 计量单位：行上写 unit（商品计量单位的代码），qty 和 price 都按这个单位；不写 = 基本单位（销售行 = 商品的销售计量单位）。
# 过账换算成基本单位（数量 × 每单位数量，舍入到 0.00001），商品分类账总是基本单位；追踪的 tracking 数量按基本单位。单据返回的行带 unit、qtyPerUnitOfMeasure、quantityBase。
curl -X POST $B/documents -H 'Content-Type: application/json' -d '{"type":"sale","date":"2026-11-21","contact":"华东机械","location":"主仓库","lines":[{"item":"精密轴承","qty":1,"price":0,"unit":"箱"}]}'
# 追踪：采购要写明批号/序列号（lot、serial、expiry，或 tracking 列表）；出库时序列号要写，批号不写就按到期日最早的出（FEFO）
curl -X POST $B/documents -H 'Content-Type: application/json' -d '{"type":"purchase","date":"2026-11-04","contact":"上海钢材供应","location":"主仓库","lines":[{"item":"白银锭","qty":2000,"price":5.8,"lot":"AG202611","expiry":"2029-11-03"}]}'
curl -X POST $B/documents -H 'Content-Type: application/json' -d '{"type":"purchase","date":"2026-11-04","contact":"上海钢材供应","location":"主仓库","lines":[{"item":"精密仪器","qty":2,"price":12000,"tracking":[{"serial":"SN-101","qty":1},{"serial":"SN-102","qty":1}]}]}'
curl -X POST $B/documents -H 'Content-Type: application/json' -d '{"type":"sale","date":"2026-11-21","contact":"华东机械","location":"主仓库","lines":[{"item":"精密仪器","qty":1,"price":18000,"serial":"SN-101"}]}'

# 行上可以改增值税产品过账组（BC 发票行上也能改）和预扣税产品过账组，例如越南现金付款 ≥ 500 万的进项不可抵扣
curl -X POST $B/documents -H 'Content-Type: application/json' -d '{"type":"purchase","date":"2026-10-16","contact":"Cửa hàng Văn phòng phẩm Hồng Hà","lines":[{"item":"办公用品","qty":1,"price":6123457,"vatProdPostingGroup":"8%-ND"}]}'

# 冲销 / 开贷项：correction=true 记红字（同方向负数），不写就用总账设置里的默认
curl -X POST $B/documents/SI-002/reverse -H 'Content-Type: application/json' -d '{"date":"2026-11-14","correction":true,"reasonCode":"CORRECT"}'
curl -X POST $B/gl-entries/46/reverse-transaction -H 'Content-Type: application/json' -d '{"correction":false,"reasonCode":"CORRECT"}'
curl -X POST $B/registers/16/reverse -H 'Content-Type: application/json' -d '{"correction":true}'

curl -X POST $B/adjust-cost
# 存货设置：自动成本过账（关 = 价值分录先进「过账值分录到总账」）、自动调整成本（从不 / 天 / 周 / 月 / 季度 / 年 / 始终）
curl -X PUT $B/setup/inventory-settings -H 'Content-Type: application/json' -d '{"automaticCostPosting":false,"automaticCostAdjustment":"月"}'
# 过账存货成本到总账（报表 1002）、调整成本的请求页：走桌面的动作接口（docs/ui-skeleton.md §5「期末成本」），preview:true 只预览
curl -X POST $B/ui/run/post-inventory-cost-to-gl -H 'Content-Type: application/json' -d '{"params":{"postMethod":"perPostingGroup","documentNo":"INVT-2611"},"preview":true}'
curl "$B/ui/data/inventory-gl-reconciliation?to=2026-11-30&item=10001"   # 存货 - 总账对账
```

## 标准成本和重估日记账

```bash
# 标准成本商品：入库按 standardCost × 数量；发票 / 附加费和标准成本的差额是「差异」价值分录，记采购差异科目
curl -X POST $B/items -H 'Content-Type: application/json' -d '{"name":"标准齿轮","unit":"件","template":"成品","costingMethod":"standard","standardCost":100}'
curl -X PUT  $B/items/标准齿轮 -H 'Content-Type: application/json' -d '{"standardCost":120}'   # 有库存时 400：请用重估日记账
curl "$B/value-entries?item=标准齿轮"                  # 每条带 entryType（直接成本 / 差异 / 重估）和 offsetAccount

# 重估日记账（批默认「默认」）：计算存货价值 → 改重估后的单位成本或价值 → 预览 / 过账
# calcBase = item / entry（按商品分类账分录，只用于先进先出、个别计价）；byLocation（先进先出、个别计价）；item、location 筛选
curl -X POST $B/revaluation-journal/calculate -H 'Content-Type: application/json' -d '{"batch":"默认","postingDate":"2026-11-23","item":"标准齿轮","calcBase":"item"}'
curl "$B/revaluation-journal?batch=默认"               # rows：quantity、unitCostCalculated、inventoryValueCalculated、unitCostRevalued、inventoryValueRevalued、amount
curl -X PUT  "$B/revaluation-journal/lines/10000?batch=默认" -H 'Content-Type: application/json' -d '{"unitCostRevalued":120}'   # 或 inventoryValueRevalued / amount
curl -X POST "$B/revaluation-journal/lines?batch=默认" -H 'Content-Type: application/json' -d '{"itemNo":"白银锭","appliesToEntry":12,"postingDate":"2026-11-23"}'
curl -X DELETE "$B/revaluation-journal/lines/20000?batch=默认"
curl -X POST "$B/revaluation-journal/post?batch=默认&preview=true"   # 预览：将要生成的总账 / 价值分录（同一段过账代码），不保存
curl -X POST "$B/revaluation-journal/post?batch=默认"                # 过账：重估价值分录（借 / 贷存货、对方存货调整科目）；标准成本商品的标准成本改成重估后的单位成本
curl -X POST $B/adjust-cost                                          # 重估日期以后已过账的出库调到新成本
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
curl $B/journals/计提                       # 行、合计余额（本位币：每行按它的币种在过账日期的汇率折算）、过不了账的原因
curl -X POST $B/journals/计提/preview       # 预览过账：和 post 同一段代码（核销的已实现 / 未实现损益、折扣都在），多给 detailedEntries
curl -X POST $B/journals/计提/post          # 过账：一个过账记录，然后清空这个批
curl $B/posted-journals                     # 已过账日记账

# 建议供应商付款（BC 报表 393；桌面付款日记账的同名按钮走同一段代码）：批要是付款模板（没有就新建）
#   到期日 ≤ lastPaymentDate 的未结清供应商分录，findPaymentDiscounts=true 时付款折扣日期在 postingDate..lastPaymentDate 的也算；
#   跳过暂挂（On Hold）的、已被未过账日记账行核销的、postingDate 之后过账的分录。每行按分录币种，金额 = 剩余 − 还能享受的折扣，
#   对方账户 bank，按核销单据编号核销；summarizePerVendor=true 每家供应商（每个币种）一行，按核销 ID 核销并冲减未核销的付款 / 贷项。
#   startingDocNo：第一行的单据号，之后每行加 1（不给按批的编号系列）；vendors 是供应商名称列表；availableAmount 本位币上限。
curl -X PUT $B/journal-batches/付款 -H 'Content-Type: application/json' -d '{"template":"付款"}'
curl -X POST $B/journals/付款/suggest-vendor-payments -H 'Content-Type: application/json' -d '{"lastPaymentDate":"2026-12-31","postingDate":"2026-11-21","bank":"工行","findPaymentDiscounts":true,"summarizePerVendor":false,"startingDocNo":"PV00100"}'
curl -X POST $B/journals/付款/post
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

## 外币（docs/ui-skeleton.md §6「外币」）

```bash
# 币种卡片：四个汇兑损益科目，核销舍入精度、欧洲货币联盟货币、残差收益 / 损失科目（附加报告币种用）
curl -X PUT $B/currencies/USD -H 'Content-Type: application/json' -d '{"applnRoundingPrecision":0.05,"residualGainsAccount":"660307","residualLossesAccount":"660307"}'
curl -X PUT $B/currencies/USD/rates -H 'Content-Type: application/json' -d '[{"startingDate":"2026-11-30","rate":7.20}]'
# 汇率调整：客户、供应商未结清分录和银行余额，差额都记未实现收益 / 损失科目
curl -X POST $B/exch-rate-adjustments/preview -H 'Content-Type: application/json' -d '{"endDate":"2026-11-30"}'
curl -X POST $B/exch-rate-adjustments -H 'Content-Type: application/json' -d '{"endDate":"2026-11-30","banks":true}'
# 币种间核销（销售和应收 / 采购和应付设置：none / emu / all）、总账设置的核销舍入精度和欧洲货币联盟货币
curl -X PUT $B/setup/currency-application -H 'Content-Type: application/json' -d '{"purchApplnBetweenCurrencies":"all","applnRoundingPrecision":0.01}'
# 核销舍入记到客户 / 供应商过账组的币种核销舍入借方 / 贷方科目
curl -X PUT $B/setup/vendor-posting-groups -H 'Content-Type: application/json' -d '{"code":"国内供应商","account":"2202","currApplnRoundingDebit":"660302","currApplnRoundingCredit":"660302"}'
# 附加报告币种（BC 报表 86「调整附加报告币种」）：先预览（填了多少分录、残差分录、两种币种的试算平衡），再运行；设好后不能换
curl -X POST $B/additional-reporting-currency/preview -H 'Content-Type: application/json' -d '{"currency":"USD"}'
curl -X POST $B/additional-reporting-currency -H 'Content-Type: application/json' -d '{"currency":"USD","docNo":"ACY-USD"}'
curl "$B/trial-balance?asOf=2026-12-31&acy=true"     # 以附加报告币种显示金额；gl-entries 每条带 additionalCurrencyAmount
```

## 读取

```bash
curl "$B/gl-entries?account=6000..6999&from=2026-11-01&to=2026-11-30&dept=销售部"   # 也可 doc=、project=
curl "$B/trial-balance?asOf=2026-11-30"
curl "$B/chart?from=2026-01-01&to=2026-12-31"
curl "$B/item-ledger?item=钢板"                         # 每条带 lotNo、serialNo、expiry
curl "$B/item-applications?item=白银锭"                 # 先进先出商品的应用分录：哪条出库分录从哪条入库分录取了多少（成本重放算出，不存）
curl "$B/documents"; curl "$B/documents/SI-001"
curl "$B/registers"                                  # 每个过账记录带 sourceCode
curl "$B/navigate?doc=SI-001&date=2026-11-20"
curl "$B/change-log?table=一般过账设置&from=2025-01-01"
```

## 增值税（BC W1 原版做法）

```bash
# 设置
curl $B/vat/setup                                   # 总账设置里的增值税字段、业务组/产品组、增值税过账设置
curl -X PUT $B/vat/settings -H 'Content-Type: application/json' -d '{"useVatDate":true,"maxVatDifference":0,"settlementAccount":"222103"}'
curl -X PUT $B/posting-groups -H 'Content-Type: application/json' -d '{"kind":"vat-bus","code":"境外","description":"境外供应商（反向征收）"}'
#   kind = vat-bus / vat-prod / gen-bus / gen-prod / inventory
# 增值税过账设置：calcType = normal / reverse-charge / full；反向征收要给 reverseChargeVat；nonDeductiblePercent 0~100
curl -X PUT $B/setup/vat -H 'Content-Type: application/json' -d '{"vatBusPostingGroup":"境外","vatProdPostingGroup":"6%","percent":6,
  "salesVat":"222101","purchaseVat":"222102","reverseChargeVat":"222104","calcType":"reverse-charge","vatIdentifier":"RC6",
  "vatClause":"境外单位提供的服务，由购买方代扣代缴增值税","blocked":false}'
curl -X PUT $B/contacts/华东机械 -H 'Content-Type: application/json' -d '{"name":"华东机械","vatRegistrationNo":"91310115DEMO00001X"}'

# 过账时自动写增值税分录：采购/销售发票、贷项、带过账类型的日记账行；冲销日记账交易时增值税分录一起冲
curl -X POST $B/documents -H 'Content-Type: application/json' -d '{"type":"purchase","date":"2026-11-19","vatDate":"2026-11-18","contact":"上海钢材供应","location":"主仓库","lines":[{"item":"包装材料","qty":10,"price":5}]}'
# 日记账行：金额含税，过账时拆出税额（genPostingType = sale / purchase，只用于总账科目行）
curl -X POST $B/journals/默认/lines -H 'Content-Type: application/json' -d '{"date":"2026-11-20","accountType":"gl","accountNo":"6602","amount":1060,
  "description":"维修费（含税）","balAccountType":"bank","balAccountNo":"工行","genPostingType":"purchase","vatBusPostingGroup":"国内一般","vatProdPostingGroup":"6%"}'
# 已关的申报期间里的增值税日期：拒绝过账

# 增值税分录（金额带总账方向：销项负数、进项正数）
curl "$B/vat/entries?from=2026-11-01&to=2026-11-30&type=销售&vatBus=国内一般&closed=false"   # 也可 vatProd=、doc=

# 增值税报表：模板/名称/行；行类型 account / vat-entry / row / description
curl $B/vat/statements
curl -X PUT $B/vat/statements/VAT/DEFAULT -H 'Content-Type: application/json' -d '{"description":"标准增值税报表","lines":[
  {"rowNo":"40","description":"销项税额 13%","type":"vat-entry","postingType":"sale","vatBusPostingGroup":"国内一般","vatProdPostingGroup":"13%","amountType":"amount","calcOppositeSign":true,"boxNo":"4"},
  {"rowNo":"70","description":"应交税额合计","type":"row","rowTotaling":"40..60","boxNo":"7"},
  {"rowNo":"170","description":"核对","type":"account","accountTotaling":"222101..222104","calcOppositeSign":true}]}'
#   业务组/产品组留空 = 不限；amountType = base / amount / non-deductible；print=false 的行不打印（给合计用）
curl "$B/vat/statements/VAT/DEFAULT/preview?from=2026-11-01&to=2026-11-30&selection=open"     # selection = open / closed / all
curl "$B/vat/statements/VAT/DEFAULT/lines/50000/entries?from=2026-11-01&to=2026-11-30"         # 钻取到增值税分录

# 申报期间（按月）和增值税申报：未结 → 已发布 → 已提交（模拟）
curl -X POST $B/vat/periods -H 'Content-Type: application/json' -d '{"year":2027}'
curl $B/vat/periods                                   # 状态：开 / 已提交 / 已关
curl -X POST $B/vat/returns -H 'Content-Type: application/json' -d '{"period":"2026-12"}'
curl -X POST $B/vat/returns/VATR-2026-12/suggest      # 建议行：报表里有栏号的行
curl -X POST $B/vat/returns/VATR-2026-12/release      # 也可 reopen
curl -X POST $B/vat/returns/VATR-2026-12/submit       # 不发送到任何地方，只改状态
curl $B/vat/returns/VATR-2026-11; curl $B/vat/returns/VATR-2026-11/boxes/15/entries

# 计算并过账增值税结算：post=false 只测算；post=true 结平各增值税科目，差额记到增值税结算科目，分录标已结，期间变已关
curl -X POST $B/vat/settlement -H 'Content-Type: application/json' -d '{"from":"2026-11-01","to":"2026-11-30","postingDate":"2026-11-30","post":false}'
curl $B/vat/settlements                               # 每次结算的过账记录和总账分录
```

演示账簿：2024-01 到 2026-10 每月已申报（已提交）并结算，期间已关；2026-11 开着，申报已建议行。
11 月有反向征收（境外软件服务）、不可抵扣（员工福利品）、日记账带税（设备维护费）和全额税（海关进口增值税）。

## Odoo 税（和 BC 增值税并存）

```bash
# 税（account.tax）：发票、退款两张分配表；分配行 type = base / tax，account 留空 = 发票行自己的科目，tags 带 +/−
curl $B/odoo/taxes
curl -X PUT $B/odoo/taxes -H 'Content-Type: application/json' -d '{"name":"进项税 10%（部分可抵扣）","use":"purchase","computation":"percent","amount":10,
  "invoiceRepartition":[{"type":"base","tags":["+30"]},{"type":"tax","percent":60,"account":"222112","tags":["+31"]},{"type":"tax","percent":40,"tags":["+32"]}],
  "refundRepartition":[{"type":"base","tags":["-30"]},{"type":"tax","percent":60,"account":"222112","tags":["-31"]},{"type":"tax","percent":40,"tags":["-32"]}]}'
#   use = sale / purchase / none；computation = percent / fixed / division / group（group 给 children）
#   还有 scope、priceInclude、includeBaseAmount、analyticCost、taxGroup、invoiceLabel、active、cashBasis + transitionAccount
# 财政位置：税 A → 税 B（"" = 不收税），科目 X → 科目 Y；autoApply + countries + vatRequired
curl $B/odoo/fiscal-positions
curl -X PUT $B/odoo/fiscal-positions -H 'Content-Type: application/json' -d '{"name":"出口","autoApply":true,"countries":["SG","US"],
  "taxMap":[{"from":"销项税 10%","to":"零税率（出口）"}],"accountMap":[{"from":"600101","to":"600102"}]}'
curl -X PUT $B/contacts/华东机械 -H 'Content-Type: application/json' -d '{"name":"华东机械","country":"CN","fiscalPosition":""}'

# 试算（不过账）：type = out_invoice / out_refund / in_invoice / in_refund；priceIncluded=true 按含税价录入
curl -X POST $B/odoo/compute -H 'Content-Type: application/json' -d '{"type":"out_invoice","contact":"Pacific Trading",
  "lines":[{"label":"出口设备","account":"600101","qty":5,"price":2000,"taxes":["销项税 10%"]}]}'
# 过账：分录带税务标签（不动库存）；也可以 POST /api/documents 带 "taxModel":"odoo"，行上给 taxes
curl -X POST $B/odoo/invoices -H 'Content-Type: application/json' -d '{"type":"out_invoice","date":"2026-11-20","contact":"华东机械",
  "lines":[{"account":"600104","qty":1,"price":8000,"taxes":["销项税 10%（收付实现制）"]}]}'
curl -X POST $B/documents -H 'Content-Type: application/json' -d '{"type":"sale","taxModel":"odoo","date":"2026-11-20","contact":"华东机械",
  "lines":[{"account":"600104","qty":2,"price":500,"taxes":["销项税 10%"]}]}'
curl $B/odoo/invoices
# 收付款：收付实现制的税按付款比例从过渡科目转到正式税科目，这时才打标签
curl -X POST $B/odoo/payments -H 'Content-Type: application/json' -d '{"invoice":"OINV-005","amount":4400,"date":"2026-11-19"}'

# 税务报表：每栏 = 标签合计（+标签的分录加、−标签的分录减，按金额绝对值）或公式（B11 + B14 - B31）
curl "$B/odoo/tax-report?from=2026-11-01&to=2026-11-30"
curl -X PUT $B/odoo/tax-report -H 'Content-Type: application/json' -d '[{"box":"11","name":"销项税额","tags":"11"},{"box":"60","name":"应纳税额","formula":"B11 - B31"}]'
curl "$B/gl-entries?tag=11"                           # 带 +11 或 −11 的分录；tag=+11 只看 +11；每条分录有 taxTags
```

Odoo 发票用单独的税科目（222111 / 222112 / 222114 / 222115），BC 的增值税报表和核对行不受影响。

## 预扣税（BC 亚太本地化的做法）

BC 标准版没有预扣税。做法和增值税一样：往来方的预扣税业务过账组 × 商品（或单据行）的预扣税产品过账组 → 预扣税过账设置。
付款时才算：按发票各行不含税金额 × 税率。付给供应商时扣下来记应付预扣税、编凭证号（如泰国 50 ทวิ）；客户扣我们的记预付预扣税，申报表一栏写「被代扣」。

```bash
curl -X PUT $B/posting-groups -H 'Content-Type: application/json' -d '{"kind":"wht-bus","code":"公司","description":"泰国法人（PND53）"}'   # kind = wht-bus / wht-prod
curl -X PUT $B/setup/wht -H 'Content-Type: application/json' -d '{"whtBusPostingGroup":"公司","whtProdPostingGroup":"广告","percent":2,
  "payableAccount":"222122","prepaidAccount":"1221","revenueType":"广告费 2%","returnForm":"PND53"}'
curl $B/wht/setup

# 付清一张已过账的采购发票（或收清一张销售发票），按行扣预扣税；bank 不写就用第一个银行账户。一张发票只能这样付一次
curl -X POST $B/wht/payments -H 'Content-Type: application/json' -d '{"invoice":"PI-005","date":"2026-10-25","bank":"Bangkok Bank"}'

curl "$B/wht/entries?form=PND53&from=2026-10-01&to=2026-10-31"   # 预扣税分录：所得额、税率、税额、科目、凭证号
curl "$B/wht/report?from=2026-10-01&to=2026-10-31"              # 按申报表、收入类型、税率汇总（lines），和每张申报表的合计（totals）
```

Odoo 那边的做法是发票上的负数税（例如 `-3%`，分配到应付预扣税科目，带 PND53 的标签），发票过账时就扣，看税务报表（按标签）。

## 一万个商品、列表视图、分析模式

```bash
# 往当前账簿里加 1 万个商品（演示商品不动）：约 60 个多级类别，库存/服务/非库存混合，
# 不同计价方法、过账组、增值税组、单位，少量冻结，部分按批号/序列号追踪；
# 再给其中一部分（movers，默认 15% 的库存商品）过采购和销售，日期默认是允许过账期间到今天。
curl -X POST $B/bulk-items -H 'Content-Type: application/json' -d '{"count":10000,"seed":7}'
# 返回 itemsAdded、categoriesAdded、documents、masterMs（建类别和商品）、postMs（过账）

# 商品列表：服务器分页、搜索（编号或名称包含）、类别（含下级）、类型、冻结、有库存、计价方法、过账组，排序
curl "$B/items?search=6204&category=轴承&hasStock=true&sort=value&desc=true&page=1&pageSize=100"
#   blocked = any / none / blocked / sales / purchase；sort = no / name / price / inventory / value / category
curl "$B/items?view=有库存"                    # 按视图（预设或保存的）筛选

# 视图：预设 全部 / 有库存 / 已冻结 / 服务，加上保存的
curl "$B/views?page=items"
curl -X POST $B/views -H 'Content-Type: application/json' -d '{"page":"items","name":"电子有库存","filters":{"category":"电子","hasStock":"true"}}'
curl -X DELETE "$B/views/items/电子有库存"

# 分析模式（page = items / ile / values / gl-entries）：服务器分组汇总
curl "$B/analysis/fields?page=ile"              # 可用字段，numeric=true 的可以求和/平均/最小/最大
curl -X POST $B/analysis -H 'Content-Type: application/json' -d '{
  "page":"items", "filters":{"hasStock":"true"},
  "layout":{"rows":["一级类别","二级类别"], "columns":["类型"],
            "values":[{"field":"编号","agg":"count"},{"field":"库存价值","agg":"sum"}],
            "filters":[{"field":"计价方法","values":["先进先出 (FIFO)"]}]}}'
#   agg = sum / count / avg / min / max；rows 每一级都有小计，第一行是合计；列最多 60 个，其余并入"（其他）"
# 保存成分析标签，以后按名字算
curl -X POST $B/analyses -H 'Content-Type: application/json' -d '{"page":"items","name":"类别库存","layout":{"rows":["一级类别"],"values":[{"field":"库存价值","agg":"sum"}]}}'
curl -X POST $B/analysis -H 'Content-Type: application/json' -d '{"page":"items","saved":"类别库存"}'
curl "$B/analyses?page=items"; curl -X DELETE "$B/analyses/items/类别库存"
```

页面上：商品列表左边是类别树和筛选，右边是虚拟滚动的表格（选择列、点表头排序）；打开"分析模式"后，
把右侧字段拖到 筛选 / 行 / 列 / 值，每次改动都在服务器重算；行可以展开折叠；点任一数字回到列表，
看组成它的那些行（上方显示钻取条件，可逐个去掉）。商品分类账、价值分录、总账分录三个列表也有分析模式。

## 批量造数和计时

```bash
curl -X POST $B/bulk -H 'Content-Type: application/json' -d '{"items":10,"documents":10000,"from":"2026-01-01","to":"2026-11-30","seed":42}'
```

单据、冲销和调整成本的返回里带 `ms`，以及追加了多少条总账分录和价值分录。
