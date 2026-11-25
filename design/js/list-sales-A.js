// 报价 / 订单 / 框架订单清单共用的动作（在 list-quotes.js、list-orders.js、list-blanket.js 之前加载；引擎 js/list.js 最后加载）。
// 规则同销售发票清单（js/list-invoices.js）：发布 / 取消发布不弹确认；删除一行红色确认；BC 拒绝时一句话 + 一个按钮。
let aSeq = { SO: 58, SDI: 121, PSS: 36, SI: 122 };   // 样张的下一个编号（SDI-120 是新草稿样张，SI-121 被发票“修改”模拟占用）
const aNext = p => `${p}-${String(aSeq[p]++).padStart(p === "SI" || p === "SDI" ? 3 : 4, "0")}`;
const aPicked = () => lsRows.filter(i => lsPicked.has(i.no));
const aLink = no => `<a class="lk" href="#" data-no="${no}">${no}</a>`;

// 发布 / 取消发布（BC Release / Reopen）
function aRelease(act, noun) {
  const from = act === "release" ? "open" : "released", to = act === "release" ? "released" : "open";
  const picked = aPicked(), hit = picked.filter(i => i.st === from);
  if (!picked.length) { toast(`先选中一张${noun}`, true); return; }
  if (!hit.length) { toast(act === "release" ? `选中的${noun}不是“未发布”` : `选中的${noun}不是“已发布”`, true); return; }
  hit.forEach(i => i.st = to); lsRender(); toast(act === "release" ? "已发布" : "已取消发布");
}
// 删除未过账单据：一行红色确认（BC：报价、订单、框架订单都能直接删）
async function aDelete(arr, noun) {
  const picked = aPicked(); if (!picked.length) { toast(`先选中一张${noun}`, true); return; }
  const r = await lsDialog(picked.length > 1 ? `删除 ${picked.length} 张${noun}？` : `删除 ${picked[0].no}？`, [["cancel", "取消"], ["ok", "删除", "danger"]]);
  if (r !== "ok") return;
  picked.forEach(i => arr.splice(arr.indexOf(i), 1)); lsPicked.clear(); lsRender(); toast(picked.length > 1 ? `已删除 ${picked.length} 张` : "已删除");
}
// 一句话提示 + 一个按钮（同 list-invoices.js 的 lsNotice）
function aNotice(no, line, act, label) {
  const ov = $("lsDlg");
  ov.innerHTML = `<div class="dialog notice" role="dialog" aria-modal="true" style="max-width:380px"><p>${icon("alert")}<span><b>${no}</b>：${line}</span></p>
    <div class="foot"><button class="btn ghost" data-dlg="cancel">知道了</button>${act ? `<button class="btn" data-dlg="${act}">${label}</button>` : ""}</div></div>`;
  ov.hidden = false;
  ov.onclick = e => { const b = e.target.closest("[data-dlg]"); if (!b && e.target !== ov) return; ov.hidden = true; if (b && b.dataset.dlg !== "cancel") toast(`${label}（样张不做事）`); };
}
// 待审批的单据：BC（Approvals Mgmt. PrePostApprovalCheckSales）不让过账、生成订单 / 发票
const aPendingBlock = (i, verb) => i.st === "pending" ? (aNotice(i.no, `等审批，审批完才能${verb}`, "", ""), true) : false;
