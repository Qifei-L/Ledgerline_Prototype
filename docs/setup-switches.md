# 设置开关对照表（按 BC 设置页）

账套里的设置开关全部放在账套数据（`BcMaster`）里，随账套一起保存。过账检查写在领域层 `GlBook`，所以 API 和 Mud 界面走的是同一套检查。
建账时由模板（公司模板 / 入门包）把所有开关值写进账套，不再等第一次用到时才生成。

状态说明：
- **已生效**：以前就接上了。
- **本次接上**：这一次实现。
- **合并**：和别处已有的设置重复，只保留一处。
- **不做**：本系统没有对应功能，括号里写原因。

## 总账设置（G/L Setup, 表 98）

| BC 字段 | 本系统 | 状态 |
|---|---|---|
| Allow Posting From / To | 允许过账起止日（`gl.AllowFrom/AllowTo`） | 已生效 |
| Register Time | 登记用户过账时间（按用户、按日记第一次 / 最后一次过账时间和笔数） | 本次接上 |
| Check G/L Account Usage | 删除科目时检查是否被过账组、设置表用到 | 本次接上（同时新增删除科目，已有分录的科目一律不能删） |
| Inv. Rounding Precision (LCY) | 发票舍入精度 | 已生效 |
| Inv. Rounding Type (LCY) | 发票舍入方式：四舍五入 / 向上 / 向下 | 本次接上 |
| LCY Code | 本位币 = 公司信息的本位币 | 合并（只认公司信息，有分录后不能改） |
| Unrealized VAT | 允许未实现增值税：关掉时，收款 / 付款时才确认的税码不能过账 | 本次接上（和税码的确认时点合并） |
| VAT Rounding Type | 增值税舍入方式：四舍五入 / 向上 / 向下 | 本次接上 |
| Amount Rounding Precision | 金额小数位（公司信息） | 已生效 |
| Max. VAT Difference Allowed | 最大增值税差额 | 已生效 |
| Use VAT Date | 使用增值税日期 | 已生效 |
| Payment Tolerance % / Max. Payment Tolerance Amount | 付款容差 | 已生效 |
| Additional Reporting Currency | 平行币种 | 已生效 |
| Global / Shortcut Dimension Codes | 维度设置 | 已生效 |
| Mark Cr. Memos as Corrections | 冲销默认红字 | 已生效 |
| Appln. Rounding Precision, Pmt. Disc. Excl. VAT, Payment / Pmt. Disc. Tolerance Warning / Posting | — | 不做（核销不跨币种，没有付款折扣容差流程） |
| EMU Currency, Local Address Format, Print VAT specification in LCY, Show Amounts | — | 不做（已废弃或只管打印格式） |
| Journal Templ. Name Mandatory, Allow G/L Acc. Deletion Before | — | 不做（没有日记账模板；科目删除只看有没有分录） |

## 销售与应收设置（Sales & Receivables Setup, 表 311）

| BC 字段 | 本系统 | 状态 |
|---|---|---|
| Credit Warnings（信用额度部分） | 信用额度提醒 | 已生效 |
| Credit Warnings（逾期余额部分） | 逾期余额提醒（信用检查接口返回逾期金额） | 本次接上 |
| — | 超信用额度禁止过账 | 已生效 |
| Stockout Warning | 缺货提醒（检查接口返回缺货行） | 本次接上 |
| Shipment on Invoice | 开票时默认自动发货 | 已生效 |
| Return Receipt on Credit Memo | 贷项通知单时自动退货收货：关掉时，库存行要先过账退货收货 | 本次接上 |
| Invoice Rounding | 发票舍入 | 已生效 |
| Ext. Doc. No. Mandatory | 外部单据号必填 | 本次接上 |
| Exact Cost Reversing Mandatory | 强制精确成本回冲 | 已生效 |
| Check Prepmt. when Posting | 预付款未付清时不能发货、开票 | 本次接上 |
| Copy Comments Order to Invoice | 订单备注带到发票 | 本次接上 |
| Default Quantity to Ship | 默认发货数量：剩余数量 / 空白（空白时必须写明每行数量） | 本次接上 |
| — | 允许独立贷项 / 借项通知单 | 已生效 |
| Discount Posting | — | 不做（折扣直接冲减收入，没有折扣科目） |
| Calc. Inv. Discount | — | 不做（没有发票折扣条件表） |
| Appln. between Currencies | — | 不做（核销不跨币种） |
| Archive Quotes / Orders, Default Posting Date, Logo Position, Quote Validity, 编号系列 | — | 不做（没有归档；界面默认值；编号走单据编号设置） |

