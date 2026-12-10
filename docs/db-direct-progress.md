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
| ChangeLog、TimeRegister | 完成（752795e）：属性带 [JsonConverter(typeof(RowTableJson))]，JSON 仍是原来的数组 |
| 11 种草稿 / 单据（凭证、核销、收付款、转账、库存单、调拨、重估、盘点、装配、发票草稿、通知单草稿） | 完成（2f7fca1） |
| Orders、ReturnOrders | 完成（79f9a1d） |
| Docs、VatReturns、BankRecs、Reminders、FinChargeMemos | 完成（b2e93d6） |
| Items、Contacts、ExchRates、Boms、Plannings、PriceLines | 完成（0ffe603） |
| ItemDims、ContactDims | 完成（752795e），IDimTable |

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
步骤 A 已全部完成（见文末「步骤 A 完成」）。步骤 B1 已完成（见文末「步骤 B1 完成」）；B2、B3 见文末「B2 / B3 接手说明」。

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

## 步骤 A 完成

### 做法（本轮新增）
- M（BcMaster）里的表（草稿、订单、主数据、ChangeLog、TimeRegister）：属性类型改成接口，加 `[JsonConverter(typeof(RowTableJson))]`（Tables/RowTable.cs）。转换器把表写成和原来 List 完全相同的数组，读回时按接口找 Mem 实现并 ReplaceAll。JSON 形状没变（测试台逐字节一致）。
- Postgres 映射（BookTables.cs）：新增 `Top<T>(table, Func<GlSnapshot, IRowTable<T>>)` 重载：读时 ScanAll().ToList()，写回 ReplaceAll。
- GlBook 级的表（Docs、VatReturns、BankRecs、Reminders、FinChargeMemos）：快照导出 ScanAll().ToList()，载入 ReplaceAll。Docs、BankRecs、Reminders、FinChargeMemos 仍在撤销用的 Appendable() 里（IUndoRowTable，TrimTo）。
- 反射式检查：GlOps.AccountUsage（:170 起）和 GlOps.ItemUsage（:346 起）遍历 `typeof(BcMaster).GetProperties()` 的每个集合属性。表对象不是 IEnumerable，所以加了非泛型 `IRowScan.ScanRows()`，这两处走它（整表扫描，数据库模式要换成按表查引用）。测试台没有覆盖这两个检查；改动是机械的，行为应不变，但没有输出证明。
- 测试台 Steps.cs:221、:239 改成 `.ScanAll().First(...)`，转储内容不变。

### 全部表对象（src/Ledgerline.Domain/Tables/）
Table.cs（IAppendTable、MemAppendTable）、RowTable.cs（IRowTable、MemRowTable、IRowScan、RowTableJson）。
- 追加型（行号 = 位置）：Entries、Registers、Iles、Values、WhtEntries、ExchAdjRegisters、VatEntries、BankEntries、DtlEntries；CvEntries（每方各自编号，ICvTable）。
- 账簿级可撤销行表（BookDocTables.cs，IUndoRowTable）：Docs（IDocsTable，Id 是计数器）、BankRecs、Reminders、FinChargeMemos（两个 IReminderTable 对象）。VatReturns（IVatReturnTable）。ChangeLog、TimeRegister（BookDocTables.cs）。
- 单号型单据表（DocTable.cs，IDocTable<T>：ByNo/HasNo/HasNoNotOpen/ByPostedDocNo/OfPostedDocNo/HasPostedDocNo/Corrections/NextSeq）：Vouchers、PaymentDocs、TransferDocs（银行转账）、InvDocs、PhysCounts、RevalDrafts、InvoiceDrafts（+OpenOfSide）、NoteDrafts、ApplicationDocs（+OfSide、PostedOfApplication）、Transfers（ITransferOrderTable：ShippedBy、ReceivedBy、ByShipDocNo、AnyShipDocNo、OfShipOrReceiveDocNo、AnyOpenAtLocation、AnyShipped）、Orders（IOrderTable：HasNoWithPosting、Open、OpenOfSide、TouchedByDocs、OfReceiptDoc、OfShipmentDoc、AnyReceiptDoc、AnyShipmentDoc、RemoveAfter）、ReturnOrders（IReturnOrderTable：Open、OfFulfilmentDocs、OfFulfilmentDoc）、Assemblies（IAssemblyTable：NextSeq、ByDocNo）。
- 主数据（MasterTables.cs）：Items（ById/ByName 带缓存，Changed()）、Contacts、ExchRates、Boms、Plannings、PriceLines（BestPrice、LastMatching）。
- DimTable.cs：ItemDims、ContactDims（IDimTable，按 Id 一行）。

