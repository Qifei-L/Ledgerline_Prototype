// 列表配置（草稿）：催款单（未发出 | 已发出）。照 BC 436 Reminder List ↔ 440 Issued Reminder List。
// 数据在 data/documents-B.js（RM_DRAFTS、RM_ISSUED、REMINDER_TERMS）；引擎 js/list.js。
// BC 的催款单没有状态字段：未发出这一边不放状态列；已发出这一边用“已取消”（Canceled）做状态点。
const LIST = {
  key: "催款单", sideKey: "ledgerline.reminder.side", unit: "张",
  chips: [["period", "日期"], ["cust", "客户"], ["cur", "币种"], ["st", "状态"]],
  open: no => { location.href = "page-document.html?doc=rm&no=" + encodeURIComponent(no); },
  emptyFb: "选中一张催款单，看这个客户的逾期情况",
  inSum: i => i.st !== "canceled",
  searchKeys: ["no", "cust", "src"],
  pages: {
  draft: { label: "未发出", rows: RM_DRAFTS, st: {}, stFilter: {},
    // BC 436 默认列：编号、客户编号、名称、币种代码、剩余金额、指派的用户 ID
    cols: [{ k: "no", title: "编号", width: 76, lock: true }, { k: "cust", title: "客户", width: 150 }, { k: "cur", title: "币种", width: 44 },
      { k: "rem", title: "剩余金额", width: 100, num: true }, { k: "assignee", title: "指派的用户 ID", width: 90 },
      { k: "date", title: "过账日期", width: 82, hide: true }, { k: "level", title: "催款级别", width: 60, hide: true }, { k: "due", title: "到期日", width: 82, hide: true },
      { k: "fee", title: "附加费", width: 80, num: true, hide: true }, { k: "terms", title: "催款条件代码", width: 80, hide: true }],
    acts: `<button class="btn" data-ls="create">创建催款单</button><button class="btn outline" data-ls="issue">发出</button><button class="btn outline" data-ls="new"><i data-i="plus"></i>新建</button>`,
    more: [["suggest", "建议催款单行"], ["updtext", "更新催款单文本"], ["test", "测试报告"], ["terms", "催款条件"], ["customer", "客户"], ["stats", "统计"], ["delete", "删除", true]],
    bulk: [["issue", "发出"], ["updtext", "更新催款单文本"], ["delete", "删除", true]], sums: ["rem"] },
  posted: { label: "已发出", rows: RM_ISSUED,
    st: { issued: ["posted", "已发出"], canceled: ["posted", "已取消"] },
    stFilter: { issued: ["已发出", i => i.st === "issued"], canceled: ["已取消", i => i.st === "canceled"] },
    // BC 440 默认列：编号、客户编号、名称、币种代码、剩余金额、已取消
    cols: [{ k: "st", title: "状态", width: 64, lock: true }, { k: "no", title: "编号", width: 80, lock: true }, { k: "cust", title: "客户", width: 150 }, { k: "cur", title: "币种", width: 44 },
      { k: "rem", title: "剩余金额", width: 100, num: true },
      { k: "date", title: "过账日期", width: 82, hide: true }, { k: "level", title: "催款级别", width: 60, hide: true }, { k: "due", title: "到期日", width: 82, hide: true },
      { k: "fee", title: "附加费", width: 80, num: true, hide: true }, { k: "printed", title: "已打印次数", width: 70, num: true, hide: true }, { k: "src", title: "预分配编号", width: 80, hide: true }],
    acts: `<button class="btn outline" data-ls="print"><i data-i="printer"></i>打印</button><button class="btn outline" data-ls="email">发邮件</button><button class="btn outline" data-ls="marksent">标记为已发送</button>`,
    more: [["delete", "删除", true], ["entries", "查找分录"], ["customer", "客户"], ["stats", "统计"]],
    bulk: [["print", "打印"], ["email", "发邮件"], ["marksent", "标记为已发送"]], sums: ["rem"] },
},
  actText: { create: "创建催款单", issue: "发出", new: "新建催款单", suggest: "建议催款单行", updtext: "更新催款单文本", test: "测试报告", terms: "催款条件",
    customer: "打开客户卡片", stats: "统计", marksent: "标记为已发送" },
  cell(i, td) { ["rem", "fee"].forEach(k => { if (td(k)) td(k).style.textDecoration = i.st === "canceled" ? "line-through" : ""; }); },
  // 信息栏：BC 434 用的是 Customer Ledger Entry FactBox（选中行的那条分录）；清单上 BC 没有，这里放客户的逾期发票（偏差）
  factbox(r) {
    const over = POSTED.filter(i => i.cust === r.cust && i.open !== 0 && i.due < TODAY && i.st !== "cancelled" && i.st !== "corrected"), past = RM_ISSUED.filter(x => x.cust === r.cust);
    return { title: "客户 · " + r.cust, html: `<div class="fs"><h5>逾期的发票</h5>${over.length ? `<table><thead><tr><th>发票</th><th>到期</th><th class="num">未收</th></tr></thead><tbody>${over.map(i => `<tr><td><a class="lk" href="#" data-no="${i.no}">${i.no}</a></td><td>${i.due.slice(5)}</td><td class="num" style="color:var(--danger)">${money(i.open, i.cur)}</td></tr>`).join("")}</tbody></table>` : '<div class="muted">没有</div>'}</div>
      <div class="fs"><h5>已发出的催款单</h5>${past.map(x => `<div class="kv"><span>${x.date.slice(5)} <a class="lk" href="#" data-no="${x.no}">${x.no}</a> 第 ${x.level} 级</span><span>${x.st === "canceled" ? "已取消" : money(x.fee, x.cur) + " 附加费"}</span></div>`).join("") || '<div class="muted">没有</div>'}</div>` };
  },
  onAct(act) {
    if (act === "new") { location.href = "page-document.html?doc=rm&new=1"; return true; }
    if (act === "create") { rmCreate(); return true; }
    if (act === "issue") { const n = lsRows.filter(i => lsPicked.has(i.no)).length; if (!n) { toast("先选中一张催款单", true); return true; } toast(`已发出 ${n} 张`); return true; }
    if (act === "delete" && lsPage === "posted") { rmCancel(); return true; }
  },
};
// 创建催款单（BC 报表 188）：一个对话框，选项照 BC 的请求页
function rmCreate() {
  const ov = $("lsDlg");
  ov.innerHTML = `<div class="dialog" role="dialog" aria-modal="true" style="max-width:420px"><h3>创建催款单</h3>
    <div class="dform"><div class="dfield"><label>过账日期</label><input class="input" value="${TODAY}"></div><div class="dfield"><label>单据日期</label><input class="input" value="${TODAY}"></div>
    <div class="dfield"><label>客户</label><input class="input" placeholder="全部（可筛选：编号、催款条件代码…）"></div>
    <label class="tgl"><input type="checkbox" checked><span></span><em>仅限有逾期金额的分录</em></label>
    <label class="tgl"><input type="checkbox"><span></span><em>包括暂挂的分录</em></label>
    <label class="tgl"><input type="checkbox"><span></span><em>使用表头级别</em></label></div>
    <div class="foot"><button class="btn ghost" data-dlg="cancel">取消</button><button class="btn" data-dlg="ok">确定</button></div></div>`;
  ov.hidden = false;
  ov.onclick = e => { const b = e.target.closest("[data-dlg]"); if (!b && e.target !== ov) return; ov.hidden = true; if (b && b.dataset.dlg === "ok") toast("已创建 0 张（样张里 RM-0003、RM-0004 已经建好）"); };
}
// 已发出 · 删除 = BC 取消已发出的催款单（codeunit 1393）：附加费 / 利息冲回，原单标“已取消”。先取消更高一级的；附加费分录已核销的要先撤销核销
async function rmCancel() {
  const r = lsRows.find(i => lsPicked.has(i.no) && i.st === "issued"); if (!r) { toast("先选中一张已发出的催款单", true); return; }
  const higher = RM_ISSUED.find(x => x.cust === r.cust && x.st === "issued" && x.level > r.level && x.date > r.date);
  if (higher) { toast(`先删除 ${higher.no}（更高一级）`, true); return; }
  if ((await lsDialog(`删除 ${r.no}？附加费会冲回`, [["cancel", "取消"], ["ok", "删除", "danger"]])) !== "ok") return;
  r.st = "canceled"; lsRender(); toast("已删除");
}
