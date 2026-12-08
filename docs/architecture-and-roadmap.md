# Ledgerline 架构规范与两轮迭代执行路径

更新日期：2026-12-08

## 1. 核心架构红线（不可偏离）

1. **严格四层 Clean Architecture + Ports & Adapters**
   - `Ledgerline.Domain`：零框架依赖，核心总账、子账、纯税种引擎、成本核算、订单履约、强类型标识、端口契约。
   - `Ledgerline.Application`：多账簿编排、统一命令执行入口（用户/权限/审批/加锁/保存）、各业务应用服务。
   - `Ledgerline.Infrastructure`：存储/日志/时钟/邮件/PDF/导出/通知/Webhook/升级等基础设施适配器。
   - `Ledgerline.Api` & UI（**MudBlazor / MudUI**）：薄接入层，零业务记账规则。
2. **无日记账（Zero Journals）**：所有单据与手工凭证直接过账到 append-only 总账与分类账，不引入 General/Item/Revaluation/Output Journal 缓冲表。
3. **纯税种引擎（Pure `Tax` + `FiscalPosition`）**：不回退到 VAT Bus × Prod 二维矩阵。
4. **不可变系统 Id + 可安全重命名 Code + 编译期强类型 ID**：新增或核心外键引用使用强类型 ID（`AccountId`, `ItemId`, `ContactId`, `LocationId`, `TaxId`, `DocId`, `IleNo` 等），JSON 保持整数兼容。
5. **严格兜底原则**：数据不完整或不一致直接明确报错、拒绝、整体撤回（任意异常回滚、入账前借贷必平）；严禁静默默认值（不 `?? 0`、不悄悄取第一个仓库、不吞公式错误返回空值、不用 `DateTime.UtcNow` 当业务日期）。
6. **UI 排版大方向（MudBlazor / MudUI）**：
   - **无侧栏（Top-Bar Only）**：仅顶部紧凑业务域导航（含下拉/子菜单），全宽工作区。
   - **四套标准骨架**：高密度台账列表（禁用大 KPI 卡片，改用单行摘要条）、真实纸面单据页、主数据卡片+窄 FactBox、A4 纸面正式报表（`tabular-nums` 等宽右对齐、双下划线总计、三栏试算平衡）。
7. **明确不做**：数据库持久化（保留端口与内存/本地适配器）、单据编号规则（使用系统编号）、银行付款文件、批量收付款、Report Layouts、Data Exchange Definitions。

## 2. 两轮迭代路径

### 第 1 轮迭代：全功能深度实现（按依赖分 5 阶段）
- **阶段 1（底层防线、强类型与统一入口）**：统一 `DomainException` 与任意异常整体撤回、所有单据入账前借贷总平校验、消除静态 `Money.Decimals`、强类型 ID、消除业务日期 `DateTime.UtcNow`、领域枚举收口、禁止静默默认仓库、逐月关账、财务报表错误显性展示、统一操作入口（`BookCommandExecutor`）接入权限与审批拦截（跳过 `CoaPage.razor`）。
- **阶段 2（核心存货成本引擎与仓储重估）**：修复多仓串池（根治 `78.65` 偏高与 `1406` 虚增）、实现真正 FIFO + `ItemApplication` 核销链、实现真正标准成本 + 差异科目、在 `GlBook` 原生实现存货重估 `ValueEntry` 并统一 `WmsService.PostRevaluation`。
- **阶段 3（采销履约闭环与应收应付深化）**：销售发货单 `GlKind.SalesShipment`（先发货后开票、分批发货、撤销发货、SNI）、修复部分撤销收货错账（按行按数量冲暂估 `1409`/`220202`）、销售/采购部分退货（含去掉采购贷项多余抵消分录与解除附加费发票限制）、合并阶梯价入 `PriceLines`、补货/采购取最近采购成本（无价明确报错绝不静默 `0`）、费用单支持全额税/反向征收/外币增值税、预付款支持外币/多次/按比例扣回、收付款冲销核对。
- **阶段 4（组装成本传导、生产动库存与 MRP）**：组装放开批号/序列号 + `SourceIleNos` 零件成本调整自动传导到成品与 COGS；生产领料/完工真实动库存 `Ile`（`ProductionConsumption` / `ProductionOutput`）；MRP 读取系统真实销售/采购/生产订单 + 提前期 + 安全库存。
- **阶段 5（固定资产走发票、三栏试算平衡与 MudUI 无侧栏化）**：采购/销售发票支持资产行（`AssetId` + 往来 + 税）、固定资产部分处置 + DB→SL 折旧；试算平衡表升级为「期初 / 本期发生 / 期末」三栏并可选期间；MudUI 去掉左侧边栏改用紧凑顶栏全宽排版并补充核心深度功能界面。

### 第 2 轮迭代：独立审计已实现与缺失功能并彻底收口
- 逐条对照 `docs/module-depth.md` 与 11 个模块进行独立核查（列明已实现、偏差与遗漏）。
- 在运行实例上对全部深度场景真实过账，手算校验借贷分录、存货数量、单位成本、暂估科目、AR/AP、WIP、固定资产净值与权限/审批/月结拦截。
- 修完所有边角问题，做到全解决方案 `0 Warning / 0 Error` 与全量验收测试通过。