### 剩余 ScanAll() 站点（file:line；共 228 处，不含 Tables/ 内部）
用途分类：列表页 / 选择框（Where、OrderBy、Select）；GlOps.Named / Find / RenameCode 按名称找（带中文错误消息）；TableQueryEngine 的 IndexById（查询引擎行）；GlobalSearchService 全局搜索；角色中心数字（BcConfigService）；快照导出（GlSnapshot.cs，必须）；BcMaster.EnsureIds 拼接主数据；反射式用途检查。
- Contacts（62）：BankImportAndMatchService.cs:309、SpreadsheetImporter.cs:132、SpreadsheetImporter.cs:133、FixedAssetService.cs:2230、InventoryApp.cs:1063、FinanceApp.cs:647、FinanceApp.cs:715、FinanceApp.cs:824、LedgerApp.cs:610、LedgerApp.cs:612、LedgerViews.cs:96、SetupApp.cs:32、SetupApp.cs:99、SetupApp.cs:114、ProjectAndResourceService.cs:1528、GlobalSearchService.cs:72、GlobalSearchService.cs:134、TableQueryEngine.cs:773、TableQueryEngine.cs:806、TableQueryEngine.cs:845、TableQueryEngine.cs:923、TableQueryEngine.cs:955、TableQueryEngine.cs:981、TableQueryEngine.cs:1044、StandardReportService.cs:560、DemoBook.cs:273、DemoBook.cs:274、DemoBook.cs:275、DemoBook.cs:276、DemoBook.cs:412、PartyCards.cs:45、PartyCards.cs:180、NotesApp.cs:249、NotesApp.cs:264、TradeApp.cs:89、TradeApp.cs:200、TradeExtService.cs:1672、TradeExtService.cs:1674、BcMaster.cs:772、BcMaster.cs:794、ModuleFeatures.cs:111、Bank.cs:445、PartyCard.cs:394、PartyCard.cs:407、PartyCard.cs:476、Reminders.cs:62、Reminders.cs:108、GlOps.cs:207、GlOps.cs:828、GlOps.cs:1076、Warehouse.cs:334、InvoiceDrafts.cs:159、NotesAndReturns.cs:596、NotesAndReturns.cs:598、NotesAndReturns.cs:1337、NotesAndReturns.cs:1339、NotesAndReturns.cs:1526、NotesAndReturns.cs:1528、Orders.cs:224、Orders.cs:343、Orders.cs:952、TradeFeatures.cs:84
- Items（46）：BcConfigService.cs:1461、BcConfigService.cs:1615、SpreadsheetImporter.cs:285、InventoryApp.cs:51、InventoryApp.cs:245、InventoryApp.cs:804、InventoryApp.cs:829、InventoryApp.cs:902、InventoryApp.cs:929、InventoryApp.cs:930、InventoryApp.cs:931、InventoryApp.cs:936、InventoryApp.cs:967、InventoryApp.cs:967、InventoryApp.cs:1001、InventoryApp.cs:1010、InventoryApp.cs:1021、InventoryApp.cs:1053、InventoryApp.cs:1063、InventoryApp.cs:1100、InventoryApp.cs:1173、LedgerApp.cs:614、LedgerApp.cs:850、LedgerViews.cs:97、ManufacturingService.cs:661、ManufacturingService.cs:1487、ManufacturingService.cs:1698、ProjectAndResourceService.cs:805、GlobalSearchService.cs:180、TableQueryEngine.cs:881、NotesApp.cs:250、NotesApp.cs:266、NotesApp.cs:268、TradeApp.cs:201、TradeExtService.cs:1687、WmsService.cs:1130、BcMaster.cs:672、BcMaster.cs:772、BcMaster.cs:796、Analysis.cs:385、GlOps.cs:208、GlOps.cs:556、InvFeatures.cs:85、InvFeatures.cs:89、Warehouse.cs:148、SnapshotUpgradeRunner.cs:149
- CvEntries（16）：BankImportAndMatchService.cs:306、BcConfigService.cs:1436、BcConfigService.cs:1439、BcConfigService.cs:1443、BcConfigService.cs:1446、TableQueryEngine.cs:984、NotesApp.cs:248、CvApplied.cs:23、CvLedger.cs:232、ExchAdjust.cs:103、ExchAdjust.cs:140、GlSnapshot.cs:55、Parallel.cs:447、SetupChecks.cs:155、Orders.cs:440、TradeFeatures.cs:86
- Docs（16）：BcConfigService.cs:1451、LedgerApp.cs:599、LedgerApp.cs:607、LedgerApp.cs:757、LedgerApp.cs:758、GlobalSearchService.cs:97、TableQueryEngine.cs:810、NotesApp.cs:363、Analysis.cs:266、GlBook.cs:188、GlOps.cs:342、GlSnapshot.cs:48、InventoryCostOps.cs:59、InventoryReports.cs:117、InventoryReports.cs:177、InvFeatures.cs:88
- Values（11）：InventoryApp.cs:76、InventoryApp.cs:841、InventoryApp.cs:1106、LedgerApp.cs:627、Analysis.cs:220、Analysis.cs:265、GlBook.cs:1227、GlBook.cs:1661、GlBook.cs:1889、GlSnapshot.cs:48、ItemCharges.cs:820
- Iles（8）：InventoryApp.cs:138、InventoryApp.cs:262、InventoryApp.cs:849、StandardReportService.cs:1044、Analysis.cs:219、GlBook.cs:191、GlBook.cs:1154、GlSnapshot.cs:48
- Orders（7）：BcConfigService.cs:1420、BcConfigService.cs:1428、BcConfigService.cs:1457、BcConfigService.cs:1459、TradeApp.cs:23、PostedDocActions.cs:411、TradeFeatures.cs:91
- PhysCounts（6）：InventoryApp.cs:415、InventoryApp.cs:960、InventoryApp.cs:963、InventoryApp.cs:968、InventoryApp.cs:968、InvFeatures.cs:92
- BankEntries（6）：FinanceApp.cs:493、FinanceApp.cs:606、TableQueryEngine.cs:1017、TableQueryEngine.cs:1047、GlBook.cs:184、GlSnapshot.cs:55
- Plannings（5）：InventoryApp.cs:566、InventoryApp.cs:934、InventoryApp.cs:1059、ManufacturingService.cs:685、Warehouse.cs:362
- BankRecs（5）：FinanceApp.cs:498、FinanceApp.cs:654、StandardReportService.cs:1196、GlBook.cs:185、GlSnapshot.cs:55
- Entries（5）：FinReportApp.cs:249、TableQueryEngine.cs:776、Analysis.cs:221、GlSnapshot.cs:48、Parallel.cs:393
- Registers（4）：LedgerApp.cs:368、LedgerApp.cs:677、StandardReportService.cs:372、GlSnapshot.cs:48
- ItemDims（3）：BcConfigService.cs:1604、ModuleFeatures.cs:109、GlSnapshot.cs:50
- ContactDims（3）：BcConfigService.cs:1609、ModuleFeatures.cs:110、GlSnapshot.cs:51
- Boms（3）：InventoryApp.cs:537、InventoryApp.cs:722、InventoryApp.cs:1050
- ExchAdjRegisters（3）：FinanceApp.cs:559、FinanceApp.cs:804、GlSnapshot.cs:56
- VatReturns（3）：TaxApp.cs:210、TaxApp.cs:322、GlSnapshot.cs:54
- VatEntries（3）：TableQueryEngine.cs:926、GlSnapshot.cs:54、Parallel.cs:461
- NoteDrafts（3）：NotesApp.cs:234、NotesApp.cs:354、InventoryCostOps.cs:61
- DtlEntries（3）：CvApplied.cs:31、GlSnapshot.cs:55、Parallel.cs:448
- Assemblies（2）：InventoryApp.cs:554、InventoryApp.cs:1050
- Reminders（2）：FinanceApp.cs:410、GlSnapshot.cs:55
- FinChargeMemos（2）：FinanceApp.cs:417、GlSnapshot.cs:56
- WhtEntries（2）：TableQueryEngine.cs:957、GlSnapshot.cs:54
- ReturnOrders（2）：NotesApp.cs:163、NotesApp.cs:263
- PriceLines（2）：TradeApp.cs:194、TradeApp.cs:200
- InvDocs（1）：InventoryApp.cs:475
- Transfers（1）：InventoryApp.cs:501
- RevalDrafts（1）：InventoryApp.cs:1117
- PaymentDocs（1）：BankDocsApp.cs:67
- TransferDocs（1）：BankDocsApp.cs:144
- ApplicationDocs（1）：FinanceApp.cs:387
- Vouchers（1）：LedgerApp.cs:241
- ChangeLog（1）：StandardReportService.cs:1630
- InvoiceDrafts（1）：TradeApp.cs:156
- ExchRates（1）：BcMaster.cs:803

### 原地修改路径（数据库实现必须逐表跟踪；内存里靠对象引用，数据库里要 Touch / Update）
行号是步骤 A 之前盘点时的位置（文件名为准，行号可能偏几行）。
- GlEntry：Reversed、ReversedByNo（GlFeatures.cs:354-356）；Parallel 金额（Parallel.cs:265、344）。
- CvEntry：Remaining、RemainingLcy（CvLedger.cs:305-307，载入时 RecalcRemaining :233）；Open、ClosedByNo、ClosedAt、ClosedByAmount（:494-496）；Reopen（:598）；RemPmtDiscPossible（:480、579、647）；Reversed（:647）；LastReminderLevel、LastReminderDue、LastFinChargeDate（Reminders.cs:194-197、227-230）。
- DtlEntry：Unapplied、UnappliedByNo（CvLedger.cs:576-577）；Parallel（Parallel.cs:414-418）。
- VatEntry：Reversed、ReversedByNo（GlVat.cs:297-298、324；CvLedger.cs:594）；Closed、ClosedByNo（GlVat.cs:326、394、632）；RemainingUnrealizedBase/Amount（GlVat.cs:176、294、330、351；CvLedger.cs:519-520、595）；ParBase、ParAmount、ParNonDeductible（Parallel.cs:262-267）。VatPeriods（GlBook 里的 List，不是表对象）：Status=Closed（GlVat.cs:634）。
- BankEntry：Reversed、Open（Bank.cs:179）；Open、StatementStatus、StatementNo、StatementLineNo（Bank.cs:271、288、295、339）。BankAccount（主数据，不是大表）：LastStatementNo、BalanceLastStatement（Bank.cs:341）。
- ValueEntry：新行刚建后立刻设 InvoicedQty、ExpectedAmount、ExpectedPostedToGl、IleQty、ExpectedCost（GlBook.cs:889、916；ItemCharges.cs:191、294-302、328-330、392、435、482-484、531-533、604、645）。
- Ile：ExtraOutputCost 原地改（ManufacturingService.cs:1255）；重算成本由 Replay 删了再插（GlBook.cs:1196-1223）。
- GlDoc：Posted=true（GlBook.cs:956；Revaluation.cs:171、218）；失败时 Posted=false（GlBook.cs:334、342）；PostedAtUtc、PostedBy、PostedByUserId（StampPosted GlBook.cs:90-95）；行字段 NetAmount、IleNo、SalesAccountId、CogsAccountId、来源（Post 过程中 GlBook.cs ~477、534、549、634、688、851）。
- TimeRegister：LastAt、Postings++（GlBook.cs:83-86，TimeRegister.OfUserDate 取到的行）。
- BankRec：Lines 整个替换（Bank.cs:227+）；Posted=true（:342）；行字段 BankEntryNos、AccountType、AccountNo、Confidence、MatchRule（:270、285、376-386、460）；FinanceOps.cs:264 批量改 Bank 代码。
- ReminderDoc / FinChargeMemo：EntryNo（Reminders.cs:187）；Issued、IssuedNo、PostingDate（:198）。注意 IssuedAfter / IssuedBefore 按追加顺序（位置）判断先后。
- ApplicationDoc：Touch 在 PostedDocActions.cs:368；Status Posted→Unapplied（ApplicationDocs.cs:157、183）。
- Item（主数据）：StandardCost（Revaluation.cs:166-168，Touch）；改名、删除后要调 Items.Changed()（缓存）；ItemApp / GlOps 里按字段原地改（Name、No、Category…）。Contact：PartyCard.cs 里按字段原地改。ExchRate：FinanceOps.cs:52-57 原地改 Rate，:76 Sort（按币种+生效日排序，数据库实现按需要排序）。PriceLine：Orders.cs ~930 原地改（UpdatePrice）；删除用 Remove。Bom / ItemPlanning：Warehouse.cs 原地改行。
- TradeOrder / OrderLine：QtyInvoiced、QtyDelivered（Orders.cs:598-599、739-740、768、830-840）；Receipts / Shipments Add / RemoveAt（493、545、635、684）；PostedDocs.Add（Orders.cs:499、550、600、641、689、741、769、843、909；Prepayments.cs:98、135；NotesAndReturns.cs:1751、1834、1885、1951、2043；TradeExtService.cs:1858）；Status（Orders.cs:398、552、691、845）；失败时用 JSON 副本整体还原 Lines / PostedDocs / Status（Orders.cs:460、562、701、855、884、916；PostedDocActions.cs:408-430 Keep；TradeExtService.cs:1866 RestoreOrderSnapshot）。Orders.RemoveAfter(count) 靠追加顺序（TradeExtService.cs:657、776）。
- ReturnOrder：ReceiptsOrShipments.Add（NotesAndReturns.cs:1732、1815）；Status（1289、1880、1892、1946、1958、2038）；Keep 里同样 JSON 副本。
- 各草稿：状态 → Posted（InvoiceDrafts.cs:459；NotesAndReturns.cs:1005；InvDocs.cs:250、362、379、393；RevalDrafts.cs:149；Warehouse.cs:227；ApplicationDocs.cs:157；BankDocs.cs:345、424；Vouchers.cs:218）；草稿整体原地编辑（`Lines = lines` 等：InvoiceDrafts.cs:269；NotesAndReturns.cs:469、976、1634；Orders.cs:303；InvDocs.cs:165、302；Vouchers.cs:113；BankDocs.cs:275；ApplicationDocs.cs:112；RevalDrafts.cs:102）。DraftLog.Snap/Changed 在这些写入前后抓前后值。
- 全部 Touch 位置（撤销用 MemberwiseClone）：Bank.cs 179、227、270、271、285、288、295、339、341、342、376、386、460；CvLedger.cs 305、480、495、519、577、579、594、595、598、647；Reminders.cs 187、194、198、227；GlFeatures.cs 354；Parallel.cs 265、344、414；PostedDocActions.cs 368；Revaluation.cs 166；GlVat.cs 324、326、330、632、634。OnUndo：Parallel.cs:334；PostedDocActions.cs:415、424。
- 默认维度（IDimTable）：整行 Set（GlOps.SetDefaultDims、PartyCard.cs、InventoryApp、SetupApp）；GlOps.cs:378 删除商品时 Remove。

