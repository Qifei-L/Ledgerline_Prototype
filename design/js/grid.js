// 表格（Jspreadsheet）：编辑器、检查、行号垃圾桶、问题条、键盘；基础页和日记账页共用
const typed = e => e && e.type === "keydown" && e.key && e.key.length === 1 && !e.ctrlKey && !e.metaKey;
const CAL_TEXT = { months: ["1月","2月","3月","4月","5月","6月","7月","8月","9月","10月","11月","12月"], weekdays: ["日","一","二","三","四","五","六"], textDone: "完成", textReset: "清空", textUpdate: "确定" };
// 日期格：我们的输入框 + jsuites 日历（和“输入”里的同一个）
const DateEditor = {
  createCell(cell, v) { cell.textContent = v ?? ""; },
  updateCell(cell, v) { cell.textContent = v ?? ""; },
  openEditor(cell, v, x, y, inst, col, e) {
    const t = typed(e);
    cell.classList.add("editor");
    cell.innerHTML = `<div class="ed-wrap"><input class="ed" autocomplete="off">${icon("cal")}</div>`;
    const inp = cell.querySelector("input"); inp.value = t ? "" : (v ?? ""); inp.focus(); cell._at = Date.now();
    cell._cal = jSuites.calendar(inp, { format: "YYYY-MM-DD", readonly: false, ...CAL_TEXT,
      onchange: (el, val) => { if (Date.now() - cell._at < 400) return; inp.value = String(val || "").slice(0, 10); setTimeout(() => { if (inst.edition && inst.edition[0] === cell) inst.closeEditor(cell, true); }, 0); } });
    if (!t) cell._cal.open();
  },
  closeEditor(cell, save) { const v = cell.querySelector("input")?.value ?? ""; try { cell._cal?.close(true, false); } catch (_) {} document.querySelectorAll(".jcalendar.jcalendar-focus").forEach(c => c.classList.remove("jcalendar-focus")); return save ? v.trim() : undefined; },
};
// 账户格：打开带分类的选择器
const AccEditor = {
  createCell(cell, v) { cell.textContent = accLabel(v); },
  updateCell(cell, v) { cell.textContent = accLabel(v); },
  openEditor(cell, v, x, y, inst) {
    cell.classList.add("editor"); cell._val = undefined;
    cell.innerHTML = `<div class="ed-wrap"><input class="ed" readonly tabindex="-1">${icon("updown")}</div>`;
    cell.querySelector("input").value = accLabel(v);
    openPicker(cell, { grid: { cell, inst }, tab: accOf(v)?.tab });
  },
  closeEditor(cell, save, x, y, inst) { closePicker(); return save ? (cell._val !== undefined ? cell._val : inst.options.data[y][x]) : undefined; },
};

const C = { st: 0, date: 1, no: 2, acc: 3, amt: 4, apply: 5, ext: 6, memo: 7, posted: 8 };
const REQ = { [C.date]: "过账日期", [C.acc]: "账户", [C.amt]: "收款金额" };
const NAMES = { [C.date]: "过账日期", [C.acc]: "账户", [C.amt]: "收款金额", [C.apply]: "核销", [C.ext]: "外部单据编号", [C.memo]: "描述" };
const USER = [C.date, C.acc, C.amt, C.apply, C.ext, C.memo];
const columns = w => [
  { title: "状态", type: "text", width: w[0], readOnly: true },
  { title: "过账日期 *", type: DateEditor, width: w[1] },
  { title: "单据编号", type: "text", width: w[2], readOnly: true },
  { title: "账户 *", type: AccEditor, width: w[3] },
  { title: "收款金额 *", type: "numeric", width: w[4], mask: "#,##0.00", decimal: ".", align: "right" },
  { title: "核销", type: "text", width: w[5] },
  { title: "外部单据编号", type: "text", width: w[6] },
  { title: "描述", type: "text", width: w[7] },
  { title: "posted", type: "hidden" },
];
jspreadsheet.setDictionary({ "No records found": "没有找到", "Search": "搜索", "Done": "完成", "Reset": "清空", "Update": "确定" });

