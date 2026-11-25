// 导航：顶栏的模块 + 左边页面栏的分组和页面。照 BC 角色中心（Business Manager、Accountant）的导航分区，按中小企业会计精简。
// 全部页面共用这一份。每项：[名称, 已设计的页面 | null, 对应的 BC 页面 / 报表]。没设计的页面打开共用的占位页 page-todo.html。
const NAV = {
  财务: [
    ["总账", [["科目表", null, "Chart of Accounts（页面 16）"], ["科目类别", null, "G/L Account Categories（页面 790）"], ["一般日记账", null, "General Journal（页面 39）"],
      ["定期日记账", null, "Recurring General Journal（页面 283）"], ["总账分录", null, "General Ledger Entries（页面 20）"], ["总账登记簿", null, "G/L Registers（页面 116）"]]],
    ["期末", [["月结", "page-month-end.html", "Ledgerline：把 BC 的期末处理（报表 596、795、1002、20、94 和锁定日期）排成一张清单，BC 没有这一页"], ["会计期间", null, "Accounting Periods（页面 100）"], ["锁定日期", null, "General Ledger Setup 的 Allow Posting From / To（页面 118）"],
      ["调整汇率", null, "Exch. Rate Adjustment（报表 596）"], ["年度结账", null, "Close Income Statement（报表 94）"]]],
    ["税务", [["增值税申报", null, "VAT Report List（页面 744）"], ["增值税报表设置", null, "VAT Statement Names（页面 320）"], ["增值税结算", null, "Calc. and Post VAT Settlement（报表 20）"]]],
    ["固定资产", [["固定资产", null, "Fixed Asset List（页面 5601）"], ["固定资产日记账", null, "Fixed Asset G/L Journal（页面 5628）"], ["计算折旧", null, "Calculate Depreciation（报表 5692）"]]],
    ["设置", [["币种与汇率", null, "Currencies（页面 5）"], ["维度", null, "Dimensions（页面 536）"], ["预算", null, "G/L Budget Names（页面 121）"]]],
  ],
  现金管理: [
    ["日记账", [["收款日记账", "page-cash-journal.html", "Cash Receipt Journal（页面 255）"], ["付款日记账", "page-cash-journal.html?j=payment", "Payment Journal（页面 256）"], ["付款对账日记账", "page-pmt-recon.html", "Payment Reconciliation Journal（页面 1290；清单 Pmt. Reconciliation Journals 页面 1294）"]]],
    ["银行", [["银行账户", "page-list.html?l=banks", "Bank Account List（页面 371）+ Bank Account Card（页面 370）"], ["银行对账", "page-bank-rec.html", "Bank Acc. Reconciliation（页面 379；清单 Bank Acc. Reconciliation List 页面 388）"], ["银行对账单", null, "Bank Account Statement List（页面 389）"]]],
    ["现金流", [["现金流预测", null, "Cash Flow Forecast List（页面 849）"]]],
  ],
  // 销售：照 BC Business Manager 角色中心的 Sales 菜单，原样顺序、不分组（见 bc/sales-menu.md）。
  // 已过账 / 已发出的单据不单列，在各自清单里用开关切换：第 4 项 = [未过账标签, 已过账标签, 对应的 BC 已过账页面]
  销售: [
    [null, [["客户", "page-customers.html", "Customer List（页面 22）+ Customer Card（页面 21）"], ["物品", "page-list.html?l=items", "Item List（页面 31）+ Item Card（页面 30）"], ["物品费用", "page-item-charges.html", "Item Charges（页面 5800）"],
      ["销售报价", "page-list.html?l=quotes", "Sales Quotes（页面 9300）"], ["销售订单", "page-list.html?l=orders", "Sales Order List（页面 9305）", ["未过账", "已过账", "Posted Sales Shipments（页面 142）"]],
      ["框架销售订单", "page-list.html?l=blanket", "Blanket Sales Orders（页面 9303）"], ["销售发票", "page-list.html?l=invoices", "Sales Invoice List（页面 9301）", ["未过账", "已过账", "Posted Sales Invoices（页面 143）"]],
      ["销售贷项通知单", "page-list.html?l=crmemos", "Sales Credit Memos（页面 9302）", ["未过账", "已过账", "Posted Sales Credit Memos（页面 144）"]],
      ["销售退货单", "page-list.html?l=returns", "Sales Return Order List（页面 9304）", ["未过账", "已过账", "Posted Return Receipts（页面 6662）"]],
      ["催款单", "page-list.html?l=reminders", "Reminder List（页面 436）", ["未发出", "已发出", "Issued Reminder List（页面 440）"]],
      ["财务费用通知单", "page-list.html?l=finchg", "Finance Charge Memo List（页面 448）", ["未发出", "已发出", "Issued Fin. Charge Memo List（页面 452）"]]]],
  ],
  采购: [
    ["单据", [["采购报价", null, "Purchase Quotes（页面 9306）"], ["采购订单", null, "Purchase Order List（页面 9307）"], ["采购发票", "page-purch-invoice.html", "Purchase Invoice（页面 51）；清单 Purchase Invoices（页面 9308）+ Posted Purchase Invoices（页面 146）"],
      ["采购贷项通知单", null, "Purchase Credit Memos（页面 9309）"], ["采购退货单", null, "Purchase Return Order List（页面 9311）"], ["收到的单据", null, "Incoming Documents（页面 190）"]]],
    ["日记账", [["采购日记账", null, "Purchase Journal（页面 254）"]]],
    ["往来", [["供应商", null, "Vendor List（页面 27）"], ["供应商分类账", null, "Vendor Ledger Entries（页面 29）"], ["供应商明细账", null, "Vendor - Detail Trial Balance（报表 304）"],
      ["应付账龄", null, "Aged Accounts Payable（报表 322）"], ["付款建议", null, "Suggest Vendor Payments（报表 393）"]]],
    ["定期", [["定期采购发票", null, "Standard Purchase Codes（页面 177）—— BC 没有批量建定期采购发票的报表"]]],
    ["设置", [["采购价格 / 折扣", null, "Purchase Price Lists（页面 7017）"], ["采购员", null, "Salespersons/Purchasers（页面 14）"], ["供应商过账组", null, "Vendor Posting Groups（页面 111）"]]],
  ],
  库存: [
    ["物品", [["物品", "page-list.html?l=items", "Item List（页面 31）"], ["物品类别", null, "Item Categories（页面 5730）"], ["计量单位", null, "Units of Measure（页面 209）"], ["仓库地点", null, "Location List（页面 15）"]]],
    ["日记账", [["物品日记账", null, "Item Journal（页面 40）—— 库存调整用它"], ["物品重分类日记账", null, "Item Reclass. Journal（页面 393）"], ["实物盘点日记账", null, "Phys. Inventory Journal（页面 392）"]]],
    ["调拨", [["调拨单", null, "Transfer Orders（页面 5742）"]]],
    ["查询", [["物品分类账", null, "Item Ledger Entries（页面 38）"], ["价值分录", null, "Value Entries（页面 5802）"], ["库存估值", null, "Inventory Valuation（报表 1001）"]]],
    ["期末", [["调整成本", null, "Adjust Cost - Item Entries（报表 795）"], ["库存成本过账到总账", null, "Post Inventory Cost to G/L（报表 1002）"]]],
  ],
  报表: [
    ["财务报表", [["资产负债表", null, "Balance Sheet（财务报告）"], ["利润表", null, "Income Statement（财务报告）"], ["现金流量表", null, "Statement of Cash Flows（财务报告）"], ["留存收益表", null, "Retained Earnings Statement（财务报告）"]]],
    ["总账报表", [["试算平衡表", null, "Trial Balance（报表 6）"], ["按期间试算平衡表", null, "Trial Balance by Period（报表 38）"], ["科目明细账", null, "Detail Trial Balance（报表 4）"], ["财务报告设计", null, "Financial Reports（页面 108）"]]],
    ["往来报表", [["应收账龄", null, "Aged Accounts Receivable（报表 120）"], ["应付账龄", null, "Aged Accounts Payable（报表 322）"], ["客户 - 明细试算表", "page-cust-detail.html", "Customer - Detail Trial Bal.（报表 104）"],
      ["供应商明细账", null, "Vendor - Detail Trial Balance（报表 304）"], ["往来科目核对", null, "Reconcile Cust. and Vend. Accs（报表 33）"]]],
    ["税务报表", [["增值税报表", null, "VAT Statement（报表 12）"], ["增值税例外", null, "VAT Exceptions（报表 31）"], ["税号检查", null, "VAT Registration No. Check（报表 32）"]]],
    ["分析", [["维度分析", null, "Analysis View List（页面 556）"]]],
  ],
  设置: [
    ["公司", [["公司信息", null, "Company Information（页面 1）"], ["用户", null, "Users（页面 9800，System Application）"], ["权限", null, "Permission Sets（页面 9802）"], ["用户设置", null, "User Setup（页面 119）—— 每个人能过账的日期"]]],
    ["模块设置", [["总账设置", null, "General Ledger Setup（页面 118）"], ["销售与应收设置", null, "Sales & Receivables Setup（页面 459）"], ["采购与应付设置", null, "Purchases & Payables Setup（页面 460）"], ["库存设置", null, "Inventory Setup（页面 461）"]]],
    ["过账组", [["一般过账设置", null, "General Posting Setup（页面 314）"], ["库存过账设置", null, "Inventory Posting Setup（页面 5826）"], ["增值税过账设置", null, "VAT Posting Setup（页面 472）"], ["银行账户过账组", null, "Bank Account Posting Groups（页面 373）"]]],
    ["通用", [["付款条件", "page-payment-terms.html", "Payment Terms（页面 4）"], ["付款方式", null, "Payment Methods（页面 427）"]]],
    ["编号", [["编号规则", null, "No. Series（页面 456，Business Foundation）"]]],
    ["初始设置", [["初始设置向导", null, "Assisted Setup（页面 1801，System Application）"], ["期初余额导入", null, "Config. Packages（页面 8615）/ 数据迁移"]]],
  ],
};
const NAV_MODS = Object.keys(NAV);
const navTodo = (m, p) => `page-todo.html?p=${encodeURIComponent(m + "/" + p)}`;
const navFind = key => { const [m, p] = key.split("/"); for (const [g, items] of NAV[m] || []) for (const it of items) if (it[0] === p) return { m, g, it }; return null; };
const navModsHtml = mod => NAV_MODS.map(m => `<button class="mod ${m === mod ? "here" : ""}" data-m="${m}" aria-pressed="${m === mod}">${m}</button>`).join("");
// 当前页 cur = "模块/页面"；只在它所在的模块里高亮
const navGroupsHtml = (mod, cur) => NAV[mod].map(([g, items]) => (g ? `<h6>${g}</h6>` : "") + items.map(([p, href]) =>
  `<a href="${href || navTodo(mod, p)}" class="${mod + "/" + p === cur ? "on" : ""}">${p}</a>`).join("")).join("");