### 取号的地方（数据库实现：max + 1，在账簿 advisory lock 内）
- 位置 = 号（Count + 1）：Entries（GlBook.cs:230）、Registers（:256）、Iles（~615）、Values（1083-1094）、BankEntries（Bank.cs:143/159/175）、WhtEntries（Payments.cs:116）、VatEntries（GlVat.cs:181）、ExchAdjRegisters（ExchAdjust.cs:262）、DtlEntries（CvLedger.cs:310）、ChangeLog（BcMaster.cs:647，现为 ChangeLog.NextNo()）。
- 每方各自编号：CvEntries.NextNo(side)（CvLedger.cs:284、636）。
- 核销号：DtlEntries.NextApplicationNo()（CvLedger.cs:347，被 Bank.cs:456、Bills.cs:196、CvLedger.cs:543/645、Payments.cs:104/194/305/312、Prepayments.cs:139、GlBook.cs:1017 用）。ItemApplication.No = Applications.Max(No)+1（GlBook.cs:~1223，GlBook 内存里的 List，不是表）。
- 凭证 Id：`_id++`（GlBook.cs:206，载入时 Docs.MaxId()+1 在 :178）；凭证单号 NextNo(GlKind)（GlBook.cs:169，靠 `_seq` 字典，载入时扫 Docs 重建 :188）；交易号 `_txn = ++_lastTxn`（GlBook.cs:246，载入时取 Entries 最大交易号）。
- 草稿 / 订单 No = 「前缀-序号」：表的 NextSeq(prefix, ignoreCase)：ApplicationDocs（ApplicationDocs.cs:100）、PaymentDocs（BankDocs.cs:260）、TransferDocs（BankDocs.cs:367）、Vouchers（Vouchers.cs:99）、InvDocs（InvDocs.cs:151）、Transfers（InvDocs.cs:290）、RevalDrafts（RevalDrafts.cs:87）、PhysCounts（Warehouse.cs:147）、Assemblies（Warehouse.cs:280）、InvoiceDrafts（InvoiceDrafts.cs:127，忽略大小写）、NoteDrafts（NotesAndReturns.cs:388，忽略大小写）、ReturnOrders（NotesAndReturns.cs:1264，忽略大小写）、Orders（Orders.cs:156，区分大小写）。
- 这些行的数值 Id：`m.NextId()`（BcMaster.NextIdValue++，主数据与单据共用一个计数器；EnsureIds 在载入时把它抬到所有 Id 之上）。
- 商品号 Items.NextNo()（BcMaster.NextItemNo，GlOps.cs:462）；往来方编号 PartyCardOps.NextNo(m, cust)（PartyCard.cs:473，扫全部 Contacts；GlOps.cs:414-415）。
- 号码段服务（INoSeriesStore）在账簿之外，不动。

### 没做到的 / 要注意
- 遗留的静态 NextNo(IEnumerable<string>…) 小函数还在几个文件里（已无调用），没有清理。
- Items 的 ById/ByName 缓存在 MemItemTable 里；Contacts.ById 是线性查找（和以前 List 一样），数据库实现按主键查。
- IssuedAfter/IssuedBefore 用 Rows.IndexOf（位置）；数据库实现要用 No 排序。
- BcMaster.EnsureIds（BcMaster.cs ~770-805）拼接了所有主数据表（含 Items、Contacts 的 ScanAll）。

## 步骤 B1 完成（直连模式，一次操作一个事务，不留账本）

提交 98b6134。配置 `Ledgerline:Store=direct`（连接串同 postgres：`Ledgerline:Postgres:ConnectionString`）。`json`、`postgres` 两种模式没动，仍是对照基准。
测试台：`bash cmp.sh direct`（测试台 Program.cs 现在把模式名直接当 Store 值；不再有 DbDirect 配置）。HEAD 三种模式都 IDENTICAL、unexpected=0。
120 步耗时（run-ms，只算 Script.Run，不含启动播种）：json 4.1 秒、postgres 4.4 秒、direct 12.8 秒（整个进程 json 约 14 秒，direct 约 35 秒，postgres 约 54 秒）。

### 做法
- `Domain/Abstractions/BookStore/IBookStore.cs`：新增 `IBookOperation`（Commit、Abandon、Dispose）和 `IDirectBookStore : IBookStore`（`Begin(bool write)`）。
- `Infrastructure/BookStore/DirectBookStore.cs`（新）：一次操作 = 一个事务。
  - 写：事务 → 保存点 op_start → `pg_advisory_xact_lock(hashtextextended(schema,0))`（锁的键是 schema，不是账套号：同一账套里切换公司会换 schema；TryLoad / Save 第一次碰到某个 schema 时才加锁）→ TryLoad（用 BookTables.Read 读行 → Build 快照 → `FromSnapshot`，基线行 = 载入时的行，只在这次操作里）→ 命令 → Save（`WriteDifference`，和 PostgresBookStore 同一套，基线是这次操作载入的行，没有进程级的"上次保存的行"）→ Commit。
  - 读：可重复读 + `set transaction read only`，不加锁，Save 会抛异常。
  - 没有 Begin 时直接调 TryLoad / Save（建账、复制、重置前的播种、启动时的默认账本）：TryLoad 单独读，Save 整本替换（自己开事务、自己加锁、truncate + 全部写入）。
  - 同一个异步调用流里的 TryLoad / Save 属于当前操作（AsyncLocal，每个存储实例一个）。
