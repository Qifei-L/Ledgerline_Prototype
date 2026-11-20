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

现有原型：

| 原型 | 内容 |
|---|---|
| `InventoryBuckets` | 商品类别 + 四种桶（① 计价方法、② 商品过账组、③ 存货过账组、④ 税组）。每个桶是一个筛选器（按类别和标签，条件之间是"且"），每种桶每个商品必须恰好被一个选中；桶里可按业务过账组、仓库、业务税组加行。另有简单库存核心（移动、移动加权平均重放、单据分录，科目在单据保存时定下） |

## 运行

需要 .NET SDK 10。

```
cd Ledgerline.Prototypes
dotnet run
```

浏览器打开 http://localhost:5187 。