## 采购与应付设置（Purchases & Payables Setup, 表 312）

| BC 字段 | 本系统 | 状态 |
|---|---|---|
| Receipt on Invoice | 开票时默认自动收货 | 已生效 |
| Return Shipment on Credit Memo | 贷项通知单时自动退货发货：关掉时，库存行要先过账退货发货 | 本次接上 |
| Invoice Rounding | 发票舍入（用供应商过账组的发票舍入科目） | 本次接上 |
| Ext. Doc. No. Mandatory | 外部单据号必填 | 已生效 |
| Exact Cost Reversing Mandatory | 强制精确成本回冲 | 已生效 |
| Check Prepmt. when Posting | 预付款未付清时不能收货、开票 | 本次接上 |
| Copy Comments Order to Invoice | 订单备注带到发票 | 本次接上 |
| Default Qty. to Receive | 默认收货数量：剩余数量 / 空白 | 本次接上 |
| — | 允许独立贷项 / 借项通知单、严格采购定价校验 | 已生效 |
| Discount Posting, Calc. Inv. Discount, Appln. between Currencies, Archive, 编号系列 | — | 不做（原因同销售） |

## 存货设置（Inventory Setup, 表 313）

| BC 字段 | 本系统 | 状态 |
|---|---|---|
| Expected Cost Posting to G/L | 预期成本过账到总账 | 已生效 |
| Average Cost Calc. Type | 平均成本核算维度 | 已生效 |
| Location Mandatory | 必须指定仓库：开着时库存行必须写仓库，不用默认仓库 | 本次接上 |
| Prevent Negative Inventory | 禁止负库存 | 本次接上 |
| Default Costing Method | 新商品的默认成本核算方法 | 本次接上 |
| Variant Mandatory if Exists | 有变体的商品必须选变体 | 本次接上 |
| Automatic Cost Posting | — | 不做（成本一律过账时即时入总账，没有「过账存货成本到总账」批处理） |
| Automatic Cost Adjustment, Average Cost Period | — | 不做（成本在过账时即时重算，没有成本调整批处理） |

## 存货功能开关与档位

存货模块开着时，再按功能开关（`BcMaster.InvFeaturesOff`）。关了就拒绝新用，已有数据不动；还有数据在用的功能不让关（报出是哪些数据）。
接口：`GET /api/setup/inventory-features` 看各项和当前档位；`PUT /api/setup/inventory-features {level}` 一键切档，或 `{feature, on}` 单项开关。

| 功能 | 关掉时拒绝 | 算「在用」 | 简单 | 标准 | 完整 |
|---|---|---|---|---|---|
| 多仓库与调拨 | 建第二个仓库、调拨单 | 已有两个以上仓库 | 关 | 开 | 开 |
| 批号 / 序列号 | 商品设追踪代码、过账带追踪的商品 | 有商品设了追踪代码 | 关 | 关 | 开 |
| 变体 | 建变体、单据行带变体 | 已有变体 | 关 | 关 | 开 |
| 多计量单位 | 建非基本单位 | 已有非基本单位 | 关 | 开 | 开 |
| 附加费（到岸成本） | 建附加费、单据行带附加费 | 已有单据用了附加费 | 关 | 开 | 开 |
| 多种成本方法 | 商品 / 模板 / 默认成本方法用移动平均以外的 | 有商品或模板不是移动平均 | 关 | 关 | 开 |
| 库存重估 | 重估预览和过账 | — | 关 | 关 | 开 |
| 实物盘点 | 新建盘点单 | 有未过账的盘点单 | 关 | 开 | 开 |
| 补货计划 | 补货参数、补货建议、生成订单 | — | 关 | 关 | 开 |

- 开关组合对不上任何一档时，档位显示「自定义」。
- 「多仓库」关着且只有一个仓库时，单据不写仓库就用这个仓库（「必须指定仓库」开着时除外）。
- 模板：`SetupSwitches.Sme()` 默认标准档；DEMO 是完整档（演示数据用到批号、序列号、附加费、各种成本方法）。改版前建的账套全部开（完整档）。

## 往来与购销功能开关与档位

应收应付和销售采购的功能开关（`BcMaster.TradeFeaturesOff`），规则和存货一样：关了就拒绝新用，已有数据不动；还有数据在用的功能不让关（报出是哪些数据）。
接口：`GET /api/setup/trade-features` 看各项和当前档位；`PUT /api/setup/trade-features {level}` 一键切档，或 `{feature, on}` 单项开关。

