// 物品费用（BC 页面 5800 Item Charges）：能改的清单（BC PageType = List，没有卡片）—— Jspreadsheet 的 Excel 模式，同 js/page-payment-terms.js。
// 页面 page-item-charges.html（网格 icGrid，底栏 icFoot，动作栏 icActs）。
// 直接打字就改；Enter 往下、Tab 往右；最后一行按 Enter 加一行；行号左边的垃圾桶点两次删除；必填没填 2px 红下划线；问题列在底栏；每行改完自动保存。
// 列 = BC 页面 5800 的全部列（没有 Visible = false 的）；“税组代码”只在美国版（SalesTax）出现，不放。
// 必填：编号（主键）；一般产品过账组（BC 过账物品费用行时 TestField）。增值税产品过账组空着时，单据行上会要求选。
(() => {
const IC_GEN = ["零售", "服务", "杂项"], IC_VAT = ["", "标准", "零税率"];   // 和 data/items.js 的 ITEM_OPT 一致
const IC_COLS = [   // [键, 标题, 宽度, 类型, 下拉选项]
  ["no", "编号 *", 120, "text"], ["desc", "描述", 240, "text"], ["genProd", "一般产品过账组 *", 130, "dropdown", IC_GEN],
  ["vatProd", "增值税产品过账组", 130, "dropdown", IC_VAT], ["searchDesc", "搜索描述", 200, "text"],
];
// 样张：编号照 BC 演示数据的写法（S- = 销售，P- = 采购）
const IC_ROWS = [
  ["S-FREIGHT", "运费（销售）", "杂项", "标准", "运费（销售）"],
  ["S-INSURANCE", "保险（销售）", "杂项", "标准", "保险（销售）"],
  ["S-RESTOCK", "重新入库费", "杂项", "标准", "重新入库费"],
  ["S-ALLOWANCE", "销售折让", "杂项", "标准", "销售折让"],
  ["P-FREIGHT", "运费（采购）", "杂项", "标准", "运费（采购）"],
  ["P-INSURANCE", "保险（采购）", "杂项", "标准", "保险（采购）"],
  ["P-ALLOWANCE", "采购折让", "杂项", "标准", "采购折让"],
];
const X = Object.fromEntries(IC_COLS.map((c, i) => [c[0], i]));
const NAME = Object.fromEntries(IC_COLS.map((c, i) => [i, c[1].replace(" *", "")]));
const blank = v => v === null || v === undefined || String(v).trim() === "";
const used = r => r && [X.no, X.desc, X.genProd, X.vatProd].some(x => !blank(r[x]));
const CHECK = [X.no, X.genProd];
function problem(data, y, x) {
  const r = data[y]; if (!used(r)) return null; const v = r[x];
  if (x === X.no) { if (blank(v)) return { kind: "miss", text: "编号必填" }; if (data.some((o, i) => i !== y && String(o[X.no]).trim().toUpperCase() === String(v).trim().toUpperCase())) return { kind: "bad", text: `编号“${v}”重复了` }; }
  if (x === X.genProd && blank(v)) return { kind: "miss", text: "一般产品过账组必填（过账时要用）" };
  return null;
}
const el = $("icGrid"), foot = $("icFoot");
let ws = null, armed = -1, msg = "", saved = JSON.stringify(IC_ROWS);
const td = (x, y) => ws.records[y]?.[x]?.element;
function problems() { const d = ws.getData(), out = []; d.forEach((r, y) => CHECK.forEach(x => { const p = problem(d, y, x); if (p) out.push({ x, y, ...p }); })); return out; }
function renderFoot() {
  const d = ws.getData(), n = d.filter(used).length, ps = problems();
  foot.innerHTML = `<span>共 <b>${n}</b> 个物品费用</span><span class="msg">${msg}</span><span class="grow"></span>`
    + issuesHtml(ps.map(p => ({ x: p.x, y: p.y, text: `第 ${p.y + 1} 行 · ${NAME[p.x]}${p.kind === "miss" ? "必填" : "不对"}` })), "icGrid");
}
function decorate() {
  const d = ws.getData();
  d.forEach((r, y) => {
    const tr = td(0, y)?.parentElement; if (!tr) return; let bad = 0;
    CHECK.forEach(x => { const p = problem(d, y, x), c = td(x, y); c.classList.toggle("miss", p?.kind === "miss"); c.classList.toggle("bad", p?.kind === "bad"); c.title = p ? `${NAME[x]}：${p.text}` : ""; if (p) bad++; });
    tr.classList.toggle("err", bad > 0); tr.classList.toggle("blank", !used(r));
  });
  renderFoot();
}
function autosave(y) {
  const d = ws.getData(); if (!used(d[y])) return;
  if (CHECK.some(x => problem(d, y, x))) { msg = ""; return; }
  const now = JSON.stringify(d.filter(used)); if (now === saved) return;
  saved = now; msg = `${icon("ok")}已保存 · ${d[y][X.no]}`;
}
let prevDesc = {};   // BC：描述改了，搜索描述原来等于旧描述（或空）就跟着改
ws = jspreadsheet(el, {
  worksheets: [{ data: IC_ROWS.map(r => [...r]), columns: IC_COLS.map(([, title, width, type, source]) => ({ title, width, type, ...(source ? { source, autocomplete: true } : {}) })),
    minDimensions: [IC_COLS.length, IC_ROWS.length], tableOverflow: false, allowInsertColumn: false, allowManualInsertColumn: false, allowDeleteColumn: false,
    allowRenameColumn: false, columnSorting: false, allowComments: false, defaultColAlign: "left" }],
  toolbar: false,
  contextMenu: () => [{ title: "复制", shortcut: "Ctrl+C", onclick: () => ws.copy() }, { type: "line" }, { title: "撤销", shortcut: "Ctrl+Z", onclick: () => ws.undo() }, { title: "重做", shortcut: "Ctrl+Y", onclick: () => ws.redo() }],
  onbeforechange: (inst, cell, x, y, v) => { x = +x; if (x === X.desc) prevDesc[y] = ws.getData()[y][X.desc]; if (x === X.no && !blank(v)) return String(v).trim().toUpperCase(); },   // BC：编号（Code）大写
  onchange: (inst, cell, x, y, v) => {
    x = +x; y = +y; if (x !== X.desc) return; const r = ws.getData()[y];
    if (blank(r[X.searchDesc]) || String(r[X.searchDesc]).toUpperCase() === String(prevDesc[y] ?? "").toUpperCase()) ws.setValueFromCoords(X.searchDesc, y, String(v).toUpperCase(), true);
  },
  onafterchanges: (inst, records) => setTimeout(() => { [...new Set((records || []).map(r => +r.y))].forEach(autosave); decorate(); }, 0),
  oninsertrow: () => setTimeout(decorate, 0), ondeleterow: () => setTimeout(decorate, 0),
  onundo: () => { msg = "已撤销"; setTimeout(decorate, 0); }, onredo: () => { msg = "已重做"; setTimeout(decorate, 0); },
})[0];
// 行号左边 20px：垃圾桶，点两次删除（同付款条件）。BC：物品费用已用在单据行或价值分录里时，删除前要提示（集成时接上）
const disarm = () => { if (armed < 0) return; td(0, armed)?.parentElement.classList.remove("armed"); armed = -1; };
el.addEventListener("mousedown", e => {
  const cell = e.target.closest("tbody td:first-child"); if (!cell) { disarm(); return; }
  const tr = cell.parentElement, y = +tr.dataset.y, r = cell.getBoundingClientRect();
  if (e.clientX - r.left > 20 || tr.classList.contains("blank")) { disarm(); return; }
  e.preventDefault(); e.stopPropagation();
  if (armed === y) { const no = ws.getData()[y][X.no]; disarm(); ws.deleteRow(y, 1); msg = `已删除 ${no || "第 " + (y + 1) + " 行"}（Ctrl+Z 撤销）`; saved = ""; return; }
  disarm(); armed = y; tr.classList.add("armed"); msg = `再点一次垃圾桶，删除第 ${y + 1} 行`; renderFoot();
}, true);
// 最后一行按 Enter：加一行
document.addEventListener("keydown", e => {
  if (jspreadsheet.current !== ws || e.key !== "Enter" || e.shiftKey) return;
  const d = ws.getData(), last = d.length - 1, s = ws.getSelected(true)?.[0]; if (!s || s.y !== last) return;
  setTimeout(() => {
    const now = ws.getData(), grew = now.length > d.length;
    if (!used(now[last])) { if (grew) ws.deleteRow(now.length - 1, 1); return; }
    if (!grew) ws.insertRow(1);
    ws.updateSelectionFromCoords(X.no, last + 1, X.no, last + 1); msg = `加了第 ${last + 2} 行`; renderFoot(); }, 0);
}, true);
document.addEventListener("click", e => {
  const j = e.target.closest('[data-jump][data-grid="icGrid"]'); if (!j) return; e.stopImmediatePropagation();
  const [x, y] = j.dataset.jump.split(",").map(Number); jspreadsheet.current = ws; ws.updateSelectionFromCoords(x, y, x, y); td(x, y).scrollIntoView({ block: "center" });
}, true);
// 动作栏（BC 页面 5800 的“物品费用”类，Promoted）：价值分录（Ctrl+F7，按这个物品费用筛选的价值分录）、维度（默认维度）。“新建”= 加一行
$("icActs").innerHTML = `<button class="btn outline" data-ic="new"><i data-i="plus"></i>新建</button><button class="btn outline" data-ic="valueEntries">价值分录</button><button class="btn outline" data-ic="dims">维度</button>`;
$("icActs").addEventListener("click", e => {
  const b = e.target.closest("[data-ic]"); if (!b) return; const s = ws.getSelected(true)?.[0], no = s ? ws.getData()[s.y][X.no] : "";
  if (b.dataset.ic === "new") { const n = ws.getData().length; ws.insertRow(1); jspreadsheet.current = ws; ws.updateSelectionFromCoords(X.no, n, X.no, n); msg = "新的一行：先写编号"; renderFoot(); }
  else if (b.dataset.ic === "valueEntries") toast(`价值分录${no ? "（物品费用 " + no + "）" : ""}：页面还没设计 · BC Value Entries（页面 5802）`);
  else toast(`维度${no ? "（" + no + "）" : ""}：默认维度（样张不做事）`);
});
document.querySelectorAll("[data-subtoggle]").forEach(b => b.onclick = () => b.closest(".subnav").classList.toggle("closed"));
decorate();
paintIcons();
})();
