# 总账原型 API

本地用，不登录。地址：`http://localhost:5187/api`（下面写成 `$B`）。

- 请求和返回都是 JSON。出错时返回 `400` 和 `{ "error": "中文说明" }`。
- 能用名字的地方都用名字：商品名（可以只写一部分，如"钢板"）、科目代码、桶名、仓库名、往来方名。
- 写入以后，页面右上角点刷新就能看到。
- **数据会保存**：每次写入（包括重置和设置）后，整本账存到 `Ledgerline.Prototypes/data/book.json`；重启时先读这个文件，没有才载入演示账簿。`POST /reset` 会重写这个文件。

**Windows 上的中文**：在 Git Bash 里直接把中文写进 `-d '…'`，会变成 `???`。中文请求体先存成 UTF-8 文件，再用 `--data-binary @文件` 发送；URL 里的中文要先编码（例如 `钢板` 写成 `%E9%92%A2%E6%9D%BF`）。下面的例子为了好读直接写中文。

## 写入

```bash
# 重置为演示账簿（Demo/DemoBook.cs：2024、2025 两年已结转，2026 年未结）
curl -X POST $B/reset -H 'Content-Type: application/json' -d '{}'
# 重置为空账：只有科目、税码、商品类别树、每种一个起始桶和对应的分配规则
curl -X POST $B/reset -H 'Content-Type: application/json' -d '{"empty":true}'

curl -X POST $B/accounts  -H 'Content-Type: application/json' -d '{"code":"1407","name":"在途物资"}'
curl -X POST $B/locations -H 'Content-Type: application/json' -d '{"name":"主仓库"}'
# 业务过账组、业务税组第一次用到时自动建
curl -X POST $B/contacts  -H 'Content-Type: application/json' -d '{"name":"华东机械","postingGroup":"国内","taxGroup":"国内一般"}'

# 桶：kind = costing / posting / inventory / tax；同名再发就是改设置（只影响以后过账）
# rows 是格子：posting 和 tax 按业务过账组 / 业务税组，inventory 按仓库
curl -X POST $B/buckets -H 'Content-Type: application/json' -d '{"kind":"posting","name":"钢材","sales":"600103","cogs":"640103","rows":[{"key":"出口","sales":"600102"}]}'
curl -X POST $B/buckets -H 'Content-Type: application/json' -d '{"kind":"inventory","name":"原材料","inventory":"1403","rows":[{"key":"寄售仓","inventory":"1406"}]}'

# 商品：没写的桶按分配规则预填
curl -X POST $B/items -H 'Content-Type: application/json' -d '{"name":"热轧钢板","unit":"吨","category":"钢材","buckets":{"posting":"钢材","inventory":"原材料"}}'
# 改商品的桶：只影响以后过账，已过账的不动
curl -X PUT $B/items/热轧钢板/buckets -H 'Content-Type: application/json' -d '{"inventory":"库存商品"}'

# 过账单据：type = purchase / sale / adjustment / transfer / manual
curl -X POST $B/documents -H 'Content-Type: application/json' -d '{"type":"purchase","date":"2026-11-03","contact":"上海钢材供应","location":"主仓库","lines":[{"item":"钢板","qty":10,"price":3000}]}'
curl -X POST $B/documents -H 'Content-Type: application/json' -d '{"type":"sale","date":"2026-11-20","contact":"华东机械","location":"主仓库","lines":[{"item":"钢板","qty":5,"price":5000,"tax":"VAT13"}]}'
curl -X POST $B/documents -H 'Content-Type: application/json' -d '{"type":"adjustment","date":"2026-11-25","location":"主仓库","lines":[{"item":"钢板","qty":-0.5}]}'
curl -X POST $B/documents -H 'Content-Type: application/json' -d '{"type":"transfer","date":"2026-11-21","location":"主仓库","toLocation":"寄售仓","lines":[{"item":"钢板","qty":2}]}'
curl -X POST $B/documents -H 'Content-Type: application/json' -d '{"type":"manual","date":"2026-11-28","lines":[{"account":"6401","debit":100,"memo":"x"},{"account":"1122","credit":100,"memo":"x"}]}'

# 冲销：发票开贷项（退货），凭证 / 调整 / 调拨反向冲
curl -X POST $B/documents/SI-002/reverse -H 'Content-Type: application/json' -d '{"date":"2026-11-14"}'

# 调整成本：只追加，不改原来的分录
curl -X POST $B/adjust-cost

# 设置：显示已冲销（默认开；关掉后列表隐藏成对冲销的分录和单据）
curl $B/settings
curl -X PUT $B/settings -H 'Content-Type: application/json' -d '{"showReversed":false}'

# 允许过账期间
curl -X PUT $B/periods -H 'Content-Type: application/json' -d '{"from":"2026-11-16","to":"2026-11-30"}'
```

## Business Central 式总账功能

