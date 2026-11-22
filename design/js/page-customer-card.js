// 客户卡片：照 BC 页面 21 Customer Card。快速选项卡、字段、重要性（Promoted / Standard / Additional）照 BC；Additional 放在每个选项卡底部的“显示更多”里。
// 改了字段就保存（BC 卡片自动保存），提示“已保存”。数据在 data/customers.js。
const q = new URLSearchParams(location.search), isNew = q.get("new") === "1";
const cust = isNew ? { no: "C10210", name: "", cur: "", hist: { quotes: 0, blanket: 0, orders: 0, invoices: 0, returns: 0, credits: 0, pShip: 0, pInv: 0, pRet: 0, pCred: 0 }, aging: [],
  bal: 0, balDue: 0, balAsVendor: 0, sales: 0, pay: 0, refunds: 0, outOrders: 0, shippedNotInv: 0, outInv: 0, invPrepmt: 0, total: 0, creditLimit: 0, lastPayDate: "", custPg: "国内", genBus: "国内", vatBus: "国内", terms: "30 天", reminder: "标准", priceCalc: "最低价格", applMethod: "手动", partnerType: "公司", blocked: "" }
  : (custByNo(q.get("no")) || CUSTOMERS[0]);
const OPT = { blocked: ["", "发货", "开票", "全部"], salesperson: ["", "Sokha Chan", "Dara Kim", "Lina Sok"], country: ["KH", "TH", "VN", "CN"], language: ["简体中文", "英语", "高棉语", "泰语"],
  genBus: ["国内", "出口"], vatBus: ["国内", "出口"], custPg: ["国内", "国外"], cur: ["", "KHR", "THB"], priceCalc: ["最低价格"], priceGroup: ["", "工程", "零售", "酒店"], discGroup: ["", "大客户"],
  applMethod: ["手动", "按最早"], partnerType: ["", "公司", "个人"], terms: ["立即付款", "15 天", "30 天", "60 天"], method: ["银行转账", "现金", "支票"], reminder: ["", "标准"], finCharge: ["", "1.5%"],
  location: ["", "金边仓", "金边二仓", "暹粒门店"], reserve: ["从不", "可选", "总是"], shipAdvice: ["部分", "完整"], shipMethod: ["", "送货上门", "自提", "快递"], agent: ["", "DHL", "Kerry"], copyAddr: ["公司", "售至客户"] };
