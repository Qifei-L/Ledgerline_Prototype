# 基础设施（Infrastructure）需要哪些

整个项目要用到的基础设施类别。参照 Rust 版（`D:\Xero Rust\crates\infra`）已有的模块，对照 C# 版现状（更新于 2026-12-08）。
都放在 `src/Ledgerline.Infrastructure`，业务层只认 `Domain/Abstractions` 里的接口。

## 数据

| 类别 | 用来干什么 | C# 现状 |
|---|---|---|
| 存储（store） | 账簿数据落库：PostgreSQL，一次过账一个事务，单据号不重不漏，多人同时过账不冲突 | 端口与内存/JSON 仓储已就位（`IBookStore`、`MultiBookManager`、`StorageBackendMode`）；PG 落库按计划暂缓 |
| 内嵌数据库（embedded-pg） | 桌面版自带 PostgreSQL，装上就能用 | 已完成端口与本地适配器（`IEmbeddedDatabaseManager` / `LocalEmbeddedPgManager` + `/api/infra/embedded-pg/status`） |
| 备份恢复（backup） | 手动备份 + 每天自动备份，保留 7 份；恢复 = 新建一个账簿 | 已完成（`IBackupService` / `InMemorySnapshotBackupService`，SHA-256 校验、默认保留 7 份、恢复新建独立账套） |
| 附件存储（blob-store） | 单据附件、收据图片、导出文件：本地文件夹或对象存储 | 已完成（`IBlobStorage` 支持 `InMemoryBlobStorage` 与防目录穿越 `LocalDiskBlobStorage` 按配置切换） |
| 数据驻留（residency） | 每个账簿的数据放在哪个地区 / 哪个库 | 已完成（`IDataResidencyService` / `InMemoryDataResidencyService`，6 个内置区域 + 分片归属 API） |

## 运行

| 类别 | 用来干什么 | C# 现状 |
|---|---|---|
| 配置（config） | 端口、数据目录、数据库连接、存储方式（embedded / postgres / memory）等启动参数 | 已完成（`LedgerlineRuntimeOptions` 强类型配置 + 脱敏快照接口 `/api/infra/config`） |
| 密钥（secrets） | 数据库密码、邮件和 AI 的密钥，不写进代码和配置文件 | 已完成（`ISecretProvider` / `ChainedSecretProvider`：环境变量优先 + AES-256-GCM 内存密钥库，接口仅返掩码） |
| 日志（logging） | 运行日志、错误日志，按天滚动 | 已完成（`DailyRollingFileLoggerProvider` 按天滚动普通/错误日志 + `IRuntimeLogStore` 与 `/api/infra/logs`） |
| 任务队列（jobs） | 所有自动任务：月末汇兑调整、折旧、税务结算、每日备份、过账后触发的任务；失败重试 | 已完成（`IJobQueueStore` / `JobSchedulerService` / `LedgerlineJobWorker`：Cron 定时、指数退避重试、死信队列） |
| 事件（events） | 过账、改主数据后发事件，给任务队列、变更日志、通知用 | 已完成（`IDomainEventBus` / `ChannelDomainEventBus`，已接通通知与 Webhooks 订阅） |
| 时区（timezone） | 每个账簿自己的时区，"今天"、过账日期、月末按账簿时区算 | 已完成（`IBookClock` / `BookTimeZoneClock`，支持跨 Windows/Linux 的 IANA 时区换算） |

## 进出

| 类别 | 用来干什么 | C# 现状 |
|---|---|---|
| Excel | 报表导出 Excel；导入科目表、期初、商品等 | 已完成（`StandardReportService.ExportExcelXml` 导出 + `ISpreadsheetImporter` 支持科目/往来/商品/汇率/期初余额 dry-run 与提交导入） |
| CSV | 银行流水导入、简单导出 | 已完成（MT940/OFX/CAMT.053/CSV 银行导入去重 + 27 报表 UTF-8 BOM CSV 导出 + 通用 CSV 批量导入） |
| PDF / 打印 | 发票、对账单、报表打印成 PDF（要能排高棉文） | 已完成（`IPdfRenderer` / `HtmlAndHeadlessPdfRenderer`：本机 Edge/Chrome Headless 真 PDF 渲染，完美排高棉文/中文，支持标准报表与自定义 HTML 代码渲染，无浏览器自动降级 A4 HTML） |
| 邮件（mail） | 发发票、对账单、催款单 | 已完成（`IMailSender` / `SmtpMailSender` + `InMemoryOutboxMailSender` 开发发件箱） |
| 汇率来源（rate-sources） | 自动取汇率（如柬埔寨 NBC），记录来源和更新时间 | 已完成（`IRateSourceProvider` / `RateSourceService`，内置 NBC / ECB / BOT / PBOC + 同步入账） |
| 多语言（i18n） | 界面和报表的中文 / 英文 / 高棉文文本 | 已完成（`ILocalizationService`，已完整导入 `zh-CN.json`、`km-KH.json`（2,947 词条）与 `en-US`） |
| 文字提取（text-extract） | 从 PDF、图片里取文字（收据、发票识别的前一步） | 已完成（`ITextExtractor` / `HeuristicTextExtractor`，提取发票号/日期/币种/总额） |
| 搜索（search） | 跨单据、往来方、商品的全局搜索 | 已完成（`GlobalSearchService`，跨 9 类实体加权检索） |
| 表格工具（table） | 列表的分页、排序、筛选在后端统一处理 | 已完成（`TableQueryEngine` / `DatasetQueryService`，14 个数据集统一协议） |

