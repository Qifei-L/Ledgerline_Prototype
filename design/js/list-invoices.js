// 列表配置：销售发票（未过账 | 已过账）。数据在 data/invoices.js；引擎在 js/list.js（在这个文件之后加载）
const dead = i => i.st === "cancelled" || i.st === "corrected";   // 已取消、已更正：被贷项通知单抵消了
const LIST = {
  key: "销售发票", sideKey: "ledgerline.salesinvoice.side", unit: "张",
  chips: [["period", "日期"], ["cust", "客户"], ["cur", "币种"], ["st", "状态"]],
  open: no => { location.href = "page-document.html?no=" + encodeURIComponent(no); },
  emptyFb: "选中一张发票，看这个客户的情况",
  inSum: i => !dead(i),
  pages: {
  draft: { label: "未过账", rows: DRAFTS,
    st: { open: ["draft", "未发布"], released: ["posted", "已发布"], pending: ["warning", "待审批"] },
    stFilter: { open: ["未发布", i => i.st === "open"], released: ["已发布", i => i.st === "released"], pending: ["待审批", i => i.st === "pending"] },
    cols: [{ k: "st", title: "状态", width: 64, lock: true }, { k: "no", title: "单据编号", width: 76, lock: true }, { k: "date", title: "单据日期", width: 82 },
      { k: "due", title: "到期日", width: 82 }, { k: "cust", title: "客户", width: 130 }, { k: "cur", title: "币种", width: 44 }, { k: "amt", title: "金额", width: 96, num: true }, { k: "gross", title: "含税金额", width: 96, num: true },
      { k: "ref", title: "外部单据编号", width: 96, hide: true }, { k: "memo", title: "描述", width: 140, hide: true }],
    acts: `<button class="btn outline" data-ls="post"><i data-i="check"></i>过账</button><button class="btn outline" data-ls="release">发布</button><button class="btn outline" data-ls="print"><i data-i="printer"></i>打印</button><button class="btn" data-ls="new"><i data-i="plus"></i>新建</button>`,
    more: [["preview", "预览过账"], ["reopen", "取消发布"], ["copy", "复制"], ["delete", "删除", true], ["approve", "发送审批"], ["email", "发邮件"]],
    bulk: [["post", "过账"], ["release", "发布"], ["reopen", "取消发布"], ["print", "打印"], ["delete", "删除", true]], sums: ["amt", "gross"] },
  posted: { label: "已过账", rows: POSTED,
    st: { unpaid: ["posted", "未收"], partial: ["warning", "部分收款"], paid: ["success", "已收清"], overdue: ["danger", "逾期"], cancelled: ["posted", "已取消"], corrected: ["posted", "已更正"] },
    stFilter: { overdue: ["逾期", i => !dead(i) && i.open !== 0 && i.due < TODAY], open: ["未收清", i => !dead(i) && i.open !== 0], paid: ["已收清", i => !dead(i) && i.open === 0],
      cancelled: ["已取消", i => i.st === "cancelled"], corrected: ["已更正", i => i.st === "corrected"] },
    cols: [{ k: "st", title: "状态", width: 72, lock: true }, { k: "no", title: "单据编号", width: 82, lock: true }, { k: "date", title: "过账日期", width: 82 },
      { k: "due", title: "到期日", width: 82 }, { k: "cust", title: "客户", width: 116 }, { k: "cur", title: "币种", width: 44 }, { k: "amt", title: "金额", width: 92, num: true }, { k: "gross", title: "含税金额", width: 92, num: true },
      { k: "open", title: "未收", width: 92, num: true }, { k: "src", title: "原单据编号", width: 90, hide: true }, { k: "memo", title: "描述", width: 140, hide: true }],
    acts: `<button class="btn" data-ls="receive">收款</button><button class="btn outline" data-ls="edit">修改</button><button class="btn outline" data-ls="print"><i data-i="printer"></i>打印</button><button class="btn outline" data-ls="export"><i data-i="download"></i>导出</button>`,
    more: [["delete", "删除", true], ["credit", "开贷项通知单"], ["copy", "复制"], ["entries", "查找分录"], ["custentries", "客户分录"], ["email", "发邮件"]],
    bulk: [["receive", "收款"], ["edit", "修改"], ["print", "打印"], ["export", "导出"], ["delete", "删除", true]], sums: ["amt", "gross", "open"] },
},
  actText: { post: "过账", release: "发布", reopen: "取消发布", print: "打印", export: "导出到 Excel", credit: "开贷项通知单", receive: "收款", new: "新建发票（草稿）", preview: "预览过账",
  copy: "复制成新草稿", approve: "发送审批", email: "发邮件", entries: "查找分录", custentries: "客户分录" },
  bulkFilter: (a, picked) => (a !== "edit" || picked.length === 1) && (a !== "release" || picked.some(i => i.st === "open")) && (a !== "reopen" || picked.some(i => i.st === "released")),
  cell(i, td) {   // 已取消 / 已更正：“未收”列写去向，金额划掉；逾期的未收红字
    if (td("open")) {
      td("open").style.color = i.st === "overdue" ? "var(--danger)" : "";
      if (i.st === "corrected") td("open").innerHTML = `<a class="lk" data-no="${i.newNo}" title="已更正为 ${i.newNo}（${i.memoNo} 冲掉原发票）">→ ${i.newNo}</a>`;
      else if (i.st === "cancelled") td("open").innerHTML = `<span class="muted" title="${i.memoNo} 整张抵消">${i.memoNo} 抵消</span>`;
    }
    ["amt", "gross"].forEach(k => { if (td(k)) td(k).style.textDecoration = dead(i) ? "line-through" : ""; });
  },
  factbox(inv) {
  const mine = POSTED.filter(i => i.cust === inv.cust && !dead(i) && i.open !== 0);
  return { title: "客户 · " + inv.cust, html: `<div class="fs"><h5>余额</h5>${sums(mine, "open").split(" · ").filter(Boolean).map(s => `<div class="kv"><span class="muted">未收</span><span class="num">${s}</span></div>`).join("") || '<div class="muted">没有未收</div>'}
      ${mine.some(i => i.st === "overdue") ? `<div class="kv"><span class="muted">其中逾期</span><span class="num" style="color:var(--danger)">${sums(mine.filter(i => i.st === "overdue"), "open")}</span></div>` : ""}</div>
    <div class="fs"><h5>未收的发票</h5>${mine.length ? `<table><thead><tr><th>发票</th><th>到期</th><th class="num">未收</th></tr></thead><tbody>${mine.map(i => `<tr><td><a class="lk" href="#" data-no="${i.no}">${i.no}</a></td><td>${i.due.slice(5)}</td><td class="num">${money(i.open, i.cur)}</td></tr>`).join("")}</tbody></table>` : '<div class="muted">没有</div>'}</div>
    <div class="fs"><h5>最近收款</h5>${(PAYS[inv.cust] || []).map(([d, no, a, c]) => `<div class="kv"><span>${d.slice(5)} <a class="lk" href="#">${no}</a></span><span class="num">${money(a, c)} ${c}</span></div>`).join("") || '<div class="muted">没有</div>'}</div>` };
  },
  onAct(act) {
    if (act === "new") { location.href = "page-document.html?new=1"; return true; }
    if (act === "credit") { const p = lsRows.find(i => lsPicked.has(i.no)); if (!p) toast("先选中一张发票", true); else location.href = "page-document.html?doc=cm&new=1&from=" + encodeURIComponent(p.no); return true; }
    if (act === "edit" || act === "delete") { lsEditDelete(act); return true; }
    if (act === "release" || act === "reopen") { lsRelease(act); return true; }
  },
};
// 发布 / 取消发布（BC Release / Reopen）：不弹确认，直接改状态
function lsRelease(act) {
  const from = act === "release" ? "open" : "released", to = act === "release" ? "released" : "open";
  const picked = lsRows.filter(i => lsPicked.has(i.no)), hit = picked.filter(i => i.st === from);
  if (!picked.length) { toast("先选中一张发票", true); return; }
  if (!hit.length) { toast(act === "release" ? "选中的发票不是“未发布”" : "选中的发票不是“已发布”", true); return; }
  hit.forEach(i => i.st = to); lsRender(); toast(act === "release" ? "已发布" : "已取消发布");
}
// ---- 修改 / 删除：用户看到的就是普通的改和删，不讲后台怎么记账 ----
// 后台（给我们看）：已过账的修改 = BC 更正（贷项通知单冲销 + 新发票），删除 = BC 取消（贷项通知单抵消、原发票标“已取消”）
let memoSeq = 4, psiSeq = 121;
const nextMemo = () => `SCM-${String(memoSeq++).padStart(3, "0")}`;
// BC 不让改 / 删的两种情况：一句话 + 一个按钮，不解释
const LOCKED_UNTIL = "2026-10-31";   // 样张假设：10 月及以前已结账
const blockOf = (i, verb) => i.gross - i.open > 0 ? [`这张发票已收款，先撤销收款再${verb}`, "unapply", "撤销收款"]
  : i.date <= LOCKED_UNTIL ? ["这个月已结账，请开贷项通知单调整", "credit", "开贷项通知单"] : null;
