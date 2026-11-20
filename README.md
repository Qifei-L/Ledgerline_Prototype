# Ledgerline 原型

用 C# 写的一次性设计原型。目的只有两个：检查设计站不站得住，让所有者能点一点。

**这里不是产品。** 正式产品是 Rust 仓库 `Ledgerline_Core_Backend`，这里的代码不搬过去。

## 规则

- 只做原型。不写测试。
- 不用真数据库：数据全在内存里，启动时种好，重启就回到初始状态。没有迁移。
- 不做登录、权限和任何安全措施。
- 不搞钉住：不写"金额必须等于某个数"的固定答案（golden numbers）。
- 不搞各类比对：不和 Rust 仓库、BC、设计文档对比；不写对账检查，也不写不变量检查器。
- 技术：Blazor Web App（交互式服务器）+ MudBlazor。增删改页面能生成就生成，求快。
- 金额用 `decimal`，舍入一律"半数远离零"（`MidpointRounding.AwayFromZero`），只在 `Money` 一个地方实现。不用默认的银行家舍入。
- 界面文字用中文，标识符用英文。

## 结构

一个 Blazor 应用，每个原型一个文件夹：

- `Ledgerline.Prototypes/<原型名>/`：模型和逻辑
- `Ledgerline.Prototypes/Components/Pages/<原型名>/`：页面

现有原型：一个用来学习 Business Central 总账的原型（`Ledgerline.Prototypes/GeneralLedger/`）。页面都是只读的"取数"页面，数据由演示账簿（`Demo/DemoBook.cs`）或本地 API（见 `docs/api.md`）放进去，存在 `data/book.json`。

- 主数据和过账设置照 BC：商品卡片上的一般产品、存货、增值税产品过账组；客户/供应商卡片上的业务过账组和客户/供应商过账组；一般过账设置、存货过账设置、增值税过账设置按组合精确查找。
- 只追加的总账：过账后的单据和分录不改，更正靠贷项和冲销（可以红字）；商品分类账 + 价值分录；调整成本只追加；允许过账期间。
- 一般日记账、定期日记账和分摊、维度、结转损益、预算、来源代码、原因代码、变更日志、按维度看余额、余额/预算矩阵。

## 运行

需要 .NET SDK 10。

```
cd Ledgerline.Prototypes
dotnet run
```

浏览器打开 http://localhost:5187 。
