// 首页 = 角色中心（BC Accountant Role Center，页面 9027）：头条 → 动作 → 活动（磁贴，按 BC 的组）→ 右边“我的账户”和应收账龄。
// 磁贴的名称、分组照 BC：Finance Cue（表 9054）/ Accountant Activities（页面 9037）、Approvals Activities（页面 9038）、O365 Activities（页面 1310 的“进行中”）。
// 数字从 data/firm.js 算（工作日期 2026-12-08）。“11 月结账”磁贴是我们加的（虚线框），BC 没有。
const openE = CLE.filter(e => e.rem !== 0), lcy = e => e.cur === "USD" ? e.rem : e.lcy;
const overdue = openE.filter(e => isOverdue(e.due, e.rem));
const overdueAmt = overdue.reduce((s, e) => s + lcy(e), 0), arBal = openE.reduce((s, e) => s + lcy(e), 0);
const hour = 9;
$("rcHello").textContent = `${hour < 12 ? "早上好" : "你好"}，Sokha！`;
$("rcHeads").innerHTML = [
  ["最近逾期的发票", `12 月 5 日起有 <a class="lk" href="page-cust-ledger.html">${overdue.length} 张发票逾期</a>，共 ${fmt(overdueAmt)} USD`, "Recently Overdue Invoices"],
  ["增值税申报", `<a class="lk" href="#" data-todo="增值税申报（VAT Return，页面 740）">2026-11 增值税申报</a>还没提交，12 月 20 日到期`, "Open VAT Return"],
  ["最大客户", `11 月销售额最高的客户是 Siam Retail Holdings（6,876.00 USD）`, "Top Customer"],
  ["最大一笔销售", `11 月最大一笔销售是 <a class="lk" href="page-navigate.html?doc=PSI-0005">PSI-0005</a> Riverside Boutique Hotel，3,630.00 USD`, "Largest Sale"],
].map(([t, h, en]) => `<li title="${en}"><span class="t">${t}</span><span>${h}</span></li>`).join("");
// BC 角色中心顶部的动作（Actions）：新建、付款、任务；“月结”是我们的页面
$("rcActs").innerHTML = [
  ["page-cash-journal.html", "收款日记账", "Cash Receipt Journal（页面 255）"], ["page-cash-journal.html?j=payment", "付款日记账", "Payment Journal（页面 256）"],
  ["page-pmt-recon.html", "付款对账日记账", "Payment Reconciliation Journal（页面 1290）"], ["page-bank-rec.html", "银行对账", "Bank Acc. Reconciliation（页面 379）"],
  ["page-purch-invoice.html", "新建采购发票", "Purchase Invoice（页面 51）"], ["page-navigate.html", "查找分录", "Find entries / Navigate（页面 344）"],
  ["page-month-end.html", "11 月结账", "Ledgerline：按 BC 期末处理排的清单（BC 没有这一页）"],
].map(([h, t, en]) => `<a class="btn outline sm" href="${h}" title="${en}">${t}</a>`).join("");
const cue = (n, t, en, { href = "#", cls = "", unit = "" } = {}) => `<a class="cue lg ${cls} ${n === 0 || n === "0.00" ? "zero" : ""}" href="${href}" title="${en}" ${href === "#" ? `data-todo="${t}（${en}）"` : ""}><span>${t}</span><b>${n}${unit ? `<small>${unit}</small>` : ""}</b></a>`;
const grp = (t, en, cues) => `<section class="cuegrp"><h3 title="${en}">${t}</h3><div class="cues rc">${cues.join("")}</div></section>`;
$("rcCues").innerHTML =
  grp("财务业绩", "Finance Cue · Accountant Activities", [
    cue(fmt(BANK_BAL_1130), "现金账户余额", "Cash Accounts Balance：科目类别 = 现金的科目余额", { cls: "kpi", unit: "USD", href: "page-bank-rec.html" }),
    cue(fmt(overdueAmt), "逾期销售发票金额", "Overdue Sales Invoice Amount", { cls: "kpi bad", unit: "USD", href: "page-cust-ledger.html" }),
    cue("0.00", "逾期采购发票金额", "Overdue Purch. Invoice Amount", { cls: "kpi", unit: "USD" })]) +
  grp("审批", "Approvals Activities", [
    cue(2, "待我审批的请求", "Requests to Approve", { cls: "warn" }), cue(1, "我发出的审批请求", "Requests Sent for Approval")]) +
  grp("付款", "Payments · Accountant Activities", [
    cue(overdue.length, "逾期销售单据", "Overdue Sales Documents", { cls: "bad", href: "page-cust-ledger.html" }), cue(0, "今天到期的采购单据", "Purchase Documents Due Today"),
    cue(0, "逾期采购单据", "Overdue Purchase Documents"), cue(1, "下周采购折扣", "Purchase Discounts Next Week：PPI-0007 在 12-10 前付款可享 2 %", { cls: "warn", href: "page-cash-journal.html?j=payment" })]) +
  grp("进行中", "Ongoing Sales / Ongoing Purchase · O365 Activities", [
    cue(0, "进行中的销售发票", "Ongoing Sales Invoices", { href: "page-list.html?l=invoices" }), cue(3, "进行中的采购发票", "Ongoing Purchase Invoices", { href: "page-purch-invoice.html" })]) +
  grp("现金管理", "Cash Management", [
    cue(1, "未核销的付款", "Non-Applied Payments：付款对账日记账里还没过账的银行流水", { cls: "warn", href: "page-pmt-recon.html" }), cue(2, "新的收到的单据", "New Incoming Documents")]) +
  grp("期末 <small>（我们加的，BC 没有这一组）</small>", "Ledgerline", [
    cue("6 / 8", "11 月结账：已完成的步骤", "Ledgerline 月结清单：月末日记账、银行对账、调整汇率、调整成本、库存成本过账、增值税结算、预缴利润税、锁定过账日期", { cls: "ours", href: "page-month-end.html" })]);