```bash
# 科目：type = posting / heading / begin-total / end-total / total；合计科目给 totaling 范围
curl -X POST $B/accounts -H 'Content-Type: application/json' -d '{"code":"6700","name":"其他费用","type":"posting","dept":"管理部"}'
curl -X POST $B/accounts -H 'Content-Type: application/json' -d '{"code":"6998","name":"费用小计","type":"total","totaling":"6602..6700"}'

# 默认维度（部门、项目）：table = account / item / contact
curl -X PUT $B/dimensions/defaults -H 'Content-Type: application/json' -d '{"table":"contact","key":"华东机械","dept":"销售部","project":"项目A"}'

# 单据或行上直接给维度（覆盖默认）；凭证行可以按比例分摊
curl -X POST $B/documents -H 'Content-Type: application/json' -d '{"type":"sale","date":"2026-11-20","contact":"华东机械","location":"主仓库","dept":"销售部","project":"项目B","lines":[{"item":"钢板","qty":1,"price":5000}]}'
curl -X POST $B/documents -H 'Content-Type: application/json' -d '{"type":"manual","date":"2026-11-20","lines":[{"account":"6602","debit":3000,"memo":"电费","allocations":[{"account":"6602","percent":50,"dept":"销售部"},{"account":"6602","percent":50,"dept":"管理部"}]},{"account":"1002","credit":3000,"memo":"电费"}]}'

# 冲销交易（从任一条分录）、冲销过账记录（整批）。只有凭证过的分录能冲
curl -X POST $B/gl-entries/46/reverse-transaction
curl -X POST $B/registers/16/reverse

# 定期日记账：定义一次，每月运行
curl -X POST $B/recurring -H 'Content-Type: application/json' -d '{"name":"办公室租金","account":"6602","balAccount":"2241","amount":10000,"allocations":[{"account":"6602","percent":60,"dept":"销售部"},{"account":"6602","percent":40,"dept":"管理部"}]}'
curl -X POST $B/recurring/run -H 'Content-Type: application/json' -d '{"date":"2026-12-01"}'

# 结转损益（年末，C 日期 12-31，转入 4104，可用 account 换科目；12-31 要在允许过账期间内）
curl -X POST $B/close-year -H 'Content-Type: application/json' -d '{"year":2026}'

# 预算：按科目、按月
curl -X PUT $B/budget -H 'Content-Type: application/json' -d '[{"account":"6602","month":"2026-12","amount":12000}]'

# 读取：科目表（本期发生和余额）、查找分录、带筛选的总账分录
curl "$B/chart?from=2026-11-01&to=2026-11-30"
curl "$B/navigate?doc=SI-001&date=2026-11-20"
curl "$B/gl-entries?account=6000..6999&from=2026-11-01&to=2026-11-30&dept=销售部"
```

## 批量造数和计时

```bash
# 生成一批单据，同时放进两个模型（model 可以是 both / gl / inv）
# 采购约 40%、销售约 50%、调拨和调整约 10%；约 2% 的单据晚录（倒填），所以有的销售会先出现负库存
curl -X POST $B/bulk -H 'Content-Type: application/json' -d '{"items":10,"documents":10000,"from":"2026-01-01","to":"2026-11-30","seed":42}'
```

- `POST /documents`、`/documents/{no}/reverse` 和 `/adjust-cost` 的返回带 `ms`，以及追加了多少条总账分录（`glEntriesAppended`）和价值分录（`valueEntriesAppended`）。
- 下面两个接口操作"存货"原型（可改可删、往后重算），返回 `ms`，以及被重算改写的移动条数和单据张数：

```bash
curl -X POST   $B/inv/documents -H 'Content-Type: application/json' -d '{"type":"purchase","date":"2026-01-05","contact":"供应商01","location":"主仓库","lines":[{"item":"商品01","qty":50,"price":100}]}'
curl -X DELETE $B/inv/documents/SI-001
```

## 读取

```bash
curl "$B/gl-entries"                    # 全部总账分录
curl "$B/gl-entries?account=640103"     # 按科目代码
curl "$B/gl-entries?doc=SI-001"         # 按单据号
curl "$B/trial-balance?asOf=2026-11-30"
curl "$B/item-ledger?item=钢板"          # 商品分类账、价值分录、按存货科目的价值
curl "$B/documents"                     # 已过账单据
curl "$B/documents/SI-001"              # 单据、行和它的分录
curl "$B/registers"                     # 过账记录
```

## 例：倒填采购后调整成本

```bash
curl -X POST $B/reset -H 'Content-Type: application/json' -d '{"empty":true}'
# 建仓库、往来方、桶、商品（同上）
# 11-02 买 10 吨 @4200 → 11-20 卖 5 吨（成本 21,000）→ 补录 11-08 买 10 吨 @4500
curl -X POST $B/adjust-cost             # {"adjusted":1,...}
curl "$B/gl-entries?account=640103"     # 原分录 21,000 不变，另追加一条 11-20 的 750
```