const blank = v => v === null || v === undefined || String(v).trim() === "";
const used = r => !!r && USER.some(x => !blank(r[x]));
const validDate = s => { const m = String(s).match(/^(\d{4})-(\d{2})-(\d{2})$/); if (!m) return false; const d = new Date(+m[1], +m[2] - 1, +m[3]); return d.getMonth() === +m[2] - 1 && d.getDate() === +m[3]; };
// 核销格存 "发票号:金额;发票号:金额"，金额空 = 收款里还剩多少就核多少
function apps(r) {
  const pay = parseNum(r[C.amt]) ?? 0;
  const list = String(r[C.apply] ?? "").split(";").map(s => s.trim()).filter(Boolean).map(s => { const [inv, a] = s.split(":"); return { inv: inv.trim(), amt: blank(a) ? null : parseNum(a) }; });
  let left = Math.max(0, pay - list.reduce((s, a) => s + (a.amt ?? 0), 0));
  return list.map(a => { if (a.amt === null) { a.amt = left; left = 0; } return a; });
}
const appsTotal = r => apps(r).reduce((s, a) => s + a.amt, 0);
function cellProblem(r, x) {
  if (!used(r) || r[C.posted]) return null;
  const v = r[x];
  if (REQ[x] && blank(v)) return { kind: "miss", text: REQ[x] + "必填" };
  if (blank(v)) return null;
  if (x === C.date && !validDate(v)) return { kind: "bad", text: "日期不对，应该像 2026-11-03" };
  if (x === C.acc && !accOf(v)) return { kind: "bad", text: `找不到“${v}”，请从选择器里选` };
  if (x === C.amt && parseNum(v) === null) return { kind: "bad", text: "金额不是数字" };
  if (x === C.apply) { const amt = parseNum(r[C.amt]), a = appsTotal(r); if (amt !== null && a > amt + 1e-9) return { kind: "bad", text: `核销 ${fmt(a)} 超出收款 ${fmt(amt)}` }; }
  return null;
}
const GRIDS = [];
const gridOf = ws => GRIDS.find(g => g.ws === ws);

