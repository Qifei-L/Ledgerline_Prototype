// 客户明细账：照 BC 报表 104 Customer - Detail Trial Bal.，做成能操作的页面。数据在 data/ledger.js。
// 每个客户：期初余额（期间开始前的全部明细分录，本币）→ 期初余额调整（期间里记到“期间前的分录”上的明细，如 11 月收款给 10 月发票带来的汇兑损益）
// → 期间里过账的每一条分录（一条一行；本币金额 = 期间里的 Amount (LCY)，汇兑损益并在分录里）→ 合计（本币）。余额一直是本币。
const CD = { period: "本月", from: "", to: "", cust: (c => c ? [c] : [])(new URLSearchParams(location.search).get("cust")), pg: [], dim: [], lcy: false, dc: true, newPage: false, excl: false,
  cols: { ext: false, entryNo: false }, collapsed: new Set(), sel: null };
const cdMoney = (n, cur) => fmt(n, cur === "KHR" ? 0 : 2);
const CD_CUSTS = [...new Set(CLE.map(e => e.cust))].sort((a, b) => custNo(a).localeCompare(custNo(b)));
const CD_PGS = [...new Set(CD_CUSTS.map(custPg))];
const CD_DIMS = [...new Set(CLE.flatMap(e => [e.dept && "部门：" + e.dept, e.project && "项目：" + e.project]).filter(Boolean))];
const dimOk = e => !CD.dim.length || CD.dim.some(d => d === "部门：" + e.dept || d === "项目：" + e.project);
function cdRange() {
  if (CD.period === "本月") return ["2026-11-01", "2026-11-30"];
  if (CD.period === "上月") return ["2026-10-01", "2026-10-31"];
  if (CD.period === "今年") return ["2026-01-01", "2026-12-31"];
  return [CD.from || "0000-00-00", CD.to || "9999-12-31"];
}
const perText = () => { const [f, t] = cdRange(); return `期间：${f === "0000-00-00" ? "" : f}..${t === "9999-12-31" ? "" : t}`; };
const bal = v => Math.abs(v) < 0.005 ? '<span class="muted">平</span>' : `<span class="dc">${v > 0 ? "借" : "贷"}</span> ${fmt(Math.abs(v))}`;
function cdGroups() {
  const [from, to] = cdRange();
  return CD_CUSTS.filter(c => (!CD.cust.length || CD.cust.includes(c)) && (!CD.pg.length || CD.pg.includes(custPg(c)))).map(c => {
    const ents = CLE.filter(e => e.cust === c && dimOk(e)).sort((a, b) => a.date < b.date ? -1 : a.date > b.date ? 1 : a.entryNo - b.entryNo);
    const open = r2(ents.reduce((s, e) => s + e.details.filter(d => d.date < from).reduce((t, d) => t + d.lcy, 0), 0));   // BC：Net Change (LCY) 到期间开始前一天
    const rows = ents.filter(e => e.date >= from && e.date <= to).map(e => ({ e, lcy: cleLcyIn(e, from, to), rem: cleRemAt(e, to, CD.lcy) }));
    const net = r2(ents.reduce((s, e) => s + cleNetIn(e, from, to), 0)), adj = r2(net - rows.reduce((s, r) => s + r.lcy, 0));
    const adjFrom = ents.filter(e => e.date < from && cleLcyIn(e, from, to)).map(e => e.no);
    const dr = r2(rows.reduce((s, r) => s + Math.max(0, r.lcy), 0)), cr = r2(rows.reduce((s, r) => s + Math.max(0, -r.lcy), 0));
    return { c, cur: ents[0]?.cur || "USD", open, adj, adjFrom, rows, dr, cr, end: r2(open + adj + dr - cr) };
  }).filter(g => g.rows.length || (g.open !== 0 && !CD.excl));   // BC：没有分录时，只有“有期初余额且没勾只看有发生额”才列出
}
// 列：照 BC 104 的顺序；外部单据编号、分录号在列设置里
function cdCols() {
  return [["date", "过账日期", 88], ["type", "单据类型", 76], ["no", "单据编号", 80], ["memo", "说明", 0], CD.cols.ext && ["ext", "外部单据编号", 96], !CD.lcy && ["cur", "币种", 44],
    ...(CD.dc ? [["dr", CD.lcy ? "借方（本币）" : "借方", 100], ["cr", CD.lcy ? "贷方（本币）" : "贷方", 100]] : [["amt", CD.lcy ? "金额（本币）" : "金额", 108]]),
    ["rem", CD.lcy ? "剩余（本币）" : "剩余金额", 100], ["bal", "余额（本币）", 112], ["due", "到期日", 84], CD.cols.entryNo && ["entryNo", "分录号", 60]].filter(Boolean);
}
const NUMS = new Set(["dr", "cr", "amt", "rem", "bal", "entryNo"]);
function cdRender() {
  const gs = cdGroups(), cols = cdCols(), n = cols.length, ix = k => cols.findIndex(c => c[0] === k);
  $("cdTable").innerHTML = `<thead><tr>${cols.map(([k, t, w]) => `<th class="${NUMS.has(k) ? "num" : ""}" style="${w ? `width:${w}px` : "min-width:140px"}">${t}</th>`).join("")}</tr></thead>`;
  // 一行：给出 {列: html}，按现在的列排好；有 label 时从“单据类型”列一直占到“说明”列
  const line = (cls, cells, label) => { let h = "", i = 0; while (i < n) { const k = cols[i][0];
      if (label !== undefined && k === "type") { const span = ix("memo") - i + 1; h += `<td colspan="${span}" class="memo" title="${label.replace(/<[^>]+>/g, "")}">${label}</td>`; i += span; continue; }
      h += `<td class="${NUMS.has(k) ? "num" : ""}${k === "memo" ? " memo" : ""}">${cells[k] ?? ""}</td>`; i++; } return `<tr class="${cls}">${h}</tr>`; };
  const amtCells = (v, cur) => CD.dc ? { dr: v > 0 ? cdMoney(v, cur) : "", cr: v < 0 ? cdMoney(-v, cur) : "" } : { amt: cdMoney(v, cur) };
  $("cdTable").insertAdjacentHTML("beforeend", gs.map(g => {
    const shut = CD.collapsed.has(g.c), sel = CD.sel === g.c ? "sel" : ""; let run = r2(g.open + g.adj);
    return `<tbody data-c="${g.c}"><tr class="grp ${sel}"><td colspan="${n}"><button class="caretbtn" data-tog="${g.c}" aria-label="${shut ? "展开" : "收起"}">${icon(shut ? "right" : "down")}</button>
        <b>${custNo(g.c)} ${g.c}</b><span class="muted"> · ${custPg(g.c)} · ${g.cur}${shut ? ` · ${g.rows.length} 条 · 期末余额 ` : ""}</span>${shut ? bal(g.end) : ""}</td></tr>`
      + (shut ? "" : line("ob", { bal: bal(g.open) }, "期初余额")
        + (g.adj ? line("adj", { bal: bal(r2(g.open + g.adj)) }, `期初余额调整 <span class="xs">· ${g.adjFrom.join("、")} 在本期的汇兑损益 ${fmt(g.adj)}</span>`) : "")
        + g.rows.map(({ e, lcy, rem }) => { run = r2(run + lcy); const cur = CD.lcy ? "USD" : e.cur;
            return line("", { date: e.date, type: e.type, no: `<a class="lk" href="#" data-no="${e.no}">${e.no}</a>`, memo: e.memo || "", ext: e.ext || "", cur: e.cur,
              ...amtCells(CD.lcy ? lcy : e.orig, cur), rem: cdMoney(rem, cur), bal: bal(run), due: e.type === "收付款" || e.type === "退款" ? "" : e.due, entryNo: e.entryNo }); }).join("")
        + line("tot", { ...(CD.dc ? { dr: fmt(g.dr), cr: fmt(g.cr) } : { amt: fmt(r2(g.dr - g.cr)) }), bal: bal(g.end) }, CD.lcy ? "合计" : "合计（本币）")) + `</tbody>`;
  }).join("") || `<tbody><tr><td colspan="${n}"><div class="empty-state" style="padding:24px"><b>这个期间没有客户</b><div class="xs">换个期间或筛选</div></div></td></tr></tbody>`);
  $("cdTable").classList.toggle("cd-newpage", CD.newPage);
  // 底栏：所有客户合计，都是本币
  const t = k => r2(gs.reduce((s, g) => s + g[k], 0));
  $("cdFoot").innerHTML = `<span><b>${gs.length}</b> 个客户</span><span>期初余额 <b>${fmt(t("open"))}</b>${t("adj") ? ` · 调整 <b>${fmt(t("adj"))}</b>` : ""} · 借方 <b>${fmt(t("dr"))}</b> · 贷方 <b>${fmt(t("cr"))}</b> · 期末余额 <b>${fmt(t("end"))}</b></span>`
    + `<span class="grow"></span><span class="muted">合计都是本币 USD</span>`;
  $("cdPer").textContent = perText() + (CD.lcy ? " · 所有金额都是本币" : "");
  chipText($("cdCustBtn"), "客户", CD.cust); chipText($("cdPgBtn"), "客户过账组", CD.pg); chipText($("cdDimBtn"), "部门 / 项目", CD.dim);
  const on = [CD.lcy, !CD.dc, CD.newPage, CD.excl].filter(Boolean).length;
  $("cdOptBtn").innerHTML = `选项${on ? ` <span class="cv">· ${on}</span>` : ""}${icon("down")}`; $("cdOptBtn").classList.toggle("set", !!on);
  $("cdColBtn").innerHTML = `${icon("sliders")}列设置`;
  $("cdRange").hidden = CD.period !== "自定义";
  cdFactbox();
}
function chipText(b, label, sel) {
  b.innerHTML = `${sel.length ? `<span class="cl">${label}：</span><span class="cv">${sel.length > 1 ? sel.length + " 个" : sel[0]}</span>` : label}${icon("down")}`;
  b.classList.toggle("set", !!sel.length); b.title = sel.join("、");
}
// 信息栏：选中一个客户（点客户那一行）时显示他的情况；放不下先收起左边页面栏，还放不下就不开；手动开 / 关过就记住
const cdFbKey = () => "ledgerline.factbox.客户明细账";
function cdFbStored() { try { return localStorage.getItem(cdFbKey()); } catch (_) { return null; } }
const cdFits = () => $("cdTable").scrollWidth <= $("cdTable").parentElement.clientWidth + 1;
function cdFactbox() {
  const m = cdFbStored(), c = CD.sel, want = m ? m === "open" : !!c, side = $("subnav3"); $("cdFbAuto").hidden = !m;
  if (!want && side.dataset.auto) { side.classList.remove("closed"); delete side.dataset.auto; }
  setFb($("fbC"), want);
  if (want && !cdFits() && !side.classList.contains("closed")) { side.classList.add("closed"); side.dataset.auto = "1"; }
  if (want && !cdFits()) setFb($("fbC"), false);
  if (!c) { $("fbCT").textContent = "信息"; $("fbCBody").innerHTML = `<div class="fs muted">点一个客户的那一行，看他的情况</div>`; return; }
  const open = CLE.filter(e => e.cust === c && e.rem !== 0 && e.type === "发票"), cur = open[0]?.cur || CLE.find(e => e.cust === c)?.cur;
  const tot = open.reduce((s, e) => s + e.rem, 0), od = open.filter(e => e.st === "overdue").reduce((s, e) => s + e.rem, 0);
  $("fbCT").textContent = "客户 · " + c;
  $("fbCBody").innerHTML = `<div class="fs"><h5>客户</h5><div class="kv"><span class="muted">编号</span><span>${custNo(c)}</span></div><div class="kv"><span class="muted">客户过账组</span><span>${custPg(c)}</span></div>
      <div class="kv"><span class="muted">现在未收</span><span class="num">${cur} <b>${cdMoney(tot, cur)}</b></span></div>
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
// 导出 Excel：平表（期初余额、期初余额调整各一行），给数据透视表用
function cdExport() {
  const [from, to] = cdRange(), d0 = from === "0000-00-00" ? "" : from, rows = [];
  cdGroups().forEach(g => {
    rows.push(xlRow({ cust: g.c, date: d0, type: "期初余额", memo: "期间开始前的余额（本币）", lcy: g.open }));
    if (g.adj) rows.push(xlRow({ cust: g.c, date: d0, type: "期初余额调整", memo: `${g.adjFrom.join("、")} 在本期的汇兑损益`, lcy: g.adj }));
    g.rows.forEach(({ e, lcy }) => rows.push(cleXlRow(e, lcy, cleRemAt(e, to, false))));
  });
  xlPreview("客户明细账", rows, ` ${perText()}；按客户把“金额(本币)”加起来就是期末余额。`);
}
$("cdActs").addEventListener("click", e => { const b = e.target.closest("[data-cd]"); if (!b) return;
  if (b.dataset.cd === "export") cdExport(); else toast(`打印 ${perText()}${CD.newPage ? "，每个客户另起一页" : ""}（样张不打印）`); });
// 筛选、选项、列设置的下拉：勾选，已选的排前面；清除 / 确定，点外面也算确定（同列表页的筛选）
function cdMenu(btn, { opts, get, set, search = false, cls = "" }) {
  const pend = new Set(get()), order = search ? [...opts.filter(([v]) => pend.has(v)), ...opts.filter(([v]) => !pend.has(v))] : opts;
  const m = document.createElement("div"); m.className = "menu multi " + cls;
  m.innerHTML = `${search ? `<div class="ps">${icon("search", "muted")}<input class="msq" placeholder="搜…" autocomplete="off"></div>` : ""}<div class="mlist"></div><div class="mfoot"><span role="button" tabindex="0" class="btn ghost sm" data-a="clear">清除</span><span role="button" tabindex="0" class="btn sm" data-a="ok">确定</span></div>`;
  const list = () => { const q = (m.querySelector(".msq")?.value || "").trim().toLowerCase(); m.querySelector(".mlist").innerHTML = order.filter(([, t]) => !q || t.toLowerCase().includes(q))
    .map(([v, t, sub]) => `<label class="opt"><input type="checkbox" class="cbox" data-v="${v}" ${pend.has(v) ? "checked" : ""}><span>${t}${sub ? `<small>${sub}</small>` : ""}</span></label>`).join("") || '<div class="mnone">没有对得上的</div>'; };
  m._apply = () => { m.remove(); set(opts.map(o => o[0]).filter(v => pend.has(v))); cdRender(); };
  m.addEventListener("click", ev => { ev.stopPropagation(); const a = ev.target.closest("[data-a]"); if (!a) return; if (a.dataset.a === "clear") pend.clear(); m._apply(); });
  m.addEventListener("change", ev => { const cb = ev.target.closest(".cbox"); if (cb) cb.checked ? pend.add(cb.dataset.v) : pend.delete(cb.dataset.v); });
  m.addEventListener("input", ev => { if (ev.target.classList.contains("msq")) list(); });   // 只在搜索时重画（勾选框也会发 input）
  btn.parentElement.appendChild(m); list(); m.querySelector(".msq")?.focus();
}
const menuOn = (id, cfg) => $(id).addEventListener("click", e => { e.stopPropagation(); const mine = $(id).parentElement.querySelector(".menu");
  document.querySelectorAll("#cdTools .menu.multi").forEach(m => m._apply()); if (!mine) cdMenu($(id), cfg); });
menuOn("cdCustBtn", { opts: CD_CUSTS.map(c => [c, `${custNo(c)} ${c}`]), get: () => CD.cust, set: v => CD.cust = v, search: true });
menuOn("cdPgBtn", { opts: CD_PGS.map(p => [p, p]), get: () => CD.pg, set: v => CD.pg = v });
menuOn("cdDimBtn", { opts: CD_DIMS.map(d => [d, d]), get: () => CD.dim, set: v => CD.dim = v });
const CD_OPTS = [["lcy", "按本币显示金额", "金额、剩余金额换成本币；余额本来就是本币"], ["dc", "借方 / 贷方分两列", "不勾就只有一列“金额”，贷方是负数"],
  ["newPage", "每个客户另起一页", "打印时用"], ["excl", "只看有发生额的客户", "不列本期没有分录、只有期初余额的客户"]];
menuOn("cdOptBtn", { opts: CD_OPTS, get: () => CD_OPTS.map(o => o[0]).filter(k => CD[k]), set: v => CD_OPTS.forEach(([k]) => CD[k] = v.includes(k)), cls: "opts" });
const CD_COLSET = [["ext", "外部单据编号"], ["entryNo", "分录号"]];
menuOn("cdColBtn", { opts: CD_COLSET, get: () => CD_COLSET.map(o => o[0]).filter(k => CD.cols[k]), set: v => CD_COLSET.forEach(([k]) => CD.cols[k] = v.includes(k)), cls: "right" });
document.addEventListener("click", e => { if (!e.target.closest(".chipwrap")) document.querySelector("#cdTools .menu.multi")?._apply(); });
document.querySelectorAll("[data-subtoggle]").forEach(b => b.onclick = () => { const sn = b.closest(".subnav"); sn.classList.toggle("closed"); delete sn.dataset.auto; });
cdRender();
paintIcons();