| 功能 | 关掉时拒绝 | 算「在用」 | 简单 | 标准 | 完整 |
|---|---|---|---|---|---|
| 多币种 | 往来方、银行账户、订单、单据用外币；汇率调整 | 有外币往来方或银行账户、有未结清的外币往来分录 | 关 | 开 | 开 |
| 付款折扣 | 付款条件设折扣 | 有带折扣的付款条件 | 关 | 开 | 开 |
| 付款容差 | 付款容差不是 0 | 付款容差不是 0 | 关 | 关 | 开 |
| 催款单与罚息单 | 生成催款单、罚息单 | 有未发出的催款单或罚息单 | 关 | 开 | 开 |
| 预付款发票 | 订单设预付款比例、过账预付款发票 | 有带预付款的未完成订单 | 关 | 关 | 开 |
| 订单与收发货 | 新建订单、单独过账收货单 / 发货单（关了直接开发票） | 有未完成订单；销售或采购设置里「开票时自动发货 / 收货」是关的 | 关 | 开 | 开 |
| 价格表与价格规则 | 加价格、建或改价格规则 | 已有价格 | 关 | 开 | 开 |
| 退货订单 | 新建退货订单、单独过账退货收货 / 退货发货（关了直接开贷项通知单） | 有未完成退货订单；「贷项通知单时自动退货收货 / 发货」是关的 | 关 | 开 | 开 |
| 一揽子订单 | 建一揽子订单、下达 | 有未关闭的一揽子订单 | 关 | 关 | 开 |
| 采购申请 | 建、提交、审批、转采购订单 | 有草稿、已提交或已审批的采购申请 | 关 | 关 | 开 |
| 直运 | 建直运、完成直运 | 有未完成的直运 | 关 | 关 | 开 |

- 开关组合对不上任何一档时，档位显示「自定义」。
- 模板：`SetupSwitches.Sme()` 默认标准档；DEMO 是完整档。TH、KH 用到外币，至少要标准档。改版前建的账套全部开（完整档）。

## 模块开关（按账套）

`BcMaster.ModulesOff` 记下本账套关掉的模块。关掉的模块：它的单据不能过账（领域层检查），它的接口直接拒绝（`ModuleGuard`）。
接口：`GET /api/setup/modules` 查看，`PUT /api/setup/modules {module, on}` 开关。

| 模块 | 内容 | 中小企业入门包 `kh-sme-en` |
|---|---|---|
| 总账、税务、应收应付、银行 | 凭证、科目、税码、客户供应商、收付款、银行账户 | 固定开，不能关 |
| 购销 | 订单、带商品的发票、收发货、退货 | 开 |
| 存货 | 库存行、库存调整、调拨、重估 | 开 |
| 生产 | 生产订单、领料、完工、物料清单、组装 | 关 |
| 服务 | 服务单 | 关 |
| 仓储 | 仓库作业 | 关 |
| 固定资产 | 资产卡片、折旧 | 关 |
| 项目 | 项目、资源 | 关 |
| 审批 | 审批流 | 关 |
| 银行对账 | 银行对账单、付款对账、对账单导入、匹配规则、付款匹配（`bank_rec`） | 关 |

入门包按 `default_modules` 写模块开关：列出的开，其余关。演示账套（DEMO / TH / VN / KH）除「银行对账」外全部模块开。

「银行对账」由模板写：`SetupSwitches.Sme()` 默认关。DEMO 带了银行对账和付款对账的演示数据，所以 DEMO 开；TH / VN / KH 和空账套关。
关掉以后银行收付款、银行分类账照常，只是不能建、导入、匹配、过账对账单。改版前建的账套不在关闭列表里，保持开。

## 建账时写入

- 公司模板（DEMO / TH / VN / KH）和空账套都用 `SetupSwitches.Sme()` 写入全部开关值；DEMO、TH 有收款时确认的增值税，所以「允许未实现增值税」开。
- 改版前建的账套第一次加载时，按账套本身补上：发票舍入精度按金额小数位，「允许未实现增值税」看有没有收款时确认的增值税码；其他开关取 BC 默认值。

## 只在接口上生效的

- 「登记时间」要知道是谁过账，只有走接口（`BookCommandExecutor`）时记录。
- 「有变体必须选变体」和冻结维度的检查用的是维度 / 变体设置服务里的数据，只在接口过账时检查。
- 模块开关的接口拦截只管接口；Mud 界面上关掉的模块，单据仍然过不了账（领域层），但页面本身由界面决定是否显示。
