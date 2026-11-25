// 收款日记账（BC Cash Receipt Journal，页面 255）/ 付款日记账（Payment Journal，页面 256）+ 核销（Apply Customer Entries 232 / Apply Vendor Entries 233）。
// 后端：都是 General Journal（页面 39 的同一张表 gen_journal_line），模板 cash_receipt / payment；过账 = gen_jnl_post_batch，预览 = 同一个操作加 ?preview=true。
// 列照 BC 页面 255 / 256 默认显示的：过账日期、单据类型、单据编号、账户类型、账户编号、说明、贷方 / 借方金额、平衡账户类型、平衡账户编号、核销（Applies-to Doc. No. / Applies-to ID）。
const J = new URLSearchParams(location.search).get("j") === "payment" ? "payment" : "receipt";
const JR = {
  receipt: { title: "收款日记账", bc: "Cash Receipt Journal（页面 255）", tpl: "cash_receipt", amtT: "贷方金额", amtEn: "Credit Amount", nav: "现金管理/收款日记账", src: "rc",
    lines: [
      { date: "2026-12-08", dt: "付款", no: "RC-0008", at: "客户", acc: "C00140", desc: "收款 PSI-0004、PSI-0008（支票 ACL-30087）", ext: "ACL-30087", amt: 1264.5, apply: { id: "RC-0008", sel: { 4: 880, 8: 385 } } },
      { date: "2026-12-08", dt: "付款", no: "RC-0009", at: "客户", acc: "C00170", desc: "收款 PSI-0007", ext: "ABA-TT-88120", amt: 1320, apply: { doc: "PSI-0007", sel: { 7: 1320 } } },
    ] },
  payment: { title: "付款日记账", bc: "Payment Journal（页面 256）", tpl: "payment", amtT: "借方金额", amtEn: "Debit Amount", nav: "现金管理/付款日记账", src: "py",
    lines: [
      { date: "2026-12-08", dt: "付款", no: "PY-0006", at: "供应商", acc: "V00110", desc: "文具 PPI-0007（8 天内付款折扣 2%）", ext: "", amt: 485.1, apply: { id: "PY-0006", sel: { 7: -495 } } },
      { date: "2026-12-08", dt: "付款", no: "PY-0007", at: "总账科目", acc: "222103", desc: "缴 2026 年 11 月增值税", amt: 752.5 },
      { date: "2026-12-08", dt: "付款", no: "PY-0007", at: "总账科目", acc: "222121", desc: "缴 11 月预扣税（居民：房租 200、外聘 135）", amt: 335 },
      { date: "2026-12-08", dt: "付款", no: "PY-0007", at: "总账科目", acc: "222122", desc: "缴 11 月预扣税（非居民：Bangkok Cloud）", amt: 84 },
      { date: "2026-12-08", dt: "付款", no: "PY-0007", at: "总账科目", acc: "222107", desc: "缴 11 月工资薪金税", amt: 305 },
      { date: "2026-12-08", dt: "付款", no: "PY-0007", at: "总账科目", acc: "222106", desc: "缴 11 月预缴利润税（1%）", amt: 149.26 },
      { date: "2026-12-08", dt: "付款", no: "PY-0008", at: "总账科目", acc: "224103", desc: "缴 11 月 NSSF", amt: 109.1 },
    ] },
}[J];
document.querySelector(".frame").dataset.nav = JR.nav; document.title = JR.title + " · Ledgerline";
document.querySelector(".subnav .groups").innerHTML = navGroupsHtml("现金管理", JR.nav);
let sel = 0;
const accName = l => l.at === "客户" ? CUSTS[l.acc].name : l.at === "供应商" ? VENDS[l.acc].name : GL[l.acc];
const ents = l => l.at === "客户" ? CLE.filter(e => e.cust === l.acc && e.rem !== 0) : VLE.filter(e => e.vend === l.acc && e.rem !== 0);
const entByNo = (l, e) => (l.at === "客户" ? CLE : VLE).find(x => x.e === +e);
const applyText = l => !l.apply ? `<span class="muted">—</span>` : l.apply.id
  ? `<a class="lk" data-apply="${lines().indexOf(l)}" title="Applies-to ID = ${l.apply.id}">核销标识 · ${Object.keys(l.apply.sel).length} 张</a>`
  : `<a class="lk" data-apply="${lines().indexOf(l)}" title="Applies-to Doc. No.">${l.apply.doc}</a>`;
