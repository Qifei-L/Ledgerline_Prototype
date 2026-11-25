// 银行账户卡片：照 BC 页面 370 Bank Account Card。快速选项卡、字段、重要性（Promoted / Standard / Additional）照 BC；渲染同 js/page-customer-card.js、js/page-item-card.js：
// 字段 [键, 标签, 重要性 P/S/A, 类型（空 = 文本；ro = 只读金额；rot = 只读文本；link = 只读金额，点开分录；money = 金额输入）]；["—", 小标题] = BC 的子分组。Additional 放在“显示更多”里。
// BC 没写 Importance 的 = Standard（S）。不放：银行账户链接状态（只在启用银行对账单服务时显示）、县（柬埔寨地址不用）、“过账”和“转账”里重复的银行分行编号 / 银行账号 / 电话号码（Visible = false）、
// 已传输支票、正向支付导出代码（Visible = false，北美功能）。搜索名称、最低余额 BC 是 Visible = false，业主要，放在“显示更多”里。
// 改了字段就保存（BC 卡片自动保存），提示“已保存”。数据在 data/firm.js 的 BANK_ACCTS。
const q = new URLSearchParams(location.search), isNew = q.get("new") === "1";
const bank = isNew ? { ...BANK_ACCTS[0], no: "", name: "", searchName: "", bankAccNo: "", swift: "", homePage: "", address: "", postCode: "", city: "", entries: [], balance: 0, balanceLcy: 0,
    lastStmtNo: "", lastPmtStmtNo: "", balLastStmt: 0, importFormat: "", openRec: "", openPmtRec: "", modified: FIRM.workDate, postingGroup: "BANK" } : (bankByNo(q.get("no")) || BANK_ACCTS[0]);
