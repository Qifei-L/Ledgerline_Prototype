// 可搜索的选择器（分类标签：客户 | 供应商 | 科目 | 银行）；表格的账户格也用它。数据在 data/accounts.js
const TABS = Object.keys(OPTIONS);
const ACC_ALL = TABS.flatMap(t => OPTIONS[t].map(o => ({ id: o[0], name: o[1], tab: t })));
const accOf = v => ACC_ALL.find(a => a.id === v);
const accLabel = v => { const a = accOf(v); return a ? a.id + " " + a.name : (v ?? ""); };
let pick = { tab: "客户", cur: 0, btn: null, val: null, tabs: TABS, grid: null };
$("pop").addEventListener("mousedown", e => e.stopPropagation());
function openPicker(anchor, { valEl = null, tabs = TABS, grid = null, tab = null } = {}) {
  pick = { tab: tab || tabs[0], cur: 0, btn: anchor, val: valEl, tabs, grid };
  const r = anchor.getBoundingClientRect();
  $("pop").style.left = Math.min(r.left, innerWidth - 330) + "px"; $("pop").style.top = (r.bottom + 4) + "px";
  $("pop").hidden = false; if (!grid) anchor.setAttribute("aria-expanded", "true");
  $("popSearch").value = ""; renderPicker(); $("popSearch").focus();
}
function closePicker() { $("pop").hidden = true; if (!pick.grid) pick.btn?.setAttribute("aria-expanded", "false"); }
const gridEditing = () => pick.grid && pick.grid.inst.edition && pick.grid.inst.edition[0] === pick.grid.cell;
function matches(tab) { const q = $("popSearch").value.trim().toLowerCase(); return OPTIONS[tab].filter(o => !q || (o[0] + " " + o[1]).toLowerCase().includes(q)); }
function renderPicker() {
  $("popTabs").innerHTML = pick.tabs.map(t => `<button role="tab" tabindex="-1" class="${t === pick.tab ? "on" : ""}" data-t="${t}">${t}<small>${matches(t).length}</small></button>`).join("");
  $("popTabs").parentElement.hidden = pick.tabs.length < 2;
  const list = matches(pick.tab);
  pick.cur = Math.min(pick.cur, Math.max(0, list.length - 1));
  $("popList").innerHTML = list.length ? list.map((o, i) => `<div class="po ${i === pick.cur ? "cur" : ""}" role="option" data-i="${i}"><span class="code">${o[0]}</span><span class="nm">${o[1]}</span><small>${o[2]}</small></div>`).join("")
    : `<div class="none">没有对得上的${pick.tab}</div>`;
}
function choose(i) {
  const o = matches(pick.tab)[i]; if (!o) return;
  if (pick.grid) { const { cell, inst } = pick.grid; cell._val = o[0]; inst.closeEditor(cell, true); return; }
  pick.val.textContent = o[0] + " " + o[1]; pick.val.classList.remove("ph"); pick.btn.classList.remove("missing");
  const er = pick.btn.parentElement.querySelector(".err"); if (er) er.hidden = true; closePicker(); pick.btn.focus();
}
function cancelPicker() { if (pick.grid) { if (gridEditing()) pick.grid.inst.closeEditor(pick.grid.cell, false); closePicker(); } else { closePicker(); pick.btn.focus(); } }
$("popTabs").addEventListener("mousedown", e => { const b = e.target.closest("button"); if (b) { e.preventDefault(); pick.tab = b.dataset.t; pick.cur = 0; renderPicker(); } });
$("popList").addEventListener("mousedown", e => { const o = e.target.closest(".po"); if (o) { e.preventDefault(); choose(+o.dataset.i); } });
$("popSearch").addEventListener("input", () => { pick.cur = 0; renderPicker(); });
$("popSearch").addEventListener("keydown", e => {
  e.stopPropagation(); // 表格的键盘处理不要插手
  const n = matches(pick.tab).length;
  if (e.key === "ArrowDown") { e.preventDefault(); pick.cur = Math.min(n - 1, pick.cur + 1); renderPicker(); }
  else if (e.key === "ArrowUp") { e.preventDefault(); pick.cur = Math.max(0, pick.cur - 1); renderPicker(); }
  else if (e.key === "Enter") { e.preventDefault(); choose(pick.cur); }
  else if (e.key === "Tab") { e.preventDefault(); const k = pick.tabs.indexOf(pick.tab); pick.tab = pick.tabs[(k + (e.shiftKey ? pick.tabs.length - 1 : 1)) % pick.tabs.length]; pick.cur = 0; renderPicker(); }
  else if (e.key === "Escape") { e.preventDefault(); cancelPicker(); }
});
$("popSearch").addEventListener("blur", () => setTimeout(() => { if (!$("pop").hidden) cancelPicker(); }, 150));