## AI

| 类别 | 用来干什么 | C# 现状 |
|---|---|---|
| 大模型调用（llm） | AI 对话、AI 录单、AI 写报表定义；统一接不同的模型服务 | 已完成（`ILlmClient` / `ConfigurableLlmClient` 兼容 OpenAI & Anthropic + 19 份会计/柬埔寨税务 Skills） |
| MCP 服务 | 让外部 AI 通过工具读写账簿 | 已完成（`McpDispatcherService`，13 个工具 + 写操作二阶段 `cfm_` 确认门禁） |

## 参照 BC 还要补的

BC 平台自带、上面没列的：

| 类别 | BC 里叫什么 | 用来干什么 | C# 现状 |
|---|---|---|---|
| 编号规则 | No. Series | 每类单据的编号前缀、起始号、按年重置；手工编号开关；保证不重号 | 已完成（`NumberingService` + 12 套预置系列） |
| 审批流程 | Workflows / Approvals | 单据过账前按金额、类型走审批；审批人、代理、超时提醒 | 已完成（`ApprovalService`：多步/并行/代理/超时扫描） |
| 通知 | Notifications / My Notifications | 页面内提醒、到期提醒、审批待办 | 已完成（`INotificationService` + 个人通知偏好 + 自动订阅事件总线） |
| 报表布局 | Report Layouts（Word / Excel） | 发票、对账单等单据的打印格式可以换，按公司、语言选布局 | 按决策暂不做（改由 HTML→PDF 代码编辑路线承接） |
| 邮件场景 | Email Scenarios / Email Accounts | 哪类单据用哪个发件邮箱，邮件模板、附件 | 已完成（`IEmailService`：多发件箱 + 7 类场景中英双语模板） |
| 数据交换 | Data Exchange Definitions | 银行流水、付款文件等外部格式的字段映射（导入导出不写死） | 按决策暂不做 |
| 配置包 | Configuration Packages（RapidStart） | 新账簿一次导入科目表、过账组、税码等设置；国家模板 | 已完成（`IConfigPackageService` 全账套配置导出/跨账套重映射导入 + JSON Starter Packs） |
| 变更日志 | Change Log | 主数据和设置的字段级修改记录（谁、何时、旧值、新值） | 已完成（`DocumentHistoryService` 字段级 Diff 与单据版本归档） |
| 数据保留 | Retention Policies | 日志、草稿、附件保留多久，到期清理 | 已完成（`IRetentionPolicyService`：6 类保留策略 + dry-run/清理） |
| 多公司 | Companies / Copy Company | 一个账套多个公司，复制公司、跨公司查看 | 已完成（`MultiBookManager`：新建/改码/深度复制/归档/重置） |
| 接口和回调 | API / OData + Webhooks | 给外部系统读写数据，数据变了通知外部 | 已完成（全量 Minimal API + `IWebhookService` HMAC-SHA256 签名回调与投递日志） |
| 遥测 | Telemetry | 性能、出错、长时间运行的操作，方便排查 | 已完成（`ITelemetryCollector` + `TelemetryMiddleware`：P95 延迟、慢操作与错误追踪） |
| 数据升级 | Upgrade Codeunits | 版本升级时自动迁移旧数据（JSON 快照的 Format 版本号就是这件事） | 已完成（`ISnapshotUpgradeRunner`：v1→v6 5 步升级链 + dry-run） |
| 后台会话 | Background Sessions / Task Scheduler | 长时间的计算（调整成本、重估）不卡页面 | 已完成（`JobSchedulerService` + `LedgerlineJobWorker`） |

## 登录权限

| 类别 | 用来干什么 | C# 现状 |
|---|---|---|
| 身份认证 | 登录、会话、密码重置 | 已完成（PBKDF2 + HS256 JWT + RefreshToken 轮换/重放检测 + `ll_pat_*` API Token） |
| 权限 | 每个账簿一个角色，角色 × 模块的权限表 | 已完成（32 项 `module:action` 权限 + 6 内置角色 + 自定义角色 + 账套级成员） |
| 审计 | 谁在什么时候改了什么（变更日志） | 已完成（`IAuthAuditStore` + `/api/audit/auth` + 字段级变更日志） |