function makeGrid({ el, foot, rows, widths, seq, onRow }) {
  const g = { el, foot, ws: null, busy: false, sel: null, armed: -1, seq, msg: "", onRow };
  const td = (x, y) => g.ws.records[y]?.[x]?.element;
  g.td = td;
  g.problems = () => { const out = []; g.ws.getData().forEach((r, y) => [C.date, C.acc, C.amt, C.apply].forEach(x => { const p = cellProblem(r, x); if (p) out.push({ x, y, ...p }); })); return out; };
  g.setMsg = m => { g.msg = m; g.renderFoot(); };
  g.renderFoot = () => {
    const data = g.ws.getData(); let sum = 0, n = 0;
    data.forEach(r => { if (!used(r)) return; n++; const a = parseNum(r[C.amt]); if (a !== null) sum += a; });
    let stats = "";
    const s = g.sel;
    if (s && !(s[0] === s[2] && s[1] === s[3])) {
      let cnt = 0, tot = 0, k = 0;
      for (let y = s[1]; y <= s[3]; y++) for (let x = s[0]; x <= Math.min(s[2], C.memo); x++) {
        const v = data[y]?.[x]; if (!blank(v)) cnt++;
        if (x === C.amt) { const num = parseNum(v); if (num !== null) { tot += num; k++; } }
      }
      stats = k ? `选中：计数<b>${cnt}</b>求和<b>${fmt(tot)}</b>` : `选中：计数<b>${cnt}</b>`;
    }
    const ps = g.problems();
    const issues = issuesHtml(ps.map(p => ({ x: p.x, y: p.y, text: `第 ${p.y + 1} 行 · ${NAMES[p.x]}${p.kind === "miss" ? "必填" : "不对"}` })), el.id);
    foot.innerHTML = `<span>合计<b>${n}</b> 张</span><span>收款合计<b>${fmt(sum)}</b> USD</span><span class="stats">${stats}</span><span class="msg">${g.msg}</span><span class="grow"></span>${issues}`;
  };
  g.decorate = () => {
    if (!g.ws || g.busy) return; g.busy = true;
    const data = g.ws.getData();
    data.forEach((r, y) => {
      const tr = td(0, y)?.parentElement; if (!tr) return;
      const u = used(r), posted = !!r[C.posted];
      if (u && blank(r[C.no])) { r[C.no] = "RC-" + g.seq++; g.ws.options.data[y][C.no] = r[C.no]; }
      let bad = 0;
      [C.date, C.acc, C.amt, C.apply].forEach(x => { const p = cellProblem(r, x), c = td(x, y); c.classList.toggle("miss", p?.kind === "miss"); c.classList.toggle("bad", p?.kind === "bad"); c.title = p ? `${NAMES[x]}：${p.text}` : ""; if (p) bad++; });
      tr.classList.toggle("posted", posted); tr.classList.toggle("err", bad > 0); tr.classList.toggle("blank", !u);
      td(C.st, y).innerHTML = !u ? "" : posted ? '<span class="badge posted">已过账</span>' : bad ? `<span class="rs bad">${bad} 个问题</span>` : '<span class="badge draft">草稿</span>';
      td(C.no, y).innerHTML = u ? `<a class="doclink">${r[C.no]}</a>` : "";
      td(C.st, y).classList.add("ro"); td(C.no, y).classList.add("ro");
      if (!(g.ws.edition && g.ws.edition[0] === td(C.apply, y))) {
        const list = apps(r);
        td(C.apply, y).innerHTML = !u ? "" : list.length ? `<button class="applylink" tabindex="-1">${list.length} 张 · ${fmt(appsTotal(r))}</button>` : `<button class="applylink empty" tabindex="-1">选择发票…</button>`;
      }
      if (posted) USER.forEach(x => { if (!g.ws.isReadOnly(x, y)) g.ws.setReadOnly(td(x, y), true); });
    });
    g.busy = false; g.renderFoot(); showTip(g); g.onRow?.(g);
  };
  const sheets = jspreadsheet(el, {
    worksheets: [{ data: rows, columns: columns(widths), minDimensions: [9, rows.length], tableOverflow: false,
      allowInsertColumn: false, allowManualInsertColumn: false, allowDeleteColumn: false, allowRenameColumn: false, columnSorting: false, allowComments: false, defaultColAlign: "left" }],
    toolbar: false,
    contextMenu: (inst, x, y) => {
      const ws = g.ws;
      return [
        { title: "复制", shortcut: "Ctrl+C", onclick: () => ws.copy() },
        { title: "粘贴", shortcut: "Ctrl+V", onclick: async () => { try { const t = await navigator.clipboard.readText(); const s = ws.getSelected(true); ws.paste(s?.[0]?.x ?? x, s?.[0]?.y ?? y, t); } catch (_) { toast("浏览器不让读剪贴板，请用 Ctrl+V", true); } } },
        { type: "line" },
        { title: "撤销", shortcut: "Ctrl+Z", onclick: () => ws.undo() },
        { title: "重做", shortcut: "Ctrl+Y", onclick: () => ws.redo() },
        { type: "line" },
        { title: "清空所选格子", shortcut: "Delete", onclick: () => { const s = g.sel; if (!s) return; const ch = []; for (let yy = s[1]; yy <= s[3]; yy++) for (let xx = s[0]; xx <= s[2]; xx++) if (USER.includes(xx) && !ws.isReadOnly(xx, yy)) ch.push({ x: xx, y: yy, value: "" }); if (ch.length) ws.setValue(ch); } },
      ];
    },
    onbeforechange: (inst, cell, x, y, v) => {
      x = +x; if (g.busy || blank(v)) return;
      if (x === C.date) { const m = String(v).trim().match(/^(?:(\d{4})[-\/.])?(\d{1,2})[-\/.](\d{1,2})$/); if (m) return `${m[1] || 2026}-${m[2].padStart(2, "0")}-${m[3].padStart(2, "0")}`; }
      if (x === C.acc && !accOf(v)) { const q = String(v).toLowerCase(), hit = ACC_ALL.filter(a => (a.id + " " + a.name).toLowerCase().includes(q)); if (hit.length === 1) return hit[0].id; }
    },
    onafterchanges: () => setTimeout(g.decorate, 0),
    oneditionstart: () => { $("ctip").hidden = true; },
    oneditionend: () => setTimeout(g.decorate, 0),
    onselection: (inst, x1, y1, x2, y2) => { g.sel = [+x1, +y1, +x2, +y2]; markCur(g); disarm(g); showTip(g); g.renderFoot(); g.onRow?.(g); },
    oninsertrow: () => setTimeout(g.decorate, 0),
    ondeleterow: () => setTimeout(g.decorate, 0),
    onundo: () => { g.setMsg("已撤销"); setTimeout(g.decorate, 0); },
    onredo: () => { g.setMsg("已重做"); setTimeout(g.decorate, 0); },
  });
  g.ws = sheets[0];
  GRIDS.push(g);
  // 行号左边 20px：垃圾桶，点两次删除
  el.addEventListener("mousedown", e => {
    const cell = e.target.closest("tbody td:first-child"); if (!cell) { disarm(g); return; }
    const tr = cell.parentElement, y = +tr.dataset.y, r = cell.getBoundingClientRect();
    if (e.clientX - r.left > 20 || tr.classList.contains("posted") || tr.classList.contains("blank")) { disarm(g); return; }
    e.preventDefault(); e.stopPropagation();
    if (g.armed === y) { disarm(g); g.ws.deleteRow(y, 1); g.setMsg(`第 ${y + 1} 行已删除（Ctrl+Z 撤销）`); return; }
    disarm(g); g.armed = y; tr.classList.add("armed"); g.setMsg(`再点一次垃圾桶，删除第 ${y + 1} 行`);
  }, true);
  el.addEventListener("mousedown", () => el.classList.remove("inactive"));
  el.addEventListener("click", e => { if (e.target.closest(".applylink")) openApply(); });
  el.addEventListener("dblclick", e => { const c = e.target.closest("td[data-x]"); if (c && +c.dataset.x === C.apply) { e.stopPropagation(); e.preventDefault(); } }, true);
  g.decorate();
  return g;
}
// 焦点格所在的行、列：行浅灰底，行号和列头字更深
// 选区的种类：单格、整行（点行号）、整列（点列头）、拖选范围；每种只有一种框
function markCur(g) {
  g.el.querySelectorAll(".act-row, .num-on, .hd-on").forEach(e => e.classList.remove("act-row", "num-on", "hd-on"));
  g.el.classList.remove("inactive", "single", "sel-row", "sel-col", "sel-range");
  const s = g.sel; if (!s) return;
  const x1 = Math.min(s[0], s[2]), x2 = Math.max(s[0], s[2]), y1 = Math.min(s[1], s[3]), y2 = Math.max(s[1], s[3]);
  const rows = g.ws.getData().length;
  const kind = x1 === 0 && x2 >= C.memo && x1 !== x2 ? "sel-row" : y1 === 0 && y2 >= rows - 1 && y1 !== y2 ? "sel-col" : x1 === x2 && y1 === y2 ? "single" : "sel-range";
  g.el.classList.add(kind);
  const tr = y => g.td(1, y)?.parentElement;
  tr(s[1])?.classList.add("act-row");
  if (kind !== "sel-col") for (let y = y1; y <= y2; y++) tr(y)?.classList.add("num-on");
  if (kind !== "sel-row") for (let x = x1; x <= Math.min(x2, C.memo); x++) g.ws.headers?.[x]?.classList.add("hd-on");
}
// "N 个问题"：最多列 3 条，多的放进“还有 N 条”的小列表
function issuesHtml(list, gridId) {
  if (!list.length) return `<span class="issues ok"><span class="cnt">${icon("ok")}没有问题</span></span>`;
  const it = p => `<button class="it" data-grid="${gridId}" data-jump="${p.x},${p.y}">${p.text}</button>`;
  return `<span class="issues"><span class="cnt">${icon("alert")}${list.length} 个问题</span>`
    + list.slice(0, 3).map(it).join('<span class="sep"> · </span>')
    + (list.length > 3 ? `<span class="sep"> · </span><span class="dd"><button class="more" data-more>还有 ${list.length - 3} 条</button><div class="menu" hidden>${list.map(it).join("")}</div></span>` : "")
    + `</span>`;
}
document.addEventListener("click", e => {
  const m = e.target.closest("[data-more]"); if (!m) return;
  e.stopPropagation(); const menu = m.nextElementSibling; const was = menu.hidden;
  document.querySelectorAll(".split .menu, .dd .menu").forEach(x => x.hidden = true); menu.hidden = !was;
}, true);
function disarm(g) { if (g.armed < 0) return; g.td(0, g.armed)?.parentElement.classList.remove("armed"); g.armed = -1; }
function showTip(g) {
  const tip = $("ctip"), s = g.sel;
  if (!s || s[0] !== s[2] || s[1] !== s[3] || g.ws.edition || jspreadsheet.current !== g.ws) { if (!s || jspreadsheet.current === g.ws) tip.hidden = true; return; }
  const [x, y] = s, p = cellProblem(g.ws.getData()[y], x);
  if (!p) { tip.hidden = true; return; }
  const r = g.td(x, y).getBoundingClientRect();
  tip.innerHTML = `<b>第 ${y + 1} 行 · ${NAMES[x]}</b>：${p.text}`; tip.hidden = false;
  tip.style.left = (r.left + scrollX) + "px"; tip.style.top = (r.bottom + scrollY + 2) + "px";
}
function jump(g, x, y) {
  jspreadsheet.current = g.ws; g.ws.updateSelectionFromCoords(x, y, x, y);
  g.td(x, y).scrollIntoView({ block: "center", behavior: "smooth" }); setTimeout(() => showTip(g), 750);
}

