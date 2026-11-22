# 给代理的说明

- **我们是在学习 Microsoft Dynamics 365 Business Central（BC）。** 业务规则、数据结构、过账逻辑、单据流程都以 BC 为准。有疑问先查 BC 源码（GitHub 上微软的 AL 源码）和微软官方文档，照 BC 做，并写明参照了哪个 BC 对象。
- 不自己发明会计规则。和 BC 不一样的地方，要说明原因，并经老板同意。
- 界面可以比 BC 简单（见 `design/design-system.html` 和 `Web/UI-GUIDE.md`），后台规则照 BC：过账只记录事实，不改历史；已过账单据的"修改"= BC 更正，"删除"= BC 取消，都生成普通贷项通知单。
- 先搜现成的库和已有组件，复用，不手搓（`Web/UI-GUIDE.md` 第 2 节）。
- 只推 `web-ui` 分支；不推 main，不开 PR，不合并。