// 我的账户（BC My Accounts，页面 9153）+ 应收账龄（Aged Acc. Receivable 图表）
const myAcc = [["1002", BANK_BAL_1130], ["1122", arBal], ["2202", -495], ["2203", -1650], ["222103", -752.5], ["222121", -335], ["222122", -84], ["222106", -149.26]];
const notDue = openE.filter(e => !isOverdue(e.due, e.rem)).reduce((s, e) => s + lcy(e), 0);
const aging = [["未到期", notDue], ["1–30 天", overdueAmt], ["31–60 天", 0], ["60 天以上", 0]], amax = Math.max(...aging.map(a => a[1]));
$("rcSide").innerHTML = `<h3 title="My Accounts（页面 9153）">我的账户</h3><div class="tablebox">` +
  ltab([{ t: "科目", en: "No. / Name", fmt: r => `<a class="lk" href="page-navigate.html" title="打开总账分录">${r[0]}</a> ${GL[r[0]]}` }, { t: "余额", en: "Balance", num: true, w: 96, fmt: r => fmt(r[1]) }], myAcc) +
  `</div><h3 title="Aged Acc. Receivable（图表，按到期日，本币）">应收账龄</h3><div class="aging" style="margin:0">${aging.map(([t, v]) => `<div class="ab"><span>${t}</span><span class="bar"><i style="width:${amax ? v / amax * 100 : 0}%" class="${t === "未到期" ? "" : v ? "late" : ""}"></i></span><span class="num">${fmt(v)}</span></div>`).join("")}</div>`;
$("rcNote").innerHTML = `<b>设计说明 · 后台要什么</b>（只在设计稿里）<ul>
  <li>角色中心照 BC 9027：头条（Essential Business Headlines 的几条洞察）、活动磁贴、我的账户、应收账龄。磁贴按 BC 的组；红 = BC 的 Unfavorable 样式，琥珀 = Ambiguous，灰 = 0。</li>
  <li>后台：要一个 <code>RoleCenter</code> 页面描述（cuegroups，每个磁贴 = Cue 表的一个 FlowField + 点开的清单页和筛选），一个 <code>GET /books/{book}/pages/9027/data</code> 算出全部磁贴（现在没有）；“我的账户”= 用户的科目清单 + 余额（FlowField）；头条要一个“洞察”接口（现在没有）。</li>
  <li>“11 月结账”磁贴是我们加的（虚线框）：从月结清单的步骤状态来。待定：要不要放在首页。</li></ul>`;
document.addEventListener("click", e => { const a = e.target.closest("[data-todo]"); if (a) { e.preventDefault(); toast(`${a.dataset.todo}：还没设计`); } });