- 设置缓存：0001_book.sql 新增 `book_version(setup_epoch uuid, setup_version int)`；写操作按差异判断有没有改到"设置类表"（不在 `DirectBookStore.Live` 清单里的表），有就在同一事务里加一；整本替换也加一。进程内缓存：`schema → (epoch, version, 设置类表的行)`，上限 256 个账套；缓存放的是行，不是对象，每次操作都从行重新造对象，所以一次操作的改动不会漏进缓存。提交成功后把这次写的设置类行放进缓存（版本 +1 之后）。`Live` 清单漏列一张只是多缓存它，不会错（写它时差异检测照样加版本）。cmp 之后 demo 账套 setup_version = 3，说明缓存确实在命中。
- `MultiBookManager`：直连模式（`defaultBookStore is IDirectBookStore`）没有 `_liveBooks`。所有人拿账本改走 `Read(bookId, f)` / `Write(bookId, f)`：json / postgres 模式是活账本上 lock；直连模式是 `Run`：`EnsureReady`（库里没有这个账套就按模板建好存一份，每个进程每个账套一次）→ 新建 `GlBook`（`seedStarterData:false`，不播演示数据；默认账本那个账套用全部国家目录，其余用只有自己的目录）→ `Begin` → `TryLoad` → f → Write 才 Commit。同一个异步流里对同一本账再 Read / Write 并入外层操作（`Frame`，对应活账本上 lock 可重入）；读里套写直接抛异常。
  - `GetLiveBook` 变成 private；`ResolveBook` 改成 `ResolveRecord`（只返回账套登记，不碰账本）；`BookIdOf` 删了（没人用）。
  - 保存仍由调用方在 f 里调 `books.Save`（统一入口就是这样）。
- `BookCommandExecutor`：Read / Write 的方法体原样，包进 `books.Read` / `books.Write`。
- 失败只留号码：`GlBook.Counters()` / `RaiseCounters()`；表 `book_counter(name, value)`（doc_id、last_txn、doc_seq:<类型>）。原因：活账本上失败的过账会用掉单据 id、凭证号、交易号且不退回（`Atomic` 的 `Rollback(mark, false)` 不恢复它们），基线里有这些空号（JV-080…JV-084）。直连模式失败时 `Abandon`：`rollback to savepoint op_start` → 把失败那本账的计数器写进 book_counter → 提交；成功的写操作也把当前计数器写进去（Reset 后会变小，所以是"写当前值"，不是 greatest）。载入时 `RaiseCounters` 取较大者。这是为了让基线 IDENTICAL 而保留的活账本行为；是不是要保留由所有者定。
- `GlBook.MaterializeAccountInfo()`：`InfoOf()` 第一次被问到时往 `Info` 里补默认值并留着；直连模式的只读操作补的会丢，所以载入时一次补齐全部科目（基线里 Info 就是齐的）。
- 其他小改：`GlBook` 构造函数加 `seedStarterData`；`PgCatalog` 认 uuid；`BookTables.Read` 加了事务和"跳过这些表"的重载；`PostgresBookLifecycle.Modules()` 排除 `book_version`、`book_counter`（它们不是业务模块表）；`StoreMode.IsPostgres` 对 direct 也返回 true（管理库、模块表、备份照旧走数据库），新增 `StoreMode.IsDirect`。

### 以前假定"账本一直在内存里"的地方，以及处理
- `MultiBookManager`：ListBooks / GetBookSummary / ToSummary（现在每个账套载入一次整本账再数数：慢，B3 要改成 SQL 计数）、ModuleOn（API 每个请求前调一次，现在整本载入：慢，B3 要改成只读 book_setting.modules_off）、CopyBook（源账套用 Read；目标账套用 WriteNew，直连模式在新账套上开一次写操作）、ResetBook（改成 Write；直连模式是载入后 Reset，再写差异，慢但对）、SyncCompanyInfo（直连模式每次都 Write；json / postgres 模式只改已加载的）、BuildGlBook（直连模式不 TryLoad，只在库里没有时建一份）、EnsureSeedBook / Register / DiscardNewBook、OpenCompany（在 Write 里：先 Save 离开的公司，再 TryLoad 另一家，基线按 schema 各记一份）。
- 外面直接拿活账本、加 lock 的地方，全部改成 `books.Read` / `books.Write`：BcConfigService.SeedBookState、BackupAndResidencyServices.CreateBackup、LayoutsExchangeAndPackagesService（导出配置包）、InfraRuntimeApp 恢复备份、`ResolveBook` 的四处调用（JobSchedulerService 三处、PlatformApi、InfraRuntimeApp、BookCommandExecutor）。
- 账本上的缓存（`_dtlIdx`、DirectCosts 增量缓存、`_byItem`、Items.ById 缓存）：都挂在账本对象上，每次操作新账本，从头重建；`RestoreCounters` 里的 `Replay()`（整本成本重算）每次载入都会跑一遍，这是现在 direct 慢的主要原因之一，B3 要做成只重放受影响的商品或载入时不重放。
- 后台任务 / 播种：都走 Read / Write，没有别的改动。PlatformSeeder.LoadDefaultBook 仍然建一本完整的账本（只为取公司代码和确保默认账本在库里），之后丢掉。
- 模块存储（审批、固定资产、BcConfig 等）是各自的连接和事务，写入不在账本事务里（和 postgres 模式一样）：账本操作失败，它们写过的不会回滚。这是现状，没改。
- 没发现别处用静态字典或 ConditionalWeakTable 挂在账本对象上（grep 过）。

### 没有测试台覆盖到的
- 并发：同一本账两个写同时进来，靠 advisory lock 串行；没有并发测试。读不加锁，看到的是开始那一刻的一致快照。
- 恢复备份、复制账套、重置、改码在 direct 下编译通过、逻辑走过一遍，测试台没有这些步骤。
- 公司切换（OpenCompany）在 direct 下未跑过。

## B2 / B3 接手说明（没有开始）

读这一节之前先读 DirectBookStore.cs 和 MultiBookManager.Run。B2 是在 B1 的框架上把"整本载入 + 整本比较"换成"按需查库的表对象"，一个表一个表换。下面是设计时看出来的几个要点，免得重新踩：

1. **账本怎么装上数据库表对象**：现在 `GlBook` 的表属性是 `{ get; } = new MemX()`（Entries、Registers、Iles……），`FromSnapshot` 做 `ReplaceAll`，`ToSnapshot` 做 `ScanAll().ToList()`。要加一个"表工厂"（`GlBook` 构造函数参数或 `UseTables(...)`），直连模式用数据库实现；`DirectBookStore.LoadInto` 对已经是数据库实现的表不再读行、不再 Collect，`BookTables` 里这些表要从"整表读"清单里拿掉（`Read` 的 skip 参数已经有了）。`Reset()` 里的 `ReplaceAll([])` 要变成"下次 flush 清空该表"。
2. **脏行检测不要靠 Touch**：进度文件里列了很多不经过 Touch 的原地修改（ValueEntry 新行刚建后设字段、Ile.ExtraOutputCost 等）。更稳的办法：数据库表对象的身份表（No → 对象）里每个已载入的行记着载入时的 `object?[]` 行，flush 时对身份表里所有行重新 `map.ToRow(obj)` 比较，不同的才 UPDATE。新增的行 flush 时 INSERT，之后也进入"已载入"。这样不用找全所有原地修改的位置。flush 要在每次聚合 / 范围查询之前做（该表的新增和脏行），其余查询走身份表保证同一行同一对象。
3. **撤销（Atomic / DryRun）用不着 SAVEPOINT**：追加型表的 `TrimTo(count)` = `delete from t where no > count`（并清掉身份表里那些行）；被撤销函数改回去的行靠第 2 点的比较重新被判定为脏行（或与载入时一致，不用写）。`MarkNow()` 里的 `Counts` 取 `IAppendable.Count`，数据库实现要把 Count 缓存在对象里（载入时 `max(no)`，Add 加一，TrimTo 设回），不要每次 count(*)。
4. **只读操作里的 DryRun**：预览接口大量走 `exec.Read(... gl.DryRun(...))`。数据库表对象的 flush 会写库，只读事务不行。办法之一：只读操作也开读写事务，但永远 rollback、不加 advisory lock（会话级可重复读下并发修改同一行会 40001，预览失败，可接受或改用 read committed）。这一点要在 B2 第一张表之前定。
5. **编号**：追加型表 `NextNo` = 缓存的 Count + 1（载入时 `max(no)`）；`CvEntries.NextNo(side)` 和 `DtlEntries.NextApplicationNo()` 是各自的 max；草稿 / 订单的 `NextSeq(prefix)` 是 `max` 按前缀的 SQL。账套锁已经在 B1 里。
6. **索引**：0001_book.sql 里已有的索引不够（gl_entry 有 account+date、doc、contact、date、txn；缺 register_no、doc_no、source_code、closing、dept/project；ile 缺 lot/serial/location；cv_entry 缺 (side, open)、applied_entry；value_entry 缺 doc_no 等）。每个查询形状对一个索引，边写边加。
7. **ScanAll 日志**：直连模式下每次 `ScanAll()` 要记 debug 日志（站点名用 `[CallerMemberName]`/`StackTrace` 的第一个非表对象帧）；还没做。
8. **B3 里已经知道的慢点**：`ToSummary` / ListBooks（B1 里每个账套载入整本）、`ModuleOn`、`RestoreCounters` 里的 `Replay()`、`MaterializeAccountInfo`（每次操作都遍历全部科目）、`FinReports.Seed`（FromSnapshot 里）、`Docs.MaxId()` / `Entries.MaxTransactionNo()`（载入时）。

