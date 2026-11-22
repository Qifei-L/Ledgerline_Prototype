// 导出 Excel：一张平表，给数据透视表用。一行一条分录（期初余额、期初余额调整也各是一行），没有分组行、小计行、合并单元格；
// 数字是数字、日期是日期。样张不真的下载，弹窗里给看导出的列和前几行。
const XL_COLS = [["custNo", "客户编号"], ["cust", "客户名称"], ["pg", "客户过账组"], ["date", "过账日期", "d"], ["type", "单据类型"], ["no", "单据编号"],
  ["ext", "外部单据编号"], ["memo", "说明"], ["cur", "币种"], ["amt", "金额(原币)", "n"], ["lcy", "金额(本币)", "n"], ["dr", "借方(本币)", "n"], ["cr", "贷方(本币)", "n"],
  ["rem", "剩余金额", "n"], ["due", "到期日", "d"], ["dept", "部门"], ["project", "项目"], ["entryNo", "分录号", "n"]];
const xlRow = o => ({ ext: "", memo: "", cur: "", amt: null, rem: null, due: "", dept: "", project: "", entryNo: null, ...o,
  custNo: custNo(o.cust), pg: custPg(o.cust), dr: o.lcy > 0 ? o.lcy : 0, cr: o.lcy < 0 ? -o.lcy : 0 });
// 一条客户分类账分录 → 一行；lcy、rem 由调用方按期间算好
const cleXlRow = (e, lcy, rem) => xlRow({ cust: e.cust, date: e.date, type: e.type, no: e.no, ext: e.ext, memo: e.memo, cur: e.cur, amt: e.orig, lcy, rem,
  due: e.type === "收付款" || e.type === "退款" ? "" : e.due, dept: e.dept, project: e.project, entryNo: e.entryNo });
function xlPreview(title, rows, note) {
  let ov = $("xlDlg"); if (!ov) { ov = document.createElement("div"); ov.className = "overlay"; ov.id = "xlDlg"; document.body.appendChild(ov); }
  const cell = (v, t) => v === null || v === undefined || v === "" ? "" : t === "n" ? String(v) : v;
  const lcy = r2(rows.reduce((s, r) => s + r.lcy, 0)), SHOW = 12;
  ov.innerHTML = `<div class="dialog" role="dialog" aria-modal="true" style="max-width:min(1080px, 100%)"><button class="btn ghost icon sm x" data-xl="close" aria-label="关闭">${icon("x")}</button>
    <div><h4>导出 Excel · ${title}</h4><div class="desc">一张平表：${rows.length} 行 × ${XL_COLS.length} 列。一行一条分录，没有分组行、小计行、合并单元格；数字存成数字（负数带负号），日期存成日期，可以直接做数据透视表。${note || ""}</div></div>
    <div class="tablebox xlbox"><table class="tbl"><thead><tr>${XL_COLS.map(([, t, ty]) => `<th class="${ty === "n" ? "num" : ""}">${t}<div class="xlt">${ty === "n" ? "数字" : ty === "d" ? "日期" : "文本"}</div></th>`).join("")}</tr></thead>
      <tbody>${rows.slice(0, SHOW).map(r => `<tr>${XL_COLS.map(([k, , ty]) => `<td class="${ty === "n" ? "num" : ""}">${cell(r[k], ty)}</td>`).join("")}</tr>`).join("")}</tbody></table></div>
    <div class="xs muted">${rows.length > SHOW ? `只显示前 ${SHOW} 行，文件里有全部 ${rows.length} 行。` : ""}核对：“金额(本币)”合计 ${fmt(lcy)} USD。</div>
    <div class="foot"><button class="btn ghost" data-xl="close">关闭</button><button class="btn" data-xl="dl">${icon("download")}下载 .xlsx</button></div></div>`;
  ov.hidden = false; paintIcons(ov);
  ov.onclick = ev => { const b = ev.target.closest("[data-xl]"); if (ev.target === ov || b?.dataset.xl === "close") ov.hidden = true; else if (b?.dataset.xl === "dl") { ov.hidden = true; toast(`${title}.xlsx（样张不下载）`); } };
}