const lines = () => JR.lines;
const inp = (v, cls = "") => `<input class="input ${cls}" value="${v}">`;
function render() {
  $("cjTitle").innerHTML = `${JR.title}`; $("cjTitle").title = JR.bc;
  $("cjBadge").textContent = `${lines().length} 行未过账`;
  $("cjActs").innerHTML = `<button class="btn outline" data-a="apply" title="Apply Entries（Shift+F11）">核销分录</button>
    <a class="btn outline" href="page-posting-preview.html?src=${JR.src}" title="Preview Posting">预览过账</a>
    <button class="btn outline" data-a="test" title="Test Report（报表 2 General Journal - Test）"><i data-i="printer"></i>测试报表</button>
    <button class="btn" data-a="post" title="Post（F9）"><i data-i="check"></i>过账</button>
    <span class="dd"><button class="btn outline icon" data-ddbtn aria-label="更多"><i data-i="more"></i></button><div class="menu" hidden>
      <button data-a="x" title="Import Bank Statement">导入银行对账单</button><button data-a="x" title="Post and Print">过账并打印</button><button data-a="x" title="Renumber Document Numbers">重新编号单据编号</button><hr><button class="dangerous" data-a="x">删除所选行…</button></div></span>`;
  $("cjTop").innerHTML = `<button class="field-btn pick" title="Batch Name（Gen. Journal Batch）"><span class="v"><span class="k">批名 </span>默认批</span><i data-i="down"></i></button>
    <button class="field-btn pick" title="Bal. Account No.（批上的默认平衡账户）"><span class="v"><span class="k">平衡账户 </span>ABA Bank</span><i data-i="down"></i></button>`;
  const cols = [
    { t: "过账日期", en: "Posting Date", w: 92, cls: "edit", fmt: l => inp(l.date) },
    { t: "单据类型", en: "Document Type", w: 66, fmt: l => l.dt },
    { t: "单据编号", en: "Document No.", w: 74, fmt: l => l.no },
    { t: "账户类型", en: "Account Type", w: 66, fmt: l => l.at },
    { t: "账户编号", en: "Account No.", w: 172, fmt: l => `<b style="font-weight:500">${l.acc}</b> <span class="muted">${accName(l)}</span>` },
    { t: "说明", en: "Description", fmt: l => l.desc },
    { t: JR.amtT, en: JR.amtEn, num: true, w: 92, cls: "edit", fmt: l => inp(fmt(l.amt), "num") },
    { t: "平衡账户", en: "Bal. Account Type / Bal. Account No.", w: 118, fmt: () => "银行账户 ABA Bank" },
    { t: "核销", en: "Applies-to Doc. No. / Applies-to ID", w: 112, fmt: applyText },
  ];
  $("cjGrid").innerHTML = ltab(cols, [...lines(), {}, {}].map(l => l), { rn: true, attr: (l, i) => l.no ? `data-pick="${i}" class="${i === sel ? "picked" : ""}"` : `class="blank"` })
    .replace(/<tr class="blank"><td class="rn">(\d+)<\/td>.*?<\/tr>/g, (m, n) => `<tr><td class="rn">${n}</td>${cols.map(() => "<td></td>").join("")}</tr>`);
  const l = lines()[sel], tot = lines().reduce((s, x) => s + x.amt, 0);
  $("cjFoot").innerHTML = `<span title="Account Name">账户名称<b>${accName(l)}</b></span><span title="Bal. Account Name">平衡账户名称<b>ABA Bank</b></span>
    <span title="Total Balance：批里全部行的平衡账户合计">合计<b>${fmt(tot)}</b> USD</span><span class="grow"></span><span class="issues ok"><span class="cnt">${icon("ok")}没有问题</span></span>`;
  renderFb(); paintIcons();
}
function renderFb() {
  const l = lines()[sel]; $("cjFbT").textContent = `信息 · ${l.no}`;
  let h = "";
  if (l.at === "客户") {
    const open = CLE.filter(e => e.cust === l.acc && e.rem !== 0), bal = open.reduce((s, e) => s + (e.cur === "USD" ? e.rem : e.lcy), 0), od = open.filter(e => isOverdue(e.due, e.rem)).reduce((s, e) => s + e.rem, 0);
    h += `<div class="fs"><h5 title="Customer Statistics FactBox">客户统计 · ${l.acc}</h5><div class="kv"><span>${CUSTS[l.acc].name}</span></div>${kvf("余额（本币）", fmt(bal))}${od ? kvf("逾期金额（本币）", `<span class="neg">${fmt(od)}</span>`) : ""}${kvf("付款条件", CUSTS[l.acc].terms)}</div>`;
  } else if (l.at === "供应商") {
    h += `<div class="fs"><h5 title="Vendor Statistics FactBox">供应商统计 · ${l.acc}</h5><div class="kv"><span>${VENDS[l.acc].name}</span></div>${kvf("余额（本币）", "495.00")}${kvf("未结发票", "1")}${kvf("下周付款折扣", "9.90")}</div>`;
  } else h += `<div class="fs"><h5>总账科目</h5><div class="kv"><span>${l.acc}</span><span>${GL[l.acc]}</span></div>${kvf("余额（11-30）", { "222103": "(752.50)", "222121": "(335.00)", "222122": "(84.00)", "222107": "(305.00)", "222106": "(149.26)", "224103": "(109.10)" }[l.acc])}</div>`;
  if (l.apply) {
    const rows = Object.entries(l.apply.sel).map(([e, a]) => { const x = entByNo(l, e); return `<div class="kv"><a class="lk" href="page-navigate.html?doc=${x.no}">${x.no}</a><span class="num">${fmt(Math.abs(a))}</span></div>`; }).join("");
    const applied = Object.values(l.apply.sel).reduce((s, a) => s + Math.abs(a), 0), diff = +(applied - l.amt).toFixed(2);
    h += `<div class="fs"><h5>核销到</h5>${rows}${diff ? kvf(J === "receipt" ? "付款容差" : "付款折扣", fmt(diff)) : ""}<button class="btn link xs" data-apply="${sel}" style="margin-top:var(--sp-0_5)">打开核销…</button></div>`;
  }
  const gl = J === "receipt" ? [["1002", l.amt, 0], [l.at === "客户" ? "1122" : l.acc, 0, l.amt + (l.apply && l.apply.id ? 0.5 : 0)], ...(l.apply && l.apply.id ? [["660306", 0.5, 0]] : [])]
    : l.at === "供应商" ? [["2202", 495, 0], ["660304", 0, 9.9], ["1002", 0, 485.1]] : [[l.acc, l.amt, 0], ["1002", 0, l.amt]];
  h += `<div class="fs"><h5>这一行的分录</h5><table><thead><tr><th>科目</th><th class="num">借方</th><th class="num">贷方</th></tr></thead><tbody>${gl.map(([a, d, c]) => `<tr><td title="${GL[a]}">${a} ${(GL[a] || "").slice(0, 8)}</td><td class="num">${d ? fmt(d) : ""}</td><td class="num">${c ? fmt(c) : ""}</td></tr>`).join("")}</tbody></table>
    <a class="lk" href="page-posting-preview.html?src=${JR.src}" style="display:inline-block;margin-top:var(--sp-1)">预览整批过账 →</a></div>
    <div class="fs"><h5 title="Incoming Document">附件</h5>${l.ext ? `<a class="lk" href="#">${l.ext}.pdf</a>` : `<span class="muted">没有附件</span>`}</div>`;
  $("cjFbBody").innerHTML = h;
}
const kvf = (k, v) => `<div class="kv"><span class="muted">${k}</span><span class="num">${v}</span></div>`;

