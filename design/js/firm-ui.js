// 新页面共用（明达会计师事务所样张）：只读小表、弹窗、BC 英文名提示、页面栏开关
// 表：cols = [{ k, t: 中文标题, en: BC 英文名（悬停提示）, num, w, cls, fmt(row) }]；rows 是对象；opt.attr(row) 给 <tr> 加属性，opt.rn 显示行号
function ltab(cols, rows, opt = {}) {
  const head = (opt.rn ? `<th class="rn" style="width:36px"></th>` : "") + cols.map(c => `<th class="${c.num ? "num" : ""}" ${c.en ? `title="${c.en}"` : ""} style="${c.w ? `width:${c.w}px` : ""}">${c.t}</th>`).join("");
  const body = rows.map((r, i) => `<tr ${opt.attr ? opt.attr(r, i) : ""}>${opt.rn ? `<td class="rn">${i + 1}</td>` : ""}${cols.map(c => {
    const v = c.fmt ? c.fmt(r, i) : (r[c.k] ?? "");
    return `<td class="${c.num ? "num " : ""}${c.cls ? (typeof c.cls === "function" ? c.cls(r) : c.cls) : ""}">${v}</td>`;
  }).join("")}</tr>`).join("");
  const foot = opt.foot ? `<tr class="sum">${opt.rn ? "<td></td>" : ""}${opt.foot}</tr>` : "";
  return `<div class="lgrid flat ${opt.wrap || ""}" ${opt.id ? `id="${opt.id}"` : ""}><table class="lt" style="width:100%"><thead><tr>${head}</tr></thead><tbody>${body}${foot}</tbody></table></div>`;
}
// 弹窗：返回一个 Promise，点了 [data-cd] 的按钮就关并给出它的值
function fdlg(html, width = 560, cls = "") {
  let ov = $("fDlg"); if (!ov) { ov = document.createElement("div"); ov.className = "overlay"; ov.id = "fDlg"; document.body.appendChild(ov); }
  ov.innerHTML = `<div class="dialog ${cls}" role="dialog" aria-modal="true" style="max-width:${width}px"><button class="btn ghost icon sm x" data-cd="x" aria-label="关闭">${icon("x")}</button>${html}</div>`;
  ov.hidden = false; paintIcons(ov);
  return new Promise(res => {
    ov.onclick = e => { const b = e.target.closest("[data-cd]"); if (b || e.target === ov) { ov.hidden = true; res(b ? b.dataset.cd : "x"); } };
    document.addEventListener("keydown", function esc(e) { if (e.key === "Escape") { ov.hidden = true; document.removeEventListener("keydown", esc); res("x"); } });
  });
}
const signed = (n, cur) => n < 0 ? `<span class="neg">${money(n, cur)}</span>` : money(n, cur);
const dueCell = (due, rem) => isOverdue(due, rem) ? `<span class="neg">${due}</span>` : due;
document.querySelectorAll("[data-subtoggle]").forEach(b => b.onclick = () => b.closest(".subnav").classList.toggle("closed"));
// 页头的下拉（⋯、报表 ▾）：同一页只开一个
document.addEventListener("click", e => {
  const d = e.target.closest("[data-ddbtn]");
  document.querySelectorAll(".page-head .dd .menu").forEach(m => { if (!d || m !== d.nextElementSibling) m.hidden = true; });
  if (d) { e.stopPropagation(); d.nextElementSibling.hidden = !d.nextElementSibling.hidden; }
});