// 每个样张框（.frame[data-nav]）：画顶栏模块和左边页面栏；点模块只换左边的内容（看看结构），点页面才跳转
function navMount(frame) {
  const cur = frame.dataset.nav === "?" ? new URLSearchParams(location.search).get("p") || "销售/销售报价" : frame.dataset.nav;
  let mod = cur.split("/")[0]; const bar = frame.querySelector(".mods"), side = frame.querySelector(".subnav");
  const paint = () => { bar.innerHTML = navModsHtml(mod); side.querySelector(".sh .t").textContent = mod; side.querySelector(".groups").innerHTML = navGroupsHtml(mod, cur); };
  bar.addEventListener("click", e => { const b = e.target.closest(".mod"); if (b) { mod = b.dataset.m; paint(); } });
  paint();
}
document.querySelectorAll(".frame[data-nav]").forEach(navMount);
// 设计说明里的整张导航图：● 已设计（能点开），○ 还没设计
function navMapHtml() {
  const all = NAV_MODS.flatMap(m => NAV[m].flatMap(([, items]) => items)), done = all.filter(i => i[1]).length;
  return `<p class="xs muted">共 ${all.length} 项，已设计 ${done} 项（● 已设计，○ 还没设计，打开占位页）。这个标记只在设计说明里，页面栏里不显示。</p><div class="navmap">` + NAV_MODS.map(m => `<div class="nm-mod"><h5>${m}</h5>` + NAV[m].map(([g, items]) =>
    `<div class="nm-g">${g ? `<span class="muted xs">${g}</span>` : ""}${items.map(([p, href, bc]) => `<a href="${href || navTodo(m, p)}" title="${bc}" class="${href ? "done" : ""}">${href ? "●" : "○"} ${p}</a>`).join("")}</div>`).join("") + `</div>`).join("") + `</div>`;
}
document.querySelectorAll("[data-navmap]").forEach(el => el.innerHTML = navMapHtml());
// 占位页（共用的清单占位）：页面名、对应的 BC 页面；有已过账 / 已发出的，带“未过账 | 已过账”开关；客户页说明分录和报表在哪
const NAV_NOTES = {
  "销售/客户": `在 BC 里，客户的<span class="nb">分录</span>打开客户分类账分录（Customer Ledger Entries，页面 25）→ <a class="lk" href="page-cust-ledger.html">客户分类账</a>；
    <span class="nb">报表 › 财务报表</span>里有客户明细试算表（Customer - Detail Trial Bal.，报表 104）→ <a class="lk" href="page-cust-detail.html">客户 - 明细试算表</a>，同组还有对账单、截至某日余额、客户试算平衡、账龄汇总。`,
};
if (document.getElementById("todoT")) {
  const key = new URLSearchParams(location.search).get("p") || "销售/客户", f = navFind(key), it = f ? f.it : [key, null, ""], sw = it[3];
  let on = 0;
  const paintTodo = () => {
    document.getElementById("todoT").textContent = it[0];
    document.getElementById("todoG").textContent = f ? (f.g ? `${f.m} › ${f.g}` : f.m) : "";
    document.getElementById("todoSw").innerHTML = sw ? sw.slice(0, 2).map((t, k) => `<button class="${k === on ? "on" : ""}" data-k="${k}">${t}</button>`).join("") : "";
    document.getElementById("todoSw").hidden = !sw;
    document.getElementById("todoBc").textContent = f ? `对应 BC：${sw ? (on ? sw[2] : it[2]) : it[2]}${sw ? `（另一边：${on ? it[2] : sw[2]}）` : ""}` : "导航里没有这一项";
    document.getElementById("todoNote").innerHTML = NAV_NOTES[key] || ""; document.getElementById("todoNote").hidden = !NAV_NOTES[key];
  };
  document.getElementById("todoSw").addEventListener("click", e => { const b = e.target.closest("[data-k]"); if (b) { on = +b.dataset.k; paintTodo(); } });
  paintTodo(); document.title = it[0] + " · Ledgerline";
}
