// 月结 = 把 BC 的期末处理按顺序排成一张清单（BC 没有这一页；每一步都是 BC 现成的对象）：
// 月末日记账 → 银行对账（页面 379）→ 调整汇率（报表 596）→ 调整成本 - 物品分录（报表 795）→ 库存成本过账到总账（报表 1002）
// → 计算并过账增值税结算（报表 20）→ 预缴利润税（一般日记账批“预缴利润税”，金额来自增值税报表“月度申报”P2）→ 锁定过账日期（总账设置 Allow Posting From）
// → 年末才做：结清损益（报表 94）、关闭年度（会计期间页面 100 的 Close Year）。BC 的会计期间不能按月关；按月“关”= 改允许过账日期。
// 数字照演示账套 demo/accounting-firm-2026-11.json 第 27–33 步。
const rq = rows => rows.map(([k, en, v]) => `<div class="rqrow" title="${en}"><label>${k}</label>${v === true || v === false ? `<label class="tgl"><input type="checkbox" ${v ? "checked" : ""}><span></span></label>` : `<div class="ro">${v}</div>`}</div>`).join("");
const kv = (k, v) => `<div class="kv" style="display:flex;justify-content:space-between;gap:var(--sp-2);font-size:var(--fs-small);padding:var(--sp-px) 0"><span class="muted">${k}</span><span style="font-variant-numeric:tabular-nums">${v}</span></div>`;
const STEPS = [
  { st: "done", t: "月末日记账", en: "General Journal（页面 39）", res: "已过账 3 张：工资、银行费用、预提", when: "11-30 · Sokha", act: ["page-navigate.html?doc=RC-0002", "查看"],
    rq: rq([["日记账模板", "Journal Template", "一般"], ["批", "Batch Name", "默认批"], ["过账日期", "Posting Date", "2026-11-28 / 11-30"]]),
    rs: ltab([{ t: "单据编号", k: "no", w: 72 }, { t: "说明", k: "d" }, { t: "金额", num: true, w: 84, fmt: r => fmt(r.a) }],
      [{ no: "GJ-0003", d: "11 月工资（5 人，按部门）", a: 5279.6 }, { no: "GJ-0004", d: "ABA 月度账户及代发工资手续费", a: 12 }, { no: "GJ-0005", d: "预提 11 月网络费、保洁费（660209 / 220202）", a: 260 }]) },
  { st: "cur", t: "银行对账", en: "Bank Acc. Reconciliation（页面 379）", res: "ABA 对账单 1：19 行里 15 行已匹配，还剩 4 行", when: "", act: ["page-bank-rec.html", "打开"],
    rq: rq([["银行账户", "Bank Account No.", "ABA Bank（USD）"], ["对账单编号", "Statement No.", "1"], ["对账单日期", "Statement Date", "2026-11-30"], ["对账单期末余额", "Statement Ending Balance", "42,136.42"]]),
    rs: kv("对账单期末余额", "42,136.42") + kv("账上余额（1002）", fmt(BANK_BAL_1130)) + kv("在途：Sophea Lim 付款（12-01 到账）", "(765.00)") + kv("对账单有、账上没有：利息", "3.42") + kv("对账单有、账上没有：短信费", "(1.00)")
      + `<hr class="fshr"><div style="font-size:var(--fs-small)"><span class="muted">要做：</span>手动匹配酒店收款（3,630.00 − 3.00 = 3,627.00）、Bangkok Cloud（银行晚一天）；利息、短信费转到一般日记账。</div>` },
  { st: "done", t: "调整汇率", en: "Exch. Rate Adjustment（报表 596）", res: "1 条客户分录：未实现汇兑收益 60.00", when: "11-30 · Sokha", act: ["page-navigate.html?doc=PSI-0009", "查找分录"],
    rq: rq([["结束日期", "Ending Date", "2026-11-30"], ["过账日期", "Posting Date", "2026-11-30"], ["单据编号", "Document No.", "EXR-2026-11"], ["币种", "Currency Code", "全部（THB 汇率 0.0295）"],
      ["调整客户", "Adjust Customers", true], ["调整供应商", "Adjust Vendors", true], ["调整银行账户", "Adjust Bank Accounts", true], ["调整总账科目（报告币种）", "Adjust G/L Accounts for Add.-Reporting Currency", false]]),
    rs: ltab([{ t: "分录", fmt: () => "PSI-0009 Siam Retail" }, { t: "原币", num: true, w: 92, fmt: () => "THB 120,000.00" }, { t: "调整前", num: true, w: 76, fmt: () => "3,480.00" }, { t: "调整后", num: true, w: 76, fmt: () => "3,540.00" }, { t: "未实现收益", num: true, w: 80, fmt: () => "60.00" }], [{}])
      + `<div style="margin-top:var(--sp-1_5)">${kv("借 1122 应收账款", "60.00")}${kv("贷 660303 财务费用—汇兑损益（未实现）", "60.00")}</div>` },
  { st: "done", t: "调整成本 - 物品分录", en: "Adjust Cost - Item Entries（报表 795）", res: "没有要调整的物品分录", when: "11-30 · Sokha", act: ["#", "再运行"],
    rq: rq([["物品编号筛选", "Item No. Filter", "（全部）"], ["物品类别筛选", "Item Category Filter", "（全部）"], ["过账到总账", "Post to G/L", true]]),
    rs: `<div class="muted" style="font-size:var(--fs-small)">这家事务所的物品都是服务类（类型 = 服务），不记库存，没有价值分录要调整。有库存的公司：这一步把采购发票、物品费用、平均成本的变化分摊到已出库的分录上。</div>` },
  { st: "done", t: "库存成本过账到总账", en: "Post Inventory Cost to G/L（报表 1002）", res: "0 条价值分录", when: "11-30 · Sokha", act: ["#", "再运行"],
    rq: rq([["过账方法", "Posting Method", "按过账组（Per Posting Group）"], ["单据编号", "Document No.", "INVT-2026-11"], ["过账", "Post", true]]),
    rs: `<div class="muted" style="font-size:var(--fs-small)">没有要过账的价值分录（库存设置的“自动成本过账”打开时，这一步平时也是 0）。</div>` },
  { st: "done", t: "计算并过账增值税结算", en: "Calc. and Post VAT Settlement（报表 20）", res: "应交增值税 752.50 → 222103（12-20 前申报缴纳）", when: "11-30 · Sokha", act: ["page-cash-journal.html?j=payment", "去付款"], open: true,
    rq: rq([["起始日期", "Starting Date", "2026-11-01"], ["结束日期", "Ending Date", "2026-11-30"], ["过账日期", "Posting Date", "2026-11-30"], ["单据编号", "Document No.", "VATSET-2026-11"],
      ["结算科目", "Settlement Account", "222103 应交增值税（结算）"], ["显示增值税分录", "Show VAT Entries", true], ["过账", "Post", true]]),
    rs: ltab([{ t: "业务组 × 产品组", w: 108, k: "g" }, { t: "类型", w: 44, k: "ty" }, { t: "基数", num: true, w: 84, fmt: r => fmt(r.b) }, { t: "税额", num: true, w: 76, fmt: r => fmt(r.v) }, { t: "转到", k: "to" }],
      [{ g: "国内 × VAT10", ty: "销售", b: 8050, v: 805, to: "222101 → 222103" }, { g: "出口 × VAT10", ty: "销售", b: 6876, v: 0, to: "0 %（出口服务）" },
       { g: "国内 × VAT10", ty: "采购", b: 525, v: 52.5, to: "222102 → 222103" }, { g: "境外 × VAT10", ty: "采购", b: 600, v: 60, to: "反向征收：进项 60 / 应交 60，抵消" },
       { g: "个人 × VAT10", ty: "采购", b: 2900, v: 0, to: "0 %（房东、外聘个人）" }, { g: "国内 × 招待10", ty: "采购", b: 120, v: 12, to: "不可抵扣，已进费用" }],
      { foot: `<td colspan="3">应交增值税（结算到 222103）</td><td class="num">752.50</td><td></td>` }) },
  { st: "done", t: "预缴利润税 1 %", en: "General Journal 批“预缴利润税”（金额来自 VAT Statement“月度申报”P2）", res: "149.26 = 营业额 14,926.00 × 1 %", when: "11-30 · Sokha", act: ["#", "查看分录"],
    rq: rq([["增值税报表", "VAT Statement Name", "月度申报"], ["P1 营业额", "P1 = V1 + V3 + V4", "8,050.00 + 6,876.00 + 0.00 = 14,926.00"], ["P2 预缴 1 %", "P2 = P1 × 1 %", "149.26"], ["日记账批", "Journal Batch", "预缴利润税（等着的一行，填金额和日期）"]]),
    rs: kv("借 1126 预缴利润税", "149.26") + kv("贷 222106 应交预缴利润税", "149.26") + `<hr class="fshr">${kv("单据编号", "GJ-0006 · 2026-11-30")}${kv("缴纳", "随 11 月申报，12-20 前")}` },
  { st: "todo", t: "锁定 11 月", en: "General Ledger Setup：Allow Posting From / To（页面 118）+ User Setup（页面 119）", res: "允许过账起始日 2026-10-01 → 2026-12-01", when: "", act: ["#", "锁定"],
    rq: rq([["允许过账起始日", "Allow Posting From", "2026-12-01"], ["允许过账截止日", "Allow Posting To", "2026-12-31"], ["用户设置里的个人日期", "User Setup：Allow Posting From / To", "Sokha Chan：同上"]]),
    rs: `<div style="font-size:var(--fs-small)">锁定后 11 月的日期不能再过账；已过账单据的“修改 / 删除”（BC 更正 / 取消）会提示“这个月已结账，请开贷项通知单”（同已定规则）。<br><span class="muted">要先做完银行对账（第 2 步）。</span></div>` },
  { st: "na", t: "结清损益", en: "Close Income Statement（报表 94）", res: "年末才做（2026-12-31）", when: "12 月结账时", act: ["#", "—"],
    rq: rq([["会计年度结束日期", "Fiscal Year Ending Date", "2026-12-31"], ["日记账模板 / 批", "Gen. Journal Template / Batch", "一般 / 年度结账"], ["单据编号", "Document No.", "CLOSE-2026"], ["留存收益科目", "Retained Earnings Acc.", "4104 未分配利润"], ["按维度结清", "Close by", "（不按维度）"]]),
    rs: `<div class="muted" style="font-size:var(--fs-small)">把损益类科目的余额转到 4104，生成一般日记账行（期末日期 C2026-12-31），检查后过账。</div>` },
  { st: "na", t: "关闭年度", en: "Accounting Periods › Close Year（页面 100 / Codeunit 6）", res: "年末才做", when: "12 月结账后", act: ["#", "—"],
    rq: rq([["会计年度", "Fiscal Year", "2026（12 个期间）"], ["下一年度", "Create Year（报表 93）", "2027 要先建好"]]),
    rs: `<div class="muted" style="font-size:var(--fs-small)">BC 只能按年度关（会计期间标“已关闭”）；按月“关”用上一步的允许过账日期。</div>` },
];
const done = STEPS.filter(s => s.st === "done").length, appl = STEPS.filter(s => s.st !== "na").length;
$("meBadge").textContent = `${done} / ${appl} 步完成`;
$("meActs").innerHTML = `<button class="btn outline" data-todo="试算平衡表（Trial Balance，报表 6）">试算平衡表</button><button class="btn outline" data-todo="增值税报表（VAT Statement，报表 12）">增值税报表</button><a class="btn outline" href="page-cust-detail.html">客户 - 明细试算表</a>`;
const ST = { done: ["完成", "badge success"], cur: ["进行中", "badge warning"], todo: ["还没做", "badge draft"], na: ["年末", "badge draft"] };
let openSet = new Set(STEPS.map((s, i) => s.st === "cur" || s.open ? i : -1).filter(i => i >= 0));
function render() {
  $("meSteps").innerHTML = STEPS.map((s, i) => `<section class="mstep ${s.st} ${openSet.has(i) ? "open" : ""}"><div class="mh" data-i="${i}">
      <span class="no">${s.st === "done" ? icon("check") : i + 1}</span>
      <span class="tt"><b>${s.t}</b><span title="${s.en}">${s.en}</span></span>
      <span class="res"><span class="${ST[s.st][1]}">${ST[s.st][0]}</span> <span style="margin-left:var(--sp-1)">${s.when}</span><br><b>${s.res}</b></span>
      <span class="act">${s.act[1] === "—" ? "" : `<a class="btn ${s.st === "cur" || s.st === "todo" ? "" : "outline"} sm" href="${s.act[0]}" ${s.act[0] === "#" ? `data-run="${i}"` : ""}>${s.act[1]}</a>`}</span></div>
    <div class="mb"><div class="rqbox"><h6>请求页面（${s.en.split("（")[0]}）</h6>${s.rq}</div><div class="rsbox"><h6>${s.st === "done" ? "结果（已过账）" : s.st === "cur" ? "现在的情况" : "做了会怎样"}</h6>${s.rs}</div></div></section>`).join("");
  paintIcons();
}
document.addEventListener("click", e => {
  const r = e.target.closest("[data-run]"); if (r) { e.preventDefault(); e.stopPropagation(); const s = STEPS[+r.dataset.run]; toast(`${r.textContent}：${s.t}（样张不做事）`); return; }
  const t = e.target.closest("[data-todo]"); if (t) { toast(`${t.dataset.todo}：还没设计`); return; }
  if (e.target.closest(".act a")) return;
  const h = e.target.closest(".mh"); if (h) { const i = +h.dataset.i; openSet.has(i) ? openSet.delete(i) : openSet.add(i); render(); }
});
$("meNote").innerHTML = `<b>设计说明 · 后台要什么</b>（只在设计稿里）<ul>
  <li>每一步 = 后台已有的操作 / 报表：<code>exch_rate_adjustment</code>（596）、<code>adjust_cost_item_entries</code>（795）、<code>post_inventory_cost_to_gl</code>（1002）、<code>calc_post_vat_settlement</code>（20）、<code>gen_jnl_post_batch</code>（预缴利润税批）、<code>close_income_statement</code>（94）、<code>close_fiscal_year</code>；银行对账 = 页面 379；锁定 = 写总账设置（页面 118）的 <code>allow_posting_from</code>。请求页面的字段照后台 <code>reports/*.json</code> 的 filters / 参数。每一步先预览（<code>?preview=true</code> 的 effects）再运行。</li>
  <li><b>缺</b>：一张“月结清单”的状态（哪一步谁什么时候做了、结果的登记簿号）—— BC 没有这张表，要后台加（或从 G/L 登记簿 + 来源代码推：EXCHRATADJ、VATSTMT、INVTADJMT…）。待定：要不要做成表。</li>
  <li>结果里的数字：调整汇率、增值税结算的结果 = 运行返回的 <code>effects</code>（总账、客户分类账明细的汇兑分录、增值税分录的结算）；预缴利润税的金额 = 增值税报表“月度申报”P2（<code>reports/vat-statement.json</code>）。</li></ul>`;
render();
