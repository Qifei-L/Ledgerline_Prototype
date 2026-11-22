// 列表配置：销售报价（BC 页面 9300 Sales Quotes）。没有已过账的对应单据，所以没有开关（只有一页）。
// 数据在 data/documents-A.js（QUOTES）；共用动作 js/list-sales-A.js；信息栏 js/factbox-A.js；引擎 js/list.js 最后加载。
// 默认显示的列 = BC 9300 默认可见的列（顺序照 BC，状态放最前，见 spec.md 偏离 1）；BC 里 Visible = false 的放列设置。
const LIST = {
  key: "销售报价", unit: "张",
  chips: [["period", "日期"], ["cust", "客户"], ["cur", "币种"], ["st", "状态"]],
  searchKeys: ["no", "custNo", "cust", "ref", "contact", "memo"],
  open: no => { location.href = "page-document.html?no=" + encodeURIComponent(no); },
  emptyFb: "选中一张报价，看这个客户的情况",
  pages: {
  all: { label: "全部", rows: QUOTES, st: A_ST,
    stFilter: { ...A_ST_FILTER, expired: ["已过期", i => i.expired], accepted: ["已接受", i => i.accepted] },
    cols: [{ k: "st", title: "状态", width: 64, lock: true }, { k: "no", title: "编号", width: 70, lock: true },
      { k: "custNo", title: "客户编号", width: 64 }, { k: "cust", title: "客户名称", width: 130 }, { k: "ref", title: "外部单据编号", width: 90 },
      { k: "contact", title: "联系人", width: 76 }, { k: "date", title: "过账日期", width: 82 }, { k: "due", title: "到期日", width: 82 },
      { k: "reqDel", title: "要求交货日期", width: 88 }, { k: "amt", title: "金额", width: 96, num: true }, { k: "accepted", title: "报价已接受", width: 70 },
      { k: "location", title: "地点代码", width: 70 }, { k: "assignee", title: "指派用户", width: 80 }, { k: "validTo", title: "报价有效期至", width: 88 },
      // BC 里默认不显示（Visible = false）的列
      { k: "gross", title: "含税金额", width: 96, num: true, hide: true }, { k: "acceptedDate", title: "报价接受日期", width: 88, hide: true },
      { k: "salesperson", title: "销售员代码", width: 80, hide: true }, { k: "cur", title: "币种代码", width: 60, hide: true },
      { k: "docDate", title: "单据日期", width: 82, hide: true }, { k: "memo", title: "描述", width: 160, hide: true }],
    acts: `<button class="btn outline" data-ls="makeorder">生成订单</button><button class="btn outline" data-ls="makeinvoice">生成发票</button><button class="btn outline" data-ls="release">发布</button><button class="btn outline" data-ls="print"><i data-i="printer"></i>打印</button><button class="btn" data-ls="new"><i data-i="plus"></i>新建</button>`,
    more: [["reopen", "取消发布"], ["email", "发邮件"], ["stats", "统计"], ["copy", "复制单据"], ["archive", "归档单据"], ["approve", "发送审批"], ["delexpired", "删除过期报价"], ["delete", "删除", true]],
    bulk: [["release", "发布"], ["reopen", "取消发布"], ["print", "打印"], ["delete", "删除", true]], sums: ["amt"] },
  },
  actText: { makeorder: "生成订单", makeinvoice: "生成发票", release: "发布", reopen: "取消发布", print: "打印", new: "新建报价", email: "发邮件", stats: "统计",
    copy: "复制单据", archive: "归档单据", approve: "发送审批", delexpired: "删除过期报价" },
  bulkFilter: (a, picked) => (a !== "release" || picked.some(i => i.st === "open")) && (a !== "reopen" || picked.some(i => i.st === "released")),
  cell(i, td) {
    if (td("accepted")) td("accepted").textContent = i.accepted ? "是" : "";
    if (td("validTo")) td("validTo").style.color = i.expired ? "var(--danger)" : "";   // 过期红字（同逾期）
  },
  factbox: q => ({ title: "客户 · " + q.cust, html: aCustStats(q.custNo) + aCustDetails(q.custNo) }),   // BC 9300：Customer Statistics + Customer Details
  onAct(act) {
    if (act === "new") { location.href = "page-document.html?new=quote"; return true; }
    if (act === "release" || act === "reopen") { aRelease(act, "报价"); return true; }
    if (act === "delete") { aDelete(QUOTES, "报价"); return true; }
    if (act === "makeorder" || act === "makeinvoice") { aMakeFromQuote(act); return true; }
    if (act === "delexpired") { aDeleteExpired(); return true; }
  },
};
// 生成订单 / 生成发票（BC codeunit 86 Sales-Quote to Order / 1305 Sales-Quote to Invoice）：
// 表头、行照搬，订单上记“报价编号”；报价随后删除（按设置归档）。待审批的不行。
async function aMakeFromQuote(act) {
  const picked = aPicked(); if (picked.length !== 1) { toast("先选中一张报价", true); return; }
  const q = picked[0], toOrder = act === "makeorder"; if (aPendingBlock(q, toOrder ? "生成订单" : "生成发票")) return;
  const r = await lsDialog(toOrder ? `把 ${q.no} 转为订单？` : `把 ${q.no} 转为发票？`, [["cancel", "取消"], ["ok", toOrder ? "生成订单" : "生成发票", ""]]);
  if (r !== "ok") return;
  const no = aNext(toOrder ? "SO" : "SI");
  if (toOrder) ORDERS.push({ ...q, no, st: "open", postDate: q.date, shipDate: q.reqDel || q.date, quoteNo: q.no, blanketNo: "", sniBase: 0, sni: 0, complete: false, shipped: false, ready: false, late: false });
  QUOTES.splice(QUOTES.indexOf(q), 1); lsPicked.clear(); lsRender();
  toastHtml(`已生成${toOrder ? "订单" : "发票"} ${toOrder ? aLink(no) : `<a class="lk" href="page-document.html?no=${no}">${no}</a>`}`);
}
// 删除过期报价（BC Delete Expired Sales Quotes，报表 5172）：报价有效期至早于今天的全部删掉
async function aDeleteExpired() {
  const ex = QUOTES.filter(q => q.expired); if (!ex.length) { toast("没有过期的报价"); return; }
  const r = await lsDialog(`删除 ${ex.length} 张过期报价（${ex.map(q => q.no).join("、")}）？`, [["cancel", "取消"], ["ok", "删除", "danger"]]);
  if (r !== "ok") return; ex.forEach(q => QUOTES.splice(QUOTES.indexOf(q), 1)); lsPicked.clear(); lsRender(); toast(`已删除 ${ex.length} 张`);
}
