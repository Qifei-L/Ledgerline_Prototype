// 列表配置（草稿）：财务费用通知单（未发出 | 已发出）。照 BC 448 Finance Charge Memo List ↔ 452 Issued Fin. Charge Memo List。
// 数据在 data/documents-B.js（FC_DRAFTS、FC_ISSUED、FIN_CHARGE_TERMS）；引擎 js/list.js。
const LIST = {
  key: "财务费用通知单", sideKey: "ledgerline.finchargememo.side", unit: "张",
  chips: [["period", "日期"], ["cust", "客户"], ["cur", "币种"], ["st", "状态"]],
  open: no => { location.href = "page-document.html?doc=fc&no=" + encodeURIComponent(no); },
  emptyFb: "选中一张财务费用通知单，看这个客户的逾期情况",
  inSum: i => i.st !== "canceled",
  searchKeys: ["no", "cust", "src"],
  pages: {
  draft: { label: "未发出", rows: FC_DRAFTS, st: {}, stFilter: {},
    // BC 448 默认列：编号、客户编号、名称、币种代码、利息金额、指派的用户 ID
    cols: [{ k: "no", title: "编号", width: 80, lock: true }, { k: "cust", title: "客户", width: 150 }, { k: "cur", title: "币种", width: 44 },
      { k: "interest", title: "利息金额", width: 100, num: true }, { k: "assignee", title: "指派的用户 ID", width: 90 },
      { k: "date", title: "过账日期", width: 82, hide: true }, { k: "due", title: "到期日", width: 82, hide: true }, { k: "fee", title: "附加费", width: 80, num: true, hide: true },
      { k: "terms", title: "财务费用条件代码", width: 96, hide: true }],
    acts: `<button class="btn" data-ls="create">创建财务费用通知单</button><button class="btn outline" data-ls="issue">发出</button><button class="btn outline" data-ls="new"><i data-i="plus"></i>新建</button>`,
    more: [["suggest", "建议财务费用通知单行"], ["updtext", "更新财务费用文本"], ["test", "测试报告"], ["customer", "客户"], ["stats", "统计"], ["delete", "删除", true]],
    bulk: [["issue", "发出"], ["delete", "删除", true]], sums: ["interest"] },
  posted: { label: "已发出", rows: FC_ISSUED,
    st: { issued: ["posted", "已发出"], canceled: ["posted", "已取消"] },
    stFilter: { issued: ["已发出", i => i.st === "issued"], canceled: ["已取消", i => i.st === "canceled"] },
    // BC 452 默认列：编号、客户编号、名称、币种代码、利息金额、已取消
    cols: [{ k: "st", title: "状态", width: 64, lock: true }, { k: "no", title: "编号", width: 84, lock: true }, { k: "cust", title: "客户", width: 150 }, { k: "cur", title: "币种", width: 44 },
      { k: "interest", title: "利息金额", width: 100, num: true },
      { k: "date", title: "过账日期", width: 82, hide: true }, { k: "due", title: "到期日", width: 82, hide: true }, { k: "printed", title: "已打印次数", width: 70, num: true, hide: true }, { k: "src", title: "预分配编号", width: 80, hide: true }],
    acts: `<button class="btn outline" data-ls="print"><i data-i="printer"></i>打印</button><button class="btn outline" data-ls="email">发邮件</button>`,
    more: [["delete", "删除", true], ["entries", "查找分录"], ["customer", "客户"], ["stats", "统计"]],
    bulk: [["print", "打印"], ["email", "发邮件"]], sums: ["interest"] },
},
  actText: { create: "创建财务费用通知单", issue: "发出", new: "新建财务费用通知单", suggest: "建议财务费用通知单行", updtext: "更新财务费用文本", test: "测试报告",
    customer: "打开客户卡片", stats: "统计" },
  cell(i, td) { if (td("interest")) td("interest").style.textDecoration = i.st === "canceled" ? "line-through" : ""; },
  // 信息栏：BC 446 / 450 只有系统的备注、链接；这里放客户的逾期发票（偏差）
  factbox(r) {
    const over = POSTED.filter(i => i.cust === r.cust && i.open !== 0 && i.due < TODAY && i.st !== "cancelled" && i.st !== "corrected");
    return { title: "客户 · " + r.cust, html: `<div class="fs"><h5>逾期的发票</h5>${over.map(i => `<div class="kv"><span><a class="lk" href="#" data-no="${i.no}">${i.no}</a> 到期 ${i.due.slice(5)}</span><span class="num" style="color:var(--danger)">${money(i.open, i.cur)} ${i.cur}</span></div>`).join("") || '<div class="muted">没有</div>'}</div>
      <div class="fs"><h5>财务费用条件</h5>${FIN_CHARGE_TERMS.filter(t => t.code === r.terms).map(t => `<div class="kv"><span class="muted">利率</span><span>${t.interestRate}% / ${t.interestPeriodDays} 天</span></div><div class="kv"><span class="muted">宽限期</span><span>${t.grace}</span></div>`).join("")}</div>` };
  },
  onAct(act) {
    if (act === "new") { location.href = "page-document.html?doc=fc&new=1"; return true; }
    if (act === "create") { toast("创建财务费用通知单：过账日期、单据日期、客户筛选（样张不做事）"); return true; }
    if (act === "delete" && lsPage === "posted") {   // = BC 取消已发出的财务费用通知单（Cancel Issued Fin. Charge Memo）
      const r = lsRows.find(i => lsPicked.has(i.no) && i.st === "issued"); if (!r) { toast("先选中一张已发出的财务费用通知单", true); return true; }
      lsDialog(`删除 ${r.no}？利息会冲回`, [["cancel", "取消"], ["ok", "删除", "danger"]]).then(v => { if (v === "ok") { r.st = "canceled"; lsRender(); toast("已删除"); } }); return true;
    }
  },
};
