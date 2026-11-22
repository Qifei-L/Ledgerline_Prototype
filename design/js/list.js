// 列表引擎：只读的 Jspreadsheet 清单（开关、快捷筛选、列设置、排序、行号选中、信息栏、底栏合计）。
// 每个列表页先放一个 LIST 配置（例：js/list-invoices.js、js/list-ledger.js），再加载这个文件。
const PLACES = { USD: 2, KHR: 0, THB: 2 };
const PAGES = LIST.pages;
const ACT_TEXT = { print: "打印", export: "导出到 Excel", entries: "查找分录", email: "发邮件", ...(LIST.actText || {}) };
const moreHtml = items => `<span class="dd"><button class="btn outline icon" data-more-acts aria-label="更多"><i data-i="more"></i></button><div class="menu" hidden>${items.map(([a, t, red]) => `<button data-ls="${a}" class="${red ? "dangerous" : ""}">${t}</button>`).join("")}</div></span>`;
let lsPage = "draft", LS, lsOrder, lsHidden, lsPicked = new Set(), lsAnchor = null, lsWs = null, lsRows = [], lsFromRowNum = false;
const P = () => PAGES[lsPage], lcol = k => P().cols.find(c => c.k === k), lidx = k => lsOrder.indexOf(k);
const money = (n, cur) => fmt(n, PLACES[cur] ?? 2);
const PERIODS = { 全部: () => true, 本月: i => i.date.startsWith("2026-11"), 上月: i => i.date.startsWith("2026-10"), 今年: i => i.date.startsWith("2026"),
  custom: i => (!LS.from || i.date >= LS.from) && (!LS.to || i.date <= LS.to) };
const PERIOD_RANGE = { 本月: { from: "2026-11-01", to: "2026-11-30" }, 上月: { from: "2026-10-01", to: "2026-10-31" }, 今年: { from: "2026-01-01", to: "2026-12-31" } };   // 给筛选窗格显示快捷日期
const FKEYS = LIST.chips.map(c => c[0]).filter(k => k !== "period" && k !== "st");   // 多选筛选（客户、币种、单据类型…）
function lsReset() { LS = { q: LS?.q ?? "", period: LS?.period ?? "全部", from: LS?.from ?? "", to: LS?.to ?? "", ...Object.fromEntries(FKEYS.map(k => [k, LS?.[k] ?? LIST.preset?.[k] ?? []])), st: [], sortK: null, sortDir: 1 };
  lsOrder = P().cols.map(c => c.k); lsHidden = new Set(P().cols.filter(c => c.hide).map(c => c.k)); lsPicked = new Set(); lsAnchor = null; }
