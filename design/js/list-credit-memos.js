// 列表配置（草稿）：销售贷项通知单（未过账 | 已过账）。照 BC 9302 Sales Credit Memos ↔ 144 Posted Sales Credit Memos。
// 数据在 data/documents-B.js（CM_DRAFTS、CM_POSTED）；引擎 js/list.js。默认显示的列 = BC 默认显示的列（客户编号 + 名称并成一列“客户”，另加“币种”）。
const cmDead = i => i.st === "cancelled";
const LIST = {
  key: "销售贷项通知单", sideKey: "ledgerline.salescrmemo.side", unit: "张",
  chips: [["period", "日期"], ["cust", "客户"], ["cur", "币种"], ["st", "状态"]],
  open: no => { location.href = "page-document.html?doc=cm&no=" + encodeURIComponent(no); },
  emptyFb: "选中一张贷项通知单，看这个客户的情况",
  inSum: i => !cmDead(i),
  searchKeys: ["no", "cust", "ref", "src", "applies"],
  pages: {
  draft: { label: "未过账", rows: CM_DRAFTS,
    st: { open: ["draft", "未发布"], released: ["posted", "已发布"], pending: ["warning", "待审批"] },
    stFilter: { open: ["未发布", i => i.st === "open"], released: ["已发布", i => i.st === "released"], pending: ["待审批", i => i.st === "pending"] },
    cols: [{ k: "st", title: "状态", width: 64, lock: true }, { k: "no", title: "编号", width: 76, lock: true }, { k: "cust", title: "客户", width: 130 },
      { k: "ref", title: "外部单据编号", width: 92 }, { k: "contact", title: "联系人", width: 80 }, { k: "date", title: "过账日期", width: 82 },
      { k: "loc", title: "仓库 / 地点", width: 70 }, { k: "assignee", title: "指派的用户 ID", width: 90 }, { k: "due", title: "到期日", width: 82 },
      { k: "cur", title: "币种", width: 44 }, { k: "amt", title: "金额", width: 92, num: true },
      { k: "gross", title: "含税金额", width: 92, num: true, hide: true }, { k: "applies", title: "核销单据编号", width: 90, hide: true }, { k: "memo", title: "过账说明", width: 140, hide: true }],
    acts: `<button class="btn outline" data-ls="post"><i data-i="check"></i>过账</button><button class="btn outline" data-ls="release">发布</button><button class="btn" data-ls="new"><i data-i="plus"></i>新建</button>`,
    more: [["preview", "预览过账"], ["reopen", "取消发布"], ["postsend", "过账并发送"], ["approve", "发送审批"], ["customer", "客户"], ["stats", "统计"], ["delete", "删除", true]],
    bulk: [["post", "过账"], ["release", "发布"], ["reopen", "取消发布"], ["delete", "删除", true]], sums: ["amt"] },
  posted: { label: "已过账", rows: CM_POSTED,
    // BC 的 Paid / Cancelled 并成一个状态点
    st: { unpaid: ["posted", "未付"], partial: ["warning", "部分"], paid: ["success", "已付"], cancelled: ["posted", "已取消"] },
    stFilter: { open: ["未付", i => !cmDead(i) && i.rem !== 0], paid: ["已付", i => !cmDead(i) && i.rem === 0], cancelled: ["已取消", i => cmDead(i)], corrective: ["更正", i => i.corrective] },
    cols: [{ k: "st", title: "状态", width: 64, lock: true }, { k: "no", title: "编号", width: 76, lock: true }, { k: "cust", title: "客户", width: 130 },
      { k: "cur", title: "币种", width: 44 }, { k: "due", title: "到期日", width: 82 }, { k: "amt", title: "金额", width: 92, num: true }, { k: "gross", title: "含税金额", width: 92, num: true },
      { k: "rem", title: "剩余金额", width: 92, num: true }, { k: "corrective", title: "更正", width: 48 }, { k: "loc", title: "仓库 / 地点", width: 70 }, { k: "printed", title: "已打印次数", width: 70, num: true },
      { k: "date", title: "过账日期", width: 82, hide: true }, { k: "applies", title: "核销单据编号", width: 90, hide: true }, { k: "src", title: "预分配编号", width: 82, hide: true }, { k: "memo", title: "过账说明", width: 160, hide: true }],
    acts: `<button class="btn outline" data-ls="edit">修改</button><button class="btn outline" data-ls="print"><i data-i="printer"></i>打印</button><button class="btn outline" data-ls="send">发送</button><button class="btn outline" data-ls="export"><i data-i="download"></i>导出</button>`,
    more: [["delete", "删除", true], ["showinv", "显示已取消 / 更正的发票"], ["apply", "核销"], ["entries", "查找分录"], ["custentries", "客户分类账"], ["email", "发邮件"], ["customer", "客户"], ["stats", "统计"]],
    bulk: [["print", "打印"], ["send", "发送"], ["export", "导出"]], sums: ["amt", "gross", "rem"] },
},
  actText: { post: "过账", release: "发布", reopen: "取消发布", new: "新建贷项通知单（草稿）", preview: "预览过账", postsend: "过账并发送", approve: "发送审批", customer: "打开客户卡片",
    stats: "统计", send: "发送", showinv: "显示已取消 / 更正的发票", apply: "核销（客户分类账 · 核销分录）", custentries: "客户分类账" },
  cell(i, td) {
    if (td("corrective")) td("corrective").textContent = i.corrective ? "是" : "";
    if (td("rem") && cmDead(i)) td("rem").innerHTML = `<span class="muted" title="已被 ${i.newNo || "新发票"} 取消">→ ${i.newNo || ""}</span>`;
    ["amt", "gross"].forEach(k => { if (td(k)) td(k).style.textDecoration = cmDead(i) ? "line-through" : ""; });
  },
  // 信息栏：照 BC 44 的 Customer Statistics FactBox + Customer Details FactBox（精简），加“核销到”那张发票
  factbox(cm) {
    const inv = cm.applies && POSTED.find(i => i.no === cm.applies), mine = POSTED.filter(i => i.cust === cm.cust && i.open !== 0 && i.st !== "cancelled" && i.st !== "corrected");
    const credits = CM_POSTED.filter(m => m.cust === cm.cust && m.rem !== 0);
    return { title: "客户 · " + cm.cust, html: `${inv ? `<div class="fs"><h5>核销到</h5><div class="kv"><span><a class="lk" href="#" data-no="${inv.no}">${inv.no}</a> ${inv.memo}</span></div>
        <div class="kv"><span class="muted">含税金额</span><span class="num">${money(inv.gross, inv.cur)}</span></div><div class="kv"><span class="muted">未收</span><span class="num">${money(inv.open, inv.cur)}</span></div></div>` : ""}
      <div class="fs"><h5>未收的发票</h5>${mine.length ? `<table><thead><tr><th>发票</th><th>到期</th><th class="num">未收</th></tr></thead><tbody>${mine.map(i => `<tr><td><a class="lk" href="#" data-no="${i.no}">${i.no}</a></td><td>${i.due.slice(5)}</td><td class="num">${money(i.open, i.cur)}</td></tr>`).join("")}</tbody></table>` : '<div class="muted">没有</div>'}</div>
      <div class="fs"><h5>未用完的贷项</h5>${credits.map(m => `<div class="kv"><span><a class="lk" href="#" data-no="${m.no}">${m.no}</a></span><span class="num">${money(m.rem, m.cur)} ${m.cur}</span></div>`).join("") || '<div class="muted">没有</div>'}</div>` };
  },
  onAct(act) {
    if (act === "new") { location.href = "page-document.html?doc=cm&new=1"; return true; }
    if (act === "release" || act === "reopen") { lsRelease(act); return true; }   // 同销售发票：不弹确认
    if (act === "edit" || act === "delete") { cmEditDelete(act); return true; }
  },
};
function lsRelease(act) {
  const from = act === "release" ? "open" : "released", to = act === "release" ? "released" : "open";
  const hit = lsRows.filter(i => lsPicked.has(i.no) && i.st === from);
  if (!hit.length) { toast(act === "release" ? "选中的不是“未发布”" : "选中的不是“已发布”", true); return; }
  hit.forEach(i => i.st = to); lsRender(); toast(act === "release" ? "已发布" : "已取消发布");
}
// ---- 已过账的修改 / 删除（界面只说改和删；后台照 BC）----
// 修改 = BC“已过账销售贷项通知单 - 更新”（页面 1354）：只能改 承运商、承运服务、包裹追踪号、过账说明、公司银行账户 → “已保存”。BC 没有“更正贷项通知单”，其它字段只读。
// 删除 = BC 取消（codeunit 1339 / 1334，只对“更正”贷项通知单）：先撤销它和原发票的核销，再按它开一张发票过账冲回；贷项通知单标“已取消”，原发票恢复未收。
const CM_LOCKED_UNTIL = "2026-10-31";
const cmBlock = m => !m.corrective ? ["这张贷项通知单不是冲发票开的，不能删除，请开一张发票冲回", "copyinv", "复制成发票"]
  : m.date <= CM_LOCKED_UNTIL ? ["这个月已结账，请开一张发票冲回", "copyinv", "复制成发票"] : null;
