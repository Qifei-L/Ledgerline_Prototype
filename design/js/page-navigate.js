// 查找分录 = BC Navigate（页面 344，Find entries）：按单据编号 + 过账日期，在所有表里找这张单据的记录；
// 右侧信息栏“相关分录”= 表名 + 分录数（BC 的 Table Name / No. of Records），已过账单据本身也是一行（点开单据）；主区是选中那张表的记录。
// 从哪进：已过账单据、分类账分录、日记账行的“查找分录”（BC 的 Find entries，Ctrl+Alt+Q），角色中心的动作。
const DOCS = {
  "RC-0002": { date: "2026-11-14", type: "付款", src: ["客户", "C00150"], docT: "收款（已过账的日记账行）", ext: "ABA-TT-77110",
    gl: [["1002", "收款 SI-005", 3630, 0], ["1122", "收款 SI-005", 0, 3630], ["660305", "收款 SI-005 银行手续费", 3, 0], ["1002", "收款 SI-005 银行手续费", 0, 3]],
    cle: [{ e: 13, dt: "付款", party: "C00150", desc: "收款 SI-005", amt: -3630, rem: 0, open: false }],
    dtl: [{ e: 14, typ: "初始分录", party: "C00150", amt: -3630, le: 13 }, { e: 15, typ: "核销", party: "C00150", amt: 3630, le: 13 }, { e: 16, typ: "核销", party: "C00150", amt: -3630, le: 5 }],
    bank: [{ e: 5, desc: "收款 SI-005", amt: 3630 }, { e: 6, desc: "收款 SI-005 银行手续费", amt: -3 }] },
  "PI-003": { date: "2026-11-10", type: "发票", src: ["供应商", "V00160"], docT: "已过账采购发票", ext: "BCIT-2026-1187", posted: ["已过账采购发票", "Purch. Inv. Header", 122],
    gl: [["660204", "2026 年 11 月云会计软件及 IT 支持", 600, 0], ["222102", "2026 年 11 月云会计软件及 IT 支持", 60, 0], ["222104", "2026 年 11 月云会计软件及 IT 支持", 0, 60], ["222122", "预扣税 14%", 0, 84], ["2202", "Bangkok Cloud BCIT-2026-1187", 0, 516]],
    vle: [{ e: 3, dt: "发票", party: "V00160", desc: "BCIT-2026-1187", amt: -516, rem: 0, open: false }], vdtl: [{ e: 3, typ: "初始分录", party: "V00160", amt: -516, le: 3 }],
    vat: [{ typ: "采购", calc: "反向征收增值税", bus: "境外", prod: "VAT10", base: 600, amt: 60 }], wht: [{ bus: "非居民", prod: "服务", pct: 14, base: 600, amt: 84 }] },
};
// 销售发票：从客户分类账分录推出来（应收 = 含税；收入按 VAT 10 %，出口 0 %）
CLE.filter(c => c.no.startsWith("SI-")).forEach(c => {
  if (DOCS[c.no]) return;
  const lcy = c.cur === "USD" ? c.amt : c.lcy, exp = CUSTS[c.cust].vatBus === "出口", net = exp ? lcy : Math.round(lcy / 1.1 * 100) / 100, vat = Math.round((lcy - net) * 100) / 100;
  const rev = c.no === "SI-005" ? [["600111", "2026 年 11 月记账服务", 0, 1500], ["600113", "年审支持 40 小时", 0, 1800]] : [[c.desc.includes("税务") ? "600112" : "600111", c.desc, 0, net]];
  DOCS[c.no] = { date: c.date, type: "发票", src: ["客户", c.cust], docT: "已过账销售发票", ext: "", posted: ["已过账销售发票", "Sales Invoice Header", 112],
    gl: [["1122", c.desc, lcy, 0], ...rev, ...(vat ? [["222101", c.desc, 0, vat]] : [])],
    cle: [{ e: c.e, dt: "发票", party: c.cust, desc: c.desc, amt: c.amt, cur: c.cur, rem: c.rem, open: c.rem !== 0 }],
    dtl: [{ e: c.e, typ: "初始分录", party: c.cust, amt: c.amt, le: c.e }],
    vat: [{ typ: "销售", calc: "一般增值税", bus: CUSTS[c.cust].vatBus, prod: "VAT10", base: net, amt: vat }] };
});
// ---- 关联单据（和 BC 不一样的地方，老板同意的方向）：上游 → 本单据 → 下游，放在一条链上 ----
// 一条链 = 几列，一列里可以有几张（同一层并列的单据，比如两次部分收款）。以哪张为中心，就在它那一列切开：左边上游，右边下游。
// RN = 链上的单据：kind 类型、en BC 表、date、who 客户 / 供应商、memo 一句话、amt [[标签, 金额或文字]]、st 状态标签、
// via 后台靠哪个字段找到它（鼠标停留显示）、gone = BC 过账后删掉的报价 / 订单（虚线框）、href = 不是单据编号、不能重新居中的（对账单）打开哪页、posted = 查找分录能找到的已过账表头
const RN = {
  "SQ-0012": { kind: "销售报价", en: "Sales Quote（表 36，已归档）", date: "2026-10-28", who: "C00150", memo: "11 月记账 + 年审支持 40 小时", amt: [["金额", 3630]], st: ["posted", "已转订单"],
    gone: "转订单后 BC 删除报价，留归档版本", via: "订单表头的报价编号（Quote No.）" },
  "SO-0015": { kind: "销售订单", en: "Sales Order（表 36）", date: "2026-11-03", who: "C00150", memo: "过账时选“发货并开票”", amt: [["金额", 3630]], st: ["posted", "已全部开票"],
    gone: "全部发货开票后 BC 删除订单", via: "发货行、发票行上的订单编号（Order No.）" },
  "SHPT-005": { kind: "已过账销售发货单", en: "Sales Shipment Header（表 110）", date: "2026-11-05", who: "C00150", memo: "11 月记账服务、年审支持", amt: [["行数", "2"]], st: ["posted", "已开票"],
    via: "发票行的发货单编号（Shipment No.）", posted: ["已过账销售发货单", "Sales Shipment Header", 110] },
  "SI-005": { kind: "已过账销售发票", en: "Sales Invoice Header（表 112）", date: "2026-11-05", who: "C00150", memo: "2026 年 11 月记账服务、年审支持", amt: [["金额", 3630], ["剩余", 0]], st: ["success", "已核销"] },
  "RC-0002": { kind: "收款", en: "Cust. Ledger Entry（表 21）· 核销", date: "2026-11-14", who: "C00150", memo: "ABA-TT-77110，另记银行手续费 3.00", amt: [["核销 SI-005", 3630], ["剩余", 0]], st: ["success", "已核销"],
    via: "客户明细分录（表 379）的核销" },
  "@STMT1-5": { label: "ABA Bank 对账单 1", kind: "银行对账", en: "Bank Acc. Reconciliation（表 273）", date: "2026-11-30", memo: "行 5 = 分录 5、6（3,630.00 − 手续费 3.00）", amt: [["对账单行", 3627]], st: ["draft", "已匹配，未过账"],
    via: "银行账户分类账分录（表 271）的对账单编号 / 行号（Statement No. / Statement Line No.）", href: "page-bank-rec.html" },

  "PQ-002": { kind: "采购报价", en: "Purchase Quote（表 38，已归档）", date: "2026-10-20", who: "V00160", memo: "云会计软件及 IT 支持，按月", amt: [["金额", 600]], st: ["posted", "已转订单"],
    gone: "转订单后 BC 删除报价，留归档版本", via: "订单表头的报价编号（Quote No.）" },
  "PO-003": { kind: "采购订单", en: "Purchase Order（表 38）", date: "2026-11-01", who: "V00160", memo: "过账时选“收货并开票”", amt: [["金额", 600]], st: ["posted", "已全部开票"],
    gone: "全部收货开票后 BC 删除订单", via: "收货行、发票行上的订单编号（Order No.）" },
  "RCPT-003": { kind: "已过账采购收货单", en: "Purch. Rcpt. Header（表 120）", date: "2026-11-10", who: "V00160", memo: "2026 年 11 月云会计软件及 IT 支持", amt: [["行数", "1"]], st: ["posted", "已开票"],
    via: "发票行的收货单编号（Receipt No.）", posted: ["已过账采购收货单", "Purch. Rcpt. Header", 120] },
  "PI-003": { kind: "已过账采购发票", en: "Purch. Inv. Header（表 122）", date: "2026-11-10", who: "V00160", memo: "BCIT-2026-1187，反向征收 + 预扣 14 %", amt: [["应付", 516], ["剩余", 0]], st: ["success", "已核销"] },
  "PY-0005": { kind: "付款", en: "Vendor Ledger Entry（表 25）· 核销", date: "2026-11-25", who: "V00160", memo: "同一张付款还付了 Sophea Lim 765.00", amt: [["核销 PI-003", 516], ["剩余", 0]], st: ["success", "已核销"],
    via: "供应商明细分录（表 380）的核销" },
  "@STMT1-13": { label: "ABA Bank 对账单 1", kind: "银行对账", en: "Bank Acc. Reconciliation（表 273）", date: "2026-11-30", memo: "行 13 = 分录 14（SWIFT OUT BANGKOK CLOUD）", amt: [["对账单行", -516]], st: ["draft", "已匹配，未过账"],
    via: "银行账户分类账分录（表 271）的对账单编号 / 行号", href: "page-bank-rec.html" },

  "SI-002": { kind: "已过账销售发票", en: "Sales Invoice Header（表 112）", date: "2026-11-05", who: "C00120", memo: "2026 年 11 月记账服务，到期 12-05", amt: [["金额", 880], ["剩余", 480]], st: ["danger", "逾期"] },
  "RC-0004": { kind: "收款", en: "Cust. Ledger Entry（表 21）· 核销", date: "2026-11-18", who: "C00120", memo: "部分收款", amt: [["核销 SI-002", 400], ["剩余", 0]], st: ["success", "已核销"],
    via: "客户明细分录（表 379）的核销" },
  "@PREC2-2": { label: "付款对账 对账单 2", kind: "付款对账日记账", en: "Bank Acc. Reconciliation（表 273，付款对账）", date: "2026-12-01", memo: "行 2 · REF SI-002，过账后核销 480.00", amt: [["对账单行", 480]], st: ["draft", "已匹配，未过账"],
    via: "付款对账行的核销单据（Applied Entries）", href: "page-pmt-recon.html" },
  "@STMT1-7": { label: "ABA Bank 对账单 1", kind: "银行对账", en: "Bank Acc. Reconciliation（表 273）", date: "2026-11-30", memo: "行 7 = 分录 8（RC-0004 部分收款）", amt: [["对账单行", 400]], st: ["draft", "已匹配，未过账"],
    via: "银行账户分类账分录（表 271）的对账单编号 / 行号", href: "page-bank-rec.html" },
};
// none = 以发票为中心时，查过但没有的种类（一行字，不画空框）
const CHAINS = [
  { cols: [["SQ-0012"], ["SO-0015"], ["SHPT-005"], ["SI-005"], ["RC-0002"], ["@STMT1-5"]], none: { "SI-005": "贷项通知单 / 更正、催款单、财务费用通知单" } },
  { cols: [["PQ-002"], ["PO-003"], ["RCPT-003"], ["PI-003"], ["PY-0005"], ["@STMT1-13"]], none: { "PI-003": "贷项通知单 / 更正" } },
  { cols: [["SI-002"], ["RC-0004", "@PREC2-2"], ["@STMT1-7"]], upNone: "直接开的发票：没有报价、订单、发货单", none: { "SI-002": "贷项通知单 / 更正、催款单、财务费用通知单" } },
];
function relOf(k) {
  const ch = CHAINS.find(c => c.cols.some(col => col.includes(k))); if (!ch) return null;
  const i = ch.cols.findIndex(col => col.includes(k));
  return { up: ch.cols.slice(0, i), down: ch.cols.slice(i + 1), upNone: i === 0 ? ch.upNone || "" : "", none: (ch.none || {})[k] || "" };
}
// 不在 DOCS 里的链上单据：收付款从银行账户分类账分录推（借贷各一行）；已过账发货 / 收货单只有表头；报价、订单查找分录找不到记录
function stubDoc(k) {
  const n = RN[k]; if (!n || n.href) return null;
  const x = { date: n.date, docT: n.kind, src: [CUSTS[n.who] ? "客户" : "供应商", n.who], ext: "", gone: n.gone };
  const b = BLE.filter(r => r.no === k);
  if (b.length) { x.bank = b.map(r => ({ e: r.e, desc: r.desc, amt: r.amt })); x.gl = b.flatMap(r => r.amt > 0 ? [["1002", r.desc, r.amt, 0], ["1122", r.desc, 0, r.amt]] : [["2202", r.desc, -r.amt, 0], ["1002", r.desc, 0, -r.amt]]); }
  if (n.posted) x.posted = n.posted;
  return x;
}
function relNode(k, cur) {
  const n = RN[k], v = a => typeof a === "number" ? fmt(a) : a;
  const body = `<div class="rk"><span>${n.kind}</span><span class="badge ${n.st[0]}">${n.st[1]}</span></div><div class="rno">${n.label || k}</div><div class="rmemo">${n.date} · ${n.memo}</div>`
    + n.amt.map(([l, a]) => `<div class="kv"><span>${l}</span><span class="num">${v(a)}</span></div>`).join("") + (n.gone ? `<div class="rg">已删除：${n.gone}</div>` : "");
  const tip = `${n.en}${n.via ? " · 找到它靠：" + n.via : ""}`;
  if (cur) return `<div class="rnode cur" title="${tip}">${body}</div>`;
  return `<a class="rnode${n.gone ? " gone" : ""}" href="${n.href || "?doc=" + encodeURIComponent(k)}" title="${tip}${n.href ? " · 打开对账页" : " · 以它为中心重新查找"}">${body}</a>`;
}
function renderRel() {
  const r = relOf(KEY), el = $("nvRel"); if (!r) { el.hidden = true; return; }
  const arr = `<span class="rarr"><i data-i="right"></i></span>`, col = c => `<div class="rcol">${c.map(k => relNode(k)).join("")}</div>`;
  const n = r.up.flat().length + r.down.flat().length;
  el.hidden = false;
  el.innerHTML = `<div class="rh"><h5 title="Related documents（BC 里分在 Navigate、Applied Entries、Document Line Tracking、银行对账几处）">关联单据</h5>
      <span class="xs muted">上游 → 本单据 → 下游；点一张，以它为中心重新查找</span><span class="grow"></span><span class="xs muted">${n} 张</span></div>
    <div class="rlanes">
      <div class="rz" style="flex:${Math.max(r.up.length, 1)} 1 0"><div class="rzl">上游</div><div class="rrow">${r.up.length ? r.up.map(col).join(arr) : `<div class="rcol rnone">${r.upNone || "没有"}</div>`}</div></div>
      <div class="rz" style="flex:1 1 0"><div class="rzl">本单据</div><div class="rrow">${arr}<div class="rcol">${relNode(KEY, true)}</div></div></div>
      <div class="rz" style="flex:${Math.max(r.down.length, 1)} 1 0"><div class="rzl">下游</div><div class="rrow">${arr}${r.down.length ? r.down.map(col).join(arr) : `<div class="rcol rnone">没有</div>`}</div></div>
    </div>${r.none ? `<div class="rnone2 xs muted">下游查过、没有：${r.none}</div>` : ""}`;
}
const KEY = (new URLSearchParams(location.search).get("doc") || "RC-0002").toUpperCase(), X = DOCS[KEY] || stubDoc(KEY);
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
// 单据编号点开哪页（样张里有页面的几种）
function docPage() { return KEY.startsWith("SI-") ? `page-document.html?no=${KEY}` : KEY.startsWith("RC") ? "page-cash-journal.html" : KEY === "PI-003" ? "page-purch-invoice.html" : ""; }
function render() {
  $("nvDoc").value = KEY; $("nvDate").value = X && !X.gone ? X.date : ""; $("nvExt").value = X ? X.ext : "";
  $("nvActs").innerHTML = `<button class="btn outline" data-a="find" title="Find">查找</button><button class="btn outline" data-a="show" title="Show Related Entries">显示相关分录</button>
    <button class="btn outline" data-a="print" title="Print"><i data-i="printer"></i>打印</button>
    <span class="dd"><button class="btn outline icon" data-ddbtn aria-label="更多"><i data-i="more"></i></button><div class="menu" hidden><button data-a="x" title="Find by Business Contact">按业务联系人查找</button><button data-a="x" title="Find by Item Reference">按物品参考号查找</button></div></span>`;
  renderRel();
  if (!X) {
    $("nvDocBox").innerHTML = `<h5>单据</h5><div class="muted">没有找到 ${KEY}</div>`; $("nvSrcBox").innerHTML = `<h5>来源</h5><div class="muted">—</div>`;
    $("nvTbls").innerHTML = `<div class="th"><span>相关分录</span><span>分录数</span></div><div class="empty-state" style="padding:var(--sp-5)">没有记录</div>`; $("nvDet").innerHTML = ""; return paintIcons();
  }
  const tabs = TBL.filter(t => count(t)), total = tabs.filter(t => t.k !== "posted").reduce((s, t) => s + count(t), 0);
  const docHref = docPage(), noTxt = docHref ? `<a class="lk" href="${docHref}">${KEY}</a>` : KEY;
  $("nvDocBox").innerHTML = `<h5 title="Document">单据</h5><div class="kv"><span>单据类型</span><span>${X.docT}</span></div><div class="kv"><span>单据编号</span><span>${noTxt}</span></div><div class="kv"><span>${X.gone ? "日期" : "过账日期"}</span><span>${X.date}</span></div><div class="kv"><span>找到</span><span>${tabs.length} 张表 · ${total} 条分录</span></div>${X.gone ? `<div class="kv"><span>状态</span><span>已删除（${X.gone}）</span></div>` : ""}`;
  $("nvSrcBox").innerHTML = `<h5 title="Source">来源</h5><div class="kv"><span title="Source Type">来源类型</span><span>${X.src[0]}</span></div><div class="kv"><span title="Source No.">来源编号</span><span><a class="lk" href="${X.src[0] === "客户" ? "page-customer-card.html" : "#"}">${X.src[1]}</a></span></div><div class="kv"><span title="Source Name">来源名称</span><span>${pn(X.src[1])}</span></div>`;
  $("nvTbls").innerHTML = `<div class="th"><span title="Table Name">相关分录</span><span title="No. of Entries">分录数</span></div>` + tabs.map(t => `<button data-t="${t.k}" class="${t.k === cur ? "on" : ""}" title="${t.en()}">${t.t()}<span class="n">${count(t)}</span></button>`).join("");
  if (!tabs.some(t => t.k !== "posted")) { if (!tabs.length) $("nvTbls").innerHTML += `<div class="empty-state" style="padding:var(--sp-5)">没有记录</div>`;
    $("nvDet").innerHTML = `<div class="empty-state"><b>没有分录</b>${X.posted ? `${X.docT}只有单据本身：行是服务（总账科目），不产生物品、价值分录` : `${X.docT}不过账，查找分录在各张表里找不到它`}；上面的关联单据照样能看、能点。</div>`; return paintIcons(); }
  const T = TBL.find(t => t.k === cur && count(t)) || TBL.find(t => t.k === "gl" && count(t)) || tabs.find(t => t.k !== "posted") || tabs[0];
  const rows = X[T.k] || [];
  let foot = "";
  if (T.k === "gl") foot = `<td colspan="5">合计</td><td class="num">${fmt(rows.reduce((s, r) => s + r[2], 0))}</td><td class="num">${fmt(rows.reduce((s, r) => s + r[3], 0))}</td>`;
  $("nvDet").innerHTML = `<h3 title="${T.en()}">${T.t()}<small>${T.en()} · ${rows.length} 条</small></h3>` + ltab(T.cols, rows, { rn: true, foot });
  paintIcons();
}
document.addEventListener("click", e => {
  const t = e.target.closest("[data-t]"); if (t) { if (t.dataset.t === "posted") { const h = docPage(); if (h) location.href = h; else toast(`样张没有 ${KEY} 的单据页`); return; } cur = t.dataset.t; render(); return; }
  const a = e.target.closest("[data-a]"); if (!a) return;
  if (a.dataset.a === "find") { const v = $("nvDoc").value.trim(); location.search = "?doc=" + encodeURIComponent(v); }
  else if (a.dataset.a === "show") toast(`打开${TBL.find(x => x.k === cur).t()}清单，筛选单据编号 = ${KEY}（样张不跳转）`);
  else toast(`${a.textContent.trim()}（样张不做事）`);
});
$("nvDoc").addEventListener("keydown", e => { if (e.key === "Enter") location.search = "?doc=" + encodeURIComponent(e.target.value.trim()); });
$("nvNote").innerHTML = `<b>设计说明 · 后台要什么</b>（只在设计稿里）<ul>
  <li>照 BC Navigate（页面 344）：输入单据编号、过账日期（可空，BC 筛选写法），在每张带“单据编号 + 过账日期”的表里数记录。BC 里 Navigate 是单据和分录上的动作（Find entries），不在菜单里；这里从角色中心和各单据进。</li>
  <li><b>后台还没有这个接口</b>：要一个 <code>GET /api/v1/books/{book}/navigate?document_no=&amp;posting_date=</code> → <code>[{ table, caption, count }]</code> + 单据和来源（来源类型、编号、名称），主区的记录用现有的 <code>GET …/pages/{page}/data?filter.document_no=…&amp;filter.posting_date=…</code>（总账分录 20、客户分类账 25、明细 573、供应商 29、明细 574、增值税 315、预扣税 50110、银行 372）。</li>
  <li>“显示相关分录”= 打开那张表的清单页并带上筛选（BC 的 Show Related Entries）。</li>
  <li><b>关联单据（和 BC 不一样，老板同意的方向）</b>：BC 没有一页把单据的前后关系串起来，分在几处：上游在 Document Line Tracking（页面 6560：发票行的 Order No. / Shipment No.，采购发票行的 Receipt No.，订单表头的 Quote No.）；收款、付款和剩余金额在 Applied Customer / Vendor Entries（页面 61 / 62，按明细分录表 379 / 380 的核销）；更正、取消在 Cancelled Document（表 1900，生成的是普通贷项通知单）；银行对账在银行账户分类账分录（表 271）的 Statement No. / Statement Line No. 和银行对账（表 273，页面 379）；催款单、财务费用通知单在已发出单据的行（表 298 / 305）。这里只是把它们排成一条链给人看，数据和规则都还是 BC 的，不新增任何过账逻辑。</li>
  <li>链怎么排：上游 → 本单据 → 下游，同一层并列的上下叠（例如 <a class="lk" href="?doc=SI-002">SI-002</a>：一笔已过账的部分收款、一笔付款对账里还没过账的）。点任何一张就以它为中心重新查找；对账单不是单据编号，点了打开对账页。BC 过账后会删掉报价（留归档）和全部开完票的订单，编号还留在发票行上，所以画成虚线框。查过但没有的种类（贷项通知单 / 更正、催款单…）写成一行字，不画空框。</li>
  <li><b>后台还没有这个接口</b>：要一个 <code>GET /api/v1/books/{book}/navigate/related?document_no=</code> → <code>{ up: [[node]], this: node, down: [[node]], none: [kind] }</code>，<code>node = { kind, document_no, date, amount, applied, remaining, status, via, deleted }</code>（<code>via</code> = 靠哪个字段找到的，界面上鼠标停留显示）。上游、发货单、收货单的编号照后台编号系列（SHPT-、RCPT-）。</li></ul>`;
// 右侧信息栏可以收起（同采购发票的信息栏按钮）；每页记住开 / 收（同日记账页的做法）
try { if (localStorage.getItem("ll.fb.navigate") === "closed") setFb($("nvFb"), false); } catch (_) {}
$("nvFb").querySelector("[data-fbtoggle]").addEventListener("click", () => { try { localStorage.setItem("ll.fb.navigate", $("nvFb").classList.contains("closed") ? "closed" : "open"); } catch (_) {} });
render();
