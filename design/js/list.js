// 列表引擎：只读清单（BC 的 List 页面）。行模型、排序、筛选、选中、列的显示 / 顺序 / 宽度用 TanStack Table core 管，表格自己画（同样的外观）；
// 开关、快捷筛选、筛选窗格、列设置、信息栏、底栏合计、批量动作都在这里。每个列表页先放一个 LIST 配置（例：js/list-invoices.js），再加载这个文件。
// 能改的设置表（例如付款条件）用 Jspreadsheet 的 Excel 模式，见 js/page-payment-terms.js。
const TANSTACK = "https://cdn.jsdelivr.net/npm/@tanstack/table-core@8.20.5/+esm";
let TC = null, lsTable = null, lsWidths = {};   // TC = @tanstack/table-core；lsWidths = 用户拉过的列宽
const PLACES = { USD: 2, KHR: 0, THB: 2 };
const PAGES = LIST.pages;
const ACT_TEXT = { print: "打印", export: "导出到 Excel", entries: "查找分录", email: "发邮件", ...(LIST.actText || {}) };
const moreHtml = items => `<span class="dd"><button class="btn outline icon" data-more-acts aria-label="更多"><i data-i="more"></i></button><div class="menu" hidden>${items.map(([a, t, red]) => `<button data-ls="${a}" class="${red ? "dangerous" : ""}">${t}</button>`).join("")}</div></span>`;
let lsPage = "draft", LS, lsOrder, lsHidden, lsPicked = new Set(), lsAnchor = null, lsWs = null, lsRows = [];
const P = () => PAGES[lsPage], lcol = k => P().cols.find(c => c.k === k), lidx = k => lsOrder.indexOf(k);
var money = (n, cur) => fmt(n, PLACES[cur] ?? 2);   // var：明达的清单（?l=banks）同时加载 data/firm.js，那里也有 money
const PERIODS = { 全部: () => true, 本月: i => i.date.startsWith("2026-11"), 上月: i => i.date.startsWith("2026-10"), 今年: i => i.date.startsWith("2026"),
  custom: i => (!LS.from || i.date >= LS.from) && (!LS.to || i.date <= LS.to) };
const PERIOD_RANGE = { 本月: { from: "2026-11-01", to: "2026-11-30" }, 上月: { from: "2026-10-01", to: "2026-10-31" }, 今年: { from: "2026-01-01", to: "2026-12-31" } };   // 给筛选窗格显示快捷日期
const FKEYS = LIST.chips.map(c => c[0]).filter(k => k !== "period" && k !== "st");   // 多选筛选（客户、币种、单据类型…）
function lsReset() { LS = { q: LS?.q ?? "", period: LS?.period ?? "全部", from: LS?.from ?? "", to: LS?.to ?? "", ...Object.fromEntries(FKEYS.map(k => [k, LS?.[k] ?? LIST.preset?.[k] ?? []])), st: [], sortK: null, sortDir: 1 };
  lsOrder = P().cols.map(c => c.k); lsHidden = new Set(P().cols.filter(c => c.hide).map(c => c.k)); lsPicked = new Set(); lsAnchor = null; }