async function cmEditDelete(act) {
  const picked = lsRows.filter(i => lsPicked.has(i.no) && !cmDead(i));
  if (!picked.length) { toast("先选中一张贷项通知单", true); return; }
  if (act === "edit") { location.href = `page-document.html?doc=cm&no=${encodeURIComponent(picked[0].no)}${lsPage === "posted" ? "&edit=1" : ""}`; return; }
  if (lsPage === "posted") {
    const m = picked[0], bad = cmBlock(m);
    if (bad) { lsNotice(m.no, bad); return; }
    if ((await lsDialog(`删除 ${m.no}？${m.applies} 会恢复为未收`, [["cancel", "取消"], ["ok", "删除", "danger"]])) !== "ok") return;
    const n = `PSI-0${122 + CM_POSTED.filter(cmDead).length}`;   // PSI-0121 已被发票“修改”模拟占用
    Object.assign(m, { st: "cancelled", newNo: n }); lsRender(); toastHtml(`已删除（冲回发票 <a class="lk" href="#">${n}</a>）`); return;
  }
  if ((await lsDialog(picked.length > 1 ? `删除 ${picked.length} 张贷项通知单？` : `删除 ${picked[0].no}？`, [["cancel", "取消"], ["ok", "删除", "danger"]])) !== "ok") return;
  picked.forEach(i => CM_DRAFTS.splice(CM_DRAFTS.indexOf(i), 1)); lsPicked.clear(); lsRender(); toast(picked.length > 1 ? `已删除 ${picked.length} 张` : "已删除");
}
function lsNotice(no, [line, act, label]) {   // 同销售发票：一句话 + 一个按钮
  const ov = $("lsDlg");
  ov.innerHTML = `<div class="dialog notice" role="dialog" aria-modal="true" style="max-width:380px"><p>${icon("alert")}<span><b>${no}</b>：${line}</span></p>
    <div class="foot"><button class="btn ghost" data-dlg="cancel">知道了</button><button class="btn" data-dlg="${act}">${label}</button></div></div>`;
  ov.hidden = false;
  ov.onclick = e => { const b = e.target.closest("[data-dlg]"); if (!b && e.target !== ov) return; ov.hidden = true; if (b && b.dataset.dlg !== "cancel") toast(`新建销售发票，从 ${no} 复制行（样张不做事）`); };
}
