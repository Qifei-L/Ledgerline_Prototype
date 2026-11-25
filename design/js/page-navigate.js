// 查找分录 = BC Navigate（页面 344，Find entries）：按单据编号 + 过账日期，在所有表里找这张单据的记录；
// 右侧信息栏“相关分录”= 表名 + 分录数（BC 的 Table Name / No. of Records），已过账单据本身也是一行（点开单据）；主区是选中那张表的记录。
// 从哪进：已过账单据、分类账分录、日记账行的“查找分录”（BC 的 Find entries，Ctrl+Alt+Q），角色中心的动作。
const DOCS = {
  "RC-0002": { date: "2026-11-14", type: "付款", src: ["客户", "C00150"], docT: "收款（已过账的日记账行）", ext: "ABA-TT-77110",
    gl: [["1002", "收款 PSI-0005", 3630, 0], ["1122", "收款 PSI-0005", 0, 3630], ["660305", "收款 PSI-0005 银行手续费", 3, 0], ["1002", "收款 PSI-0005 银行手续费", 0, 3]],
    cle: [{ e: 13, dt: "付款", party: "C00150", desc: "收款 PSI-0005", amt: -3630, rem: 0, open: false }],
    dtl: [{ e: 14, typ: "初始分录", party: "C00150", amt: -3630, le: 13 }, { e: 15, typ: "核销", party: "C00150", amt: 3630, le: 13 }, { e: 16, typ: "核销", party: "C00150", amt: -3630, le: 5 }],
    bank: [{ e: 5, desc: "收款 PSI-0005", amt: 3630 }, { e: 6, desc: "收款 PSI-0005 银行手续费", amt: -3 }] },
  "PPI-0003": { date: "2026-11-10", type: "发票", src: ["供应商", "V00160"], docT: "已过账采购发票", ext: "BCIT-2026-1187", posted: ["已过账采购发票", "Purch. Inv. Header", 122],
    gl: [["660204", "2026 年 11 月云会计软件及 IT 支持", 600, 0], ["222102", "2026 年 11 月云会计软件及 IT 支持", 60, 0], ["222104", "2026 年 11 月云会计软件及 IT 支持", 0, 60], ["222122", "预扣税 14%", 0, 84], ["2202", "Bangkok Cloud BCIT-2026-1187", 0, 516]],
    vle: [{ e: 3, dt: "发票", party: "V00160", desc: "BCIT-2026-1187", amt: -516, rem: 0, open: false }], vdtl: [{ e: 3, typ: "初始分录", party: "V00160", amt: -516, le: 3 }],
    vat: [{ typ: "采购", calc: "反向征收增值税", bus: "境外", prod: "VAT10", base: 600, amt: 60 }], wht: [{ bus: "非居民", prod: "服务", pct: 14, base: 600, amt: 84 }] },
};
// 销售发票：从客户分类账分录推出来（应收 = 含税；收入按 VAT 10 %，出口 0 %）
CLE.filter(c => c.no.startsWith("PSI-")).forEach(c => {
  if (DOCS[c.no]) return;
  const lcy = c.cur === "USD" ? c.amt : c.lcy, exp = CUSTS[c.cust].vatBus === "出口", net = exp ? lcy : Math.round(lcy / 1.1 * 100) / 100, vat = Math.round((lcy - net) * 100) / 100;
  const rev = c.no === "PSI-0005" ? [["600111", "2026 年 11 月记账服务", 0, 1500], ["600113", "年审支持 40 小时", 0, 1800]] : [[c.desc.includes("税务") ? "600112" : "600111", c.desc, 0, net]];
  DOCS[c.no] = { date: c.date, type: "发票", src: ["客户", c.cust], docT: "已过账销售发票", ext: "", posted: ["已过账销售发票", "Sales Invoice Header", 112],
    gl: [["1122", c.desc, lcy, 0], ...rev, ...(vat ? [["222101", c.desc, 0, vat]] : [])],
    cle: [{ e: c.e, dt: "发票", party: c.cust, desc: c.desc, amt: c.amt, cur: c.cur, rem: c.rem, open: c.rem !== 0 }],
    dtl: [{ e: c.e, typ: "初始分录", party: c.cust, amt: c.amt, le: c.e }],
    vat: [{ typ: "销售", calc: "一般增值税", bus: CUSTS[c.cust].vatBus, prod: "VAT10", base: net, amt: vat }] };
});
const KEY = (new URLSearchParams(location.search).get("doc") || "RC-0002").toUpperCase(), X = DOCS[KEY];
const pn = p => (CUSTS[p] || VENDS[p] || {}).name || p;
const C = (t, en, f, num, w) => ({ t, en, fmt: f, num, w });
const dcol = C("过账日期", "Posting Date", () => X.date, 0, 94), nocol = C("单据编号", "Document No.", () => KEY, 0, 80);
const TBL = [
  { k: "posted", t: () => X.posted[0], en: () => `${X.posted[1]}（表 ${X.posted[2]}）`, n: () => X.posted ? 1 : 0 },
  { k: "gl", t: () => "总账分录", en: () => "G/L Entry（表 17）", cols: [dcol, nocol, C("科目编号", "G/L Account No.", r => r[0], 0, 70), C("科目名称", "G/L Account Name", r => GL[r[0]]), C("说明", "Description", r => r[1]),
      C("借方金额", "Debit Amount", r => r[2] ? fmt(r[2]) : "", 1, 92), C("贷方金额", "Credit Amount", r => r[3] ? fmt(r[3]) : "", 1, 92)] },
  { k: "cle", t: () => "客户分类账分录", en: () => "Cust. Ledger Entry（表 21）", cols: cv("客户") },
  { k: "dtl", t: () => "客户明细分录", en: () => "Detailed Cust. Ledg. Entry（表 379）", cols: dt("客户") },
  { k: "vle", t: () => "供应商分类账分录", en: () => "Vendor Ledger Entry（表 25）", cols: cv("供应商") },
  { k: "vdtl", t: () => "供应商明细分录", en: () => "Detailed Vendor Ledg. Entry（表 380）", cols: dt("供应商") },
  { k: "vat", t: () => "增值税分录", en: () => "VAT Entry（表 254）", cols: [dcol, nocol, C("类型", "Type", r => r.typ, 0, 50), C("增值税计算类型", "VAT Calculation Type", r => r.calc, 0, 120),
      C("业务组", "VAT Bus. Posting Group", r => r.bus, 0, 60), C("产品组", "VAT Prod. Posting Group", r => r.prod, 0, 64), C("基数", "Base", r => fmt(r.base), 1, 92), C("金额", "Amount", r => fmt(r.amt), 1, 92)] },
  { k: "wht", t: () => "预扣税分录", en: () => "WHT Entry（表 50110，KH 本地化）", cols: [dcol, nocol, C("业务组", "WHT Business Posting Group", r => r.bus, 0, 80), C("产品组", "WHT Product Posting Group", r => r.prod, 0, 64),
      C("%", "WHT %", r => r.pct, 1, 40), C("基数", "Base", r => fmt(r.base), 1, 92), C("金额", "Amount", r => fmt(r.amt), 1, 92)] },
  { k: "bank", t: () => "银行账户分类账分录", en: () => "Bank Account Ledger Entry（表 271）", cols: [dcol, nocol, C("银行账户", "Bank Account No.", () => "ABA Bank", 0, 80), C("说明", "Description", r => r.desc),
      C("金额", "Amount", r => fmt(r.amt), 1, 96), C("已对账", "Statement Status", () => `<span class="badge success">已关闭</span>`, 0, 80)] },
];
function cv(p) { return [dcol, C("单据类型", "Document Type", r => r.dt, 0, 64), nocol, C(p + "编号", p === "客户" ? "Customer No." : "Vendor No.", r => `${r.party} ${pn(r.party)}`), C("说明", "Description", r => r.desc),
  C("币种", "Currency Code", r => r.cur || "USD", 0, 44), C("金额", "Amount", r => money(r.amt, r.cur), 1, 92), C("剩余金额", "Remaining Amount", r => money(r.rem, r.cur), 1, 92), C("未结", "Open", r => r.open ? "是" : "否", 0, 44)]; }