const BOOL = new Set(["blocked", "defaultForCur", "icEnable", "disableAutoMatch", "disableRecOpt"]);
const OPT = { curCode: ["", "THB"], postingGroup: Object.keys(BANK_PG), country: ["KH", "TH", "VN", "CN"], tolType: ["百分比", "金额"], importFormat: ["", "ABA-CSV", "LL-BANK-CSV"], exportFormat: [""] };
const TABS = [
  { id: "gen", title: "常规", open: true, fields: [["no", "编号", "S", isNew ? "" : "rot"], ["name", "名称", "P"], ["bankBranchNo", "银行分行编号", "S"], ["bankAccNo", "银行账号", "P"],
    ["searchName", "搜索名称", "A"], ["balance", "余额", "P", "link"], ["balanceLcy", "余额（本币）", "A", "link"], ["minBal", "最低余额", "A", "money"], ["ourContact", "我方联系人代码", "A"],
    ["blocked", "冻结", "S"], ["sepaDd", "SEPA 直接借记导出格式", "A"], ["ctMsgNos", "贷记转账消息编号规则", "A"], ["ddMsgNos", "直接借记消息编号规则", "A"], ["creditorNo", "债权人编号", "A"],
    ["clearStd", "银行清算标准", "A"], ["clearCode", "银行清算代码", "A"], ["defaultForCur", "用作币种的默认账户", "A"], ["icEnable", "启用公司间交易", "A"], ["modified", "上次修改日期", "A", "rot"],
    ["—", "付款匹配"], ["disableAutoMatch", "禁用自动付款匹配", "A"], ["disableRecOpt", "禁用银行对账优化", "A"],
    ["—", "付款匹配容差"], ["tolType", "匹配容差类型", "A"], ["tolValue", "匹配容差值", "A"]] },
  { id: "comm", title: "通信", fields: [["address", "地址", "S"], ["address2", "地址 2", "S"], ["postCode", "邮政编码", "S"], ["city", "城市", "S"], ["country", "国家/地区代码", "S"],
    ["phone", "电话号码", "S"], ["mobile", "手机号码", "S"], ["contact", "联系人", "S"], ["fax", "传真号码", "A"], ["email", "电子邮件", "P"], ["homePage", "主页", "S"]] },
  { id: "post", title: "过账", fields: [["curCode", "币种代码", "P"], ["lastCheckNo", "上次支票编号", "S"], ["transitNo", "中转编号", "S"], ["lastStmtNo", "上次对账单编号", "P"],
    ["lastPmtStmtNo", "上次付款对账单编号", "S"], ["pmtRecNos", "付款对账编号规则", "S"], ["balLastStmt", "上次对账单余额", "P", "money"], ["postingGroup", "银行账户过账组", "P"]] },
  { id: "xfer", title: "转账", fields: [["transitNo", "中转编号", "S"], ["swift", "SWIFT 代码", "P"], ["iban", "IBAN", "P"], ["importFormat", "银行对账单导入格式", "S"], ["exportFormat", "付款导出格式", "S"]] },
];
const tOpen = Object.fromEntries(TABS.map(t => [t.id, !!t.open])), tMore = {};
const show = v => v === undefined || v === null || v === "" ? "" : v;
function ctl([k, label, imp, type]) {
  const v = bank[k];
  if (type === "ro") return `<div class="ro num">${money(+v || 0, bank.cur)}</div>`;
  if (type === "link") return `<div class="ro num"><a class="lk" href="#" data-bk="entries">${money(+v || 0, k === "balanceLcy" ? FIRM.lcy : bank.cur)}</a></div>`;
  if (type === "rot") return `<div class="ro">${show(v) === "" ? '<span class="muted">—</span>' : v}</div>`;
  if (type === "money") return `<div class="affix"><input class="input num" data-k="${k}" value="${money(+v || 0, bank.cur)}"><span class="sfx">${bank.cur}</span></div>`;
  if (BOOL.has(k)) return `<label class="tgl"><input type="checkbox" data-k="${k}" ${v === "是" ? "checked" : ""}><span></span><em>${v === "是" ? "是" : "否"}</em></label>`;
  if (k === "postingGroup") return `<select class="input" data-k="${k}">${OPT[k].map(o => `<option value="${o}" ${o === v ? "selected" : ""}>${o} → ${BANK_PG[o]}${o === "BANK-THB" ? "（样张）" : ""}</option>`).join("")}</select>`;
  if (OPT[k]) return `<select class="input" data-k="${k}">${[...new Set([...OPT[k], show(v)])].map(o => `<option value="${o}" ${o === show(v) ? "selected" : ""}>${o || (k === "curCode" ? `（本币 ${FIRM.lcy}）` : "—")}</option>`).join("")}</select>`;
  return `<input class="input ${k === "name" && !v ? "missing" : ""}" data-k="${k}" value="${show(v)}" autocomplete="off">`;
}
// 收起时一行摘要 = 这个选项卡的 Promoted 字段（BC 收起的快速选项卡上显示 Promoted 字段）
const summary = t => t.fields.filter(f => f[2] === "P" && f[0] !== "—").map(f => f[3] === "money" || f[3] === "link" ? money(+bank[f[0]] || 0, bank.cur) : f[0] === "curCode" ? bankCurText(bank) : show(bank[f[0]]) || "—").join(" · ");
function renderTabs() {
  $("ccTabs").innerHTML = TABS.map(t => {
    const open = tOpen[t.id], more = t.fields.filter(f => f[2] === "A");
    const fields = t.fields.filter(f => f[0] === "—" || f[2] !== "A" || tMore[t.id]);
    const body = fields.map(f => f[0] === "—" ? `<div class="dsub">${f[1]}</div>` : `<div class="dfield"><label>${f[1]}</label>${ctl(f)}</div>`).join("")
      .replace(/<div class="dsub[^"]*">[^<]*<\/div>(?=(<div class="dsub|$))/g, "");   // 子分组里没有显示的字段就不要标题
    return `<section class="ftab ${open ? "" : "closed"}" data-t="${t.id}"><div class="fh2" data-tt="${t.id}" role="button" tabindex="0" aria-expanded="${open}">${icon("down")}<span>${t.title}</span>${open ? "" : `<span class="fsum">${summary(t)}</span>`}</div>
      <div class="dform">${body}</div>
      ${more.length ? `<div class="dmore"><button class="btn more-t ${tMore[t.id] ? "open" : ""}" data-tm="${t.id}">${tMore[t.id] ? "显示更少" : "显示更多"}</button></div>` : ""}</section>`;
  }).join("");
}
// 信息栏：BC 370 只有系统的链接、备注，没有银行账户统计 FactBox → 放按月收付、最近的分录、对账情况（js/bank-account.js 的 bankFb）；可以收起，记住开 / 收
function renderFb() { $("fbCcBody").innerHTML = bankFb(bank); }
function render() {
  $("ccTitle").textContent = isNew ? "新建银行账户" : `${bank.no} · ${bank.name}`; document.title = (isNew ? "新建银行账户" : bank.no + " · " + bank.name) + " · Ledgerline";
  $("ccCrumbs").innerHTML = `<a class="lk" href="page-list.html?l=banks">银行账户</a><span class="sep">›</span><span>${isNew ? "新建" : bank.no}</span>`;
  $("ccBadge").hidden = bank.blocked !== "是"; $("ccBadge").textContent = "已冻结"; $("ccSample").hidden = !bank.sample;
  renderTabs(); renderFb(); paintIcons();
}
// 动作栏（BC 页面 370 Promoted 的“银行账户”组）：分录（Ledger Entries，页面 372）· 统计（页面 375）· 维度（Default Dimensions，页面 540）·
// 银行对账、导入银行对账单（BC 370 没有：BC 在银行对账清单 388 / 银行对账 379 上，业主要放在卡片上）· 报表 ▾（BC 370 area(reporting)）· ⋯（BC 370 其余的动作）
const ccDd = (label, items) => `<span class="dd"><button class="btn outline" data-ccdd>${label}<i data-i="down"></i></button><div class="menu" hidden>${items}</div></span>`;
const CARD_REPORTS = BANK_REPORTS.filter(r => ["list", "detTb", "recPay", "checkDetails"].includes(r[0]));
$("ccActs").innerHTML = `<button class="btn outline" data-cc="entries">分录</button><button class="btn outline" data-cc="stats">统计</button><button class="btn outline" data-cc="dims">维度</button>`
  + `<button class="btn outline" data-cc="reconcile">银行对账</button><button class="btn outline" data-cc="import">导入银行对账单</button>`
  + ccDd("报表", CARD_REPORTS.map(([a, t]) => `<button data-cc="rep:${a}">${t}</button>`).join(""))
  + `<span class="dd"><button class="btn outline icon" data-ccdd aria-label="更多"><i data-i="more"></i></button><div class="menu" hidden>${[["stmts", "对账单"], ["bankBal", "余额"], ["checkEntries", "支票分类账分录"],
    ["recPay", "应收应付"], ["pmtRec", "付款对账日记账"], ["cashJnl", "收款日记账"], ["payJnl", "付款日记账"], ["comments", "备注"], ["contactCard", "联系人"], ["map", "在线地图"], ["email", "发送电子邮件"], ["delete", "删除", true]]
    .map(([a, t, red]) => `<button data-cc="${a}" class="${red ? "dangerous" : ""}">${t}</button>`).join("")}</div></span>`;