const BOOL = new Set(["privacyBlocked", "disableSearch", "useGln", "allowLineDisc", "pricesInclVat", "printStatements", "blockPmtTol", "exclPmtPractices", "combineShip"]);
const ledgerHref = `page-cust-ledger.html?cust=${encodeURIComponent(cust.name)}`;
// 字段：[键, 标签, 重要性 P/S/A, 类型（空 = 文本；ro = 只读金额；rot = 只读文本；link = 只读金额，点开客户分类账）]；["—", 小标题] = BC 的子分组
const TABS = [
  { id: "gen", title: "常规", open: true, fields: [["no", "编号", "S", isNew ? "" : "rot"], ["name", "名称", "P"], ["bal", "余额（本币）", "S", "link"], ["balAsVendor", "作为供应商的余额（本币）", "S", "ro"],
    ["balDue", "到期余额（本币）", "S", "link"], ["creditLimit", "信用额度（本币）", "S", "money"], ["blocked", "冻结", "S"], ["privacyBlocked", "隐私冻结", "A"], ["salesperson", "销售员代码", "A"],
    ["respCenter", "责任中心", "A"], ["docSending", "单据发送配置", "A"], ["sales", "本财年销售总额", "S", "ro"], ["costs", "成本（本币）", "S", "ro"], ["profit", "利润（本币）", "A", "ro"],
    ["profitPct", "利润 %", "A", "rot"], ["modified", "上次修改日期", "A", "rot"], ["disableSearch", "禁用按名称搜索", "A"]] },
  { id: "addr", title: "地址和联系人", fields: [["—", "地址"], ["address", "地址", "S"], ["address2", "地址 2", "S"], ["country", "国家/地区代码", "S"], ["city", "城市", "S"], ["postCode", "邮政编码", "P"],
    ["map", "显示地图", "S", "map"], ["—", ""], ["phone", "电话号码", "S"], ["mobile", "手机号码", "S"], ["email", "电子邮件", "P"], ["fax", "传真号码", "A"], ["homePage", "主页", "S"],
    ["language", "语言代码", "A"], ["formatRegion", "格式区域", "A"], ["—", "联系人"], ["contactNo", "联系人代码", "A"], ["contact", "联系人姓名", "P"]] },
  { id: "inv", title: "开票", fields: [["billTo", "账单客户", "A"], ["vatRegNo", "增值税登记号", "S"], ["eori", "EORI 编号", "S"], ["gln", "GLN", "A"], ["useGln", "在电子单据中使用 GLN", "S"],
    ["copyAddr", "复制售至地址到报价，来自", "S"], ["regNo", "注册号", "A"], ["—", "过账明细"], ["genBus", "一般业务过账组", "P"], ["vatBus", "增值税业务过账组", "A"], ["custPg", "客户过账组", "P"],
    ["—", "价格和折扣"], ["cur", "币种代码", "A"], ["priceCalc", "价格计算方法", "P"], ["priceGroup", "客户价格组", "P"], ["discGroup", "客户折扣组", "P"], ["allowLineDisc", "允许行折扣", "A"],
    ["invDiscCode", "发票折扣代码", "A"], ["pricesInclVat", "价格含增值税", "A"]] },
  { id: "pay", title: "付款", fields: [["prepayPct", "预付款 %", "A"], ["applMethod", "核销方法", "A"], ["partnerType", "合作伙伴类型", "A"], ["intrastatPartner", "Intrastat 合作伙伴类型", "A"],
    ["terms", "付款条件代码", "P"], ["method", "付款方式代码", "A"], ["reminder", "催款条件代码", "A"], ["finCharge", "财务费用条件代码", "A"], ["cfTerms", "现金流付款条件代码", "A"],
    ["printStatements", "打印对账单", "A"], ["lastStatementNo", "上次对账单编号", "A", "rot"], ["blockPmtTol", "冻结付款容差", "A"], ["prefBank", "首选银行账户代码", "A"], ["exclPmtPractices", "不计入付款实践", "A"]] },
  { id: "ship", title: "发货", fields: [["shipTo", "收货地址代码", "S"], ["location", "地点代码", "P"], ["combineShip", "合并发货", "S"], ["reserve", "保留", "S"], ["shipAdvice", "发货通知", "P"],
    ["—", "发货方法"], ["shipMethod", "代码", "P"], ["agent", "承运人", "A"], ["agentService", "承运人服务", "A"], ["shipTime", "发货时间", "A"], ["baseCal", "基础日历代码", "S"], ["customCal", "自定义日历", "S", "rot"]] },
  { id: "stat", title: "统计", fields: [["—", "常规"], ["first", "客户起始日期", "A", "rot"], ["daysSinceSale", "距上次销售天数", "A", "rot"], ["items", "已售不同物品数", "A", "rot"],
    ["—", "余额"], ["bal", "欠款 - 当前", "S", "link"], ["owedExpected", "欠款 - 预期", "A", "ro"], ["owedTotal", "欠款 - 合计", "S", "ro"], ["creditLimit", "信用额度", "S", "ro"], ["creditUse", "信用额度使用率", "S", "pct"],
    ["—", "付款"], ["balDue", "到期余额", "S", "link"], ["pay", "付款（本币）", "S", "ro"], ["avgDays", "平均收款期（天）", "A", "rot"], ["avgLate", "平均逾期付款（天）", "A", "rot"], ["paidLate", "逾期付款的发票", "A", "rot"],
    ["paidOnTime", "按时付款的发票", "A", "rot"], ["percentLate", "逾期付款百分比", "A", "pct"], ["overdueCount", "逾期付款笔数", "A", "rot"], ["lastPayDate", "最近收款日期", "A", "rot"], ["lastPayAmt", "最近收款金额", "A", "ro"], ["lastPayOnTime", "最近付款是否按时", "A", "rot"],
    ["—", "本年销售"], ["postedInvAmt", "已过账发票金额", "S", "ro"], ["crMemoAmt", "已过账贷项通知单金额", "S", "ro"], ["outInvAmt", "未过账发票金额", "S", "ro"], ["outCrAmt", "未过账贷项通知单金额", "S", "ro"],
    ["totalSales", "销售总额", "S", "ro"], ["invDisc", "发票折扣", "S", "ro"], ["—", "交互"], ["inter", "交互", "A", "rot"], ["interDate", "最近交互日期", "A", "rot"], ["interType", "最近交互类型", "A", "rot"], ["interFreq", "最常见交互类型", "A", "rot"]],
    chart: true },
];
const tOpen = Object.fromEntries(TABS.map(t => [t.id, !!t.open])), tMore = {};
const show = v => v === undefined || v === null || v === "" ? "" : v;
function ctl([k, label, imp, type]) {
  const v = cust[k];
  if (type === "ro") return `<div class="ro num">${fmt(+v || 0)}</div>`;
  if (type === "link") return `<div class="ro num"><a class="lk" href="${ledgerHref}">${fmt(+v || 0)}</a></div>`;
  if (type === "rot") return `<div class="ro">${show(v) === "" ? '<span class="muted">—</span>' : v}</div>`;
  if (type === "pct") return `<div class="ro num">${+v || 0} %</div>`;
  if (type === "map") return `<div class="ro"><a class="lk" href="#" data-map>显示地图</a></div>`;
  if (type === "money") return `<div class="affix"><input class="input num" data-k="${k}" value="${fmt(+v || 0)}"><span class="sfx">USD</span></div>`;
  if (BOOL.has(k)) return `<label class="tgl"><input type="checkbox" data-k="${k}" ${v === "是" ? "checked" : ""}><span></span><em>${v === "是" ? "是" : "否"}</em></label>`;
  if (OPT[k]) return `<select class="input" data-k="${k}">${[...new Set([...OPT[k], show(v)])].map(o => `<option value="${o}" ${o === show(v) ? "selected" : ""}>${o || (k === "cur" ? "（本币 USD）" : "—")}</option>`).join("")}</select>`;
  return `<input class="input ${k === "name" && !v ? "missing" : ""}" data-k="${k}" value="${show(v)}" autocomplete="off">`;
}
// 收起时一行摘要 = 这个选项卡的 Promoted 字段（BC 收起的快速选项卡上显示 Promoted 字段）
const summary = t => t.fields.filter(f => f[2] === "P" && f[0] !== "—").map(f => show(cust[f[0]]) || "—").join(" · ");
function renderTabs() {
  $("ccTabs").innerHTML = TABS.map(t => {
    const open = tOpen[t.id], more = t.fields.filter(f => f[2] === "A");
    const fields = t.fields.filter(f => f[0] === "—" || f[2] !== "A" || tMore[t.id]);
    const body = fields.map((f, i) => f[0] === "—" ? (f[1] ? `<div class="dsub">${f[1]}</div>` : `<div class="dsub gap"></div>`) : `<div class="dfield"><label>${f[1]}</label>${ctl(f)}</div>`).join("")
      .replace(/<div class="dsub[^"]*">[^<]*<\/div>(?=(<div class="dsub|$))/g, "");   // 子分组里没有显示的字段就不要标题
    return `<section class="ftab ${open ? "" : "closed"}" data-t="${t.id}"><div class="fh2" data-tt="${t.id}" role="button" tabindex="0" aria-expanded="${open}">${icon("down")}<span>${t.title}</span>${open ? "" : `<span class="fsum">${summary(t)}</span>`}</div>
      <div class="dform">${body}</div>${t.chart && open ? agingChart() : ""}
      ${more.length ? `<div class="dmore"><button class="btn more-t ${tMore[t.id] ? "open" : ""}" data-tm="${t.id}">${tMore[t.id] ? "显示更少" : "显示更多"}</button></div>` : ""}</section>`;
  }).join("");
}
// BC Aged Acc. Receivable Chart（统计选项卡里）：按到期日的账龄，本币
function agingChart() {
  const max = Math.max(1, ...cust.aging.map(a => Math.abs(a[1])));
  return `<div class="aging"><div class="xs muted">应收账龄（按到期日，本币）</div>${cust.aging.map(([t, v]) => `<div class="ab"><span>${t}</span><span class="bar"><i style="width:${Math.abs(v) / max * 100}%" class="${t === "未到期" ? "" : v ? "late" : ""}"></i></span><span class="num">${fmt(v)}</span></div>`).join("")}</div>`;
}
// 信息栏（BC 页面 21 的 FactBox）：客户图片、附件、售至客户销售历史、客户统计、维度
function renderFb() {
  const ini = (cust.name || "?").replace(/[^A-Za-z一-龥]/g, "").slice(0, 2).toUpperCase();
  $("fbCcBody").innerHTML = `<div class="fs"><h5>客户图片</h5><div class="cpic">${ini}</div></div><div class="fs"><h5>附件</h5><div class="muted">0 个附件</div></div>`
    + custHistFb(cust) + custStatsFb(cust)
    + `<div class="fs"><h5>维度</h5>${cust.no === "C10010" ? kvRow("部门", "工程部") : '<div class="muted">没有默认维度</div>'}</div>`;
}
function render() {
  $("ccTitle").textContent = isNew ? "新建客户" : `${cust.no} · ${cust.name}`;
  $("ccCrumbs").innerHTML = `<a class="lk" href="page-customers.html">客户</a><span class="sep">›</span><span>${cust.no}</span>`;
  $("ccBadge").hidden = !cust.blocked; $("ccBadge").textContent = cust.blocked ? "已冻结：" + cust.blocked : "";
  renderTabs(); renderFb(); paintIcons();
}
// 动作：分录、统计、新建单据 ▾、报表 ▾（BC 页面 21 的报表），⋯ 里其它
const CC_REPORTS = [["detAging", "客户详细账龄", "Customer Detailed Aging（报表 106）"], ["labels", "客户 - 标签", "Customer - Labels（报表 110）"],
  ["balToDate", "客户 - 截至某日余额", "Customer - Balance to Date（报表 121）"], ["statement", "对账单", "Customer Statement（报表 153）"], ["schedStatement", "计划对账单", "Scheduled Statements"]];