function dt(p) { return [dcol, C("分录类型", "Entry Type", r => r.typ, 0, 76), nocol, C(p + "编号", p === "客户" ? "Customer No." : "Vendor No.", r => `${r.party} ${pn(r.party)}`), C("金额", "Amount", r => fmt(r.amt), 1, 92),
  C("分类账分录号", p === "客户" ? "Cust. Ledger Entry No." : "Vendor Ledger Entry No.", r => r.le, 1, 96)]; }
const count = t => t.n ? t.n() : (X[t.k] || []).length;
let cur = "gl";
function render() {
  $("nvDoc").value = KEY; $("nvDate").value = X ? X.date : ""; $("nvExt").value = X ? X.ext : "";
  $("nvActs").innerHTML = `<button class="btn outline" data-a="find" title="Find">查找</button><button class="btn outline" data-a="show" title="Show Related Entries">显示相关分录</button>
    <button class="btn outline" data-a="print" title="Print"><i data-i="printer"></i>打印</button>
    <span class="dd"><button class="btn outline icon" data-ddbtn aria-label="更多"><i data-i="more"></i></button><div class="menu" hidden><button data-a="x" title="Find by Business Contact">按业务联系人查找</button><button data-a="x" title="Find by Item Reference">按物品参考号查找</button></div></span>`;
  if (!X) {
    $("nvDocBox").innerHTML = `<h5>单据</h5><div class="muted">没有找到 ${KEY}</div>`; $("nvSrcBox").innerHTML = `<h5>来源</h5><div class="muted">—</div>`;
    $("nvTbls").innerHTML = `<div class="th"><span>相关分录</span><span>分录数</span></div><div class="empty-state" style="padding:var(--sp-5)">没有记录</div>`; $("nvDet").innerHTML = ""; return paintIcons();
  }
  const tabs = TBL.filter(t => count(t)), total = tabs.filter(t => t.k !== "posted").reduce((s, t) => s + count(t), 0);
  const docHref = KEY.startsWith("PSI") ? `page-document.html?no=${KEY}` : KEY.startsWith("RC") ? "page-cash-journal.html" : "page-purch-invoice.html";
  $("nvDocBox").innerHTML = `<h5 title="Document">单据</h5><div class="kv"><span>单据类型</span><span>${X.docT}</span></div><div class="kv"><span>单据编号</span><span><a class="lk" href="${docHref}">${KEY}</a></span></div><div class="kv"><span>过账日期</span><span>${X.date}</span></div><div class="kv"><span>找到</span><span>${tabs.length} 张表 · ${total} 条分录</span></div>`;
  $("nvSrcBox").innerHTML = `<h5 title="Source">来源</h5><div class="kv"><span title="Source Type">来源类型</span><span>${X.src[0]}</span></div><div class="kv"><span title="Source No.">来源编号</span><span><a class="lk" href="${X.src[0] === "客户" ? "page-customer-card.html" : "#"}">${X.src[1]}</a></span></div><div class="kv"><span title="Source Name">来源名称</span><span>${pn(X.src[1])}</span></div>`;
  $("nvTbls").innerHTML = `<div class="th"><span title="Table Name">相关分录</span><span title="No. of Entries">分录数</span></div>` + tabs.map(t => `<button data-t="${t.k}" class="${t.k === cur ? "on" : ""}" title="${t.en()}">${t.t()}<span class="n">${count(t)}</span></button>`).join("");
  const T = TBL.find(t => t.k === cur && count(t)) || TBL.find(t => t.k === "gl");
  const rows = X[T.k] || [];
  let foot = "";
  if (T.k === "gl") foot = `<td colspan="5">合计</td><td class="num">${fmt(rows.reduce((s, r) => s + r[2], 0))}</td><td class="num">${fmt(rows.reduce((s, r) => s + r[3], 0))}</td>`;
  $("nvDet").innerHTML = `<h3 title="${T.en()}">${T.t()}<small>${T.en()} · ${rows.length} 条</small></h3>` + ltab(T.cols, rows, { rn: true, foot });
  paintIcons();
}
document.addEventListener("click", e => {
  const t = e.target.closest("[data-t]"); if (t) { if (t.dataset.t === "posted") { location.href = KEY.startsWith("PSI") ? `page-document.html?no=${KEY}` : "page-purch-invoice.html"; return; } cur = t.dataset.t; render(); return; }
  const a = e.target.closest("[data-a]"); if (!a) return;
  if (a.dataset.a === "find") { const v = $("nvDoc").value.trim(); location.search = "?doc=" + encodeURIComponent(v); }
  else if (a.dataset.a === "show") toast(`打开${TBL.find(x => x.k === cur).t()}清单，筛选单据编号 = ${KEY}（样张不跳转）`);
  else toast(`${a.textContent.trim()}（样张不做事）`);
});
$("nvDoc").addEventListener("keydown", e => { if (e.key === "Enter") location.search = "?doc=" + encodeURIComponent(e.target.value.trim()); });
$("nvNote").innerHTML = `<b>设计说明 · 后台要什么</b>（只在设计稿里）<ul>
  <li>照 BC Navigate（页面 344）：输入单据编号、过账日期（可空，BC 筛选写法），在每张带“单据编号 + 过账日期”的表里数记录。BC 里 Navigate 是单据和分录上的动作（Find entries），不在菜单里；这里从角色中心和各单据进。</li>
  <li><b>后台还没有这个接口</b>：要一个 <code>GET /api/v1/books/{book}/navigate?document_no=&amp;posting_date=</code> → <code>[{ table, caption, count }]</code> + 单据和来源（来源类型、编号、名称），主区的记录用现有的 <code>GET …/pages/{page}/data?filter.document_no=…&amp;filter.posting_date=…</code>（总账分录 20、客户分类账 25、明细 573、供应商 29、明细 574、增值税 315、预扣税 50110、银行 372）。</li>
  <li>“显示相关分录”= 打开那张表的清单页并带上筛选（BC 的 Show Related Entries）。</li></ul>`;
// 右侧信息栏可以收起（同采购发票的信息栏按钮）；每页记住开 / 收（同日记账页的做法）
try { if (localStorage.getItem("ll.fb.navigate") === "closed") setFb($("nvFb"), false); } catch (_) {}
$("nvFb").querySelector("[data-fbtoggle]").addEventListener("click", () => { try { localStorage.setItem("ll.fb.navigate", $("nvFb").classList.contains("closed") ? "closed" : "open"); } catch (_) {} });
render();