// ---------- 核销（BC 页面 232 / 233） ----------
// 上面：应用中的分录（这一行日记账）；中间：这个客户 / 供应商的未结分录，勾“核销标识”（Applies-to ID）或填“本次核销金额”（Amount to Apply）；
// 下面一排：核销币种、核销金额、付款折扣金额、舍入、已核销金额、可用金额、余额（BC 页面 232 底部的字段，原样）。
// 余额在付款容差内（总账设置：0.5 %，最多 1.00）：一行选择“记为付款容差 / 留作剩余金额”（BC 的 Payment Tolerance Warning 也是这两个选项）。
function openApply(i) {
  const l = lines()[i], cust = l.at === "客户", sign = cust ? 1 : -1, list = ents(l), sel0 = { ...(l.apply ? l.apply.sel : {}) };
  const id = l.apply && l.apply.id ? l.apply.id : l.no;
  const disc = e => e.discDate && l.date <= e.discDate ? e.disc : 0;
  const body = () => {
    const rows = list.map(e => ({ ...e, on: e.e in sel0, ata: sel0[e.e] ?? 0 }));
    const appliedAmt = rows.reduce((s, r) => s + (r.on ? r.ata : 0), 0), pdisc = rows.reduce((s, r) => s + (r.on ? disc(r) : 0), 0);
    const applied = appliedAmt - pdisc, avail = -sign * l.amt, bal = +(applied + avail).toFixed(2);
    const tolMax = rows.reduce((s, r) => s + (r.on ? r.maxTol || 0 : 0), 0), inTol = bal !== 0 && Math.abs(bal) <= tolMax;
    const cols = [
      { t: "核销标识", en: "Applies-to ID", w: 80, cls: "ctr", fmt: r => `<button class="btn ghost sm" data-id="${r.e}" title="Set Applies-to ID（Shift+F11）"><span class="idmark ${r.on ? "on" : ""}">${r.on ? id : "—"}</span></button>` },
      { t: "过账日期", en: "Posting Date", w: 92, k: "date" }, { t: "单据类型", en: "Document Type", w: 64, k: "type" },
      { t: "单据编号", en: "Document No.", w: 72, fmt: r => `<a class="lk" href="page-navigate.html?doc=${r.no}">${r.no}</a>` },
      { t: "说明", en: "Description", fmt: r => r.desc }, { t: "币种", en: "Currency Code", w: 40, k: "cur" },
      { t: "原始金额", en: "Original Amount", num: true, w: 80, fmt: r => money(r.amt, r.cur) },
      { t: "剩余金额", en: "Remaining Amount", num: true, w: 80, fmt: r => money(r.rem, r.cur) },
      { t: "本次核销金额", en: "Amount to Apply", num: true, w: 100, cls: "edit", fmt: r => `<input class="input num" data-ata="${r.e}" value="${r.on ? fmt(r.ata) : ""}" ${r.cur !== "USD" ? "disabled title=\"泰铢分录：收款是 USD，币种不同不能核销（总账设置 Appln. between Currencies = 无）\"" : ""}>` },
      { t: "到期日", en: "Due Date", w: 92, fmt: r => dueCell(r.due, r.rem) },
      { t: "付款折扣日期", en: "Pmt. Discount Date", w: 92, fmt: r => r.discDate || "" },
      { t: "剩余可享付款折扣", en: "Remaining Pmt. Disc. Possible", num: true, w: 116, fmt: r => r.disc ? fmt(r.disc) : "0.00" },
      { t: "最大付款容差", en: "Max. Payment Tolerance", num: true, w: 96, fmt: r => fmt((r.maxTol || 0) * sign) },
    ];
    return `<div><h4>${cust ? "核销客户分录" : "核销供应商分录"} · ${l.no}</h4><div class="desc">${cust ? "Apply Customer Entries（页面 232）" : "Apply Vendor Entries（页面 233）"} · 点“核销标识”选分录，金额默认 = 剩余金额${cust ? "" : "（付款折扣日期内减去可享折扣）"}</div></div>
      <div class="applying" title="Applying Entry">${[["过账日期", l.date], ["单据类型", l.dt], ["单据编号", l.no], [cust ? "客户编号" : "供应商编号", l.acc],
        ["名称", accName(l)], ["币种", "USD"], ["金额", fmt(-sign * l.amt)], ["剩余金额", fmt(-sign * l.amt)]].map(([k, v]) => `<div class="kv"><span>${k}</span><span>${v}</span></div>`).join("")}</div>
      ${ltab(cols, rows, { attr: r => `class="${r.on ? "picked" : ""}"` })}
      <div class="apfoot">${[["核销币种", "USD", "Appln. Currency"], ["核销金额", fmt(appliedAmt), "Amount to Apply"], ["付款折扣金额", fmt(-pdisc), "Pmt. Disc. Amount"], ["舍入", "0.00", "Rounding"],
        ["已核销金额", fmt(applied), "Applied Amount"], ["可用金额", fmt(avail), "Available Amount"], ["余额", fmt(bal), "Balance"]].map(([k, v, en]) => `<div title="${en}"><span>${k}</span><b class="${k === "余额" && bal && !inTol ? "over" : ""}">${v}</b></div>`).join("")}</div>
      ${inTol ? `<div class="tolline" title="Payment Tolerance Warning">${icon("alert")}<span>余额 ${fmt(Math.abs(bal))} 在付款容差内（${fmt(tolMax)}）：</span><label><input type="radio" name="tol" checked>记为付款容差（${glName("660306")}）</label><label><input type="radio" name="tol">留作剩余金额</label></div>`
        : bal && Math.abs(bal) > tolMax ? `<div class="xs muted">${cust ? (bal < 0 ? `收款多 ${fmt(-bal)}：多的留在这笔收款上（未核销的付款）` : `还差 ${fmt(bal)}：发票留剩余金额`) : (bal > 0 ? `付款多 ${fmt(bal)}` : `还差 ${fmt(-bal)}：发票留剩余金额`)}</div>` : ""}
      <div class="foot"><button class="btn outline" data-cd="cancel">取消</button><button class="btn" data-cd="ok">确定</button></div>`;
  };
  const paint = () => { const ov = $("fDlg"); ov.querySelector(".dialog").innerHTML = `<button class="btn ghost icon sm x" data-cd="x" aria-label="关闭">${icon("x")}</button>` + body(); paintIcons(ov); };
  fdlg(body(), 1220, "wide").then(r => { if (r === "ok") { l.apply = { ...(l.apply || {}), id, sel: { ...sel0 } }; delete l.apply.doc; render(); toast("核销已保存到这一行"); } });
  const ov = $("fDlg");
  if (ov._cap) { ov.removeEventListener("click", ov._cap, true); ov.removeEventListener("change", ov._chg); }
  ov._cap = e => {
    const b = e.target.closest("[data-id]"); if (!b) return; e.stopPropagation();
    const x = list.find(r => r.e === +b.dataset.id); if (x.cur !== "USD") { toast("币种不同，不能核销", true); return; }
    if (x.e in sel0) delete sel0[x.e]; else sel0[x.e] = x.rem; paint();
  };
  ov._chg = e => { const t = e.target.closest("[data-ata]"); if (!t) return; const v = parseNum(t.value); if (v === null || v === 0) delete sel0[t.dataset.ata]; else sel0[t.dataset.ata] = v; paint(); };
  ov.addEventListener("click", ov._cap, true); ov.addEventListener("change", ov._chg);
}
document.addEventListener("click", e => {
  const ap = e.target.closest("[data-apply]"); if (ap) { e.preventDefault(); openApply(+ap.dataset.apply); return; }
  const tr = e.target.closest("tr[data-pick]"); if (tr && !e.target.closest("input")) { sel = +tr.dataset.pick; render(); return; }
  const a = e.target.closest("[data-a]"); if (!a) return;
  if (a.dataset.a === "apply") openApply(sel);
  else if (a.dataset.a === "post") toast(`已过账 ${lines().length} 行（${JR.title} · 默认批）· 样张不改数据`);
  else toast(`${a.textContent.trim()}（样张不做事）`);
});
$("cjNote").innerHTML = `<b>设计说明 · 后台要什么</b>（只在设计稿里）<ul>
  <li>页面 = BC ${JR.bc}；后台现在只有一般日记账页面 39（模板 general），要加 255 / 256 两个页面描述（同一张 <code>gen_journal_line</code>，<code>journal_template</code> = ${JR.tpl}），列照 BC 默认显示的。</li>
  <li>“核销”打开 BC ${J === "receipt" ? "232 Apply Customer Entries" : "233 Apply Vendor Entries"}：后台页面 232 / 233 有了，但缺 <b>本次核销金额</b>（Amount to Apply）、付款折扣日期、剩余可享付款折扣、最大付款容差这几列，也缺底部的“已核销金额 / 可用金额 / 余额”（要一个算这几个数的接口，或者页面描述里的 FlowField）。核销标识 = 行的 <code>applies_to_id</code>，写回分类账分录的 Applies-to ID。</li>
  <li>付款容差：总账设置已有 0.5 %、最多 1.00（KH 起始账套）；“记为付款容差 / 留作剩余金额”要过账时带一个参数（BC 的 Payment Tolerance Warning 的选择）。</li>
  <li>信息栏的“这一行的分录”= 预览接口 <code>effects.gl</code> 里这一行的部分；“预览过账”= <code>POST …/pages/${J === "receipt" ? 255 : 256}/actions/PreviewPosting</code>（后台现在挂在页面 39 上）。</li></ul>`;
render();
