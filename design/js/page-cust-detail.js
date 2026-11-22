// 客户明细账（像 BC 报表 104 Customer - Detail Trial Bal.，但做成能操作的页面）：按客户分组，期初 → 本期每一笔 → 本期合计 → 期末。
// 余额来自明细分录（data/ledger.js 的 details：初始 + 汇兑损益；核销只是分录之间对冲，不改客户余额）
const CD = { period: "本月", from: "", to: "", cust: [], view: "lcy", onlyActive: false, collapsed: new Set(), sel: null };
const cdMoney = (n, cur) => fmt(n, cur === "KHR" ? 0 : 2);
const cdCustNo = name => OPTIONS["客户"].find(o => o[1] === name)?.[0] || "";
const CD_CUSTS = [...new Set(CLE.map(e => e.cust))].sort((a, b) => cdCustNo(a).localeCompare(cdCustNo(b)));
function cdRange() {
  if (CD.period === "本月") return ["2026-11-01", "2026-11-30"];
  if (CD.period === "上月") return ["2026-10-01", "2026-10-31"];
  if (CD.period === "今年") return ["2026-01-01", "2026-12-31"];
  return [CD.from || "0000-00-00", CD.to || "9999-12-31"];
}
function cdMoves(cust) {   // 每一笔发生额：发票 / 贷项通知单 / 收付款的初始金额，本币视图另加汇兑损益
  return CLE.filter(e => e.cust === cust).flatMap(e => e.details.filter(d => d.t === "初始" || (d.t === "汇兑损益" && CD.view === "lcy")).map(d => ({
    date: d.date, type: d.t === "汇兑损益" ? "汇兑损益" : e.type, no: e.no, memo: d.t === "汇兑损益" ? `汇兑收益（${d.no} 收款当天汇率不同）` : e.memo,
    cur: CD.view === "lcy" ? "USD" : e.cur, v: CD.view === "lcy" ? d.lcy : d.amt }))).sort((a, b) => a.date < b.date ? -1 : a.date > b.date ? 1 : CD_ORDER[a.type] - CD_ORDER[b.type]);   // 同一天：发票、贷项通知单、收款、汇兑损益
}
const CD_ORDER = { 发票: 0, 贷项通知单: 1, 收付款: 2, 退款: 3, 汇兑损益: 4 };
const bal = (v, cur) => Math.abs(v) < 0.005 ? '<span class="muted">平</span>' : `<span class="dc">${v > 0 ? "借" : "贷"}</span> ${cdMoney(Math.abs(v), cur)}`;
function cdGroups() {
  const [from, to] = cdRange();
  return CD_CUSTS.filter(c => !CD.cust.length || CD.cust.includes(c)).map(c => {
    const all = cdMoves(c), cur = all[0]?.cur || "USD", open = all.filter(m => m.date < from).reduce((s, m) => s + m.v, 0), rows = all.filter(m => m.date >= from && m.date <= to);
    const dr = rows.reduce((s, m) => s + Math.max(0, m.v), 0), cr = rows.reduce((s, m) => s + Math.max(0, -m.v), 0);
    return { c, cur, open, rows, dr, cr, end: open + dr - cr };
  }).filter(g => !CD.onlyActive || g.rows.length);
}
function cdRender() {
  const gs = cdGroups(), [from, to] = cdRange();
  $("cdTable").querySelectorAll("tbody").forEach(t => t.remove());
  $("cdTable").insertAdjacentHTML("beforeend", gs.map(g => {
    const shut = CD.collapsed.has(g.c), sel = CD.sel === g.c ? "sel" : ""; let run = g.open;
    return `<tbody data-c="${g.c}"><tr class="grp ${sel}"><td colspan="7"><button class="caretbtn" data-tog="${g.c}" aria-label="${shut ? "展开" : "收起"}">${icon(shut ? "right" : "down")}</button>
        <b>${cdCustNo(g.c)} ${g.c}</b><span class="muted"> · ${g.cur}${shut ? ` · ${g.rows.length} 笔 · 期末 ` : ""}</span>${shut ? bal(g.end, g.cur) : ""}</td></tr>`
      + (shut ? "" : `<tr class="ob"><td>${from === "0000-00-00" ? "" : from}</td><td colspan="3">期初余额</td><td></td><td></td><td class="num">${bal(g.open, g.cur)}</td></tr>`
        + g.rows.map(m => { run += m.v; return `<tr><td>${m.date}</td><td>${m.type}</td><td><a class="lk" href="#" data-no="${m.no}">${m.no}</a></td><td class="memo">${m.memo || ""}</td>
            <td class="num">${m.v > 0 ? cdMoney(m.v, g.cur) : ""}</td><td class="num">${m.v < 0 ? cdMoney(-m.v, g.cur) : ""}</td><td class="num">${bal(run, g.cur)}</td></tr>`; }).join("")
        + `<tr class="tot"><td></td><td colspan="3">本期合计</td><td class="num">${cdMoney(g.dr, g.cur)}</td><td class="num">${cdMoney(g.cr, g.cur)}</td><td></td></tr>`
        + `<tr class="eb"><td>${to === "9999-12-31" ? "" : to}</td><td colspan="3">期末余额</td><td></td><td></td><td class="num">${bal(g.end, g.cur)}</td></tr>`) + `</tbody>`;
  }).join("") || `<tbody><tr><td colspan="7"><div class="empty-state" style="padding:24px"><b>这个期间没有客户</b><div class="xs">换个期间或客户</div></div></td></tr></tbody>`);
  // 底栏：所有客户合计（本币一个数；原币按币种）
  const by = {}; gs.forEach(g => { const t = by[g.cur] ||= { open: 0, dr: 0, cr: 0, end: 0 }; t.open += g.open; t.dr += g.dr; t.cr += g.cr; t.end += g.end; });
  $("cdFoot").innerHTML = `<span><b>${gs.length}</b> 个客户</span>` + Object.entries(by).map(([cur, t]) => `<span>${cur}：期初 <b>${cdMoney(t.open, cur)}</b> · 借方 <b>${cdMoney(t.dr, cur)}</b> · 贷方 <b>${cdMoney(t.cr, cur)}</b> · 期末 <b>${cdMoney(t.end, cur)}</b></span>`).join("")
    + `<span class="grow"></span><span class="muted">${CD.view === "lcy" ? "本币 USD" : "原币"}</span>`;
  $("cdView").innerHTML = [["lcy", "本币"], ["fcy", "原币"]].map(([v, t]) => `<button class="${CD.view === v ? "on" : ""}" data-view="${v}">${t}</button>`).join("");
  $("cdCustBtn").innerHTML = `${CD.cust.length ? `<span class="cl">客户：</span><span class="cv">${CD.cust.length > 1 ? CD.cust.length + " 个" : CD.cust[0]}</span>` : "客户"}${icon("down")}`;
  $("cdCustBtn").classList.toggle("set", !!CD.cust.length); $("cdCustBtn").title = CD.cust.join("、");
  $("cdRange").hidden = CD.period !== "自定义";
  cdFactbox();
}
// 信息栏：选中一个客户（点客户那一行）时显示他的情况；没选收起；手动开 / 关过就记住
const cdFbKey = () => "ledgerline.factbox.客户明细账";
function cdFbStored() { try { return localStorage.getItem(cdFbKey()); } catch (_) { return null; } }
function cdFactbox() {
  const m = cdFbStored(), c = CD.sel; $("cdFbAuto").hidden = !m; setFb($("fbC"), m ? m === "open" : !!c);
  if (!c) { $("fbCT").textContent = "信息"; $("fbCBody").innerHTML = `<div class="fs muted">点一个客户的那一行，看他的情况</div>`; return; }
  const open = CLE.filter(e => e.cust === c && e.rem !== 0 && e.type === "发票"), cur = open[0]?.cur || CLE.find(e => e.cust === c)?.cur;
  const tot = open.reduce((s, e) => s + e.rem, 0), od = open.filter(e => e.st === "overdue").reduce((s, e) => s + e.rem, 0);
  $("fbCT").textContent = "客户 · " + c;
  $("fbCBody").innerHTML = `<div class="fs"><h5>余额</h5><div class="kv"><span class="muted">未收</span><span class="num">${cur} <b>${cdMoney(tot, cur)}</b></span></div>
      ${od ? `<div class="kv"><span class="muted">其中逾期</span><span class="num" style="color:var(--danger)">${cdMoney(od, cur)}</span></div>` : ""}</div>
    <div class="fs"><h5>未收的发票</h5>${open.length ? `<table><thead><tr><th>发票</th><th>到期</th><th class="num">未收</th></tr></thead><tbody>${open.map(e => `<tr><td><a class="lk" href="#" data-no="${e.no}">${e.no}</a></td><td>${e.due.slice(5)}</td><td class="num">${cdMoney(e.rem, e.cur)}</td></tr>`).join("")}</tbody></table>` : '<div class="muted">没有</div>'}</div>
    <div class="fs"><a class="lk" href="page-cust-ledger.html">在客户分类账里看全部分录</a></div>`;
}
$("fbC").querySelector("[data-fbtoggle]").addEventListener("click", () => { try { localStorage.setItem(cdFbKey(), $("fbC").classList.contains("closed") ? "closed" : "open"); } catch (_) {} $("cdFbAuto").hidden = false; });
$("cdFbAuto").onclick = () => { try { localStorage.removeItem(cdFbKey()); } catch (_) {} cdFactbox(); };
// 点单据编号打开单据（发票有单据页，其它还没设计）；点客户那一行选中；点 ▸ 收起 / 展开
const cdOpen = no => no.startsWith("PSI-") ? location.href = "page-document.html?no=" + encodeURIComponent(no) : toast(`打开 ${no}（这类单据的页面还没设计）`);
$("cdTable").addEventListener("click", e => {
  const a = e.target.closest("[data-no]"); if (a) { e.preventDefault(); cdOpen(a.dataset.no); return; }
  const t = e.target.closest("[data-tog]"); if (t) { const c = t.dataset.tog; CD.collapsed.has(c) ? CD.collapsed.delete(c) : CD.collapsed.add(c); cdRender(); return; }
  const g = e.target.closest("tr.grp"); if (g) { const c = g.closest("tbody").dataset.c; CD.sel = CD.sel === c ? null : c; cdRender(); }
});
$("fbCBody").addEventListener("click", e => { const a = e.target.closest("[data-no]"); if (a) { e.preventDefault(); cdOpen(a.dataset.no); } });
$("cdAll").onclick = () => { const gs = cdGroups(), allShut = gs.every(g => CD.collapsed.has(g.c)); gs.forEach(g => allShut ? CD.collapsed.delete(g.c) : CD.collapsed.add(g.c)); cdRender(); };
$("cdPeriod").addEventListener("change", e => { CD.period = e.target.value; cdRender(); });
["cdFrom", "cdTo"].forEach(id => jSuites.calendar($(id), { format: "YYYY-MM-DD", readonly: false, ...CAL_TEXT,
  onchange: (el, v) => { const nv = String(v || "").slice(0, 10), k = id === "cdFrom" ? "from" : "to"; if (nv === CD[k]) return; CD[k] = nv; cdRender(); } }));
