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
| Registers、Iles、Values、VatEntries、WhtEntries、CvEntries、DtlEntries、BankEntries、ExchAdjRegisters、ChangeLog、TimeRegister | 未做 |
| Docs、Orders、各草稿、VatReturns、BankRecs、Reminders、FinChargeMemos… | 未做 |
| Items、Contacts、ExchRates、Boms、Plannings、PriceLines、ItemDims、ContactDims | 未做 |

代码：src/Ledgerline.Domain/Tables/（Table.cs、EntryTable.cs）；GlBook.Entries 是 IEntryTable。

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
下一步：迁移 Registers 与 Iles（接口 + 内存实现，build，cmp.sh json，提交）。