// 共同的筛选（日期、客户、币种、搜索）；状态只对当前这一边
function lsBase(page = lsPage) { return PAGES[page].rows.filter(i => lsPass(i, page)); }   // 开关上的条数；同一个筛选里“或”，不同筛选之间“且”
// 一行是否通过现在的筛选（快速筛选 + 搜索 + 筛选窗格）—— 交给 TanStack 的 globalFilterFn
function lsPass(i, page = lsPage) {
  const q = LS.q.trim().toLowerCase(), stf = page === lsPage ? LS.st.map(v => PAGES[page].stFilter[v][1]) : [];
  return PERIODS[LS.period](i) && FKEYS.every(k => !LS[k].length || LS[k].includes(i[k])) && (!stf.length || stf.some(f => f(i)))
    && (!q || (LIST.searchKeys || ["no", "cust", "ref", "src"]).map(k => i[k]).join(" ").toLowerCase().includes(q))
    && (typeof FP === "undefined" || FP.match(i));
}
const cmpv = (a, b) => (a > b ? 1 : a < b ? -1 : 0);
// TanStack 表：数据 = 这一边的全部行；状态 = 排序、筛选、选中、列顺序 / 显示 / 宽度（都从我们的状态来）
function lsBuild() {
  const cols = P().cols.map(c => ({ id: c.k, accessorFn: r => r[c.k], header: c.title, size: c.width, enableSorting: true,
    sortingFn: c.num ? (a, b) => cmpv(a.original.cur, b.original.cur) || cmpv(+a.original[c.k] || 0, +b.original[c.k] || 0) : (a, b) => cmpv(String(a.original[c.k] ?? ""), String(b.original[c.k] ?? "")) }));   // 金额：先币种，再金额
  lsTable = TC.createTable({
    data: P().rows, columns: cols, getRowId: r => r.no, renderFallbackValue: null,
    state: lsState(), onStateChange: () => {}, enableRowSelection: true, enableMultiSort: false,
    getCoreRowModel: TC.getCoreRowModel(), getFilteredRowModel: TC.getFilteredRowModel(), getSortedRowModel: TC.getSortedRowModel(),
    globalFilterFn: row => lsPass(row.original), getColumnCanGlobalFilter: () => true,
  });
  lsRender();
}
function lsState() {
  return { sorting: LS.sortK ? [{ id: LS.sortK, desc: LS.sortDir < 0 }] : [], globalFilter: "on", columnFilters: [], columnPinning: { left: [], right: [] },
    columnOrder: lsOrder, columnVisibility: Object.fromEntries(P().cols.map(c => [c.k, !lsHidden.has(c.k)])),
    columnSizing: Object.fromEntries(P().cols.map(c => [c.k, lsWidths[c.k] || c.width])), columnSizingInfo: {}, rowSelection: Object.fromEntries([...lsPicked].map(n => [n, true])),
    expanded: {}, grouping: [], pagination: { pageIndex: 0, pageSize: 1e6 } };
}
function lsList() {
  if (!lsTable) return [];
  lsTable.setOptions(o => ({ ...o, data: P().rows, state: lsState() }));
  return lsTable.getRowModel().rows.map(r => r.original);
}
// 开关（如 未过账 | 已过账）：换数据和列，记住上次那一边；只有一页时不显示开关
const SIDE_KEY = LIST.sideKey || "ledgerline.list.side." + LIST.key;
function lsOpenPage(page) {
  lsPage = page; lsReset();
  try { localStorage.setItem(SIDE_KEY, page); } catch (_) {}
  $("lsActs").innerHTML = P().acts + moreHtml(P().more); paintIcons($("lsActs"));
  $("lsColMenu").hidden = true; lsWidths = {}; lsBuild();
}
function lsRender() {
  lsRows = lsList();
  lsPicked = new Set([...lsPicked].filter(no => lsRows.some(i => i.no === no)));
  $("lsSide").hidden = Object.keys(PAGES).length < 2;
  $("lsSide").innerHTML = Object.keys(PAGES).map(p => `<button role="tab" aria-selected="${p === lsPage}" class="${p === lsPage ? "on" : ""}" data-side="${p}">${PAGES[p].label}<small>${lsBase(p).length}</small></button>`).join("");
  const any = LS.period !== "全部" || LS.st.length || LS.q || FKEYS.some(k => LS[k].length);
  $("lsChips").innerHTML = CHIPS.map(([k, label]) => chipHtml(k, label)).join("") + (any ? `<button class="btn link xs" data-ls="clear" style="flex-shrink:0">清除全部</button>` : "");
  fitChips();
  const empty = !lsRows.length;
  $("g3").hidden = empty; $("lsEmpty").hidden = !empty;
  if (!empty) lsDraw();
  lsPaint();
  if (typeof FP !== "undefined") FP.paint();
}
// 画表：表头（排序箭头、拉宽）、行号列、每行；单元格内容同以前（状态点、编号链接、金额按币种的小数位），再交给 LIST.cell 加工
const escH = v => String(v ?? "").replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
function lsDraw() {
  const heads = lsTable.getHeaderGroups()[0].headers, rows = lsTable.getRowModel().rows, W = h => h.column.getSize() + 12;   // 列宽 = 内容宽 + 左右各 6px（同以前的表格）
  const total = 36 + heads.reduce((s, h) => s + W(h), 0);
  $("g3").innerHTML = `<table class="lt" tabindex="0" aria-label="${escH(LIST.key)}" style="width:${total}px"><colgroup><col style="width:36px">${heads.map(h => `<col style="width:${W(h)}px">`).join("")}</colgroup>
    <thead><tr><th class="rn"></th>${heads.map(h => { const c = lcol(h.id), so = h.column.getIsSorted();
      return `<th data-k="${h.id}" class="${c.num ? "num" : ""} ${so ? "sort-" + (so === "desc" ? "desc" : "asc") : ""}" title="点击排序；拖右边线改宽度">${escH(c.title)}<span class="rz" data-rz="${h.id}"></span></th>`; }).join("")}</tr></thead>
    <tbody>${rows.map((r, y) => { const i = r.original;
      return `<tr data-y="${y}" class="${lsPicked.has(i.no) ? "picked" : ""}"><td class="rn">${y + 1}</td>${r.getVisibleCells().map(cell => { const k = cell.column.id, c = lcol(k), v = cell.getValue();
        const html = k === "st" && P().st[i.st] ? `<span class="badge ${P().st[i.st][0]}">${P().st[i.st][1]}</span>` : k === "no" ? `<a class="doclink" data-no="${escH(i.no)}">${escH(i.no)}</a>`
          : c.num ? escH(v === null || v === undefined || v === "" ? "" : money(+v, c.cur || i.cur)) : escH(v);
        return `<td data-k="${k}" class="${c.num ? "num" : ""}">${html}</td>`; }).join("")}</tr>`; }).join("")}</tbody></table>`;
  if (LIST.cell) $("g3").querySelectorAll("tbody tr").forEach(tr => { const i = rows[+tr.dataset.y].original; LIST.cell(i, k => tr.querySelector(`td[data-k="${k}"]`)); });
}
function sums(list, k) { const m = {}, fc = P().cols.find(c => c.k === k)?.cur; list.filter(LIST.inSum || (() => true)).forEach(i => { const c = fc || i.cur; m[c] = (m[c] || 0) + i[k]; }); return ["USD", "KHR", "THB"].filter(c => c in m).map(c => `${c} <b>${money(m[c], c)}</b>`).join(" · "); }
function lsPaint() {
  $("g3").querySelectorAll("tbody tr").forEach(tr => tr.classList.toggle("picked", lsPicked.has(lsRows[+tr.dataset.y]?.no)));
  const picked = lsRows.filter(i => lsPicked.has(i.no));
  $("lsActs").hidden = picked.length > 0 && !LIST.keepActs; $("lsBulk").hidden = !picked.length || !!LIST.keepActs;   // keepActs：页头按钮一直在，作用于选中的那一行（BC 的清单）
  const U = LIST.unit || "张";
  $("lsBulk").innerHTML = `已选 <b>${picked.length}</b> ${U}：` + P().bulk.filter(([a]) => LIST.bulkFilter ? LIST.bulkFilter(a, picked) : true).map(([a, t, red]) => `<button class="btn link" data-ls="${a}" ${red ? 'style="color:var(--destructive)"' : ""}>${t}</button>`).join('<span class="sep">·</span>')
    + `<span class="sep">·</span><button class="btn link" style="color:var(--muted-foreground)" data-ls="unpick">取消选择</button>`;
  const sel = LIST.selSum || "amt";
  $("g3foot").innerHTML = `<span>共 <b>${lsRows.length}</b> ${U}</span>` + P().sums.map(k => `<span>${lcol(k)?.title || k} ${sums(lsRows, k) || "—"}</span>`).join("") + `<span class="grow"></span>`
    + (picked.length ? `<span>已选 <b>${picked.length}</b> ${U}：${lcol(sel)?.title || ""} ${sums(picked, sel)}</span>` : "");
  lsFactbox(picked.length === 1 ? picked[0] : null);
}
// 信息栏：没选或选了多行收起；选中一行展开（内容由 LIST.factbox 给）；手动开关过就记住（每张列表单独记）；列多到放不下时一定收起
const fb3Key = () => "ledgerline.factbox." + LIST.key;
function fb3Stored() { try { return localStorage.getItem(fb3Key()); } catch (_) { return null; } }
function lsFbFits() {
  const need = 36 + lsOrder.filter(k => !lsHidden.has(k)).reduce((s, k) => s + lcol(k).width, 0);
  return need <= $("listFrame").querySelector(".pagebody").clientWidth - 280 - 12 - (typeof FP !== "undefined" ? FP.width() : 0);
}
function lsFactbox(inv) {
  const m = fb3Stored(), want = m ? m === "open" : !!inv, side = $("subnav3"); $("fb3Auto").hidden = !m;
  if (want && !lsFbFits() && !side.classList.contains("closed")) { side.classList.add("closed"); side.dataset.auto = "1"; fitChips(); }
  else if (!want && side.dataset.auto) { side.classList.remove("closed"); delete side.dataset.auto; fitChips(); }
  const fits = lsFbFits();
  setFb($("fb3"), fits && (m ? m === "open" : !!inv));
  $("fb3").querySelector("[data-fbtoggle]").title = fits ? "" : "显示的列太多，放不下信息栏";
  if (!inv) { $("fb3T").textContent = "信息"; $("fb3Body").innerHTML = `<div class="fs muted">${LIST.emptyFb || "选中一行看详情"}</div>`; return; }
  const f = LIST.factbox(inv); $("fb3T").textContent = f.title; $("fb3Body").innerHTML = f.html;
}
function openInv(no) { if (no) LIST.open(no); }
// ---- 筛选条 ----
const CHIPS = LIST.chips;
function rangeText() {   // 跨年才写年份：2025-12-20 至 01-05；同一年：10-10 至 10-31
  const f = LS.from, t = LS.to, cross = f && t && f.slice(0, 4) !== t.slice(0, 4);
  if (f && t) return cross ? `${f} 至 ${t.slice(5)}` : `${f.slice(5)} 至 ${t.slice(5)}`;
  return f ? `从 ${f.slice(5)}` : `到 ${t.slice(5)}`;
}
function chipVal(k) {
  const fx = typeof FP !== "undefined" && FP.chipText(k); if (fx) return fx;   // 筛选窗格里写的高级表达式
  if (k === "period") { if (LS.period === "全部") return null; const v = LS.period === "custom" ? rangeText() : LS.period; return { short: v, full: LS.period === "custom" ? `${LS.from || "…"} 至 ${LS.to || "…"}` : v }; }
  if (!LS[k].length) return null;
  const names = k === "st" ? LS[k].map(v => P().stFilter[v][0]) : LS[k];
  return { short: names.length > 1 ? `${names.length} 个` : names[0], full: names.join("、") };
}
function chipHtml(k, label) {
  const v = chipVal(k);
  return `<span class="chipwrap" data-k="${k}"><button class="chip ${v ? "set" : ""}" data-chip="${k}" ${v ? `title="${label}：${v.full}"` : ""}>`
    + (v ? `<span class="cl">${label}：</span><span class="cv">${v.short}</span><span class="x" data-unset="${k}" title="去掉">${icon("x")}</span>` : `${label}${icon("down")}`) + `</button></span>`;
}
// 放不下就不换行、不撑宽：放得下的显示，其余收进“+N 个筛选”
function fitChips() {
  const box = $("lsChips"), tools = box.parentElement, wraps = [...box.querySelectorAll(".chipwrap[data-k]")];
  box.querySelector(".chipmore")?.remove(); wraps.forEach(w => w.hidden = false);
  const others = [...tools.children].filter(c => c !== box && !c.classList.contains("grow")).reduce((s, c) => s + c.offsetWidth + 8, 0);
  const clear = box.querySelector("[data-ls='clear']"), avail = tools.clientWidth - others - (clear ? clear.offsetWidth + 4 : 0) - 8;
  const widths = wraps.map(w => w.offsetWidth + 4);
  if (widths.reduce((a, b) => a + b, 0) <= avail) return;
  let acc = 0, hid = [];
  wraps.forEach((w, i) => { if (!hid.length && acc + widths[i] <= avail - 96) acc += widths[i]; else { hid.push(w.dataset.k); w.hidden = true; } });
  const more = document.createElement("span"); more.className = "chipwrap chipmore";
  more.innerHTML = `<button class="chip set" data-more-chips="${hid.join(",")}">+${hid.length} 个筛选</button>`;
  clear ? box.insertBefore(more, clear) : box.appendChild(more);
}
// 打开的下拉：点外面 = 确定（多选的照样生效）
function applyOpenMenus() { document.querySelectorAll(".chipwrap .menu").forEach(m => { const a = m._apply; m.remove(); a && a(); }); }
function lsMenu(anchor, html, onClick) {
  document.querySelectorAll(".chipwrap .menu").forEach(m => m.remove());
  const m = document.createElement("div"); m.className = "menu"; m.innerHTML = html;
  m.addEventListener("click", e => { e.stopPropagation(); onClick(e, m); });
  anchor.parentElement.appendChild(m); return m;
}
const optHtml = items => items.map(([v, label, on]) => `<button data-v="${v}" class="${on ? "on" : ""}">${label}${icon("check", "ck")}</button>`).join("");
function lsRangeMenu(anchor) {
  const m = lsMenu(anchor, `<div class="range"><label>从</label><input class="input" id="lsFrom" value="${LS.from}" placeholder="2026-10-01"><label>到</label><input class="input" id="lsTo" value="${LS.to}" placeholder="2026-11-30">
    <div class="foot"><span role="button" tabindex="0" class="btn ghost sm" data-v="cancel">取消</span><span role="button" tabindex="0" class="btn sm" data-v="ok">确定</span></div></div>`, (e, m) => {
    const b = e.target.closest("[data-v]"); if (!b) return;
    if (b.dataset.v === "ok") { LS.from = $("lsFrom").value.trim(); LS.to = $("lsTo").value.trim(); LS.period = LS.from || LS.to ? "custom" : "全部"; }
    m.remove(); lsRender();
  });
  ["lsFrom", "lsTo"].forEach(id => jSuites.calendar($(id), { format: "YYYY-MM-DD", readonly: false, ...CAL_TEXT }));
  m.classList.add("rangemenu");
}
// 多选：客户有搜索框（和基础页“输入”选择器一样按名称包含来搜），已选的排在前面；币种、状态只有勾选
function multiMenu(anchor, k) {
  const uniq = f => [...new Set(P().rows.map(f))];
  const opts = k === "st" ? Object.entries(P().stFilter).map(([v, [l]]) => [v, l]) : uniq(i => i[k]).map(v => [v, v]);
  const pend = new Set(LS[k]), sorted = [...opts.filter(o => pend.has(o[0])), ...opts.filter(o => !pend.has(o[0]))];
  const m = lsMenu(anchor, (k === "cust" ? `<div class="ps">${icon("search", "muted")}<input class="msq" placeholder="搜客户…" autocomplete="off"></div>` : "")
    + `<div class="mlist"></div><div class="mfoot"><span role="button" tabindex="0" class="btn ghost sm" data-a="clear">清除</span><span role="button" tabindex="0" class="btn sm" data-a="ok">确定</span></div>`, (e, m) => {
    const a = e.target.closest("[data-a]"); if (!a) return;
    if (a.dataset.a === "clear") pend.clear();
    m.remove(); m._apply();
  });
  m.classList.add("multi");
  const list = () => { const q = (m.querySelector(".msq")?.value || "").trim().toLowerCase(), rows = sorted.filter(([, l]) => !q || l.toLowerCase().includes(q));
    m.querySelector(".mlist").innerHTML = rows.map(([v, l]) => `<label class="opt"><input type="checkbox" class="cbox" data-v="${v}" ${pend.has(v) ? "checked" : ""}><span>${l}</span></label>`).join("") || '<div class="mnone">没有对得上的客户</div>'; };
  m._apply = () => { LS[k] = opts.map(o => o[0]).filter(v => pend.has(v)); lsRender(); };
  m.addEventListener("change", e => { const cb = e.target.closest(".cbox"); if (cb) cb.checked ? pend.add(cb.dataset.v) : pend.delete(cb.dataset.v); });
  m.addEventListener("input", e => { if (e.target.classList.contains("msq")) list(); });
  m.addEventListener("keydown", e => { if (e.key === "Enter") { e.preventDefault(); m.remove(); m._apply(); } if (e.key === "Escape") m.remove(); });
  list(); m.querySelector(".msq")?.focus();
}
function openChip(k) {
  const chip = $("lsChips").querySelector(`.chipwrap[data-k="${k}"]:not([hidden]) [data-chip]`) || $("lsChips").querySelector("[data-more-chips]");
  if (!chip) return;
  if (k !== "period") return multiMenu(chip, k);
  lsMenu(chip, optHtml([...["全部", "本月", "上月", "今年"].map(p => [p, p, LS.period === p]), ["custom", "自定义区间…", LS.period === "custom"]]), (ev, m) => {
    const b = ev.target.closest("button[data-v]"); if (!b) return;
    if (b.dataset.v === "custom") { lsRangeMenu(chip); return; }
    m.remove(); Object.assign(LS, { period: b.dataset.v, from: "", to: "" }); lsRender();
  });
}
$("lsChips").addEventListener("click", e => {
  const un = e.target.closest("[data-unset]");
  if (un) { e.stopPropagation(); applyOpenMenus(); const k = un.dataset.unset; if (k === "period") Object.assign(LS, { period: "全部", from: "", to: "" }); else LS[k] = []; if (typeof FP !== "undefined") FP.clear(k); lsRender(); return; }
  const mo = e.target.closest("[data-more-chips]");
  if (mo && !e.target.closest(".menu")) {
    e.stopPropagation(); applyOpenMenus();
    const btn = $("lsChips").querySelector("[data-more-chips]"), keys = btn.dataset.moreChips.split(",");
    lsMenu(btn, keys.map(k => { const v = chipVal(k), l = CHIPS.find(c => c[0] === k)[1]; return `<button data-open="${k}" title="${v ? `${l}：${v.full}` : l}">${l}${v ? `：${v.short}` : ""}</button>`; }).join(""),
      (ev) => { const b = ev.target.closest("[data-open]"); if (b) openChip(b.dataset.open); });
    return;
  }
  const c = e.target.closest("[data-chip]"); if (!c || e.target.closest(".menu")) return; e.stopPropagation();
  const k = c.dataset.chip; applyOpenMenus(); openChip(k);
});
document.addEventListener("click", e => { if (!e.target.closest(".chipwrap, .jcalendar")) applyOpenMenus(); });
$("lsSide").addEventListener("click", e => { const b = e.target.closest("[data-side]"); if (b && b.dataset.side !== lsPage) lsOpenPage(b.dataset.side); });
$("lsQ").addEventListener("input", e => { LS.q = e.target.value; lsRender(); });
$("listFrame").addEventListener("click", e => {
  const a = e.target.closest("a[data-no]"); if (a) { e.preventDefault(); openInv(a.dataset.no); return; }
  const b = e.target.closest("[data-ls]"); if (!b) return;
  const act = b.dataset.ls, n = lsPicked.size;
  if (act === "clear") { Object.assign(LS, { q: "", period: "全部", from: "", to: "", st: [], ...Object.fromEntries(FKEYS.map(k => [k, []])) }); if (typeof FP !== "undefined") FP.clearAll(); $("lsQ").value = ""; lsRender(); }
  else if (act === "unpick") { lsPicked.clear(); lsPaint(); }
  else if (LIST.onAct && LIST.onAct(act, lsRows.filter(i => lsPicked.has(i.no)))) {}
  else toast(`${ACT_TEXT[act] || act}${n ? `：选中的 ${n} 张` : ""}（样张不做事）`);
});
// 选中整行（BC 清单：没有单元格框）：点一行选中；Ctrl 加选、Shift 连选；↑ / ↓ 换行（Shift 扩选）；Enter、双击、点编号打开；点列头排序；拖列头右边线改宽度
function lsPick(y, e = {}) {
  const no = lsRows[y]?.no; if (!no) return;
  if (e.ctrlKey || e.metaKey) { lsPicked.has(no) ? lsPicked.delete(no) : lsPicked.add(no); lsAnchor = no; }
  else if (e.shiftKey && lsAnchor) { const a = lsRows.findIndex(i => i.no === lsAnchor); lsPicked = new Set(lsRows.slice(Math.min(a, y), Math.max(a, y) + 1).map(i => i.no)); }
  else { lsPicked = new Set([no]); lsAnchor = no; }
  lsCursor = y; lsPaint();
  $("g3").querySelector(`tbody tr[data-y="${y}"]`)?.scrollIntoView({ block: "nearest" });
}
let lsCursor = -1, lsResize = null;
$("g3").addEventListener("mousedown", e => {
  const rz = e.target.closest("[data-rz]");
  if (rz) { e.preventDefault(); e.stopPropagation(); const k = rz.dataset.rz; lsResize = { k, x: e.clientX, w: lsWidths[k] || lcol(k).width, moved: false }; return; }
  const tr = e.target.closest("tbody tr"); if (!tr || e.button !== 0 || e.target.closest("a")) return;
  e.preventDefault(); $("g3").querySelector("table")?.focus({ preventScroll: true }); lsPick(+tr.dataset.y, e);
});
addEventListener("mousemove", e => { if (!lsResize) return; lsResize.moved = true; lsWidths[lsResize.k] = Math.max(40, Math.round(lsResize.w + e.clientX - lsResize.x)); lsRender(); });
addEventListener("mouseup", () => { if (lsResize) setTimeout(() => { lsResize = null; }, 0); });
$("g3").addEventListener("click", e => {
  const th = e.target.closest("thead th[data-k]"); if (!th || lsResize || e.target.closest("[data-rz]")) return;
  const k = th.dataset.k; LS.sortDir = LS.sortK === k ? -LS.sortDir : 1; LS.sortK = k; lsRender();
});
$("g3").addEventListener("dblclick", e => { const tr = e.target.closest("tbody tr"); if (tr) openInv(lsRows[+tr.dataset.y]?.no); });
$("g3").addEventListener("keydown", e => {
  if (!lsRows.length) return;
  if (e.key === "ArrowDown" || e.key === "ArrowUp") { e.preventDefault(); const y = Math.max(0, Math.min(lsRows.length - 1, (lsCursor < 0 ? -1 : lsCursor) + (e.key === "ArrowDown" ? 1 : -1))); lsPick(y, { shiftKey: e.shiftKey }); }
  else if (e.key === "Enter" && lsCursor >= 0) { e.preventDefault(); openInv(lsRows[lsCursor]?.no); }
  else if (e.key === "a" && (e.ctrlKey || e.metaKey)) { e.preventDefault(); lsPicked = new Set(lsRows.map(i => i.no)); lsPaint(); }
});
// 右键：复制、打开、筛选此列…、筛选到此值（BC 的列菜单 / Alt+F3）
$("g3").addEventListener("contextmenu", e => {
  const td = e.target.closest("tbody td[data-k], thead th[data-k]"); if (!td) return; e.preventDefault();
  const k = td.dataset.k, tr = td.closest("tbody tr"), i = tr ? lsRows[+tr.dataset.y] : null;
  if (tr && !lsPicked.has(i.no)) lsPick(+tr.dataset.y);
  document.querySelector(".lsctx")?.remove();
  const m = document.createElement("div"); m.className = "menu lsctx"; m.style.cssText = `position:fixed;left:${e.clientX}px;top:${e.clientY}px;right:auto`;
  m.innerHTML = (i ? `<button data-cx="copy">复制<span class="k">Ctrl+C</span></button><button data-cx="open">打开</button><hr>` : "")
    + (typeof FP !== "undefined" ? `<button data-cx="col">筛选此列…<span class="k">Shift+Alt+F3</span></button>${i ? `<button data-cx="val">筛选到此值<span class="k">Alt+F3</span></button>` : ""}` : "");
  document.body.appendChild(m);
  m.onclick = ev => { const b = ev.target.closest("[data-cx]"); if (!b) return; m.remove();
    if (b.dataset.cx === "copy") navigator.clipboard?.writeText(lsOrder.filter(x => !lsHidden.has(x)).map(x => i[x] ?? "").join("\t")).catch(() => {});
    if (b.dataset.cx === "open") openInv(i.no);
    if (b.dataset.cx === "col") FP.focus(k);
    if (b.dataset.cx === "val") { const v = i[k]; FP.focus(k, v === "" || v === undefined || v === null ? "''" : /[&|()=]|\.\./.test(String(v)) ? `'${v}'` : String(v)); } };
});
document.addEventListener("mousedown", e => { if (!e.target.closest(".lsctx")) document.querySelector(".lsctx")?.remove(); });
// 列设置（照 Core 的 ColumnsMenu）：左边勾选；显示中按表格顺序，右边 ⋮⋮ 拖动换顺序（SortableJS）；未显示在下面
let lsColQ = "", lsSortable = null;
function lsColMenu() {
  const q = lsColQ.trim().toLowerCase(), cols = P().cols, match = c => !q || c.title.toLowerCase().includes(q);
  const row = (c, drag) => `<li data-k="${c.k}"><input type="checkbox" class="cbox" id="cm-${c.k}" ${lsHidden.has(c.k) ? "" : "checked"} ${c.lock ? 'disabled title="这一列不能隐藏"' : ""}>`
    + `<label for="cm-${c.k}">${c.title}</label>${c.lock ? icon("lock", "lock") : ""}${drag ? `<span class="grip" title="拖动换顺序">${icon("grip")}</span>` : ""}</li>`;
  const shown = lsOrder.filter(k => !lsHidden.has(k)).map(lcol), hidden = cols.filter(c => lsHidden.has(c.k));
  $("lsColMenu").innerHTML = (cols.length > 8 ? `<div class="cm-search"><input class="input" id="cmQ" placeholder="找列…" value="${lsColQ}"></div>` : "")
    + `<div class="cm-h">显示中</div><ul id="cmShown">${shown.filter(match).map(c => row(c, !q)).join("") || '<li class="cm-none">没有</li>'}</ul>`
    + `<div class="cm-h">未显示</div><ul id="cmHidden">${hidden.filter(match).map(c => row(c, false)).join("") || '<div class="cm-none">没有</div>'}</ul>`
    + `<div class="cm-foot"><button data-col="reset">恢复默认</button><span>已显示 ${shown.length} / ${cols.length} 列</span></div>`;
  lsSortable?.destroy(); lsSortable = null;
  if (!q && window.Sortable) lsSortable = Sortable.create($("cmShown"), { handle: ".grip", animation: 120, ghostClass: "ghost",
    onEnd: () => { const keys = [...$("cmShown").children].map(li => li.dataset.k); lsOrder = [...keys, ...lsOrder.filter(k => lsHidden.has(k))]; lsRender(); lsColMenu(); } });
}
function lsColMenuRefresh() { if (!$("lsColMenu").hidden) lsColMenu(); }
$("lsColBtn").addEventListener("click", e => { e.stopPropagation(); lsColQ = ""; lsColMenu(); $("lsColMenu").hidden = !$("lsColMenu").hidden; if (!$("lsColMenu").hidden) $("cmQ")?.focus(); });
$("lsColMenu").addEventListener("click", e => {
  e.stopPropagation();
  if (e.target.closest("[data-col='reset']")) { lsOrder = P().cols.map(c => c.k); lsHidden = new Set(P().cols.filter(c => c.hide).map(c => c.k)); lsWidths = {}; lsRender(); lsColMenu(); }
});
$("lsColMenu").addEventListener("change", e => {
  const cb = e.target.closest(".cbox"); if (!cb) return; const k = cb.closest("li").dataset.k;
  if (lcol(k).lock) return;
  cb.checked ? lsHidden.delete(k) : lsHidden.add(k); lsRender(); lsColMenu();
});
$("lsColMenu").addEventListener("input", e => { if (e.target.id === "cmQ") { lsColQ = e.target.value; const pos = e.target.selectionStart; lsColMenu(); $("cmQ").focus(); $("cmQ").setSelectionRange(pos, pos); } });
$("fb3").querySelector("[data-fbtoggle]").addEventListener("click", () => {
  const side = $("subnav3");
  if (!$("fb3").classList.contains("closed") && !lsFbFits() && !side.classList.contains("closed")) { side.classList.add("closed"); side.dataset.auto = "1"; fitChips(); }
  if (!lsFbFits()) { setFb($("fb3"), false); toast("显示的列太多，放不下信息栏：先在列设置里隐藏几列", true); return; }
  try { localStorage.setItem(fb3Key(), $("fb3").classList.contains("closed") ? "closed" : "open"); } catch (_) {} $("fb3Auto").hidden = false;
});
$("fb3Auto").onclick = () => { try { localStorage.removeItem(fb3Key()); } catch (_) {} lsPaint(); };
document.querySelectorAll("[data-subtoggle]").forEach(b => b.onclick = () => { const sn = b.closest(".subnav"); sn.classList.toggle("closed"); delete sn.dataset.auto; if (lsTable) { lsPaint(); fitChips(); } });
// 更多：页头右边的 ⋯
$("lsActs").addEventListener("click", e => { const b = e.target.closest("[data-more-acts]"); if (!b) return; e.stopPropagation(); const m = b.nextElementSibling, was = m.hidden;
  $("lsActs").querySelectorAll(".dd .menu").forEach(x => x.hidden = true); m.hidden = !was; });
