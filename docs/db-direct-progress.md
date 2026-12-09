# db-direct 进度

分支 db-direct，起点 ef24cee。目标：账簿不再整本放内存，集合改成表对象。

## 基线与测试台
- 测试台在仓库外：D:\repos\Ledgerline_Prototype-db-harness（源码、脚本、基线）。
- 基线：baseline/baseline-json.txt、baseline-postgres.txt（两者一致）。
- 运行：`bash cmp.sh json`（对比基线）；`rundb.sh <mode> <out> [db]`，数据库只用 ledgerline_dbwork*。
- 120 步操作，其中 13 步预期失败；每步绿后必须与基线逐字节一致。

## 步骤 A：接口 + 内存实现（每个集合一次提交）
| 集合 | 状态 |
|---|---|
| Entries（总账分录） | 完成，harness 一致 |
| Registers、Iles、Values、WhtEntries、ExchAdjRegisters、VatEntries、BankEntries、CvEntries、DtlEntries | 完成，harness 一致（06fdbe6、29c4aee、a213ce3、cb58928、d7ed575、5b316ca、b8cb830） |
| ChangeLog、TimeRegister | 跳过：它们是 BcMaster（M）里的 List，随 M 整体 JSON 序列化，改成接口会改 JSON 形状；留到 M 的序列化处理时一起做 |
| Docs、Orders、各草稿、VatReturns、BankRecs、Reminders、FinChargeMemos… | 未做 |
| Items、Contacts、ExchRates、Boms、Plannings、PriceLines、ItemDims、ContactDims | 未做 |

代码：src/Ledgerline.Domain/Tables/（Table.cs、EntryTable.cs）；GlBook.Entries 是 IEntryTable。

## 规则变更（所有者，本次重构）
允许脚本批量替换（正则/小脚本，脚本放仓库外）：先批量替换相同调用形状，再让编译器指出剩余并手工修。保险不变：每次提交前 build 绿 + `bash cmp.sh json` IDENTICAL；批量替换后抽查 diff；不批量改字符串、注释、消息、JSON 属性名。可以多个集合合并一次提交。
注意：改完源码后要先重新 build 测试台（`cd /d/repos/Ledgerline_Prototype-db-harness && dotnet build`），否则 cmp.sh 会跑旧的 dll 而误报一致。测试台 Steps.cs:239 已改成 `gl.Iles.ScanAll().FirstOrDefault(...)`。

## 决定
- 编号：内存用 Count/NextNo；数据库用 max+1，在账簿的 advisory lock 之内。
- Touch 暂时仍是 GlBook 级撤销捕获；数据库模式要加脏跟踪。
- 接口只放查询形状，其余用 ScanAll() 显式声明整表扫描。

## 剩余整表扫描（Entries）
- Analysis "gl-entries"（Analysis.cs）
- Parallel.Backfill（ScanAll）、ParallelTrialBalance（Between(null,to)）
- FinReportApp.DimensionAnalysis（ScanAll）
- TableQueryEngine.BuildEntryRows（ScanAll）
- StandardReportService 个别报表按科目取全部分录

## 未完成 / 下一步
B：数据库表对象 + BookCommandExecutor 工作单元；C：范围重放、SQL 读取；D：Version；E：50 万分录规模检查。
下一步（本轮之后）：DOCS —— Docs（+行）、Orders、各草稿集合（InvoiceDrafts、NoteDrafts、ReturnOrders、InvDocs、Transfers、RevalDrafts、PhysCounts、Assemblies、ApplicationDocs、PaymentDocs、TransferDocs、Vouchers）、VatReturns、BankRecs、Reminders、FinChargeMemos；然后 MASTER-BIG：Items、Contacts、ExchRates、Boms、Plannings、PriceLines、ItemDims、ContactDims。
做法：同本轮——新建 Tables/XxxTable.cs（接口+Mem 实现，基类 MemAppendTable<T>），脚本批量替换相同调用形状（脚本放仓库外），编译器指出剩余手工修；先 build 测试台再 cmp.sh json。
注意：Docs 的 Id 不是位置（_id 计数）；草稿编号靠全表 max+1 字符串解析；Orders/ReturnOrders 在 PostedDocActions.cs:408-430 用 JSON 快照做撤销；这些集合里不少地方原地改行（Touch）。