// 键盘：核销格按 Enter 开弹窗；最后一行按 Enter 自动加一行
document.addEventListener("keydown", e => {
  const g = gridOf(jspreadsheet.current);
  if (!g || e.key !== "Enter" || e.shiftKey || !g.sel || !$("applyView").hidden || !$("pop").hidden) return;
  const data = g.ws.getData(), last = data.length - 1, [x, y] = g.sel;
  if (x === C.apply && !g.ws.edition && used(data[y]) && !data[y][C.posted]) { e.preventDefault(); e.stopImmediatePropagation(); openApply(); return; }
  if (y !== last) return;
  setTimeout(() => { if (!used(g.ws.getData()[last])) return; g.ws.insertRow(1); g.ws.updateSelectionFromCoords(C.date, last + 1, C.date, last + 1); g.setMsg(`最后一行按 Enter，加了第 ${last + 2} 行`); }, 0);
}, true);
addEventListener("scroll", () => { $("ctip").hidden = true; }, { passive: true });
document.addEventListener("mousedown", e => {
  if (e.target.closest(".jss_container, .pop, .jcalendar, .jcontextmenu, .overlay, .ctip")) return;
  const g = gridOf(jspreadsheet.current); if (!g) return;
  if (g.ws.edition) g.ws.closeEditor(g.ws.edition[0], true);
  jspreadsheet.current = null; g.el.classList.add("inactive"); $("ctip").hidden = true;
}, true);
document.addEventListener("mouseover", e => {
  const on = e.target.closest?.("td.highlight-selected, .jss_corner");
  document.querySelectorAll(".lgrid.hovsel").forEach(l => { if (!on || !l.contains(on)) l.classList.remove("hovsel"); });
  if (on) on.closest(".lgrid")?.classList.add("hovsel");
}, true);
document.addEventListener("click", e => {
  const j = e.target.closest("[data-jump]"); if (!j) return;
  const g = GRIDS.find(k => k.el.id === (j.dataset.grid || "g1")); const [x, y] = j.dataset.jump.split(",").map(Number); jump(g, x, y);
});
document.querySelectorAll("[data-undo]").forEach(b => b.onclick = () => GRIDS.find(k => k.el.id === b.dataset.undo).ws.undo());
document.querySelectorAll("[data-redo]").forEach(b => b.onclick = () => GRIDS.find(k => k.el.id === b.dataset.redo).ws.redo());