// 小工具：一行确认框、带链接的提示条
function lsDialog(title, buttons) {
  const ov = $("lsDlg");
  ov.innerHTML = `<div class="dialog" role="alertdialog" aria-modal="true" style="max-width:360px"><div><h4>${title}</h4></div>
    <div class="foot">${buttons.map(([k, t, cls]) => `<button class="btn ${cls || "outline"}" data-dlg="${k}">${t}</button>`).join("")}</div></div>`;
  ov.hidden = false; ov.querySelector('[data-dlg="ok"]')?.focus();
  return new Promise(res => { ov.onclick = e => { const b = e.target.closest("[data-dlg]"); if (b || e.target === ov) { ov.hidden = true; res(b ? b.dataset.dlg : "cancel"); } }; });
}
function toastHtml(html) { toast(""); $("toastText").innerHTML = html; }
$("toast").addEventListener("click", e => { const a = e.target.closest("[data-no]"); if (a) { e.preventDefault(); openInv(a.dataset.no); } });
// 点空白处（不在行上）或按 Esc：取消选中，信息栏收起（同日记账页）
function lsClear() { if (!lsPicked.size) return; lsPicked.clear(); lsCursor = -1; lsPaint(); }
$("listFrame").addEventListener("mousedown", e => {
  if (e.target.closest("#g3 tbody, #g3 thead, #fb3, .menu, .chipwrap, .page-head, .ltools, .qv, .subnav, .app-bar, .gridfoot, .jcalendar, .fpane, .fpbar")) return;
  lsClear();
});
document.addEventListener("keydown", e => { if (e.key === "Escape" && lsPicked.size && !document.querySelector(".chipwrap .menu, .overlay:not([hidden])")) lsClear(); });
addEventListener("resize", () => { if (lsTable) { lsPaint(); fitChips(); } });
// ---- 筛选窗格（js/filter-pane.js）的接口：它只通过这里读写清单的筛选状态 ----
if (typeof FP !== "undefined") FP.init({
  key: LIST.key, frame: $("listFrame"), tools: $("listFrame").querySelector(".ltools"), body: $("listFrame").querySelector(".pagebody"), gridEl: $("g3"),
  fields: () => [...P().cols, ...(LIST.fields || [])], rows: () => P().rows, chips: CHIPS, st: () => P().stFilter || {}, flow: LIST.flow,
  get: k => k === "period" ? (LS.period === "全部" ? null : LS.period === "custom" ? { from: LS.from, to: LS.to } : PERIOD_RANGE[LS.period]) : LS[k],
  set: (k, v) => { if (k === "period") Object.assign(LS, v ? { period: "custom", from: v.from, to: v.to } : { period: "全部", from: "", to: "" }); else LS[k] = v || []; },
  refresh: () => { lsRender(); fitChips(); },
});
// TanStack Table core 是 ES 模块：加载好再开第一页
import(TANSTACK).then(m => { TC = m;
  lsOpenPage((() => { const first = Object.keys(PAGES)[0], side = new URLSearchParams(location.search).get("side"); if (side in PAGES) return side; try { const v = localStorage.getItem(SIDE_KEY); return v in PAGES ? v : first; } catch (_) { return first; } })());
  window.dispatchEvent(new Event("list-ready"));
}).catch(() => { $("g3").innerHTML = '<div class="empty-state"><b>表格组件没加载上</b><div class="xs">需要联网（cdn.jsdelivr.net）</div></div>'; });

paintIcons();
