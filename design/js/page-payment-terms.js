// 付款条件（BC 页面 4 Payment Terms）：能改的设置表 —— Jspreadsheet 的 Excel 模式。
// 直接打字就改；Enter 往下、Tab 往右；最后一行按 Enter 加一行；行号左边的垃圾桶点两次删除；必填没填 2px 红下划线；问题列在底栏；每行改完自动保存（底栏一句“已保存”）。
(() => {   // 自己的作用域：不和 js/grid.js 的全局名字（blank、used、disarm…）撞
const PT_COLS = [   // [键, 标题, 宽度, 类型]
  ["code", "代码 *", 110, "text"], ["due", "到期日计算公式", 130, "text"], ["disc", "付款折扣日期计算公式", 160, "text"],
  ["pct", "折扣 %", 80, "numeric"], ["crMemo", "计算贷项通知单的付款折扣", 180, "checkbox"], ["desc", "说明", 240, "text"],
];
const PT_ROWS = [   // 样张：和客户、发票上用的付款条件代码一致
  ["立即付款", "0D", "", "", false, "收到发票当天付款"],
  ["15 天", "15D", "", "", false, "15 天内付款"],
  ["30 天", "30D", "", "", false, "30 天内付款"],
  ["60 天", "60D", "", "", false, "60 天内付款"],
  ["1M(8D)", "1M", "8D", 2, true, "1 个月内付款；8 天内付款折扣 2%"],
  ["当月底", "CM", "", "", false, "当月月底前付款"],
];
const X = Object.fromEntries(PT_COLS.map((c, i) => [c[0], i]));
const NAME = Object.fromEntries(PT_COLS.map((c, i) => [i, c[1].replace(" *", "")]));
// BC 日期公式：30D、2W、1M、CM、CM+10D、-1Y、D10、WD4 …（字母 C D W M Q Y，大小写都行）
const FORMULA = /^-?(?:\d{1,4}[DWMQY]|C[DWMQY]|W?D\d{1,2}|[MQY]\d{1,2})(?:[+-](?:\d{1,4}[DWMQY]|C[DWMQY]))*$/i;
const blank = v => v === null || v === undefined || String(v).trim() === "";
const used = r => r && [X.code, X.due, X.disc, X.pct, X.desc].some(x => !blank(r[x]));
function problem(data, y, x) {
  const r = data[y]; if (!used(r)) return null; const v = r[x];
  if (x === X.code) { if (blank(v)) return { kind: "miss", text: "代码必填" }; if (data.some((o, i) => i !== y && String(o[X.code]).trim().toUpperCase() === String(v).trim().toUpperCase())) return { kind: "bad", text: `代码“${v}”重复了` }; }
  if ((x === X.due || x === X.disc) && !blank(v) && !FORMULA.test(String(v).trim().replace(/\s/g, ""))) return { kind: "bad", text: `“${v}”不是日期公式（例：30D、1M、CM、CM+10D）` };
  if (x === X.pct && !blank(v)) { const n = parseNum(v); if (n === null || n < 0 || n > 100) return { kind: "bad", text: "折扣 % 要在 0 到 100 之间" }; }
  if (x === X.disc && blank(v) && !blank(r[X.pct]) && parseNum(r[X.pct])) return { kind: "miss", text: "有折扣 % 时要写付款折扣日期计算公式" };
  return null;
}
const el = $("ptGrid"), foot = $("ptFoot");
let ws = null, armed = -1, msg = "", saved = JSON.stringify(PT_ROWS);
const td = (x, y) => ws.records[y]?.[x]?.element;
function problems() { const d = ws.getData(), out = []; d.forEach((r, y) => [X.code, X.due, X.disc, X.pct].forEach(x => { const p = problem(d, y, x); if (p) out.push({ x, y, ...p }); })); return out; }
function renderFoot() {
  const d = ws.getData(), n = d.filter(used).length, ps = problems();
  foot.innerHTML = `<span>共 <b>${n}</b> 个付款条件</span><span class="msg">${msg}</span><span class="grow"></span>`
    + issuesHtml(ps.map(p => ({ x: p.x, y: p.y, text: `第 ${p.y + 1} 行 · ${NAME[p.x]}${p.kind === "miss" ? "必填" : "不对"}` })), "ptGrid");
}
function decorate() {
  const d = ws.getData();
  d.forEach((r, y) => {
    const tr = td(0, y)?.parentElement; if (!tr) return; let bad = 0;
    [X.code, X.due, X.disc, X.pct].forEach(x => { const p = problem(d, y, x), c = td(x, y); c.classList.toggle("miss", p?.kind === "miss"); c.classList.toggle("bad", p?.kind === "bad"); c.title = p ? `${NAME[x]}：${p.text}` : ""; if (p) bad++; });
    tr.classList.toggle("err", bad > 0); tr.classList.toggle("blank", !used(r));
  });
  renderFoot();
}
// 每行自动保存：这一行没有问题、内容变了就存（样张只记在页面里），底栏一句“已保存”
function autosave(y) {
  const d = ws.getData(); if (!used(d[y])) return;
  if ([X.code, X.due, X.disc, X.pct].some(x => problem(d, y, x))) { msg = ""; return; }
  const now = JSON.stringify(d.filter(used)); if (now === saved) return;
  saved = now; msg = `${icon("ok")}已保存 · ${d[y][X.code]}`;
}
ws = jspreadsheet(el, {
  worksheets: [{ data: PT_ROWS.map(r => [...r]), columns: PT_COLS.map(([, title, width, type]) => ({ title, width, type, ...(type === "numeric" ? { align: "right" } : {}) })),
    minDimensions: [PT_COLS.length, PT_ROWS.length], tableOverflow: false, allowInsertColumn: false, allowManualInsertColumn: false, allowDeleteColumn: false,
    allowRenameColumn: false, columnSorting: false, allowComments: false, defaultColAlign: "left" }],
  toolbar: false,
  contextMenu: (inst, x, y) => [{ title: "复制", shortcut: "Ctrl+C", onclick: () => ws.copy() }, { type: "line" }, { title: "撤销", shortcut: "Ctrl+Z", onclick: () => ws.undo() }, { title: "重做", shortcut: "Ctrl+Y", onclick: () => ws.redo() }],
  onbeforechange: (inst, cell, x, y, v) => { x = +x; if ((x === X.due || x === X.disc) && !blank(v)) return String(v).trim().toUpperCase().replace(/\s/g, ""); },
  onafterchanges: (inst, records) => setTimeout(() => { [...new Set((records || []).map(r => +r.y))].forEach(autosave); decorate(); }, 0),
  oninsertrow: () => setTimeout(decorate, 0), ondeleterow: () => setTimeout(decorate, 0),
  onundo: () => { msg = "已撤销"; setTimeout(decorate, 0); }, onredo: () => { msg = "已重做"; setTimeout(decorate, 0); },
})[0];
// 行号左边 20px：垃圾桶，点两次删除（同日记账）
const disarm = () => { if (armed < 0) return; td(0, armed)?.parentElement.classList.remove("armed"); armed = -1; };
el.addEventListener("mousedown", e => {
  const cell = e.target.closest("tbody td:first-child"); if (!cell) { disarm(); return; }
  const tr = cell.parentElement, y = +tr.dataset.y, r = cell.getBoundingClientRect();
  if (e.clientX - r.left > 20 || tr.classList.contains("blank")) { disarm(); return; }
  e.preventDefault(); e.stopPropagation();
  if (armed === y) { const code = ws.getData()[y][X.code]; disarm(); ws.deleteRow(y, 1); msg = `已删除 ${code || "第 " + (y + 1) + " 行"}（Ctrl+Z 撤销）`; saved = ""; return; }
  disarm(); armed = y; tr.classList.add("armed"); msg = `再点一次垃圾桶，删除第 ${y + 1} 行`; renderFoot();
}, true);
// 最后一行按 Enter：加一行
document.addEventListener("keydown", e => {
  if (jspreadsheet.current !== ws || e.key !== "Enter" || e.shiftKey) return;
  const d = ws.getData(), last = d.length - 1, s = ws.getSelected(true)?.[0]; if (!s || s.y !== last) return;
  setTimeout(() => {   // 只在最后一行有内容时加一行（表格自己也可能加了一行，就不重复加；最后一行是空的就不加）
    const now = ws.getData(), grew = now.length > d.length;
    if (!used(now[last])) { if (grew) ws.deleteRow(now.length - 1, 1); return; }
    if (!grew) ws.insertRow(1);
    ws.updateSelectionFromCoords(X.code, last + 1, X.code, last + 1); msg = `加了第 ${last + 2} 行`; renderFoot(); }, 0);
}, true);
// 底栏的问题：点一条跳到那一格（先于 grid.js 的处理）
document.addEventListener("click", e => {
  const j = e.target.closest('[data-jump][data-grid="ptGrid"]'); if (!j) return; e.stopImmediatePropagation();
  const [x, y] = j.dataset.jump.split(",").map(Number); jspreadsheet.current = ws; ws.updateSelectionFromCoords(x, y, x, y); td(x, y).scrollIntoView({ block: "center" });
}, true);
$("ptActs").addEventListener("click", e => {
  const b = e.target.closest("[data-pt]"); if (!b) return;
  if (b.dataset.pt === "new") { const n = ws.getData().length; ws.insertRow(1); jspreadsheet.current = ws; ws.updateSelectionFromCoords(X.code, n, X.code, n); msg = "新的一行：先写代码"; renderFoot(); }
  else toast(`${b.textContent.trim()}（样张不做事）`);
});
document.querySelectorAll("[data-subtoggle]").forEach(b => b.onclick = () => b.closest(".subnav").classList.toggle("closed"));
decorate();
paintIcons();
})();
