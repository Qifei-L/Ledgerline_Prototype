// 付款对账日记账 = BC Payment Reconciliation Journal（页面 1290）：导入银行流水 → 自动核销（Apply Automatically，按 Payment Application Rules 给出匹配可信度）
// → 看一遍：可信度低 / 没有的行手动核销（Apply Manually → Payment Application，页面 1292）或把差额转到科目（Transfer Difference to Account，页面 1297）
// → 过账付款并对账（Post Payments and Reconcile Bank Account）。收付款、核销、银行对账一次做完。
// 样张：ABA 12 月第一周流水（data/firm.js 的 STMT2），已经点过“导入银行交易”和“自动核销”。
const LN = STMT2.map(s => ({ ...s }));
const CONF = { high: ["高", "conf-high", "High"], map: ["高 · 文本映射", "conf-map", "High - Text-to-Account Mapping"], med: ["中", "conf-med", "Medium"], low: ["低", "conf-low", "Low"], none: ["无", "conf-none", "None"], man: ["手动", "conf-man", "Manual"], acc: ["已接受", "conf-high", "Accepted"] };
const LAST = STMT1_END, END = 43379.92;
let sel = 4;
const diff = l => +(l.amt - l.applied).toFixed(2);
const accLabel = l => !l.acct[1] ? `<span class="muted">—</span>` : l.acct[0] === "客户" ? `${l.acct[1]} <span class="muted">${CUSTS[l.acct[1]].name}</span>` : l.acct[0] === "总账科目" ? `${l.acct[1]} <span class="muted">${GL[l.acct[1]]}</span>` : l.acct[1];
// 匹配依据（BC Payment Application Rules 的三项）：关联方、单据编号 / 外部单据编号、金额（含容差）
const WHY = { 1: ["是（银行账户）", "是 PY-0005", "是"], 2: ["是（名称）", "是 SI-002 → PSI-0002", "是"], 3: ["是（名称）", "否", "是（一张未结发票）"], 4: ["—", "—", "文本映射：ABA SERVICE CHARGE → 660305"], 5: ["否", "否", "否"], 6: ["是（名称）", "否", "否（这个客户没有未结分录）"] };
function render() {
  const need = LN.filter(l => diff(l) !== 0 || ["low", "none"].includes(l.conf)).length;
  $("prBadge").textContent = need ? `${need} 行要看` : "可以过账"; $("prBadge").className = `badge ${need ? "warning" : "success"}`;
  $("prActs").innerHTML = `<button class="btn outline" data-a="import" title="Import Bank Transactions"><i data-i="upload"></i>导入银行交易</button>
    <button class="btn outline" data-a="auto" title="Apply Automatically">自动核销</button><button class="btn outline" data-a="manual" title="Apply Manually（Payment Application，页面 1292）">手动核销</button>
    <button class="btn outline" data-a="transfer" title="Transfer Difference to Account（页面 1297）">差额转到科目</button><button class="btn outline" data-a="accept" title="Accept Applications">接受核销</button>
    <a class="btn outline" href="#" data-a="preview" title="Preview Posting">预览过账</a>
    <div class="split"><button class="btn" data-a="post" title="Post Payments and Reconcile Bank Account"><i data-i="check"></i>过账并对账</button><button class="btn caret" data-ddbtn aria-label="更多过账方式"><i data-i="down"></i></button>
      <div class="menu" hidden><button data-a="post" title="Post Payments and Reconcile Bank Account">过账付款并对账</button><button data-a="postonly" title="Post Payments Only">只过账付款</button><button data-a="x" title="Test Report（报表 1408）">测试报表</button></div></div>
    <span class="dd"><button class="btn outline icon" data-ddbtn aria-label="更多"><i data-i="more"></i></button><div class="menu" hidden><button data-a="x" title="Map Text to Account（页面 1251）">文本到科目映射</button><button data-a="x" title="Payment Application Rules（页面 1252）">付款核销规则</button><hr><button class="dangerous" data-a="x">删除这一行</button></div></span>`;
  const ro = (t, en, v, num) => `<div class="dfield" style="grid-template-columns:96px 1fr" title="${en}"><label>${t}</label><div class="ro ${num ? "num" : ""}">${v}</div></div>`;
  $("prHead").innerHTML = ro("银行账户", "Bank Account No.", "ABA Bank（USD）") + ro("对账单编号", "Statement No.", "2") + ro("对账单日期", "Statement Date", "2026-12-07")
    + ro("上次对账单余额", "Balance Last Statement", fmt(LAST), 1) + ro("对账单期末余额", "Statement Ending Balance", fmt(END), 1);
  const tot = LN.reduce((s, l) => s + l.amt, 0), app = LN.reduce((s, l) => s + l.applied, 0), dif = +(tot - app).toFixed(2), chk = +(END - LAST - tot).toFixed(2);
  $("prSum").innerHTML = [["交易合计", fmt(tot), "Total Transaction Amount"], ["已核销合计", fmt(app), "Total Applied Amount"], ["未核销（差额）", fmt(dif), "Total Difference", dif ? "bad" : "ok"],
    ["过账后银行余额", fmt(LAST + tot), "Balance on Bank Account After Posting"], ["对账单期末余额", fmt(END), "Statement Ending Balance"], ["期末余额对得上", chk ? fmt(chk) : "是", "Statement Ending Balance − (上次余额 + 交易合计)", chk ? "bad" : "ok"]]
    .map(([k, v, en, c]) => `<div title="${en}"><span>${k}</span><b class="${c || ""}">${v}</b></div>`).join("");
  $("prLines").innerHTML = ltab([
    { t: "交易日期", en: "Transaction Date", w: 94, k: "date" }, { t: "交易文本", en: "Transaction Text", k: "text" },
    { t: "交易金额", en: "Statement Amount", num: true, w: 84, fmt: l => fmt(l.amt) }, { t: "已核销金额", en: "Applied Amount", num: true, w: 84, fmt: l => fmt(l.applied) },
    { t: "差额", en: "Difference", num: true, w: 72, fmt: l => diff(l) ? `<span class="neg">${fmt(diff(l))}</span>` : "0.00" },
    { t: "账户类型", en: "Account Type", w: 68, fmt: l => l.acct[0] || "" }, { t: "账户编号", en: "Account No.", w: 132, fmt: accLabel },
    { t: "已核销单据", en: "Applied Document No(s).", w: 80, fmt: l => l.docs ? `<a class="lk" href="page-navigate.html?doc=${l.docs.split("（")[0]}">${l.docs.split("（")[0]}</a>` : "" },
    { t: "匹配可信度", en: "Match Confidence", w: 100, fmt: l => `<span class="badge ${CONF[l.conf][1]}" title="${CONF[l.conf][2]}">${CONF[l.conf][0]}</span>` },
  ], LN, { rn: true, attr: (l, i) => `data-pick="${i}" class="${i === sel ? "picked" : ""}"` });
  const ok = LN.filter(l => !diff(l) && !["low", "none"].includes(l.conf)).length;
  $("prFoot").innerHTML = `<span>${LN.length} 笔交易</span><span>已核销<b>${ok}</b></span><span>交易合计<b>${fmt(tot)}</b> USD</span><span class="grow"></span>${need ? `<span class="issues"><span class="cnt">${icon("alert")}${need} 行要看</span>${LN.map((l, i) => diff(l) || ["low", "none"].includes(l.conf) ? `<button class="it" data-go="${i}">第 ${i + 1} 行 · ${diff(l) ? "差额 " + fmt(diff(l)) : "可信度" + CONF[l.conf][0]}</button>` : "").filter(Boolean).join('<span class="sep">·</span>')}</span>` : `<span class="issues ok"><span class="cnt">${icon("ok")}没有问题</span></span>`}`;
  renderFb(); paintIcons();
}
function renderFb() {
  const l = LN[sel], w = WHY[l.l] || ["—", "—", "—"], kv = (k, v) => `<div class="kv"><span class="muted">${k}</span><span class="num">${v}</span></div>`;
  $("prFbT").textContent = `信息 · 第 ${sel + 1} 行`;
  const ent = l.docs && l.acct[0] === "客户" ? CLE.find(e => e.no === l.docs) : null;
  $("prFbBody").innerHTML = `<div class="fs"><h5 title="Bank Statement Line Details">银行交易</h5><div style="font-weight:500;word-break:break-all;white-space:normal">${l.text}</div>${kv("交易日期", l.date)}${kv("金额", fmt(l.amt))}${kv("关联方名称", l.rel || "—")}</div>
    <div class="fs"><h5 title="Payment Application Rules：Related Party Matched / Doc. No. Matched / Amount Incl. Tolerance Matched">匹配依据 · 可信度 ${CONF[l.conf][0]}</h5>${kv("关联方对上", w[0])}${kv("单据编号对上", w[1])}${kv("金额对上", w[2])}</div>
    ${ent ? `<div class="fs"><h5>核销到</h5>${kv("单据", `<a class="lk" href="page-navigate.html?doc=${ent.no}">${ent.no}</a>`)}${kv("剩余金额", fmt(ent.rem))}${kv("到期日", dueCell(ent.due, ent.rem))}${kv("核销后剩余", fmt(ent.rem - l.applied))}</div>` : ""}
    <div class="fs"><h5>下一步</h5>${l.conf === "none" ? `查不到是谁的钱：<button class="btn link xs" data-a="transfer">差额转到科目…</button>（先记到暂收款，查清再转）` : l.conf === "low" ? `客户对上了，但没有未结发票：<button class="btn link xs" data-a="transfer">差额转到科目…</button>（记成客户的未核销付款）或<button class="btn link xs" data-a="manual">手动核销…</button>` : diff(l) ? `<button class="btn link xs" data-a="manual">手动核销…</button>` : `<span class="muted">已核销；可信度中的看一眼再“接受核销”</span>`}</div>`;
}
// Payment Application（页面 1292）：这一笔交易的候选分录，按可信度排；勾“已核销”、改“核销金额”
function applyManually() {
  const l = LN[sel];
  const cands = [
    ...CLE.filter(e => e.rem !== 0 && e.cur === "USD").map(e => ({ at: "客户", no: e.cust, doc: e.no, due: e.due, rem: e.rem, conf: e.cust === l.acct[1] ? "low" : "none", other: LN.find(x => x.docs === e.no && x !== l) })),
    { at: "银行账户", no: "ABA Bank", doc: "PY-0005", due: "", rem: -765, conf: "none", other: LN[0] },
  ].sort((a, b) => (a.conf === "low" ? -1 : 0) - (b.conf === "low" ? -1 : 0));
  fdlg(`<div><h4>手动核销 · 第 ${sel + 1} 行</h4><div class="desc">Payment Application（页面 1292）· ${l.date} · ${l.text} · ${fmt(l.amt)} USD</div></div>
    <div class="row"><span class="seg" style="margin:0"><button class="on">相关的分录</button><button>全部未结分录</button></span><span class="xs muted">只列和本行币种（USD）相同的未结分录；已核销在别的行上的灰字</span></div>
    ${ltab([{ t: "已核销", en: "Applied", w: 56, cls: "ctr", fmt: () => `<input type="checkbox" class="cbox">` }, { t: "核销金额", en: "Applied Amount", num: true, w: 96, cls: "edit", fmt: () => `<input class="input num" value="">` },
      { t: "可信度", en: "Match Confidence", w: 72, fmt: c => `<span class="badge ${CONF[c.conf][1]}">${CONF[c.conf][0]}</span>` }, { t: "账户类型", en: "Account Type", w: 72, k: "at" },
      { t: "账户编号", en: "Account No.", fmt: c => `${c.no} <span class="muted">${(CUSTS[c.no] || {}).name || ""}</span>` }, { t: "单据编号", en: "Document No.", w: 80, k: "doc" },
      { t: "到期日", en: "Due Date", w: 90, fmt: c => c.due ? dueCell(c.due, c.rem) : "" }, { t: "剩余金额", en: "Remaining Amount", num: true, w: 90, fmt: c => fmt(c.rem) },
      { t: "已核销在", en: "Applied on line", w: 74, fmt: c => c.other ? `第 ${LN.indexOf(c.other) + 1} 行` : "" }], cands, { attr: c => c.other ? `class="dim"` : "" })}
    <div class="apfoot" style="grid-template-columns:repeat(4,minmax(0,1fr))">${[["交易金额", fmt(l.amt)], ["已核销金额", fmt(l.applied)], ["差额", fmt(diff(l))], ["核销后的可信度", "手动"]].map(([k, v]) => `<div><span>${k}</span><b>${v}</b></div>`).join("")}</div>
    <div class="foot"><button class="btn outline" data-cd="cancel">取消</button><button class="btn" data-cd="ok">确定</button></div>`, 980, "wide");
}
async function transferDiff() {
  const l = LN[sel], d = diff(l); if (!d) { toast("这一行没有差额"); return; }
  const isLow = l.conf === "low";
  const r = await fdlg(`<div><h4>差额转到科目 · 第 ${sel + 1} 行</h4><div class="desc">Transfer Difference to Account（页面 1297）· 差额 ${fmt(d)} USD</div></div>
    <div class="rqsec"><div class="rqrow"><label title="Account Type">账户类型</label><button class="field-btn"><span class="v">${isLow ? "客户" : "总账科目"}</span>${icon("down")}</button></div>
      <div class="rqrow"><label title="Account No.">账户编号</label><button class="field-btn"><span class="v">${isLow ? "C00110 Mekong Agro Trading Co., Ltd." : "2241 其他应付款（暂收款，查清再转）"}</span>${icon("down")}</button></div>
      <div class="rqrow"><label title="Description">说明</label><input class="input" value="${isLow ? "预收 12 月记账服务费（未核销付款）" : "银行现金存款，来源待查"}"></div>
      <div class="rqrow"><label title="Amount">金额</label><div class="ro num">${fmt(d)}</div></div></div>
    <p class="xs muted" style="margin:0">${isLow ? "记成这个客户的未核销付款（客户分类账里一条付款，剩余金额 −400.00），开了发票再核销。" : "查清是谁的钱以后，用一般日记账从 2241 转到客户。"}</p>
    <div class="foot"><button class="btn outline" data-cd="cancel">取消</button><button class="btn" data-cd="ok">确定</button></div>`, 560);
  if (r === "ok") { Object.assign(l, { acct: isLow ? ["客户", "C00110"] : ["总账科目", "2241"], applied: l.amt, conf: "man" }); if (!isLow) GL["2241"] = "其他应付款"; toast(`第 ${sel + 1} 行：差额已转到 ${l.acct[1]}`); render(); }
}
document.addEventListener("click", e => {
  const t = e.target.closest("[data-todo]"); if (t) { e.preventDefault(); toast(`${t.dataset.todo}：还没设计`); return; }
  const go = e.target.closest("[data-go]"); if (go) { sel = +go.dataset.go; render(); return; }
  const tr = e.target.closest("tr[data-pick]"); if (tr && !e.target.closest("a")) { sel = +tr.dataset.pick; render(); return; }
  const a = e.target.closest("[data-a]"); if (!a) return; e.preventDefault();
  const act = a.dataset.a;
  if (act === "manual") applyManually();
  else if (act === "transfer") transferDiff();
  else if (act === "accept") { LN.forEach(l => { if (l.conf === "med") l.conf = "acc"; }); toast("已接受可信度“中”的核销"); render(); }
  else if (act === "post") toast(LN.some(l => diff(l)) ? "还有差额没处理（第 5、6 行），不能过账" : "已过账付款并对账：对账单 2 关闭", LN.some(l => diff(l)));
  else if (act === "postonly") toast("只过账付款：收付款和核销记账，银行不对账（以后在银行对账里再对）");
  else if (act === "preview") toast("预览过账：同一个预览页（总账、客户分类账、明细、银行分录），样张见收款日记账的预览");
  else toast(`${a.textContent.trim()}（样张不做事）`);
});
$("prNote").innerHTML = `<b>设计说明 · 后台要什么</b>（只在设计稿里）<ul>
  <li>页面 = BC 1290 + 1291（行）+ 1292（已核销分录）；后台已有页面和动作：<code>ImportBankTransactions</code>、<code>ApplyAutomatically</code>、<code>ApplyEntries</code>（<code>pmt_rec_apply_manually</code>）、<code>TransferDiffToAccount</code>（<code>pmt_rec_transfer_difference</code>）、<code>Post</code>、<code>PreviewPosting</code>、<code>TestReport</code>。匹配可信度的写法同后台：高 / 高 - 文本到科目映射 / 中 / 低 / 无 / 手动 / 已接受。</li>
  <li><b>缺</b>：“接受核销”（Accept Applications）、“只过账付款”（Post Payments Only，BC 1290 的另一个过账动作）后台没有；信息栏的“匹配依据”要后台给出每行命中的规则（BC 的 Payment Application Rules：关联方、单据编号、金额），现在只有可信度；手动核销的候选列表（页面 1292 的全部未结分录 + 可信度）要一个接口，现在 <code>pmt_rec_apply_manually</code> 只收 entry_nos。</li>
  <li>泰铢发票（PSI-0009）不在候选里：后台规定“只核销和银行同币种的未结分录”，同 BC 默认。</li></ul>`;
render();