document.addEventListener("click", () => $("ccActs").querySelectorAll(".menu").forEach(x => x.hidden = true));
$("ccActs").addEventListener("click", e => {
  const d = e.target.closest("[data-ccdd]"); if (d) { e.stopPropagation(); const m = d.nextElementSibling, was = m.hidden; $("ccActs").querySelectorAll(".menu").forEach(x => x.hidden = true); m.hidden = !was; return; }
  const b = e.target.closest("[data-cc]"); if (!b) return; const a = b.dataset.cc;
  if (a === "entries") bankEntriesDlg(bank);
  else if (a === "stats") bankStatsDlg(bank);
  else if (a === "dims") toast(`默认维度（页面 540）· ${bank.no}：演示账套没有默认维度（全局维度 1 = 部门）`);
  else if (a === "reconcile") bankReconcile(bank);
  else if (a === "import") bankImportDlg(bank);
  else if (a.startsWith("rep:")) bankReport(a.slice(4), bank);
  else if (a === "stmts") location.href = navTodo("现金管理", "银行对账单");
  else if (a === "pmtRec") location.href = "page-pmt-recon.html";
  else if (a === "cashJnl") location.href = "page-cash-journal.html";
  else if (a === "payJnl") location.href = "page-cash-journal.html?j=payment";
  else if (a === "delete") bankDelete(bank);
  else toast(`${b.textContent}（样张不做事）`);
});
$("ccTabs").addEventListener("click", e => {
  const t = e.target.closest("[data-tt]"); if (t) { tOpen[t.dataset.tt] = !tOpen[t.dataset.tt]; renderTabs(); paintIcons($("ccTabs")); return; }
  const m = e.target.closest("[data-tm]"); if (m) { tMore[m.dataset.tm] = !tMore[m.dataset.tm]; renderTabs(); paintIcons($("ccTabs")); return; }
});
document.addEventListener("click", e => { const a = e.target.closest("[data-bk='entries']"); if (a) { e.preventDefault(); bankEntriesDlg(bank); } });
$("ccTabs").addEventListener("change", async e => {
  const el = e.target.closest("[data-k]"); if (!el) return; const k = el.dataset.k;
  const val = el.type === "checkbox" ? (el.checked ? "是" : "否") : el.closest(".affix") ? parseNum(el.value) || 0 : el.value.trim();
  // BC 表 270“币种代码”OnValidate：本币之间换不检查；否则余额必须是 0、不能有未结分录
  if (k === "curCode" && bank.entries.length) { el.value = bank.curCode; toast("不能改币种代码：这个银行账户有一条或多条未结分录", true); return; }
  // BC 页面 370“上次对账单余额”OnValidate：先确认
  if (k === "balLastStmt" && val !== bank.balLastStmt) {
    const r = await fdlg(`<div><h4>可能有对账单在用 ${bank.no} 的上次对账单余额</h4><div class="desc">要改上次对账单余额吗？</div></div><div class="foot"><button class="btn outline" data-cd="cancel">取消</button><button class="btn" data-cd="ok">改</button></div>`, 420);
    if (r !== "ok") { el.value = money(bank.balLastStmt, bank.cur); toast("已取消", true); return; }
  }
  bank[k] = val;
  if (k === "curCode") bank.cur = val || FIRM.lcy;
  if (k === "name" && isNew && val) { bank.no = bank.no || val.toUpperCase().replace(/\s+/g, "-").slice(0, 20); toast(`已建立银行账户 ${bank.no}`); } else toast("已保存");
  render();
});
document.querySelectorAll("[data-subtoggle]").forEach(b => b.onclick = () => b.closest(".subnav").classList.toggle("closed"));
// 右侧信息栏可以收起（同预览过账页）；记住开 / 收
try { if (localStorage.getItem("ll.fb.bank-card") === "closed") setFb($("fbCc"), false); } catch (_) {}
$("fbCc").querySelector("[data-fbtoggle]").addEventListener("click", () => { try { localStorage.setItem("ll.fb.bank-card", $("fbCc").classList.contains("closed") ? "closed" : "open"); } catch (_) {} });
$("bkNote").innerHTML = `<b>设计说明 · 后台要什么</b>（只在设计稿里）<ul>
  <li>页面 = BC 370（卡片）/ 371（清单 <a class="lk" href="page-list.html?l=banks">银行账户</a>）。字段、选项卡、重要性照 BC 370；“显示更多”= BC 的 Additional；搜索名称、最低余额 BC 默认隐藏（Visible = false），按业主要求放在“显示更多”里。</li>
  <li><b>后台已有</b>：表 <code>bank_account</code>（BC 270）的 <code>no</code>、<code>name</code>、<code>currency</code>、<code>posting_group</code>、<code>last_statement_no</code>、<code>balance_last_statement</code>、<code>last_payment_statement_no</code>、<code>bank_statement_import_format</code>，FlowField <code>balance</code>、<code>balance_lcy</code>；
    表 <code>bank_account_posting_group</code>（BC 277：<code>code</code>、<code>gl_account</code>，演示账套 BANK → 1002）；页面 <code>pages/370.bank-account-card.json</code>（选项卡 General / Posting / Reconciliation，动作 LedgerEntries、Reconciliations、PaymentReconciliationJournals、Statements）、
    <code>371.bank-account-list.json</code>（列 no、name、currency、balance、balance_lcy、posting_group，动作 LedgerEntries）、<code>373.bank-account-posting-groups.json</code>、372 / 379 / 388 / 389；
    导入格式：<code>data_exch_def</code> + <code>data_exch_column_def</code> + <code>bank_export_import_setup</code> 的 <code>ABA-CSV</code>（逗号、1 行表头：Date dd/MM/yyyy、Transaction Details、Reference No.、Money In、Money Out × −1、Balance 不导入）和通用的 <code>LL-BANK-CSV</code>。</li>
  <li><b>缺（表 270 的字段）</b>：银行分行编号、银行账号、搜索名称、最低余额、我方联系人代码、冻结、上次修改日期、用作币种的默认账户、付款匹配（禁用自动付款匹配、禁用银行对账优化）、匹配容差类型 / 值（付款对账日记账的“金额含容差匹配”规则要用）；
    通信（地址、地址 2、邮政编码、城市、国家/地区代码、电话号码、手机号码、联系人、传真号码、电子邮件、主页）；过账（上次支票编号、中转编号、付款对账编号规则）；转账（SWIFT 代码、IBAN、付款导出格式）；SEPA / 清算 / 公司间那几个可以先不要（柬埔寨用不到）。
    演示账套的 ABA Bank 没填 <code>bank_statement_import_format</code>，应填 <code>ABA-CSV</code>。</li>
  <li><b>缺（页面 / 动作）</b>：370 的选项卡要照 BC 改成 常规 / 通信 / 过账 / 转账（后台的 Reconciliation 组不是 BC 的分组：上次对账单编号、上次对账单余额、上次付款对账单编号在 BC 的“过账”，导入格式在“转账”）；370 / 371 要加 Statistics（页面 375 的净变动：本期 / 本年 / 上年 / 截至今天）、Dimensions（默认维度，页面 540）、Balance（页面 377）、Check Ledger Entries（页面 374）和报表；
    371 默认列照 BC 是 编号、名称、电话号码、联系人、余额、余额（本币），后台的列不一样（有 currency、posting_group，没有电话、联系人）；“导入银行对账单”要一个从银行账户直接导入、生成银行对账（379）的动作；删除要照 BC 检查分录（MoveEntries）；改币种代码要照 BC 检查余额和未结分录。</li>
  <li><b>信息栏（我们选的）</b>：BC 370 / 371 没有银行账户统计 FactBox（只有链接、备注，371 有默认隐藏的维度）。这里放 本月 / 上月 收入、支出 + 最近 5 条分录 + 对账情况 → 后台要一个按月汇总银行账户分类账分录（金额 > 0 / < 0）的接口，和页面描述的 factboxes 段。</li>
  <li>泰铢账户 ABA-THB（过账组 BANK-THB → 1003）是设计样张：后台演示账套没有这个账户、过账组和科目。</li></ul>`;
render();
if (isNew) toast("新银行账户：先填名称，其它可以以后再填");