建议顺序：先在 `GlBook` 上做表工厂（点 1）+ 最简单的 `Registers` 一张表跑通（IDENTICAL），再 `Entries`、`Iles`、`Values`，每张提交一次。

## 步骤 B2 进度（旧；最新状态见文件最后一节「最新状态」，下面「仍然整表载入 / 耗时 / 开放问题 / 下一步」已过时）

### 已换成数据库表对象（direct 模式）的表
gl_register、exch_adj_register、wht_entry、vat_entry、bank_entry、ile、value_entry（上一批）；
本批：**gl_entry（+ gl_entry_parallel 子表）、cv_entry、dtl_entry（+ dtl_entry_parallel 子表）、change_log、time_register**。
提交：总账分录 a3fc2c2；客户 / 供应商 + 明细分类账 6c6c004；恢复 / 复制 / Clock 12e8b64；预览冲突重试 136c067；ChangeLog / TimeRegister 见 git log 最后一条。

### 公共部分（Infrastructure/Postgres/PgAppendTable.cs）
- **子表**：`AddChild(IPgChild<T>)`；`PgSlotChild<T>` 是 `Dictionary<int,decimal>`（槽位 → 金额）那种子表（gl_entry_parallel、dtl_entry_parallel）。载入时一批取回（`where <父号列> = any(@n)`），Flush 时逐个父行比较子行，变了的先删后插；新增行父子一起 COPY；TrimTo / ReplaceAll 靠 on delete cascade / delete 父表。别的子表形状（对象列表）要自己实现 IPgChild。
- **号列可配**：`keyColumn` / `keyOffset`。cv_entry 的 No 每方各自编，所以按 pos 列做位置（号 = pos + 1），身份表按位置，另有"方 + 号"字典（PgCvTable）；time_register 没有号，也用 pos（PgTimeRegisterTable）。这两张表的行对象不知道自己的位置，用一个引用字典记（`Registered` 钩子）。
- **脏行改成按 Touch**：`GlBook.OnTouched`（Touch 时回调）→ `PgOpContext.MarkDirty` → 各表 `_dirty`（整个操作里一直留着）。`Flush()`（每次查询前）只比较新增行和 `_dirty` 里的行；`FlushFull()`（`PgOpContext.FlushAll`，只在 Commit 和 Save 里调）再把所有已载入的行比较一遍，没 Touch 的原地修改也不会丢。新增 `GlBook.Dirty(obj)`：原地改但不要撤销记录时用（GlVat.cs AddVatEntry 合并进同一笔过账里刚加的 VatEntry）。
- **调试检查**：环境变量 `LEDGERLINE_DIRTYCHECK=1` 时每次 Flush 都全量比较，发现"没 Touch 就变了"的行输出 `[dirty-miss] 表 号 列(旧->新)`。harness 全部 120 步 + shapes 跑下来 0 条（修了 GlVat AddVatEntry 那一处之后）。以后新增的原地修改要在改之前 Touch / Dirty，并用这个开关跑一遍 harness。
- **修了一个潜在性能 bug**：date 列读回来是 `DateOnly`，PgMap 生成的行是 `DateTime`，行比较永远不等，旧实现每次 Flush 都对所有已载入的行发 UPDATE。现在读行时 `PgRows.Norm` 换成 DateTime（包括标量查询的返回值）。
- 新增查询辅助：`QueryPage`（offset/limit）、`IntDecDec`、`Strings`、`ScalarOf`。

### 其它修正（direct 模式的真实缺陷，测试台附加步骤发现）
- **恢复备份 / 复制账套**：`FromSnapshot` 对数据库表对象不灌行，恢复出来的账套没有分录。现在 `FromSnapshot(s, rowsInStore: false)`：只有直连存储自己载入时传 true；别处（恢复、复制）会把快照里的行写进数据库表（ReplaceAll → flush 时 delete + insert）。
- **M.Clock 不存库**：BookCommandExecutor 在操作里临时盖 Clock，json 模式操作后恢复；direct 模式在操作里 Save 会把"现在"写进 book_setting，之后读到的是旧时间。`DirectBookStore.Save` 里把 book_setting.clock 置空再比较。（postgres 模式同样会存，没改。）
- **M 里的表换成数据库表对象**（ChangeLog、TimeRegister 是第一批）：`DirectBookStore.LoadInto` 在 `FromSnapshot` 之后给 `book.M.ChangeLog / TimeRegister` 赋数据库实现；`BookTables.Top(IRowTable)` 的读写对 IDbBacked 表跳过；`GlBook.Reset` 遇到数据库表对象的 ChangeLog / TimeRegister 时清空它们并保留（不换成内存空表）。DOCS / MASTER-BIG 的 M 表照这个做法。
- **只读操作（预览 / 试过账）的并发冲突**：决定 = 只读操作保持可重复读（一致快照）、不占锁；碰到 40001 / 23505 / 40P01 就从头再来最多 3 次（`IDirectBookStore.IsConflict`、`MultiBookManager.Run` 的重试循环）。原因：只读操作永远回滚、无副作用，重试最简单且不让写操作等预览；读已提交会让一次操作里前后语句看到不同的已提交状态；共享锁会让报表挡住写。harness conc2 里 12 个预览同时和 40 个写并行：0 错误。

### 测试台（D:\repos\Ledgerline_Prototype-db-harness）新增
- `Shapes.cs`：Entries / Cv / Dtl / ChangeLog / TimeRegister 的每个查询形状和内存实现逐个比较（现在 Fmt 对 Domain 的行对象带 JSON，比内容不只比号）；`InOperation`：事务里新增、Touch 改动、截尾（TrimTo）之后再比一遍，最后抛异常回滚。参数 `shapes`。当前 6559 项 0 不一致。
- `Extra.cs`（参数 `extra`，输出到单独文件，不进基线，json 和 direct 各跑一遍比较）：科目使用检查（被设置用到、有分录、未用、不存在）、商品使用检查（用过、新建未用）、复制账套、复制后过账、改账套代码（含代码已占用）、重置（起始数据 / 空）、备份 → 恢复为新账套。比较时不算 FinColDefs / FinRowDefs / FinReports（每次载入都会补默认报表定义，json 活账本重置后要重启才补）和备份编号。命令：`dotnet run --no-build -- json out-extra-json.txt x extra`、`... direct out-extra-direct.txt ledgerline_dbwork_extra extra`，再 diff。
- `Program.cs` 的 `conc2`：8 个线程同时往同一本账过账（4 个各 6 张凭证，4 个各 4 张销售发票）+ 1 个线程做 12 次更正预览；打印号码是否重复、借贷是否平、分录号是否连续、每个交易号是否只属于一张单据、过账单据数是否等于成功数。

### 附加步骤结果（direct = json）
extra：json 和 direct 输出逐字节一致（26 步）。conc2（direct）：24 张凭证 + 16 张发票全部成功，号码无重复，借贷相等，分录号 1..935 连续无重复，登记簿连续，过账单据数 +40 = 成功数 40；预览 12 次 0 错误。

