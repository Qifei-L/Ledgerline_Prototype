// 列表配置：销售订单（未过账 = BC 页面 9305 Sales Order List | 已过账 = BC 页面 142 Posted Sales Shipments）。
// 数据在 data/documents-A.js（ORDERS、SHIPMENTS）；共用动作 js/list-sales-A.js；信息栏 js/factbox-A.js；引擎 js/list.js 最后加载。
// 默认显示的列 = BC 默认可见的列（状态放最前，见 spec.md 偏离 1）；BC 里 Visible = false 的放列设置。
const LIST = {
  key: "销售订单", sideKey: "ledgerline.salesorder.side", unit: "张",
  chips: [["period", "日期"], ["cust", "客户"], ["cur", "币种"], ["st", "状态"]],
  searchKeys: ["no", "custNo", "cust", "ref", "memo", "orderNo", "quoteNo", "blanketNo", "tracking"],
  open: no => { location.href = "page-document.html?no=" + encodeURIComponent(no); },
  emptyFb: "选中一张订单，看这个客户的情况",
  pages: {
  draft: { label: "未过账", rows: ORDERS, st: A_ST,
    // 视图照 BC 9305 的 views：未发布的销售订单、已发布、可以发货、部分发货、已延迟、已发货未开票；另加待审批
    stFilter: { ...A_ST_FILTER, ready: ["可以发货", i => i.ready], partial: ["部分发货", i => i.st === "released" && i.shipped && !i.complete],
      late: ["已延迟", i => i.late], sni: ["已发货未开票", i => i.sni !== 0] },
    cols: [{ k: "st", title: "状态", width: 64, lock: true }, { k: "no", title: "编号", width: 70, lock: true },
      { k: "custNo", title: "客户编号", width: 64 }, { k: "cust", title: "客户名称", width: 130 }, { k: "ref", title: "外部单据编号", width: 90 },
      { k: "location", title: "地点代码", width: 70 }, { k: "assignee", title: "指派用户", width: 80 }, { k: "docDate", title: "单据日期", width: 82 },
      { k: "complete", title: "完全发货", width: 60 },
      { k: "sniBase", title: "已发货未开票金额（本币）", width: 140, num: true, cur: "USD" }, { k: "sni", title: "已发货未开票金额（本币，含税）", width: 170, num: true, cur: "USD" },
      { k: "amt", title: "金额", width: 96, num: true }, { k: "gross", title: "含税金额", width: 96, num: true },
      // BC 里默认不显示的列
      { k: "postDate", title: "过账日期", width: 82, hide: true }, { k: "quoteNo", title: "报价编号", width: 70, hide: true }, { k: "blanketNo", title: "框架订单编号", width: 84, hide: true },
      { k: "cur", title: "币种代码", width: 60, hide: true }, { k: "due", title: "到期日", width: 82, hide: true }, { k: "shipDate", title: "发货日期", width: 82, hide: true },
      { k: "memo", title: "描述", width: 160, hide: true }],
    acts: `<button class="btn outline" data-ls="post"><i data-i="check"></i>过账</button><button class="btn outline" data-ls="release">发布</button><button class="btn outline" data-ls="print"><i data-i="printer"></i>打印</button><button class="btn" data-ls="new"><i data-i="plus"></i>新建</button>`,
    more: [["preview", "预览过账"], ["reopen", "取消发布"], ["email", "发邮件确认"], ["pick", "打印拣货单"], ["stats", "统计"], ["shipments", "发货单"], ["invoices", "发票"],
      ["copy", "复制单据"], ["approve", "发送审批"], ["delete", "删除", true]],
    bulk: [["post", "过账"], ["release", "发布"], ["reopen", "取消发布"], ["print", "打印"], ["delete", "删除", true]], sums: ["amt", "gross", "sniBase"] },
  posted: { label: "已过账", rows: SHIPMENTS,
    // BC 发货单没有状态；这里是从行推出来的“开票情况”（spec.md 偏离 3）
    st: { notinv: ["posted", "未开票"], partinv: ["warning", "部分开票"], invoiced: ["success", "已开票"], undone: ["posted", "已撤销"] },
    stFilter: { notinv: ["未开票", i => i.st === "notinv" || i.st === "partinv"], invoiced: ["已开票", i => i.st === "invoiced"], undone: ["已撤销", i => i.st === "undone"] },
    cols: [{ k: "st", title: "状态", width: 64, lock: true }, { k: "no", title: "编号", width: 76, lock: true },
      { k: "custNo", title: "客户编号", width: 64 }, { k: "cust", title: "客户名称", width: 140 }, { k: "cur", title: "币种代码", width: 60 },
      { k: "location", title: "地点代码", width: 70 }, { k: "printed", title: "打印次数", width: 60 },
      // BC 里默认不显示的列；订单编号、发票编号不在 BC 142 上（表 110 有订单编号），放列设置
      { k: "date", title: "过账日期", width: 82, hide: true }, { k: "shipDate", title: "发货日期", width: 82, hide: true }, { k: "ref", title: "外部单据编号", width: 90, hide: true },
      { k: "agent", title: "承运商代码", width: 70, hide: true }, { k: "tracking", title: "包裹追踪号", width: 100, hide: true },
      { k: "orderNo", title: "订单编号", width: 70, hide: true }, { k: "invNo", title: "发票编号", width: 76, hide: true }, { k: "memo", title: "描述", width: 160, hide: true }],
    acts: `<button class="btn outline" data-ls="edit">修改</button><button class="btn outline" data-ls="print"><i data-i="printer"></i>打印</button><button class="btn outline" data-ls="export"><i data-i="download"></i>导出</button>`,
    more: [["delete", "删除", true], ["entries", "查找分录"], ["stats", "统计"], ["track", "追踪包裹"], ["email", "发邮件"]],
    bulk: [["edit", "修改"], ["print", "打印"], ["export", "导出"], ["delete", "删除", true]], sums: [] },
  },
  actText: { post: "过账", preview: "预览过账", release: "发布", reopen: "取消发布", print: "打印确认单", new: "新建订单", email: "发邮件确认", pick: "打印拣货单",
    stats: "统计", shipments: "发货单", invoices: "发票", copy: "复制单据", approve: "发送审批", track: "追踪包裹", entries: "查找分录", export: "导出到 Excel" },
  bulkFilter: (a, picked) => (a !== "edit" || picked.length === 1) && (a !== "release" || picked.some(i => i.st === "open")) && (a !== "reopen" || picked.some(i => i.st === "released")),
  cell(i, td) {
    if (td("complete")) td("complete").textContent = i.complete ? "是" : "";
    if (td("shipDate")) td("shipDate").style.color = i.late ? "var(--danger)" : "";
    if (td("printed")) td("printed").textContent = String(i.printed);
    if (lsPage === "posted" && i.st === "undone" && td("no")) td("no").style.textDecoration = "line-through";
  },
  factbox(d) {
    if (lsPage === "draft") return { title: "客户 · " + d.cust, html: aCustStats(d.custNo) + aCustDetails(d.custNo) };   // BC 9305：Customer Statistics + Customer Details
    // 已过账发货单：BC 142 只有附件和备注；这里给出处（订单、发票）和客户（偏离 4）
    return { title: "发货单 · " + d.no, html: `<div class="fs"><h5>来源和去向</h5><div class="kv"><span class="muted">订单</span><span>${ORDERS.some(o => o.no === d.orderNo) ? aLink(d.orderNo) : d.orderNo + "（已全部开票，订单已删除）"}</span></div>
      <div class="kv"><span class="muted">发票</span><span>${d.invNo ? `<a class="lk" href="page-document.html?no=${d.invNo}">${d.invNo}</a>` : "还没开票"}</span></div>
      ${d.tracking ? `<div class="kv"><span class="muted">包裹追踪号</span><span>${d.agent} · ${d.tracking}</span></div>` : ""}</div>` + aCustDetails(d.custNo) };
  },
  onAct(act) {
    if (act === "new") { location.href = "page-document.html?new=order"; return true; }
    if (act === "release" || act === "reopen") { aRelease(act, "订单"); return true; }
    if (act === "post") { aPostOrders(); return true; }
    if (act === "delete") { lsPage === "draft" ? aDelete(ORDERS, "订单") : aUndoShipment(); return true; }
    if (act === "edit") { const p = aPicked(); if (p.length !== 1) { toast("先选中一张发货单", true); return true; }
      if (p[0].st === "undone") { toast(`${p[0].no} 已撤销，不能再改`, true); return true; }
      location.href = `page-document.html?no=${encodeURIComponent(p[0].no)}&edit=1`; return true; }
  },
};
// 过账（BC codeunit 81 Sales-Post (Yes/No) → Posting Selection Management）：先选 发货 / 开票 / 发货并开票（默认发货并开票）
// 发货 → 已过账销售发货单 PSS-…；开票 → 已过账销售发票 PSI-…（只开已发货未开票的数量）；全部发完、开完的订单 BC 自动删除
async function aPostOrders() {
  const picked = aPicked(); if (!picked.length) { toast("先选中一张订单", true); return; }
  const bad = picked.find(i => i.st === "pending"); if (bad) { aPendingBlock(bad, "过账"); return; }
  const r = await lsDialog(picked.length > 1 ? `过账 ${picked.length} 张订单` : `过账 ${picked[0].no}`, [["cancel", "取消"], ["ship", "发货"], ["invoice", "开票"], ["ok", "发货并开票", ""]]);
  if (r === "cancel") return;
  const made = [];
  picked.forEach(o => {
    const ship = r !== "invoice", inv = r !== "ship";
    if (inv && !ship && o.sni === 0) return;   // 只开票但没有已发货未开票的：BC 提示“没有可过账的内容”
    let s = null; if (ship && !o.complete) { s = aNext("PSS"); SHIPMENTS.push({ no: s, date: A_TODAY, custNo: o.custNo, cust: o.cust, cur: o.cur, location: o.location, printed: 0, orderNo: o.no, src: o.no, ref: o.ref, shipDate: A_TODAY, agent: "", tracking: "", st: inv ? "invoiced" : "notinv", invNo: "", memo: o.memo }); }
    let v = null; if (inv) { v = aNext("PSI"); if (s) SHIPMENTS[SHIPMENTS.length - 1].invNo = v; SHIPMENTS.filter(x => x.orderNo === o.no && x.st === "notinv").forEach(x => { x.st = "invoiced"; x.invNo = v; }); }
    if ((ship && inv) || (inv && o.complete)) ORDERS.splice(ORDERS.indexOf(o), 1);   // 全部发完、开完：订单删除（同 BC）
    else if (ship) Object.assign(o, { st: "released", shipped: true, complete: true, sni: aLcy(o.gross, o.cur), sniBase: aLcy(o.amt, o.cur), ready: false, late: false });
    else Object.assign(o, { sni: 0, sniBase: 0 });
    made.push([s, v].filter(Boolean).map(aLink).join("、"));
  });
  lsPicked.clear(); lsRender();
  if (!made.filter(Boolean).length) { toast("没有可过账的内容（还没发货）", true); return; }
  toastHtml(`已过账为 ${made.filter(Boolean).join("；")}`);
}
// 删除已过账发货单 = BC 撤销发货（Undo Shipment，codeunit 5815）：每行加负数更正行，订单的已发货数量退回。
// BC 拒绝：已开票（先开退货单 / 贷项通知单）；所在期间已结账。
const A_LOCKED_UNTIL = "2026-10-31";
async function aUndoShipment() {
  const picked = aPicked().filter(i => i.st !== "undone"); if (!picked.length) { toast("先选中一张发货单", true); return; }
  const inv = picked.find(i => i.st === "invoiced" || i.st === "partinv"); if (inv) { aNotice(inv.no, "这张发货单已开票，请开销售退货单", "return", "开销售退货单"); return; }
  const lk = picked.find(i => i.date <= A_LOCKED_UNTIL); if (lk) { aNotice(lk.no, "这个月已结账，请开销售退货单", "return", "开销售退货单"); return; }
  const r = await lsDialog(picked.length > 1 ? `删除 ${picked.length} 张发货单？` : `删除 ${picked[0].no}？`, [["cancel", "取消"], ["ok", "删除", "danger"]]);
  if (r !== "ok") return;
  picked.forEach(s => { s.st = "undone"; const o = ORDERS.find(x => x.no === s.orderNo); if (o) Object.assign(o, { complete: false, sni: 0, sniBase: 0, shipped: SHIPMENTS.some(x => x.orderNo === o.no && x.st !== "undone") }); });
  lsRender(); toast(picked.length > 1 ? `已删除 ${picked.length} 张` : "已删除");
}