$("cdView").addEventListener("click", e => { const b = e.target.closest("[data-view]"); if (b) { CD.view = b.dataset.view; cdRender(); } });
$("cdActive").addEventListener("change", e => { CD.onlyActive = e.target.checked; cdRender(); });
$("cdActs").addEventListener("click", e => { const b = e.target.closest("[data-cd]"); if (b) toast(`${b.textContent.trim()}（样张不做事）`); });
// 客户多选：搜索 + 勾选，已选的排前面；清除 / 确定，点外面也算确定（同列表页的筛选）
$("cdCustBtn").addEventListener("click", e => {
  e.stopPropagation(); const w = $("cdCustBtn").parentElement; if (w.querySelector(".menu")) { w.querySelector(".menu")._apply(); return; }
  const pend = new Set(CD.cust), opts = [...CD_CUSTS.filter(c => pend.has(c)), ...CD_CUSTS.filter(c => !pend.has(c))];
  const m = document.createElement("div"); m.className = "menu multi";
  m.innerHTML = `<div class="ps">${icon("search", "muted")}<input class="msq" placeholder="搜客户…" autocomplete="off"></div><div class="mlist"></div><div class="mfoot"><span role="button" tabindex="0" class="btn ghost sm" data-a="clear">清除</span><span role="button" tabindex="0" class="btn sm" data-a="ok">确定</span></div>`;
  const list = () => { const q = m.querySelector(".msq").value.trim().toLowerCase(); m.querySelector(".mlist").innerHTML = opts.filter(c => !q || (cdCustNo(c) + " " + c).toLowerCase().includes(q))
    .map(c => `<label class="opt"><input type="checkbox" class="cbox" data-v="${c}" ${pend.has(c) ? "checked" : ""}><span>${cdCustNo(c)} ${c}</span></label>`).join("") || '<div class="mnone">没有对得上的客户</div>'; };
  m._apply = () => { m.remove(); CD.cust = CD_CUSTS.filter(c => pend.has(c)); cdRender(); };
  m.addEventListener("click", ev => { ev.stopPropagation(); const a = ev.target.closest("[data-a]"); if (!a) return; if (a.dataset.a === "clear") pend.clear(); m._apply(); });
  m.addEventListener("change", ev => { const cb = ev.target.closest(".cbox"); if (cb) cb.checked ? pend.add(cb.dataset.v) : pend.delete(cb.dataset.v); });
  m.addEventListener("input", list); w.appendChild(m); list(); m.querySelector(".msq").focus();
});
document.addEventListener("click", e => { if (!e.target.closest(".chipwrap")) document.querySelector("#cdTools .menu.multi")?._apply(); });
document.querySelectorAll("[data-subtoggle]").forEach(b => b.onclick = () => b.closest(".subnav").classList.toggle("closed"));
cdRender();
paintIcons();
