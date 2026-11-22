// 列表配置：客户分类账（照 BC 25 Customer Ledger Entries + Detailed Cust. Ledg. Entries），只读。数据在 data/ledger.js；引擎在 js/list.js
const CLE_DOC = { 发票: "page-document.html?no=", 贷项通知单: "page-document.html?no=", 催款单: "page-document.html?no=", 财务费用通知单: "page-document.html?no=" };   // 收款的页面还没设计
let LEDIT = null;   // 正在“修改”的分录号（只改 BC Cust. Entry-Edit 允许的字段）
const LIST = {
  key: "客户分类账", preset: (() => { const c = new URLSearchParams(location.search).get("cust"); return c ? { cust: [c] } : undefined; })(), unit: "条", selSum: "rem",
  chips: [["period", "日期"], ["cust", "客户"], ["type", "单据类型"], ["cur", "币种"], ["st", "状态"]],
  searchKeys: ["no", "cust", "memo", "ext"],
  open: no => { const e = CLE.find(x => x.no === no); if (e && CLE_DOC[e.type]) location.href = CLE_DOC[e.type] + encodeURIComponent(no); else toast(`打开 ${no}（${e ? e.type : ""}的页面还没设计）`); },
  emptyFb: "选中一条分录，看单据和核销情况",
  pages: { all: { label: "全部", rows: CLE,
    st: { open: ["posted", "未结"], closed: ["success", "已结"], overdue: ["danger", "逾期"] },
    stFilter: { open: ["未结", i => i.rem !== 0], closed: ["已结", i => i.rem === 0], overdue: ["逾期", i => i.rem !== 0 && i.due < TODAY] },
    cols: [{ k: "st", title: "状态", width: 52, lock: true }, { k: "date", title: "过账日期", width: 80 }, { k: "type", title: "单据类型", width: 64 },
      { k: "no", title: "单据编号", width: 72, lock: true }, { k: "cust", title: "客户", width: 100 }, { k: "memo", title: "说明", width: 80 }, { k: "cur", title: "币种", width: 40 },
      { k: "orig", title: "原始金额", width: 88, num: true }, { k: "rem", title: "剩余金额", width: 88, num: true }, { k: "due", title: "到期日", width: 80 },
      { k: "lcy", title: "本币金额", width: 84, num: true, cur: "USD" },
      { k: "ext", title: "外部单据编号", width: 84, hide: true }, { k: "amt", title: "金额", width: 88, num: true, hide: true }, { k: "remLcy", title: "本币剩余金额", width: 92, num: true, cur: "USD", hide: true },
      { k: "pdDate", title: "付款折扣日期", width: 92, hide: true }, { k: "onHold", title: "暂挂", width: 52, hide: true }, { k: "dept", title: "部门", width: 64, hide: true },
      { k: "project", title: "项目", width: 120, hide: true }, { k: "entryNo", title: "分录号", width: 64, hide: true }],
    acts: `<button class="btn outline" data-ls="export"><i data-i="download"></i>导出</button><button class="btn outline" data-ls="print"><i data-i="printer"></i>打印</button>`,
    more: [["entries", "查找分录"], ["custcard", "打开客户卡片"]],
    bulk: [["apply", "核销"], ["unapply", "撤销核销"], ["entries", "查找分录"], ["detail", "明细分录"], ["edit", "修改"]],
    sums: ["orig", "rem", "lcy"] } },
  actText: { custcard: "打开客户卡片", unapply: "撤销核销" },
  bulkFilter: (a, picked) => ["detail", "edit", "apply", "unapply"].includes(a) ? picked.length === 1 : true,
  cell(i, td) {
    if (td("rem")) td("rem").style.color = i.st === "overdue" ? "var(--danger)" : "";
    if (td("st")) td("st").title = i.st === "overdue" ? `到期日 ${i.due} 已过` : "";
  },
  factbox(e) {
    const kv = (k, v) => `<div class="kv"><span class="muted">${k}</span><span class="num">${v}</span></div>`;
    if (LEDIT === e.entryNo) return { title: `修改 · ${e.no}`, html: `<div class="fs ledit">
        ${[["due", "到期日", "date"], ["pdDate", "付款折扣日期", "date"], ["onHold", "暂挂", "text"], ["method", "付款方式", "select"], ["payRef", "付款参考号", "text"], ["memo", "说明", "text"]].map(([k, l, t]) =>
          `<label>${l}</label>${t === "select" ? `<select class="input" data-le="${k}">${["银行转账", "现金", "支票"].map(o => `<option ${o === e[k] ? "selected" : ""}>${o}</option>`).join("")}</select>` : `<input class="input" data-le="${k}" value="${e[k] || ""}" ${t === "date" ? 'placeholder="2026-12-31"' : ""}>`}`).join("")}
        <div class="foot"><button class="btn ghost sm" data-led="cancel">取消</button><button class="btn sm" data-led="save">保存</button></div>
        <p class="muted">只能改这几项（BC 的 Cust. Entry-Edit）；金额要改就开贷项通知单。</p></div>` };
    return { title: `${e.type} · ${e.no}`, html: `<div class="fs"><h5>单据</h5>
        <div class="kv"><span class="muted">${e.type}</span><a class="lk" href="#" data-no="${e.no}">${e.no}</a></div>${kv("客户", e.cust)}${kv("过账日期", e.date)}${kv("到期日", e.due)}
        ${kv("原始金额", money(e.orig, e.cur) + " " + e.cur)}${kv("剩余金额", `<b style="${e.st === "overdue" ? "color:var(--danger)" : ""}">${money(e.rem, e.cur)}</b>`)}${kv("本币金额", money(e.lcy, "USD") + " USD")}
        ${e.onHold ? kv("暂挂", e.onHold) : ""}</div>
      <div class="fs"><h5>核销情况</h5>${e.applied.length ? `<table><thead><tr><th>日期</th><th>单据</th><th class="num">金额</th></tr></thead><tbody>${e.applied.map(a =>
        `<tr><td>${a.date.slice(5)}</td><td><a class="lk" href="#" data-no="${a.no}">${a.no}</a></td><td class="num">${money(a.amt, e.cur)}</td></tr>`).join("")}</tbody></table>` : '<div class="muted">还没有核销</div>'}</div>` };
  },
  onAct(act, picked) {
    const e = picked[0];
    if (act === "export") { xlPreview("客户分类账", lsRows.map(e => cleXlRow(e, e.lcy, e.rem)), "按现在的筛选和排序导出。"); return true; }
    if (act === "apply") { if (!e) return true; if (e.rem === 0) { toast("这条已经结清，没有可核销的余额", true); return true; }
      openApply(); const d = $("applyView").querySelector(".dialog"); d.querySelector("h4").textContent = `核销 · ${e.no}`;
      d.querySelector(".desc").textContent = `${e.cust} · 剩余 ${money(e.rem, e.cur)} ${e.cur} · 选要核销的单据，填本次核销金额（样张里的列表是示例）`; return true; }
    if (act === "unapply") { if (e && e.applied.length) toast(`撤销 ${e.no} 和 ${e.applied.map(a => a.no).join("、")} 的核销（样张不改数据）`); else toast("这条没有核销过", true); return true; }
    if (act === "detail") { if (e) cleDetail(e); return true; }
    if (act === "edit") { if (e) { LEDIT = e.entryNo; lsPaint(); } return true; }
  },
};
// 明细分录：初始、核销、汇兑损益、付款折扣、舍入（BC Detailed Cust. Ledg. Entry）
function cleDetail(e) {
  const ov = $("lsDlg"), tot = k => e.details.reduce((s, d) => s + d[k], 0);
  ov.innerHTML = `<div class="dialog" role="dialog" aria-modal="true" style="max-width:560px"><button class="btn ghost icon sm x" data-dlg="cancel" aria-label="关闭">${icon("x")}</button>
    <div><h4>明细分录 · ${e.no}</h4><div class="desc">${e.cust} · ${e.type} · 余额 = 明细分录的合计</div></div>
    <div class="tablebox"><table class="tbl"><thead><tr><th>类型</th><th>日期</th><th>单据</th><th class="num">金额（${e.cur}）</th><th class="num">本币金额（USD）</th></tr></thead><tbody>
    ${e.details.map(d => `<tr><td>${d.t}</td><td>${d.date}</td><td>${d.no}</td><td class="num">${money(d.amt, e.cur)}</td><td class="num">${money(d.lcy, "USD")}</td></tr>`).join("")}</tbody>
    <tfoot><tr><td colspan="3">余额</td><td class="num">${money(tot("amt"), e.cur)}</td><td class="num">${money(tot("lcy"), "USD")}</td></tr></tfoot></table></div>
    <div class="foot"><button class="btn" data-dlg="cancel">关闭</button></div></div>`;
  ov.hidden = false; paintIcons(ov);
  ov.onclick = ev => { if (ev.target === ov || ev.target.closest("[data-dlg]")) ov.hidden = true; };
}
// 修改（在信息栏里）：保存只提示“已保存”
$("fb3Body").addEventListener("click", ev => {
  const b = ev.target.closest("[data-led]"); if (!b) return; const e = CLE.find(x => x.entryNo === LEDIT);
  if (b.dataset.led === "save" && e) { $("fb3Body").querySelectorAll("[data-le]").forEach(el => e[el.dataset.le] = el.value.trim()); e.st = e.rem === 0 ? "closed" : e.due < TODAY ? "overdue" : "open"; toast("已保存"); }
  LEDIT = null; lsRender();
});
document.querySelectorAll("[data-try-le]").forEach(b => b.onclick = () => {
  const [no, act] = b.dataset.tryLe.split(":"); lsPicked = new Set([no]); lsAnchor = no; lsPaint(); LIST.onAct(act, lsRows.filter(i => i.no === no));
});
