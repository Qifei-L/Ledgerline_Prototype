# Ledgerline 原型

用 C# 写的一次性设计原型。目的只有两个：检查设计站不站得住，让所有者能点一点。

**这里不是产品。** 正式产品是 Rust 仓库 `Ledgerline_Core_Backend`，这里的代码不搬过去。

## 规则

- 只做原型。不写测试。
- 不用真数据库：账簿在内存里，每次写入后整本存成 `data/book-<公司>.json`（每家公司一个文件），启动时读回；没有文件才载入公司的起始数据（只有主数据和设置）。没有迁移。
- 不做登录、权限和任何安全措施。
- 不搞钉住：不写"金额必须等于某个数"的固定答案（golden numbers）。
- 不搞各类比对：不和 Rust 仓库、BC、设计文档对比；不写对账检查，也不写不变量检查器。
- 技术：ASP.NET Core 后端（只有 `/api/ui/*`）+ Slint 桌面端（Rust）。页面是 JSON 描述，能生成就生成，求快。
- 金额用 `decimal`，舍入一律"半数远离零"（`MidpointRounding.AwayFromZero`），只在 `Money` 一个地方实现。不用默认的银行家舍入。
- 界面文字用中文，标识符用英文。

## 结构

桌面端是唯一的界面，后端只为它服务：

- `Slint/`：桌面端（Rust + Slint）。它没有写死的业务页面：菜单和每个页面都来自后端的 JSON 页面描述，按描述画列表、卡片、日记账和报表，读写都走 `/api/ui/*`。首页的 AI 助手也只用这些接口查数。
- `Ledgerline.Prototypes/UiPages/pages/{id}.json`：页面描述（列、筛选、字段、动作、菜单位置 `menu`）。改文件就改页面，不用重新编译，也不用发新的桌面端。写法见 `docs/ui-skeleton.md`。
- `Ledgerline.Prototypes/GeneralLedger/`：模型和业务逻辑（照 BC 的总账、应收应付、银行、存货、增值税），以及桌面端的接口：`UiPages.cs`（菜单和页面描述）、`UiData*.cs`（`/api/ui/data/{source}`）、`UiWrite*.cs`（`/api/ui/write/{name}` 和 `/api/ui/run/{action}`）。接口见 `docs/api.md`。
- `Ledgerline.Prototypes/Demo/`：公司的起始数据。现在只有一家公司 KH（金边贸易有限公司（柬埔寨），本位币 USD，申报币种 KHR），也是第一次启动时打开的公司。第一次打开时直接调用 C# 业务方法生成，只有主数据和设置（科目表、过账组和过账设置、增值税和预扣税设置、付款条件、币种和汇率、仓库和库位、往来方、商品、附加费、银行账户、审批用户和工作流、财务报表、增值税报表和期间），没有过账单据、分录和期初余额，商品都是 0 库存。
- 数据：当前公司的账簿在内存里，每次写入和动作之后存到 `data/book-<公司>.json`（如 `data/book-KH.json`），`data/company.txt` 记打开的是哪家。

- 主数据和过账设置照 BC：商品卡片上的一般产品、存货、增值税产品过账组；客户/供应商卡片上的业务过账组和客户/供应商过账组；一般过账设置、存货过账设置、增值税过账设置按组合精确查找。
- 只追加的总账：过账后的单据和分录不改，更正靠贷项和冲销（可以红字）；商品分类账 + 价值分录；调整成本只追加；允许过账期间。
- 一般日记账、定期日记账和分摊、维度、结转损益、预算、来源代码、原因代码、变更日志、按维度看余额、余额/预算矩阵。

## 运行

需要 .NET SDK 10 和 Rust。

```
cd Ledgerline.Prototypes
dotnet run                 # 后端：http://localhost:5187
```

```
cd Slint
cargo run --release        # 桌面端；别的地址用 -- --api http://localhost:端口
```
