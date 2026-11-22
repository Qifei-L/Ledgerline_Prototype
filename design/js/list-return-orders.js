// 列表配置（草稿）：销售退货单（未过账 | 已过账）。照 BC 9304 Sales Return Order List ↔ 6662 Posted Return Receipts。
// “已过账”这一边 = 已过账退货收货单（收货过账产生的）；退货单开票产生的贷项通知单在“销售贷项通知单 › 已过账”里。
// 数据在 data/documents-B.js（RO_DRAFTS、RR_POSTED）；引擎 js/list.js。
const LIST = {
  key: "销售退货单", sideKey: "ledgerline.salesretorder.side", unit: "张",
  chips: [["period", "日期"], ["cust", "客户"], ["cur", "币种"], ["st", "状态"]],
  open: no => { location.href = "page-document.html?doc=" + (no.startsWith("PRR") ? "rr" : "ro") + "&no=" + encodeURIComponent(no); },
  emptyFb: "选中一张退货单，看这个客户的情况",
  searchKeys: ["no", "cust", "ref", "applies", "order"],
  pages: {
  draft: { label: "未过账", rows: RO_DRAFTS,
    st: { open: ["draft", "未发布"], released: ["posted", "已发布"], pending: ["warning", "待审批"] },
    stFilter: { open: ["未发布", i => i.st === "open"], released: ["已发布", i => i.st === "released"], pending: ["待审批", i => i.st === "pending"], received: ["已收货未开票", i => i.received] },
    // BC 9304 默认列：编号、客户编号、客户名称、外部单据编号、仓库代码、指派的用户 ID、状态、金额、含税金额
    cols: [{ k: "st", title: "状态", width: 64, lock: true }, { k: "no", title: "编号", width: 76, lock: true }, { k: "cust", title: "客户", width: 130 },
      { k: "ref", title: "外部单据编号", width: 92 }, { k: "loc", title: "仓库 / 地点", width: 70 }, { k: "assignee", title: "指派的用户 ID", width: 90 },
      { k: "cur", title: "币种", width: 44 }, { k: "amt", title: "金额", width: 92, num: true }, { k: "gross", title: "含税金额", width: 92, num: true },
      { k: "date", title: "单据日期", width: 82, hide: true }, { k: "applies", title: "核销单据编号", width: 90, hide: true }, { k: "received", title: "已全部收货", width: 70, hide: true }, { k: "memo", title: "过账说明", width: 140, hide: true }],
    acts: `<button class="btn outline" data-ls="post"><i data-i="check"></i>过账</button><button class="btn outline" data-ls="release">发布</button><button class="btn" data-ls="new"><i data-i="plus"></i>新建</button>`,
    more: [["getlines", "获取要冲销的已过账单据行"], ["preview", "预览过账"], ["reopen", "取消发布"], ["postprint", "过账并打印"], ["print", "打印"], ["approve", "发送审批"], ["stats", "统计"], ["delete", "删除", true]],
    bulk: [["post", "过账"], ["release", "发布"], ["reopen", "取消发布"], ["print", "打印"], ["delete", "删除", true]], sums: ["amt", "gross"] },
  posted: { label: "已过账", rows: RR_POSTED,
    // BC 的已过账退货收货单没有状态字段；这里按行的“已开票数量”算一个点（偏差，见 spec）
    st: { received: ["warning", "未开票"], invoiced: ["success", "已开票"] },
    stFilter: { received: ["未开票", i => i.st === "received"], invoiced: ["已开票", i => i.st === "invoiced"] },
    // BC 6662 默认列：编号、客户编号、客户名称、币种代码、仓库代码、已打印次数
    cols: [{ k: "st", title: "状态", width: 64, lock: true }, { k: "no", title: "编号", width: 80, lock: true }, { k: "cust", title: "客户", width: 140 },
      { k: "cur", title: "币种", width: 44 }, { k: "loc", title: "仓库 / 地点", width: 70 }, { k: "printed", title: "已打印次数", width: 70, num: true },
      { k: "date", title: "过账日期", width: 82, hide: true }, { k: "order", title: "退货单号", width: 80, hide: true }, { k: "memoNo", title: "贷项通知单", width: 80, hide: true }],
    acts: `<button class="btn outline" data-ls="edit">修改</button><button class="btn outline" data-ls="print"><i data-i="printer"></i>打印</button><button class="btn outline" data-ls="send">发送</button>`,
    more: [["delete", "删除", true], ["entries", "查找分录"], ["email", "发邮件"], ["stats", "统计"]],
    bulk: [["print", "打印"], ["send", "发送"]], sums: [] },
},
  actText: { post: "过账（收货 / 开票 / 收货并开票）", release: "发布", reopen: "取消发布", new: "新建退货单（草稿）", getlines: "获取要冲销的已过账单据行", preview: "预览过账",
    postprint: "过账并打印", approve: "发送审批", stats: "统计", send: "发送" },
  cell(i, td) { if (td("received")) td("received").textContent = i.received ? "是" : ""; },
  factbox(r) {
    const mine = POSTED.filter(i => i.cust === r.cust && i.open !== 0 && i.st !== "cancelled" && i.st !== "corrected"), rr = RR_POSTED.filter(x => x.cust === r.cust);
    return { title: "客户 · " + r.cust, html: `<div class="fs"><h5>未收的发票</h5>${mine.map(i => `<div class="kv"><span><a class="lk" href="#" data-no="${i.no}">${i.no}</a></span><span class="num">${money(i.open, i.cur)} ${i.cur}</span></div>`).join("") || '<div class="muted">没有</div>'}</div>
      <div class="fs"><h5>退货收货</h5>${rr.map(x => `<div class="kv"><span>${x.date.slice(5)} <a class="lk" href="#" data-no="${x.no}">${x.no}</a></span><span>${x.memoNo ? "已开票 " + x.memoNo : "未开票"}</span></div>`).join("") || '<div class="muted">没有</div>'}</div>` };
  },
  onAct(act) {
    if (act === "new") { location.href = "page-document.html?doc=ro&new=1"; return true; }
    if (act === "post") { roPost(); return true; }
    if (act === "release" || act === "reopen") { const from = act === "release" ? "open" : "released";
      const hit = lsRows.filter(i => lsPicked.has(i.no) && i.st === from); hit.forEach(i => i.st = act === "release" ? "released" : "open");
      if (!hit.length) toast("选中的状态不对", true); else { lsRender(); toast(act === "release" ? "已发布" : "已取消发布"); } return true; }
    if (act === "delete" && lsPage === "posted") { rrUndo(); return true; }
  },
};
// 过账：BC 退货单过账问“收货 / 开票 / 收货并开票”。已全部收货的只剩“开票”
async function roPost() {
  const r = lsRows.find(i => lsPicked.has(i.no)); if (!r) { toast("先选中一张退货单", true); return; }
  const btns = r.received ? [["cancel", "取消"], ["inv", "开票"]] : [["cancel", "取消"], ["rcv", "收货"], ["inv", "开票"], ["both", "收货并开票", "primary"]];
  const a = await lsDialog(`过账 ${r.no}`, btns); if (a === "cancel" || !a) return;
  toast(a === "rcv" ? "已过账：退货收货单 PRR-0003" : a === "inv" ? "已过账：贷项通知单 SCM-004" : "已过账：PRR-0003、SCM-004");
}
// 已过账退货收货单 · 删除 = BC 撤销退货收货（codeunit 5816，只对还没开票的行）
function rrUndo() {
  const r = lsRows.find(i => lsPicked.has(i.no)); if (!r) { toast("先选中一张退货收货单", true); return; }
  if (r.st === "invoiced") { toast(`${r.no} 已开贷项通知单 ${r.memoNo}，不能删除`, true); return; }
  lsDialog(`删除 ${r.no}？${r.order} 回到未收货`, [["cancel", "取消"], ["ok", "删除", "danger"]]).then(v => { if (v === "ok") { RR_POSTED.splice(RR_POSTED.indexOf(r), 1); lsRender(); toast("已删除"); } });
}