## 剩余整表扫描（本轮新增）
- Registers：LedgerApp.cs:369（登记簿列表）、:678（登记簿页，按隐藏判断）、StandardReportService.cs:372（分录登记报表）。
- Iles：InventoryApp.cs:138、:262（取每条分录的仓库）、:849（按商品+仓库分组算剩余）；StandardReportService.cs:1044（按号字典）；Analysis.cs:219（分析页 "ile"）；GlBook.cs:191（重建 _byItem）、:1154（Replay 的拓扑依赖图）。
- Values：InventoryApp.cs:76（价值分录列表，用 Ile 的单号）、:841（按分录合计成本/预期/已开票）、:1106（按附加费编号分组）；LedgerApp.cs:628（按单号 lookup）；Analysis.cs:220、:265；GlBook.cs:1227（重估分录按商品）、:1661（PendingAdjustments 的实际金额分组）、:1891（ItemValues 里已不用，仍有一处遍历）；ItemCharges.cs:820（落地成本表 ToLookup）。
- 另外：快照导出 ToSnapshot 对每张表 ScanAll（必须）。

## 其他发现（本轮）
- ManufacturingService.cs:1255 `var ile = gl.Iles.Get(ileNo); ile.ExtraOutputCost = ...` 原地改了 Ile（盘点里写的“Ile 无原地修改”不对）；数据库实现要给 Ile 加 Update/Touch。
- 接口里 `Get(no)` 保持原 List 下标的行为（越界抛 ArgumentOutOfRangeException）；`Find(no)` 越界返回 null。
- Iles.Qty(item, loc?, lot?, serial?)、Values.InvoicedQtyByIle、Values.AmountByItem 等聚合已放进表对象，数据库实现应写成 SQL 聚合。
- 4 个 Undone*Expected 现在走 Iles.AppliedFrom(src) + Values.OfIle，不再遍历全部价值分录。
- DirectCosts 增量缓存改用 Values.After(_directCount)。

## 剩余整表扫描（第二批：Wht、ExchAdj、Vat、Bank、Cv、Dtl）
- VatEntries：TableQueryEngine.cs:926（税务表）；Parallel.cs:461（平行币种补算 Backfill）。
- WhtEntries：TableQueryEngine.cs:957。
- ExchAdjRegisters：FinanceApp.cs:804（重估登记页，倒序）；FinanceApp.cs 的 ExchAdjRegisters() 整表复制（API）。
- BankEntries：FinanceApp.cs:493、:606（列表页，银行/未结/日期筛选）；TableQueryEngine.cs:1017、:1047；GlBook.cs:184（载入时补 BankAccountId）。
- CvEntries：BankImportAndMatchService.cs:306（银行对账匹配找未结分录）；BcConfigService.cs:1438、:1441、:1445、:1448（角色中心：逾期/未结应收应付）；TableQueryEngine.cs:984；NotesApp.cs:248（未结发票）；CvApplied.cs:23（AppliedIndex 重建）；CvLedger.cs:232（RecalcRemaining）；ExchAdjust.cs:103、:140（重估按币种+日期）；Parallel.cs:447（Backfill 字典）；SetupChecks.cs:155（信用额度，只按 DocId）；Orders.cs:440（预付款未付）；TradeFeatures.cs:86（还有外币未结）。
- DtlEntries：CvApplied.cs:31（AppliedIndex 重建）；Parallel.cs:448。
- 注意：CvEntries 的 No 是每一方各自编号（不是位置），所以 ICvTable 不继承 IAppendTable，Find(side,no)/NextNo(side)；DtlEntries 的 No 是位置。
- DtlOf 的 _dtlIdx 缓存和 DirectCosts 的增量缓存都改用 After(count)。
- 仍未做：ChangeLog、TimeRegister（见上表）。