### 剩余整表扫描（direct 模式，harness 120 步，LEDGERLINE_SCANLOG=1 的次数）
过账路径 / 每次载入都会做的（B3 第一优先）：
- `GlBook.RestoreCounters`（每次载入，141 次）：`Iles.ScanAll()`（建 _byItem）、`BankEntries.ScanAll()`（补老数据的 BankAccountId）、`RecalcRemaining()` 里的 `CvEntries.ScanAll()`、`Replay()`。→ direct 慢的主因。
- `GlBook.Replay`：`Values.ScanAll()`（211 次）；`OrderItemsForReplay`：`Iles.ScanAll()`（211 次）。载入时 141 次，过账后的成本调整 70 次。要做成"只重放受影响的商品"（Replay 会改 ILE / 价值分录里的字段，要先看清它的输入输出）。
- `GlBook.Applied`（CvApplied.cs：重建 AppliedIndex，`CvEntries` + `DtlEntries` 各 ScanAll，6 次）、`GlBook.ExchAdjLines`（`CvEntries.ScanAll()`，3 次）、`GlBook.PendingAdjustments`（`Values.ScanAll()`，2 次）。
其它（不在过账路径上）：快照导出 `GlBook.Rows`（备份、复制，必须）、`ToSnapshot` 的 CvEntries、登记簿 / 重估登记页（LedgerApp、FinanceApp）、分析页（Analysis.IleSet）、IleList / DocList 报表、银行分录列表。
完整的 file:line 站点清单仍见上面「剩余 ScanAll() 站点」（行号是步骤 A 时的，文件名为准）；本批已换掉的表（Entries、CvEntries、DtlEntries、ChangeLog、TimeRegister 之外的）清单里的行现在是数据库表对象的 ScanAll，会进日志。

### 仍然整表载入（每次操作开头）
DOCS：Docs（+ gl_line、gl_line_charge_assign）、Orders、ReturnOrders、所有草稿（Vouchers、PaymentDocs、TransferDocs、InvDocs、Transfers、RevalDrafts、PhysCounts、Assemblies、InvoiceDrafts、NoteDrafts、ApplicationDocs）、VatReturns、BankRecs、Reminders、FinChargeMemos、VatPeriods（GlBook 里的 List）。
MASTER-BIG：Items、Contacts（+ 子表）、ExchRates、Boms、Plannings、PriceLines、ItemDims、ContactDims。
设置类（cache）：不算。

### 120 步耗时（run-ms，Script.Run）
json 2.3–5.5 秒（机器忙时波动）、postgres 约 3–4 秒、direct 约 20–27 秒。direct 比上一批（15 秒）慢，因为 Entries / Cv / Dtl 换成数据库表后，载入时的 RestoreCounters 里的 ScanAll（见上）要把它们整表读进来，B3 做掉载入时的扫描才会降下来。

### 开放问题（file:line）
1. 载入时 RestoreCounters 里的整表扫描（GlBook.cs:232-251；已做：直连载入时跳过 BankEntries 补账户号和 RecalcRemaining（`rowsInStore`），还剩 Iles.ScanAll 建 _byItem 和 Replay；Index/RecalcRemaining/Replay/BankEntries 补 BankAccountId）：direct 模式没必要：_byItem 可以按商品懒建；RecalcRemaining 和库里存的值应该一致（可只在 DEBUG 检查）；BankAccountId 补全是老数据升级，可改成一条 SQL `exists(... bank_account_id = 0 and bank <> '')`；Replay 见下一条。
2. Replay（GlBook.cs，名字 Replay / OrderItemsForReplay）：每次整本重放。要先弄清它改了哪些行的哪些字段（ILE 的 ExtraOutputCost、价值分录金额、Applications 列表），才能按商品收窄；载入时重放的结果应该等于库里存的（可以先试"载入时不重放"，用 harness + extra 验证）。
3. PgDtlTable / PgCvTable 的 OfSide 等"按方整表"的查询形状，调用方（BcConfigService 角色中心、NotesApp 未结发票、BankImportAndMatchService、ExchAdjust、SetupChecks 信用额度、Orders 预付款、TradeFeatures）还是 ScanAll 后在内存里筛，要换成 SQL（按 open、按到期日、按币种……）。
4. direct 模式下 M.Items / M.Contacts 的 ById 缓存、`BcMaster.EnsureIds`（拼接所有主数据表 ScanAll）每次载入都跑。
5. cv_entry 的 pos 唯一索引（cv_entry_pos_ix）：postgres 模式的差异写入如果以后改成先插后删会冲突，目前是先删后插。
6. 并发：写操作靠账套 advisory lock 串行（已测 8 线程）。读操作不加锁，可重复读，冲突重试 3 次，没有对"重试用尽仍冲突"的测试。

### 下一步（精确）
1. DOCS 组：按"M 里的表"办法做 Docs（先做，它最大；GlDoc + gl_line + gl_line_charge_assign 三层子表，需要 IPgChild 的"对象列表"形状，或直接复用 BookTables 的 BookList/BookKid 树：给 BookNode 加"只读某些父键下的行 / 只写某个对象的行"两个入口，避免再写一套映射），再 Orders（trade_order → order_line → order_receipt / order_shipment）、ReturnOrders、各草稿、VatReturns、BankRecs、Reminders、FinChargeMemos。这些是 IRowTable（随机编号、可删除、按 Id / No 找），需要一个 PgRowTable 基类：身份表按主键、Remove = 删行、脏行按 Touch（草稿多是整体替换 `Lines = ...`，没有 Touch，靠 FlushFull 和 Save 时全量比较；要先在草稿的保存路径上加 Touch/Dirty）。NextSeq(prefix) 用 SQL `max` 按前缀。
2. MASTER-BIG 组：Items（ById / ByName 缓存要改成按键查）、Contacts（子表 contact_person / contact_dim_rule / contact_side / contact_address / contact_bank_account）、ExchRates、Boms、Plannings、PriceLines、ItemDims、ContactDims。
3. B3：先做开放问题 1、2（载入时不扫描、Replay 收窄），再把剩余整表扫描清单里"过账路径"的几处换成 SQL；然后列表页 / 选择框 / 全局搜索 / 角色中心 / ListBooks / ToSummary / ModuleOn / 试算表 / 总账报表。
每做完一组：`dotnet build` 主工程 → `dotnet build` 测试台（cmp.sh 用 --no-build）→ `bash cmp.sh json|direct|postgres` 全部 IDENTICAL（unexpected=0）→ shapes 0 不一致（`LEDGERLINE_DIRTYCHECK=1`，0 条 dirty-miss）→ extra json / direct diff 为空 → 提交。

## 最新状态（B2 全部完成 + B3 第一批；以这一节为准）

### 提交（db-direct 分支，起点 871adb2）
B2 第 4 组 docs / 草稿 / 订单 / 增值税申报 / 银行对账 / 催款 / 财务费用 1df80d2；增值税期间 2b8bcc5；B2 第 5 组 主数据 60efa5e；B3 第一批（载入不扫描、不重放）e1e24fd。

### 已换成数据库表对象（直连模式，一次操作里不整表载入）
- 追加型：gl_register、exch_adj_register、wht_entry、vat_entry、bank_entry、ile、value_entry、gl_entry、cv_entry、dtl_entry、change_log、time_register。
- 行表（`PgRowTable<T>`，Infrastructure/Postgres/PgRowTable.cs；身份表按主键、子表复用 BookTables 的 BookList/BookKid 映射、Flush 全量比较已载入对象、Remove 当场删、TrimTo 删最大 pos）：Docs（gl_doc + gl_line + gl_line_charge_assign）、Orders / ReturnOrders、所有草稿（Vouchers、PaymentDocs、TransferDocs、InvDocs、Transfers、RevalDrafts、PhysCounts、Assemblies、InvoiceDrafts、NoteDrafts、ApplicationDocs）、VatReturns、VatPeriods、BankRecs、Reminders、FinChargeMemos（PgDocTables.cs）；Items、Contacts（+ contact_person、contact_dim_rule、contact_side、contact_address、contact_bank_account）、ExchRates、Boms、Plannings、PriceLines（PgMasterTables.cs）。
- ItemDims / ContactDims：`PgDimTable`（当场写同一事务，没有身份表）。
- M 里的表在 `FromSnapshot` 里换（`GlBook.BindMaster`，每次载入调一次，因为 M 随快照整个换掉）；`GlBook.Reset` 经 `BcMaster.KeepDbTables` 保留数据库表。
- 唯一性查找：按名 / 号 / 码 / 条码 / 币种 + 日期等一律"同 pos 序第一条"，和内存实现一致（以前的 `TryAdd` 缓存首个）。没有找到进度文件里提到的"两处假定唯一的查找"的具体位置，所以没有单独改；所有 ByXxx 都是精确查询并带索引（0001_book.sql）。