const ccDd = (label, items) => `<span class="dd"><button class="btn outline" data-ccdd>${label}<i data-i="down"></i></button><div class="menu" hidden>${items}</div></span>`;
$("ccActs").innerHTML = `<button class="btn outline" data-cc="entries">分录</button><button class="btn outline" data-cc="stats">统计</button>`
  + ccDd("新建单据", CL_NEWDOC.map(([a, t]) => `<button data-cc="${a}">${t}</button>`).join("")) + ccDd("报表", CC_REPORTS.map(([a, t]) => `<button data-cc="rep:${a}">${t}</button>`).join(""))
  + `<span class="dd"><button class="btn outline icon" data-ccdd aria-label="更多"><i data-i="more"></i></button><div class="menu" hidden>${[["dims", "维度"], ["approvals", "审批"], ["comments", "备注"], ["bankAcc", "银行账户"],
    ["shipTo", "收货地址"], ["contactCard", "联系人"], ["prices", "价格和折扣"], ["template", "应用模板"], ["email", "发送电子邮件"], ["merge", "合并重复项"], ["delete", "删除", true]]
    .map(([a, t, red]) => `<button data-cc="${a}" class="${red ? "dangerous" : ""}">${t}</button>`).join("")}</div></span>`;
$("ccActs").addEventListener("click", e => {
  const d = e.target.closest("[data-ccdd]"); if (d) { e.stopPropagation(); const m = d.nextElementSibling, was = m.hidden; $("ccActs").querySelectorAll(".menu").forEach(x => x.hidden = true); m.hidden = !was; return; }
  const b = e.target.closest("[data-cc]"); if (!b) return; const a = b.dataset.cc;
  if (a === "entries") location.href = ledgerHref;
  else if (a === "stats") custStatsDlg(cust);
  else if (a.startsWith("new")) custNewDoc(a, cust);
  else if (a.startsWith("rep:")) { const r = CC_REPORTS.find(x => x[0] === a.slice(4)); toast(`${r[1]}（${cust.name}）：报表还没设计 · BC ${r[2]}`); }
  else if (a === "delete") custDelete(cust);
  else toast(`${b.textContent}（样张不做事）`);
});
$("ccTabs").addEventListener("click", e => {
  const t = e.target.closest("[data-tt]"); if (t) { tOpen[t.dataset.tt] = !tOpen[t.dataset.tt]; renderTabs(); paintIcons($("ccTabs")); return; }
  const m = e.target.closest("[data-tm]"); if (m) { tMore[m.dataset.tm] = !tMore[m.dataset.tm]; renderTabs(); paintIcons($("ccTabs")); return; }
  if (e.target.closest("[data-map]")) { e.preventDefault(); toast(`在地图上打开：${cust.address}, ${cust.city}（样张不打开）`); }
});
$("ccTabs").addEventListener("change", e => {
  const el = e.target.closest("[data-k]"); if (!el) return; const k = el.dataset.k;
  cust[k] = el.type === "checkbox" ? (el.checked ? "是" : "否") : el.closest(".affix") ? parseNum(el.value) || 0 : el.value.trim();
  if (k === "name" && isNew && cust[k]) toast(`已建立客户 ${cust.no}`); else toast("已保存");
  render();
});
$("fbCcBody").addEventListener("click", e => { const a = e.target.closest("[data-cue]"); if (a) { e.preventDefault(); } });
document.querySelectorAll("[data-subtoggle]").forEach(b => b.onclick = () => b.closest(".subnav").classList.toggle("closed"));
render();
if (isNew) toast("新客户：先填名称，其它可以以后再填");
