// 客户清单和客户卡片共用：信息栏（BC Customer Statistics FactBox、Sales Hist. Sell-to FactBox）、统计、新建单据、报表、删除
const CL_REPORTS = [   // BC 页面 22 的 报表（Reports）：分组和名称照 BC；客户明细试算表已设计，其余还没设计
  ["财务报表", [["statement", "对账单", "Customer Statement（报表 153）"], ["schedStatement", "计划对账单", "Scheduled Statements"], ["balToDate", "客户 - 截至某日余额", "Customer - Balance to Date（报表 121）"],
    ["trialBal", "客户 - 试算平衡", "Customer - Trial Balance（报表 129）"], ["detailTrial", "客户 - 明细试算表", "Customer - Detail Trial Bal.（报表 104）"], ["sumAging", "客户 - 账龄汇总", "Customer - Summary Aging（报表 105）"],
    ["detAging", "客户详细账龄", "Customer Detailed Aging（报表 106）"], ["payReceipt", "客户 - 付款收据", "Customer - Payment Receipt（报表 211）"], ["reminderRep", "催款单", "Reminder（报表 117）"]]],
  ["销售报表", [["salesList", "客户 - 销售清单", "Customer - Sales List（报表 119）"], ["salesStats", "销售统计", "Sales Statistics（报表 112）"]]],
  ["常规", [["custList", "客户清单", "Customer - List（报表 101）"], ["custRegister", "客户登记簿", "Customer Register（报表 103）"]]],
  ["销售", [["orderSum", "客户 - 订单汇总", "Customer - Order Summary（报表 107）"], ["orderDetail", "客户 - 订单明细", "Customer - Order Detail（报表 108）"], ["custItem", "客户 / 物品销售", "Customer/Item Sales（报表 113）"]]],
];
const CL_NEWDOC = [["newQuote", "销售报价"], ["newOrder", "销售订单"], ["newInvoice", "销售发票"], ["newCrMemo", "销售贷项通知单"], ["newReminder", "催款单"]];   // BC：新建单据（Promoted）
const usd = n => fmt(n);
const kvRow = (k, v, cls = "") => `<div class="kv ${cls}"><span class="muted">${k}</span><span class="num">${v}</span></div>`;
const entLink = (c, v, open) => `<a class="lk" href="page-cust-ledger.html?cust=${encodeURIComponent(c.name)}" title="打开客户分类账${open ? "" : ""}">${v}</a>`;
// BC 页面 9084 Customer Statistics FactBox：客户编号、余额、作为供应商的余额；销售：未结订单、已发货未开票、未结发票；付款：付款、退款、最近收款日期；合计、信用额度、到期余额、销售总额、已开票预付款
function custStatsFb(c) {
  return `<div class="fs"><h5>客户统计</h5>${kvRow("客户编号", c.no)}${kvRow("余额（本币）", entLink(c, usd(c.bal)))}${kvRow("作为供应商的余额（本币）", usd(c.balAsVendor))}
    <h6 class="fsg">销售</h6>${kvRow("未结订单（本币）", usd(c.outOrders))}${kvRow("已发货未开票（本币）", usd(c.shippedNotInv))}${kvRow("未结发票（本币）", usd(c.outInv))}
    <h6 class="fsg">付款</h6>${kvRow("付款（本币）", usd(c.pay))}${kvRow("退款（本币）", usd(c.refunds))}${kvRow("最近收款日期", c.lastPayDate || "—")}
    <hr class="fshr">${kvRow("合计（本币）", `<b>${usd(c.total)}</b>`)}${kvRow("信用额度（本币）", usd(c.creditLimit))}
    ${kvRow("到期余额（本币）", `<span style="${c.balDue > 0 ? "color:var(--danger)" : ""}">${usd(c.balDue)}</span>`)}${kvRow("销售总额（本币）", usd(c.sales))}${kvRow("已开票预付款金额（本币）", usd(c.invPrepmt))}</div>`;
}
// BC 页面 9080 Sales Hist. Sell-to FactBox：进行中的单据和已过账单据的张数（点数字打开清单）
function custHistFb(c) {
  const h = c.hist, cue = (n, t, href) => kvRow(t, `<a class="lk" ${href ? `href="${href}"` : `href="#" data-cue="${t}"`}>${n}</a>`);
  return `<div class="fs"><h5>售至客户销售历史</h5>${kvRow("客户编号", c.no)}${cue(h.quotes, "进行中的销售报价", "page-list.html?l=quotes")}${cue(h.blanket, "进行中的框架销售订单", "page-list.html?l=blanket")}${cue(h.orders, "进行中的销售订单", "page-list.html?l=orders")}
    ${cue(h.invoices, "进行中的销售发票", "page-list.html?l=invoices")}${cue(h.returns, "进行中的销售退货单", "page-list.html?l=returns")}${cue(h.credits, "进行中的销售贷项通知单", "page-list.html?l=crmemos")}
    ${cue(h.pShip, "已过账销售发货单", "page-list.html?l=orders&side=posted")}${cue(h.pInv, "已过账销售发票", "page-list.html?l=invoices&side=posted")}${cue(h.pRet, "已过账销售退货收货单", "page-list.html?l=returns&side=posted")}${cue(h.pCred, "已过账销售贷项通知单", "page-list.html?l=crmemos&side=posted")}</div>`;
}
document.addEventListener("click", e => { const a = e.target.closest("[data-cue]"); if (a) { e.preventDefault(); toast(`${a.dataset.cue}（清单还没设计）`); } });
function custDlg(html, width = 520) {
  let ov = $("custDlg"); if (!ov) { ov = document.createElement("div"); ov.className = "overlay"; ov.id = "custDlg"; document.body.appendChild(ov); }
  ov.innerHTML = `<div class="dialog" role="dialog" aria-modal="true" style="max-width:${width}px"><button class="btn ghost icon sm x" data-cd="x" aria-label="关闭">${icon("x")}</button>${html}</div>`;
  ov.hidden = false; paintIcons(ov);
  return new Promise(res => { ov.onclick = e => { const b = e.target.closest("[data-cd]"); if (b || e.target === ov) { ov.hidden = true; res(b ? b.dataset.cd : "x"); } }; });
}
// 统计：BC 页面 151 Customer Statistics（这里只放本币的主要数字）
function custStatsDlg(c) {
  custDlg(`<div><h4>客户统计 · ${c.no} ${c.name}</h4><div class="desc">本币 USD；BC 页面 151 Customer Statistics</div></div>
    <div class="stat2"><div class="fs">${kvRow("余额（本币）", usd(c.bal))}${kvRow("未结订单（本币）", usd(c.outOrders))}${kvRow("已发货未开票（本币）", usd(c.shippedNotInv))}${kvRow("未结发票（本币）", usd(c.outInv))}
      <hr class="fshr">${kvRow("合计（本币）", `<b>${usd(c.total)}</b>`)}${kvRow("信用额度（本币）", usd(c.creditLimit))}${kvRow("超出信用额度（本币）", usd(Math.max(0, c.total - (c.creditLimit || Infinity))))}${kvRow("到期余额（本币）", usd(c.balDue))}</div>
    <div class="fs">${kvRow("销售额（本币）", usd(c.sales))}${kvRow("利润（本币）", usd(c.profit))}${kvRow("利润 %", c.profitPct + " %")}${kvRow("发票折扣（本币）", usd(c.invDisc))}
      ${kvRow("付款（本币）", usd(c.pay))}${kvRow("退款（本币）", usd(c.refunds))}${kvRow("最近收款日期", c.lastPayDate || "—")}${kvRow("平均收款期（天）", c.avgDays)}</div></div>
    <div class="foot"><button class="btn" data-cd="ok">关闭</button></div>`, 640);
}
// 新建单据：带上客户，打开对应的单据页
function custNewDoc(act, c) {
  const q = { newQuote: "new=quote", newOrder: "new=order", newInvoice: "new=1", newCrMemo: "doc=cm&new=1", newReminder: "doc=rm&new=1" }[act];
  location.href = `page-document.html?${q}${c ? "&cust=" + encodeURIComponent(c.name) : ""}`;
}
// 报表：客户 - 明细试算表已设计（JSON 报表，打开 page-cust-detail.html），其它报表还没设计
function custReport(a, c) {
  if (a === "detailTrial") { location.href = "page-cust-detail.html" + (c ? "?cust=" + encodeURIComponent(c.name) : ""); return; }
  const r = CL_REPORTS.flatMap(g => g[1]).find(x => x[0] === a);
  toast(`${r[1]}${c ? "（" + c.name + "）" : ""}：报表还没设计 · BC ${r[2]}`);
}
// 删除：有分录（余额、未结单据）的客户不能删，不再往来就“冻结”（BC：冻结 = 发货 / 开票 / 全部）
async function custDelete(c) {
  const ents = CLE.filter(e => e.cust === c.name);
  if (c.bal !== 0 || DRAFTS.some(d => d.cust === c.name)) { toast(`${c.no} 还有余额或未过账的单据，不能删除；不再往来就把“冻结”设为“全部”`, true); return; }
  const r = await custDlg(`<div><h4>删除客户 ${c.no} ${c.name}？</h4><div class="desc">${ents.length ? `已结清的 ${ents.length} 条分录会留着。` : ""}</div></div>
    <div class="foot"><button class="btn outline" data-cd="cancel">取消</button><button class="btn danger" data-cd="ok">删除</button></div>`, 380);
  if (r === "ok") toast(`已删除 ${c.no}（样张不改数据）`);
}