### 载入时不再做的事（直连，`rowsInStore = true`）
- 不再 `BcMaster.EnsureIds`、不再补商品号、不再补银行账户号、不再 RecalcRemaining。
- 不再 `Iles.ScanAll` 建 `_byItem`：按商品用到才 `Iles.OfItem(id)` 取（`GlBook.ItemList`），新增分录时该商品列表没取过就不插（取的时候库里已有）。
- 不再载入时整本 `Replay()`：`Applications` 改成属性，第一次读才整本重放一次（`_appsStale`）；Rollback 同样。Replay 本身（过账后成本调整）只重放受影响商品（原本就是），`OrderItemsForReplay` 的依赖图改用 `Iles.WithSources()`（只取有来源分录的），全量范围用 `Iles.ItemIds()`；重估分录用 `Values.Revaluations(items, upTo)`，不再整表扫 value_entry。
- 已知差别：核销编号（ItemApplication.No）在直连模式下，读核销前如果发生过部分重放，读时的整本重放会从 1 重新编号；json 模式是累加编号。harness 没有覆盖到核销编号（GET /item-applications 的 No 字段）。需要同号时再改。

### 仍然整表载入
没有（所有 DOCS / MASTER-BIG / 追加型表都是数据库表对象）。设置类（科目、税码、仓库等）走设置缓存（setup_version）。

### 剩余整表扫描（直连，harness 120 步，LEDGERLINE_SCANLOG=1；次数）
过账路径：
- `GlOps.Post` 里 `contact` 12 次（GlOps.cs 里对 Contacts.ScanAll 的筛选，应换成 ByName / 按 id 查询）。
- `OrderOps.NewOrder` contact 4、`InvoiceDraftOps.SaveDraft` contact 4、`ReturnOrderOps.NewReturnOrder` contact 2（同一类：按名 / 码找往来方）。
- `GlBook.Applied`（CvApplied.cs）cv_entry 6 + dtl_entry 6：只被列表页用（BankDocsApp.cs:128/189-196、FinanceApp.cs:396-397/609-635），不在过账路径；要改成按当前页的分录取（by-entry 查询）。
- `GlBook.ExchAdjLines`（ExchAdjust.cs:103、140）cv_entry 3；`GlBook.PendingAdjustments`（GlBook.cs:1756）value_entry 2：汇兑调整 / 成本调整任务，不是每次过账。
其它（非过账）：快照导出 `GlBook.Rows`（备份、复制，按规定保留）、`item` 3 次（ItemFilter.Apply、NamesView.Of、WarehouseOps.NewCount）、`ile` / `value_entry` 各 1（列表 / 分析页 Analysis.IleSet、IleList）、读操作里的 `<Read>b__0` 项（报表 / 列表，全部 14 项，每项 1–3 次）、`item_dim`（ToSnapshot）、`item_planning`（WarehouseOps.Suggest）、gl_register / gl_entry / gl_doc（Rows、Registers）。
这些没做的原因：B3 其余部分（名称 / 码查找、CvEntries / DtlEntries 内存筛选、列表页、全局搜索、报表、ToSummary / ListBooks、试算表）还没开始。

### 120 步耗时（run-ms，Script.Run；机器忙时波动）
json 2.2 秒；direct 11.7 秒（B2 第 3 批时 20–27 秒，B3 第一批前 22 秒）；postgres 模式不计时（IDENTICAL）。

### 验证结果（HEAD e1e24fd）
cmp json IDENTICAL；cmp direct IDENTICAL（13 个预期失败，unexpected=0）；cmp postgres IDENTICAL；Shapes（DIRTYCHECK=1）19420 项 0 不一致、0 dirty-miss；Extra json = direct（26 步）；conc2：24 凭证 + 16 发票全部成功、号码无重复、借贷平、分录号连续、预览 12 次 0 错误。

### 开放问题（file:line）
1. 核销编号差别，见上（GlBook.cs `Applications` 属性、`Replay` 里 `_apps`）。
2. `cv_entry_pos_ix` 唯一索引（0001_book.sql）：postgres 模式的差异写入目前是先删后插，所以不冲突；harness postgres 模式 IDENTICAL。以后差异写入改成先插后删或按 pos 位移时会冲突。没有改。
3. `PgRowTable.Flush` 每次把已载入的对象全部比较一遍；一次操作里同一张表载入很多行时成本随行数增长（现在每次操作只载入用到的行，所以小）。
4. 并发：写靠账套 advisory lock；读不加锁，可重复读，冲突重试 3 次，没有"重试用尽"的测试。
5. 进度文件里旧的"开放问题 1、2、4"已解决（载入扫描、Replay、EnsureIds）。

### 下一步（精确）
1. 过账路径剩余：GlOps.Post / NewOrder / SaveDraft / NewReturnOrder 里对 `Contacts.ScanAll()` 的筛选改成 `Contacts.ByName` / `ById` / `ByCode`（用 `LEDGERLINE_SCANLOG=1` 看站点；注意保持"第一条同名"语义）。
2. `Applied()`（CvApplied.cs）改成按分录取：`DtlEntries` 按 (side, entry_no) 取、`CvEntries` 按 (side, no) / transaction_no 取，再改 BankDocsApp / FinanceApp 的 6 个调用点。
3. `ExchAdjLines`、`PendingAdjustments`：加 SQL（未结分录按币种 / 日期；未调整的价值分录）。
4. B3 其余：名称 / 码查找、CvEntries / DtlEntries 的内存筛选（角色中心、未结发票、银行匹配、信用额度、预付款）、列表页、全局搜索、报表、ToSummary / ListBooks、试算表。快照导出保留 ScanAll。
5. 每一步：`dotnet build` 主工程 → 测试台 build → `bash cmp.sh json|direct|postgres` IDENTICAL → Shapes（DIRTYCHECK=1）0 → Extra 一致 → conc2 → 提交（提交说明末尾加 Co-Authored-By 行）。

## 接手第二轮（HEAD 0c46f3f 起；这一节是最新）

### 57bfd04 之后的提交
- a99e890：B3 过账路径不再整表扫描（往来方按名查询 `GlOps.NamedContact` / `IContactTable.FindNamed`、汇率重估 `ICvTable.UpTo`、`IValueTable.ActualByIleAccount`、核销情况 `IDtlTable.LiveApplications`、`GlBook.AppliedOf / CvOrNull / CvOfBank` 按分录查、核销编号 `ItemApplication.No` 读时按整本重放顺序编号）。
- 0c46f3f：角色中心数字、未结发票、银行匹配候选、信用额度、预付款检查，账套列表 / 汇总、模块开关改成 SQL。

### 整表扫描日志（LEDGERLINE_SCANLOG=1，harness 120 步 direct；0c46f3f）
日志现在输出前 3 个非表对象的调用帧（file:line），不再只给一个帧名。57 个站点 / 62 次扫描（修改前后一致）。

**过账路径：空。** （没有任何一次过账 / 订单 / 草稿保存扫描整表。）
批量写操作（不是过账，本来就要遍历所有往来方 / 商品；记在这里，不算过账路径）：
- Reminders.cs:62（CreateReminders，contact 1 次）、Reminders.cs:108（CreateFinChargeMemos，contact 1 次）；Warehouse.cs:148（NewCount，item 1 次，盘点单要列出所有商品）；Warehouse.cs:362（Suggest，item_planning 1 次，计划建议要看所有计划参数）。

**读侧（列表 / 报表 / 搜索）13 次：**
- LedgerApp.cs:368 gl_register（登记簿列表）、LedgerApp.cs:627 value_entry（DocList）
- InventoryApp.cs:841 value_entry、:849 ile（IleList）、:873 → Analysis.cs:265 value_entry、:266 gl_doc（Analysis.IleSet）、LedgerViews.cs:94 NamesView.Of（item 1、contact 1）
- InventoryApp.cs:643 → Analysis.cs:385 ItemFilter.Apply（item 1）、:644 → GlBook.cs:2009 ItemValues（value_entry 1）
- FinanceApp.cs:493 bank_entry、FinanceApp.cs:559 exch_adj_register、FinanceApp.cs:297 → :824 Party（contact 1）

