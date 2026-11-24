// 银行对账 = BC Bank Acc. Reconciliation（页面 379）：左边 = 银行对账单行（页面 380，导入或手填），右边 = 银行账户分类账分录（未结的）。
// 匹配：自动匹配（Match Automatically：金额相同、日期在容差内，一对一）→ 剩下的手动匹配（Match Manually：左边选一行或几行、右边选一条或几条，金额合计相同）→
// 对账单上有、账上没有的（利息、手续费）用“转到一般日记账”（Trans. Bank Rec. to Gen. Jnl.，报表 1497）记账后再匹配 → 差额 = 0 才能过账（Post 关闭匹配的分录）。
// 账上有、对账单上没有的（在途付款）留着：未结的银行分录，下一张对账单再对。
// 样张状态：已经点过“自动匹配”（日期容差 0 天）；还剩：酒店的 3,627.00（= 3,630.00 收款 − 3.00 手续费，一对多）、Bangkok Cloud（银行晚一天）、利息、短信费；Sophea 的 765.00 在途。
const L = STMT1.map(s => ({ ...s, m: null })), E = BLE.map(b => ({ ...b, m: null }));
// 自动匹配的结果：金额相同、同一天、一对一
L.forEach(l => { const e = E.find(x => !x.m && x.amt === l.amt && x.date === l.date); if (e && ![5].includes(l.l)) { l.m = l.l; e.m = l.l; l.auto = e.auto = true; } });
let pickL = new Set(), pickE = new Set(), transferred = new Set();
const lineApplied = l => E.filter(e => e.m === l.l).reduce((s, e) => s + e.amt, 0);
function render() {
  $("brActs").innerHTML = `<button class="btn outline" data-a="suggest" title="Suggest Lines（报表 1496）">建议行</button>
    <button class="btn outline" data-a="auto" title="Match Automatically">自动匹配</button><button class="btn outline" data-a="manual" title="Match Manually">手动匹配</button>
    <button class="btn outline" data-a="remove" title="Remove Match">取消匹配</button><button class="btn outline" data-a="transfer" title="Transfer to General Journal（报表 1497）">转到一般日记账</button>
    <button class="btn" data-a="post" title="Post（F9）"><i data-i="check"></i>过账</button>
    <span class="dd"><button class="btn outline icon" data-ddbtn aria-label="更多"><i data-i="more"></i></button><div class="menu" hidden><button data-a="x" title="Import Bank Statement">导入银行对账单</button><button data-a="x" title="Test Report（报表 1408）">测试报表</button><button data-a="x" title="Bank Account Ledger Entries（页面 372）">银行账户分类账分录</button><button data-a="x" title="Preview Posting">预览过账</button></div></span>`;
  const ro = (t, en, v, num) => `<div class="dfield" style="grid-template-columns:96px 1fr" title="${en}"><label>${t}</label><div class="ro ${num ? "num" : ""}">${v}</div></div>`;
  $("brHead").innerHTML = ro("银行账户", "Bank Account No.", "ABA Bank（USD）") + ro("对账单编号", "Statement No.", "1") + ro("对账单日期", "Statement Date", "2026-11-30")
    + ro("上次对账单余额", "Balance Last Statement", "0.00", 1) + `<div class="dfield" style="grid-template-columns:96px 1fr" title="Statement Ending Balance"><label>对账单期末余额</label><input class="input num" value="${fmt(STMT1_END)}"></div>`;
  const stTot = L.reduce((s, l) => s + l.amt, 0), diff = +(STMT1_END - (0 + stTot)).toFixed(2), applied = L.reduce((s, l) => s + (l.m ? l.amt : 0), 0);
  const unL = L.filter(l => !l.m), unE = E.filter(e => !e.m), notApplied = +(stTot - applied).toFixed(2);
  const outst = unE.reduce((s, e) => s + e.amt, 0);
  $("brSum").innerHTML = [["对账单行合计", fmt(stTot), "Total Statement Amount（Balance）"], ["对账单期末余额", fmt(STMT1_END), "Statement Ending Balance"], ["差额", fmt(diff), "Total Difference：期末余额 −（上次余额 + 对账单行）", diff ? "bad" : "ok"],
    ["还没匹配的对账单行", `${unL.length} 行 · ${fmt(notApplied)}`, "Bank Statement Lines with Difference ≠ 0", unL.length ? "bad" : "ok"], ["账上余额（11-30）", fmt(BANK_BAL_1130), "G/L Balance (LCY)：银行账户的过账组科目 1002"],
    ["在途（账上有、对账单没有）", `${unE.length} 条 · ${fmt(outst)}`, "Outstanding Bank Transactions / Outstanding Payments"]].map(([k, v, en, c]) => `<div title="${en}"><span>${k}</span><b class="${c || ""}">${v}</b></div>`).join("");
  const showL = $("brOnlyL").checked ? unL : L, showE = $("brOnlyE").checked ? unE : E;
  $("brLc").textContent = `${L.length} 行 · 未匹配 ${unL.length}`; $("brEc").textContent = `${E.length} 条 · 未匹配 ${unE.length}`;
  const mcell = x => x.m ? `<span class="mno ${x.auto ? "" : "man"}" title="${x.auto ? "自动匹配" : "手动匹配"} · 对账单行 ${x.m}">${x.m}</span>` : "";
  $("brLines").innerHTML = ltab([
    { t: "匹配", en: "Match（对账单行号）", w: 44, cls: "ctr", fmt: mcell }, { t: "交易日期", en: "Transaction Date", w: 86, k: "date" },
    { t: "交易文本", en: "Transaction Text", fmt: l => l.text + (transferred.has(l.l) ? ` <span class="badge posted">已转到一般日记账</span>` : "") },
    { t: "对账单金额", en: "Statement Amount", num: true, w: 90, fmt: l => fmt(l.amt) }, { t: "已匹配", en: "Applied Amount", num: true, w: 90, fmt: l => l.m ? fmt(lineApplied(l)) : "" },
    { t: "差额", en: "Difference", num: true, w: 76, fmt: l => { const d = +(l.amt - (l.m ? lineApplied(l) : 0)).toFixed(2); return d ? `<span class="neg">${fmt(d)}</span>` : "0.00"; } },
  ], showL, { attr: l => `data-pl="${l.l}" data-pick class="${pickL.has(l.l) ? "picked" : l.m ? "dim" : ""}"` });
  $("brEnts").innerHTML = ltab([
    { t: "匹配", en: "Statement Line No.", w: 44, cls: "ctr", fmt: mcell }, { t: "过账日期", en: "Posting Date", w: 86, k: "date" }, { t: "单据编号", en: "Document No.", w: 74, fmt: e => `<a class="lk" href="page-navigate.html?doc=${e.no}">${e.no}</a>` },
    { t: "说明", en: "Description", k: "desc" }, { t: "剩余金额", en: "Remaining Amount", num: true, w: 92, fmt: e => fmt(e.amt) },
  ], showE, { attr: e => `data-pe="${e.e}" data-pick class="${pickE.has(e.e) ? "picked" : e.m ? "dim" : ""}"` });
  const sl = [...pickL].reduce((s, n) => s + L.find(l => l.l === n).amt, 0), se = [...pickE].reduce((s, n) => s + E.find(e => e.e === n).amt, 0), d = +(sl - se).toFixed(2);
  $("brFoot").innerHTML = pickL.size || pickE.size
    ? `<span>已选对账单行<b>${pickL.size}</b> · ${fmt(sl)}</span><span>已选分录<b>${pickE.size}</b> · ${fmt(se)}</span><span>相差<b class="${d ? "neg" : ""}">${fmt(d)}</b></span>
       ${pickL.size && pickE.size && !d ? `<button class="btn sm" data-a="manual">手动匹配</button>` : pickL.size && pickE.size ? `<span class="xs">金额合计相同才能匹配</span>` : ""}<span class="grow"></span><button class="btn link xs" data-a="clearpick">取消选择</button>`
    : `<span>点行选中（可多选）：左边选对账单行、右边选分录，合计相同就能“手动匹配”</span><span class="grow"></span>${diff || unL.length ? `<span class="issues"><span class="cnt">${icon("alert")}${unL.length} 行没匹配</span><span class="xs">都匹配、差额 = 0 才能过账</span></span>` : `<span class="issues ok"><span class="cnt">${icon("ok")}可以过账</span></span>`}`;
  paintIcons();
}
document.addEventListener("change", e => { if (e.target.id === "brOnlyL" || e.target.id === "brOnlyE") render(); });
document.addEventListener("click", async e => {
  const t = e.target.closest("[data-todo]"); if (t) { e.preventDefault(); toast(`${t.dataset.todo}：还没设计`); return; }
  const rl = e.target.closest("[data-pl]"), re = e.target.closest("[data-pe]");
  if ((rl || re) && !e.target.closest("a")) { const s = rl ? pickL : pickE, n = +(rl || re).dataset[rl ? "pl" : "pe"]; s.has(n) ? s.delete(n) : s.add(n); render(); return; }
  const a = e.target.closest("[data-a]"); if (!a) return;
  const act = a.dataset.a;
  if (act === "clearpick") { pickL.clear(); pickE.clear(); }
  else if (act === "manual") {
    const sl = [...pickL].reduce((s, n) => s + L.find(l => l.l === n).amt, 0), se = [...pickE].reduce((s, n) => s + E.find(x => x.e === n).amt, 0);
    if (!pickL.size || !pickE.size) { toast("左边选对账单行、右边选分录，再点手动匹配", true); return; }
    if (Math.abs(sl - se) > 0.004) { toast(`金额不一样：对账单 ${fmt(sl)}，分录 ${fmt(se)}`, true); return; }
    const m = Math.min(...pickL); pickL.forEach(n => Object.assign(L.find(l => l.l === n), { m, auto: false })); pickE.forEach(n => Object.assign(E.find(x => x.e === n), { m, auto: false }));
    toast(`已匹配：对账单行 ${[...pickL].join("、")} ↔ ${pickE.size} 条分录`); pickL.clear(); pickE.clear();
  } else if (act === "remove") {
    const ms = new Set([...[...pickL].map(n => L.find(l => l.l === n).m), ...[...pickE].map(n => E.find(x => x.e === n).m)].filter(Boolean));
    if (!ms.size) { toast("先选已匹配的行", true); return; }
    L.concat(E).forEach(x => { if (ms.has(x.m)) { x.m = null; x.auto = false; } }); toast(`已取消 ${ms.size} 组匹配`); pickL.clear(); pickE.clear();
  } else if (act === "auto") {
    let n = 0; L.forEach(l => { if (l.m) return; const x = E.find(y => !y.m && y.amt === l.amt && Math.abs(new Date(y.date) - new Date(l.date)) <= 864e5); if (x) { l.m = x.m = l.l; l.auto = x.auto = true; n++; } });
    toast(n ? `自动匹配了 ${n} 行（日期容差 1 天）` : "没有可以自动匹配的行");
  } else if (act === "transfer") {
    const ls = (pickL.size ? [...pickL] : L.filter(l => !l.m && !transferred.has(l.l)).map(l => l.l)).map(n => L.find(l => l.l === n)).filter(l => !l.m);
    const r = await fdlg(`<div><h4>转到一般日记账</h4><div class="desc">Trans. Bank Rec. to Gen. Jnl.（报表 1497）· 对账单上有、账上没有的行，各生成一行一般日记账，平衡账户 = ABA Bank</div></div>
      <div class="rqsec"><h6>选项</h6><div class="rqrow"><label>日记账模板</label><button class="field-btn"><span class="v">一般</span>${icon("down")}</button></div><div class="rqrow"><label>日记账批</label><button class="field-btn"><span class="v">银行对账</span>${icon("down")}</button></div></div>
      ${ltab([{ t: "交易日期", w: 90, k: "date" }, { t: "说明", k: "text" }, { t: "金额", num: true, w: 80, fmt: l => fmt(l.amt) }, { t: "对方科目（日记账里填）", w: 210, fmt: l => l.amt > 0 ? "660301 财务费用—利息收支" : glName("660305") }], ls)}
      <div class="foot"><button class="btn outline" data-cd="cancel">取消</button><button class="btn" data-cd="ok">转过去</button></div>`, 720);
    if (r === "ok") { ls.forEach(l => transferred.add(l.l)); toast(`已生成 ${ls.length} 行一般日记账（批：银行对账）；过账后点“建议行”或手动匹配`); }
  } else if (act === "post") { toast(L.some(l => !l.m) ? "还有对账单行没匹配，差额不是 0，不能过账" : "已过账：对账单 1 关闭，匹配的分录标为已对账", L.some(l => !l.m)); }
  else if (act === "suggest") toast("建议行：把未结的银行分录加成对账单行（手填对账单时用；样张已导入对账单）");
  else toast(`${a.textContent.trim()}（样张不做事）`);
  render();
});
$("brNote").innerHTML = `<b>设计说明 · 后台要什么</b>（只在设计稿里）<ul>
  <li>页面 = BC 379（后台已有页面 379 / 380 和动作：<code>ImportBankStatement</code>、<code>SuggestLines</code>、<code>MatchAutomatically</code>（参数 <code>date_tolerance</code>）、<code>MatchManually</code>（<code>statement_line_nos</code>、<code>entry_nos</code>）、<code>RemoveMatch</code>、<code>TransferToGeneralJournal</code>、<code>Post</code>、<code>PreviewPosting</code>、<code>TestReport</code>）。</li>
  <li><b>缺</b>：右边“银行账户分类账分录”在后台页面 379 里不是一个 part（BC 379 有 Apply Bank Acc. Ledger Entries 子页）—— 要加一个 ListPart（表 bank_account_ledger_entry，筛选 = 这个银行账户、未结，列：过账日期、单据编号、说明、剩余金额、对账单状态、对账单行号）。上面一排合计里的“在途”“还没匹配”要 FlowField 或接口算（页面 379 的 Totals 组已有 total_difference、total_balance、gl_balance_lcy、total_outstd_bank_transactions）。</li>
  <li>一对多匹配（一行对账单 = 收款 3,630.00 + 手续费 −3.00）BC 支持（MatchManually 多选）；我们的规则同 BC：合计相同才能匹配。</li></ul>`;
render();