// 共同的筛选（日期、客户、币种、搜索）；状态只对当前这一边
function lsBase(page = lsPage) {
  // 同一个筛选里是“或”，不同筛选之间是“且”
  const q = LS.q.trim().toLowerCase(), stf = page === lsPage ? LS.st.map(v => PAGES[page].stFilter[v][1]) : [];
  return PAGES[page].rows.filter(i => PERIODS[LS.period](i) && FKEYS.every(k => !LS[k].length || LS[k].includes(i[k])) && (!stf.length || stf.some(f => f(i)))
    && (!q || (LIST.searchKeys || ["no", "cust", "ref", "src"]).map(k => i[k]).join(" ").toLowerCase().includes(q))
    && (typeof FP === "undefined" || FP.match(i)));   // 筛选窗格里的表达式（js/filter-pane.js）
}
function lsList() {
  const list = lsBase(), k = LS.sortK, num = k && lcol(k).num;
  const cmp = (a, b) => (a > b ? 1 : a < b ? -1 : 0);
  if (k) list.sort((a, b) => (num ? cmp(a.cur, b.cur) || cmp(a[k], b[k]) : cmp(a[k], b[k])) * LS.sortDir);   // 金额：先币种，再金额
  return list;
}
function lsBuild() {
  if (lsWs) { try { jspreadsheet.destroy($("g3")); } catch (_) {} $("g3").innerHTML = ""; }
  lsWs = jspreadsheet($("g3"), {
    worksheets: [{ data: [lsOrder.map(() => "")], columns: lsOrder.map(k => ({ title: lcol(k).title, width: lcol(k).width, type: lcol(k).num ? "numeric" : "text", align: lcol(k).num ? "right" : "left" })),
      editable: false, columnDrag: true, columnSorting: false, allowInsertRow: false, allowManualInsertRow: false, allowDeleteRow: false, allowInsertColumn: false,
      allowManualInsertColumn: false, allowDeleteColumn: false, allowRenameColumn: false, allowComments: false, defaultColAlign: "left" }],
    toolbar: false,
    contextMenu: (inst, x, y) => [{ title: "复制", shortcut: "Ctrl+C", onclick: () => inst.copy() }, { title: "打开单据", onclick: () => y !== null && openInv(lsRows[y]?.no) },
      ...(typeof FP !== "undefined" && x !== null ? [{ type: "line" }, { title: "筛选此列…", shortcut: "Shift+Alt+F3", onclick: () => FP.focus(lsOrder[+x]) },
        ...(y !== null ? [{ title: "筛选到此值", shortcut: "Alt+F3", onclick: () => { const v = lsRows[+y]?.[lsOrder[+x]]; FP.focus(lsOrder[+x], v === "" || v === undefined ? "''" : /[&|()=]|\.\./.test(String(v)) ? `'${v}'` : String(v)); } }] : [])] : [])],
    onselection: (inst, x1, y1, x2, y2) => { if (lsFromRowNum) return; lsPicked = new Set(lsRows.slice(Math.min(+y1, +y2), Math.max(+y1, +y2) + 1).map(i => i.no)); lsAnchor = lsRows[+y1]?.no; lsPaint(); },
    onmovecolumn: (inst, from, to) => { lsOrder.splice(+to, 0, lsOrder.splice(+from, 1)[0]); setTimeout(() => { lsRender(); lsColMenuRefresh(); }, 0); },
  })[0];
  lsRender();
}
// 开关（如 未过账 | 已过账）：换数据和列，记住上次那一边；只有一页时不显示开关
const SIDE_KEY = LIST.sideKey || "ledgerline.list.side." + LIST.key;
function lsOpenPage(page) {
  lsPage = page; lsReset();
  try { localStorage.setItem(SIDE_KEY, page); } catch (_) {}
  $("lsActs").innerHTML = P().acts + moreHtml(P().more); paintIcons($("lsActs"));
  $("lsColMenu").hidden = true; lsBuild();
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
  if (!empty) {
    lsWs.setData(lsRows.map(i => lsOrder.map(k => i[k] ?? "")));
    lsOrder.forEach((k, x) => lsHidden.has(k) ? lsWs.hideColumn(x) : lsWs.showColumn(x));
    lsWs.headers.forEach((h, x) => { h.classList.toggle("sort-asc", lsOrder[x] === LS.sortK && LS.sortDir > 0); h.classList.toggle("sort-desc", lsOrder[x] === LS.sortK && LS.sortDir < 0); });
    lsRows.forEach((i, y) => {
      const td = k => lsWs.records[y]?.[lidx(k)]?.element; if (!td("no")) return;
      if (td("st")) td("st").innerHTML = `<span class="badge ${P().st[i.st][0]}">${P().st[i.st][1]}</span>`;
      td("no").innerHTML = `<a class="doclink" data-no="${i.no}">${i.no}</a>`;
      P().cols.filter(c => c.num).forEach(c => { if (td(c.k)) td(c.k).textContent = money(i[c.k], c.cur || i.cur); });
      LIST.cell?.(i, td);
    });
  }
  lsPaint();
  if (typeof FP !== "undefined") FP.paint();
}
function sums(list, k) { const m = {}, fc = P().cols.find(c => c.k === k)?.cur; list.filter(LIST.inSum || (() => true)).forEach(i => { const c = fc || i.cur; m[c] = (m[c] || 0) + i[k]; }); return ["USD", "KHR", "THB"].filter(c => c in m).map(c => `${c} <b>${money(m[c], c)}</b>`).join(" · "); }
function lsPaint() {
  lsRows.forEach((i, y) => { const tr = lsWs.records[y]?.[0]?.element.parentElement; if (tr) tr.classList.toggle("picked", lsPicked.has(i.no)); });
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
  else if (act === "unpick") { lsPicked.clear(); lsWs.resetSelection(); lsPaint(); }
  else if (LIST.onAct && LIST.onAct(act, lsRows.filter(i => lsPicked.has(i.no)))) {}
  else toast(`${ACT_TEXT[act] || act}${n ? `：选中的 ${n} 张` : ""}（样张不做事）`);
});
// 点列头排序（拖动、拉宽不算）；点行号选中（Shift 连选、Ctrl 加选）
let lsDown = null;
$("g3").addEventListener("mousedown", e => {
  const h = e.target.closest("thead td[data-x]");
  if (h) { const r = h.getBoundingClientRect(); lsDown = { x: e.clientX, y: e.clientY, edge: r.right - e.clientX < 8 }; return; }
  const rn = e.target.closest("tbody td:first-child"); if (!rn) return;
  e.preventDefault(); e.stopPropagation();
  const y = +rn.parentElement.dataset.y, no = lsRows[y]?.no; if (!no) return;
  if (e.ctrlKey || e.metaKey) { lsPicked.has(no) ? lsPicked.delete(no) : lsPicked.add(no); lsAnchor = no; }
  else if (e.shiftKey && lsAnchor) { const a = lsRows.findIndex(i => i.no === lsAnchor); lsPicked = new Set(lsRows.slice(Math.min(a, y), Math.max(a, y) + 1).map(i => i.no)); }
  else { lsPicked = new Set([no]); lsAnchor = no; }
  lsFromRowNum = true; try { lsWs.resetSelection(); } finally { lsFromRowNum = false; }
  lsPaint();
}, true);
$("g3").addEventListener("click", e => {
  const h = e.target.closest("thead td[data-x]"); if (!h || !lsDown) return;
  const moved = Math.abs(e.clientX - lsDown.x) + Math.abs(e.clientY - lsDown.y) > 4, edge = lsDown.edge; lsDown = null;
  if (moved || edge) return;
  const k = lsOrder[+h.dataset.x]; LS.sortDir = LS.sortK === k ? -LS.sortDir : 1; LS.sortK = k;
  lsWs.resetSelection(); lsRender();
});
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
    onEnd: () => { const keys = [...$("cmShown").children].map(li => li.dataset.k); lsOrder = [...keys, ...lsOrder.filter(k => lsHidden.has(k))]; lsBuild(); lsColMenu(); } });
}
function lsColMenuRefresh() { if (!$("lsColMenu").hidden) lsColMenu(); }
$("lsColBtn").addEventListener("click", e => { e.stopPropagation(); lsColQ = ""; lsColMenu(); $("lsColMenu").hidden = !$("lsColMenu").hidden; if (!$("lsColMenu").hidden) $("cmQ")?.focus(); });
$("lsColMenu").addEventListener("click", e => {
  e.stopPropagation();
  if (e.target.closest("[data-col='reset']")) { lsOrder = P().cols.map(c => c.k); lsHidden = new Set(P().cols.filter(c => c.hide).map(c => c.k)); lsBuild(); lsColMenu(); }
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
document.querySelectorAll("[data-subtoggle]").forEach(b => b.onclick = () => { const sn = b.closest(".subnav"); sn.classList.toggle("closed"); delete sn.dataset.auto; if (lsWs) { lsPaint(); fitChips(); } });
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
function lsClear() { if (!lsPicked.size) return; lsPicked.clear(); try { lsWs.resetSelection(); } catch (_) {} lsPaint(); }
$("listFrame").addEventListener("mousedown", e => {
  if (e.target.closest("#g3 tbody, #g3 thead, #fb3, .menu, .chipwrap, .page-head, .ltools, .qv, .subnav, .app-bar, .gridfoot, .jcalendar, .jcontextmenu")) return;
  lsClear();
});
document.addEventListener("keydown", e => { if (e.key === "Escape" && lsPicked.size && (jspreadsheet.current === lsWs || !jspreadsheet.current) && !document.querySelector(".chipwrap .menu")) lsClear(); });
addEventListener("resize", () => { if (lsWs) { lsPaint(); fitChips(); } });
// ---- 筛选窗格（js/filter-pane.js）的接口：它只通过这里读写清单的筛选状态 ----
if (typeof FP !== "undefined") FP.init({
  key: LIST.key, frame: $("listFrame"), tools: $("listFrame").querySelector(".ltools"), body: $("listFrame").querySelector(".pagebody"), gridEl: $("g3"),
  fields: () => [...P().cols, ...(LIST.fields || [])], rows: () => P().rows, chips: CHIPS, st: () => P().stFilter || {}, flow: LIST.flow,
  get: k => k === "period" ? (LS.period === "全部" ? null : LS.period === "custom" ? { from: LS.from, to: LS.to } : PERIOD_RANGE[LS.period]) : LS[k],
  set: (k, v) => { if (k === "period") Object.assign(LS, v ? { period: "custom", from: v.from, to: v.to } : { period: "全部", from: "", to: "" }); else LS[k] = v || []; },
  refresh: () => { lsRender(); fitChips(); },
});
lsOpenPage((() => { const first = Object.keys(PAGES)[0]; try { const v = localStorage.getItem(SIDE_KEY); return v in PAGES ? v : first; } catch (_) { return first; } })());

paintIcons();