**导出（备份 / 复制 / JSON）45 次：** GlBook.Rows（GlBook.cs:78、:82，GlSnapshot.cs:46 ToSnapshot）：wht_entry、vat_entry、vat_return、vat_return_period、value_entry、ile、gl_register、gl_entry、gl_doc、fin_charge_memo、exch_adj_register、dtl_entry、bank_rec、bank_entry、reminder_doc、item_dim、contact_dim、cv_entry 各 1 次；另外 BookCommandExecutor.cs:72 里 Read lambda 直接显示的 27 次（item 4、ile 2、contact 2，以及 warehouse_transfer、voucher_doc、trade_order、time_register、reval_draft、return_order、price_line、phys_count、payment_doc、note_draft、item_planning、invoice_draft、inv_doc、exch_rate、change_log、bom、bank_transfer_doc、assembly_record、application_doc 各 1）是 harness 取整本快照 JSON（M 里的表 RowTableJson 序列化），属于导出。

### HEAD 0c46f3f 验证
cmp json / direct / postgres 全部 IDENTICAL（unexpected=0）；Shapes（DIRTYCHECK=1）17782 项 0 不一致、0 dirty-miss；Extra json = direct（77 步）、与参考代码 4 处允许的差别（unexpected 0）；conc2：24 凭证 + 16 发票全部成功、号码无重复、借贷平、分录号连续、预览 12 次 0 错误。120 步 run-ms：json 2.9 秒、direct 17.4 秒（机器忙时波动）、postgres 4.1 秒。

## 接手第三轮（HEAD b413aa0 之后；这一节是最新）

### 本轮完成
- 草稿版本（9105104）：13 种草稿 / 订单带 `Version`（从 1 起，每次保存 +1，旧版本保存拒绝，消息「这张单据刚被别人改过，请刷新后再改」）；REST `version` 可选；页面透传。
- 规模测量（harness `Big.cs`、`big/gen.sql`、`big/mk.sh`；库 `ledgerline_dbwork_big`：50 万总账分录、2 万往来方、15 万往来分录、5000 商品、30 万 ILE / 价值分录、10 万已过账单据、2000 草稿）。`PgStats`（Infrastructure/Postgres/PgStats.cs，仅调试计数：语句数、读回行数、按语句文字累计、第 3000 行时的调用栈）。
- 1f67508：过账 / 冲销不再整表读取。
  - `GlBook.Replay`（GlBook.cs:1346 附近）只重放部分商品时，直接成本用 `IValueTable.DirectCostsOf(itemIds)` 在 SQL 里按商品汇总（以前每次读整张 value_entry，30 万行）。
  - `DtlOf`（CvLedger.cs）改成 `IDtlTable.OfEntry(side, entryNo)`（以前第一次调用就把整张 dtl_entry 读进索引，27.5 万行）；内存实现自己建索引。
  - `CancelledDocs`（GlFeatures.cs:412）只按有更正单的原单编号取原单（以前读全部已过账单据 40 万行）。
  - `PostedDocActions.cs:222` 冲销链找「从它的商品分录开的票」改成 `IDocsTable.PostedReferencingIles`（SQL；加了 gl_line 四个 ile 列和 gl_line_charge_assign.ile_no 的索引，0001_book.sql）。
- b413aa0：`CvLedger.Stats` 一次取该往来方全部明细分录（`IDtlTable.OfEntries`）；`FinanceApp.LedgerEntries` 按名称筛时只读该往来方的分录（`IContactTable.AllByName` + `CvEntries.OfParty`）。

### 测量（直连，大库；时间 ms / 语句数 / 读回行数）
| 操作 | 之前 | 之后 |
|---|---|---|
| 过账凭证 | 3147 / 56 / 300100 | 329 / 56 / 30 |
| 销售发票 3 行过账 | 4429 / 110 / 300349 | 537 / 110 / 470 |
| 收款核销过账 | 6750 / 76 / 575357 | 326 / 76 / 41 |
| 冲销已过账发票 | 68263 / 230 / 2520903 | 1308 / 289 / 1289 |
| 打开已过账单据（DocCard） | 381 / 31 / 38 | 203 / 31 / 38 |
| 客户列表（PartyList，不分页、不筛选） | 90084 / 380142 / 486677 | 8785 / 30031 / 292881 |
| 客户分类账（一个客户） | 413003 / 60039 / 120742 | 174 / 20 / 38 |
| 试算表（11 月） | 398 / 17 / 85 | 368 / 17 / 85 |
| 商品分类账（一个商品） | 13852 / 99 / 549918 | 1266 / 317 / 65871 |
| 全局搜索（一个名称） | 1156 / 732 / 2805 | 1126 / 732 / 2805 |
注：「之后」是修改后单次运行（BIG_ONLY / BIG_SKIP 分段跑），不是 5 次中位数；内存 3 GB 上下是生成大库后的进程，不是账本（账本不留在内存）。冲销行的语句数 289 比之前多是因为现在逐步骤小查询，不是整表。

### 仍然读很多行 / 语句（file:line，未修）
1. `InventoryApp.cs:879` → `LedgerViews.cs:94 NamesView.Of`：商品分类账页读全部商品（5011 行）和全部往来方（2 万行）+ contact_side 4 万行（65871 行的来源）。
2. `FinanceApp.cs:732 PartyList` / `CvLedger.cs:712 Stats`：整份客户列表仍每个往来方 2 条语句（3 万语句）；要按页、按名称在 SQL 里筛、排、分页（第 2 项）。
3. 全局搜索 732 条语句：`GlobalSearchService` 对每个候选单据分别取行和往来方（gl_line `= any` 批量 + contact 逐个）。
4. `LedgerApp.cs:626/675/742`、`InventoryApp.cs:837/888`、`Analysis.cs:215`、`Revaluation.cs:193`：`CancelledDocs()` 仍被列表页调用，现在便宜（只读更正单），但每次列表一条查询。

### 没做的（按任务清单）
- 第 2 项：账户余额 / 账户分类账期初余额、登记簿、草稿 / 订单列表、客户 / 供应商 / 商品列表页和选择器的 SQL 筛选排序分页、TableQueryEngine / IndexById、Aging；harness `Extra.cs` 里对应读调用（每个 2–3 组参数 json vs direct）。除上面两处外没有开始。
- 第 3 项的多账套检查（200 个小账套复制、50 个不同账套各过一笔、每笔耗时和进程内存、必要时设置缓存 LRU）：`Big.cs` 里 `Many` 仍是占位（打印 "many: todo"），没有开始。设置缓存没有上限（MultiBookManager 的 setup 缓存），这是开放风险。

### 扫描清单（LEDGERLINE_SCANLOG=1，harness 120 步 direct，HEAD b413aa0；50 个站点 / 55 次）
过账路径：空。读侧：约 10 个站点（IleList item/contact/value_entry/ile、Analysis.IleSet、ItemFilter.Apply、gl_register 登记簿、exch_adj_register、FinanceApp.Party contact、各草稿 / 订单列表的 `<Read>` 内表扫描）。导出（ToSnapshot / GlBook.Rows，保留 ScanAll）：约 25 个站点。批量写（Reminders、FinChargeMemos、NewCount、Suggest）：4 个站点。明细见 `scan-summary.txt`（harness 目录）。

### 验证（HEAD b413aa0）
repo 与 harness 构建 0 错误；cmp json / direct / postgres IDENTICAL（13 个预期失败，unexpected=0）；Shapes（DIRTYCHECK=1）17782 项 0 不一致、0 dirty-miss；Extra json = direct（318 步），与参考代码 4 处允许差别（unexpected 0）；conc2：24 凭证 + 16 发票 distinct，平衡，编号连续。预览一项 `25P02` 是已有的预览事务提示，未变。
120 步耗时（run-ms）：json 2.4 秒；direct 11.2 秒（本轮之前 12.8 秒）。

### 开放问题
- 设置缓存无上限（见上）。
- PartyList / 商品分类账页 / 全局搜索仍按整份或逐条读（上面 1–3）。

### 下一步（精确）
1. `LedgerViews.cs:94 NamesView.Of` 改成只取页面上出现的商品 / 往来方 id（`Items.ByIds` / `Contacts.ByIds`），再测商品分类账。
2. `FinanceApp.PartyList` 带筛选 / 排序 / 分页的 SQL 版（名称包含、编码、余额排序由 cv_entry 汇总）。
3. 实现 `Big.Many`（bigmany 模式）并给设置缓存加 LRU（容量 64 个账套）。
4. 每一步：repo build → harness build 0 错误 → cmp json / direct → Shapes → Extra → 结束时 cmp postgres + conc2 → 提交。