function lsNotice(no, [line, act, label]) {
  const ov = $("lsDlg");
  ov.innerHTML = `<div class="dialog notice" role="dialog" aria-modal="true" style="max-width:380px"><p>${icon("alert")}<span><b>${no}</b>：${line}</span></p>
    <div class="foot"><button class="btn ghost" data-dlg="cancel">知道了</button><button class="btn" data-dlg="${act}">${label}</button></div></div>`;
  ov.hidden = false;
  ov.onclick = e => { const b = e.target.closest("[data-dlg]"); if (!b && e.target !== ov) return; ov.hidden = true;
    if (b && b.dataset.dlg === "credit") { location.href = "page-document.html?doc=cm&new=1&from=" + encodeURIComponent(no); return; }   // = BC Create Corrective Credit Memo
    if (b && b.dataset.dlg !== "cancel") toast(`打开 ${no} 的收款核销（样张不做事）`); };
}
async function lsEditDelete(act) {
  const picked = lsRows.filter(i => lsPicked.has(i.no) && !dead(i));
  if (!picked.length) { toast("先选中一张发票", true); return; }
  if (lsPage === "posted") { const bad = picked.find(i => blockOf(i, "")); if (bad) { lsNotice(bad.no, blockOf(bad, act === "edit" ? "改" : "删")); return; } }
  if (act === "edit") { location.href = `page-document.html?no=${encodeURIComponent(picked[0].no)}${lsPage === "posted" ? "&edit=1" : ""}`; return; }
  const r = await lsDialog(picked.length > 1 ? `删除 ${picked.length} 张发票？` : `删除 ${picked[0].no}？`, [["cancel", "取消"], ["ok", "删除", "danger"]]);
  if (r !== "ok") return;
  if (lsPage === "draft") picked.forEach(i => DRAFTS.splice(DRAFTS.indexOf(i), 1));
  else picked.forEach(i => Object.assign(i, { st: "cancelled", open: 0, memoNo: nextMemo() }));
  lsPicked.clear(); lsRender(); toast(picked.length > 1 ? `已删除 ${picked.length} 张` : "已删除");
}
// 模拟“修改后保存”：只改 BC 1355 那组字段（到期日、承诺付款日、争议状态、备注、您的参考号、付款方式…）只说“已保存”；
// 改了别的（外部单据编号、金额…），后台一次做完 取消 + 新发票 + 过账，就说“已保存为 PSI-0121”
function lsSimSave(no, kind) {
  if (lsPage !== "posted") lsOpenPage("posted");
  const i = POSTED.find(x => x.no === no); if (!i || dead(i)) { toast(`${no} 已经删除或改过了`, true); return; }
  const bad = blockOf(i, "改"); if (bad) { lsNotice(no, bad); return; }
  if (kind === "fields") { toast("已保存"); return; }
  const n = `PSI-0${psiSeq++}`;
  POSTED.push({ ...i, no: n, date: TODAY, open: i.gross, st: i.due < TODAY ? "overdue" : "unpaid", memoNo: undefined, newNo: undefined });
  Object.assign(i, { st: "corrected", open: 0, memoNo: nextMemo(), newNo: n });
  lsPicked = new Set([n]); lsRender(); toastHtml(`已保存为 <a class="lk" href="#" data-no="${n}">${n}</a>`);
}
document.querySelectorAll("[data-try]").forEach(b => b.onclick = () => {
  if (b.dataset.act === "save") { lsSimSave(b.dataset.try, b.dataset.kind); return; }
  if (lsPage !== "posted") lsOpenPage("posted");
  lsPicked = new Set([b.dataset.try]); lsPaint(); lsEditDelete(b.dataset.act);
});
