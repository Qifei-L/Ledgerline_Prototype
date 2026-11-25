// 银行账户清单和银行账户卡片共用：信息栏、统计（BC 页面 375）、分录、报表、删除。清单配置在 js/list-bank-accounts.js，卡片在 js/page-bank-account-card.js。
// 数据在 data/firm.js（BANK_ACCTS、BLE）；表格和弹窗用 js/firm-ui.js 的 ltab / fdlg。
const bkv = (k, v) => `<div class="kv"><span class="muted">${k}</span><span class="num">${v}</span></div>`;
const bym = d => d.slice(0, 7), BK_CUR = FIRM.workDate.slice(0, 7), BK_PREV = "2026-11";   // 工作日期 2026-12-08：本月 = 12 月，上月 = 11 月（在结账）
const bankSum = (b, f) => +b.entries.filter(f).reduce((s, e) => s + e.amt, 0).toFixed(2);
const bankCurText = b => b.curCode || `${FIRM.lcy}（本币）`;
// 信息栏。BC 页面 370 / 371 的 FactBox 只有系统的链接、备注（371 另有维度 FactBox，默认隐藏），没有银行账户统计 FactBox；
// 这里按业主说的放：按月收付（本月、上月）+ 最近 5 条分录 + 对账情况。都是只读参考信息。
function bankFb(b) {
  const row = (t, ym) => ({ t, in: bankSum(b, e => bym(e.date) === ym && e.amt > 0), out: bankSum(b, e => bym(e.date) === ym && e.amt < 0) });
  const months = [row(`${+BK_CUR.slice(5)} 月（本月）`, BK_CUR), row(`${+BK_PREV.slice(5)} 月`, BK_PREV)];
  const last = [...b.entries].sort((x, y) => y.date.localeCompare(x.date) || y.e - x.e).slice(0, 5);
  return `<div class="fs"><h5>收付 · 按月（${b.cur}）</h5>${ltab([{ t: "月份", k: "t", w: 96 }, { t: "收入", num: true, fmt: r => money(r.in, b.cur) }, { t: "支出", num: true, fmt: r => money(-r.out, b.cur) }], months)}
      <p class="xs muted" style="margin:var(--sp-1) 0 0">${months[0].in || months[0].out ? "" : "本月还没有过账的收付；"}余额 ${money(b.balance, b.cur)}</p></div>
    <div class="fs"><h5>最近的分录</h5>${last.length ? ltab([{ t: "过账日期", w: 70, fmt: e => e.date.slice(5) }, { t: "单据编号", fmt: e => `<a class="lk" href="page-navigate.html?doc=${e.no}" title="${e.desc}">${e.no}</a>` },
      { t: "金额", num: true, fmt: e => signed(e.amt, b.cur) }], last) + `<p class="xs" style="margin:var(--sp-1) 0 0"><a class="lk" href="#" data-bk="entries">全部 ${b.entries.length} 条分录</a></p>` : '<div class="muted">没有分录</div>'}</div>
    <div class="fs"><h5>对账</h5>${bkv("上次对账单编号", b.lastStmtNo || "—")}${bkv("上次对账单余额", money(b.balLastStmt, b.cur))}
      ${bkv("银行对账", b.openRec ? `<a class="lk" href="page-bank-rec.html">对账单 ${b.openRec} · 未过账</a>` : "—")}${bkv("付款对账日记账", b.openPmtRec ? `<a class="lk" href="page-pmt-recon.html">对账单 ${b.openPmtRec}</a>` : "—")}</div>
    <div class="fs"><h5>备注</h5><div class="muted">${b.sample ? "设计样张：后端演示账套没有这个账户" : "没有备注"}</div></div>`;
}
// 统计 = BC 页面 375 Bank Account Statistics：余额、余额（本币）、币种；净变动：本期 / 本年 / 上年 / 截至今天（原币和本币）
function bankStatsDlg(b) {
  const y = FIRM.workDate.slice(0, 4), net = f => bankSum(b, f);
  const rows = [["本期", `${BK_CUR}`, e => bym(e.date) === BK_CUR], ["本年", y, e => e.date.startsWith(y)], ["上年", String(+y - 1), e => e.date.startsWith(String(+y - 1))], ["截至今天", `… ${FIRM.workDate}`, e => e.date <= FIRM.workDate]]
    .map(([t, d, f]) => ({ t, d, n: net(f) }));
  return fdlg(`<div><h4 title="Bank Account Statistics（页面 375）">银行账户统计 · ${b.no}</h4><div class="desc">${b.name} · 币种 ${bankCurText(b)} · BC 页面 375</div></div>
    <div class="fs">${ltab([{ t: "余额", num: true, fmt: () => money(b.balance, b.cur) }, { t: "余额（本币）", num: true, fmt: () => money(b.balanceLcy, FIRM.lcy) }, { t: "币种", fmt: () => bankCurText(b) }], [{}])}</div>
    <h5 style="margin:var(--sp-3) 0 var(--sp-1)">净变动</h5>${ltab([{ t: "", k: "t", w: 80 }, { t: "期间", k: "d" }, { t: "净变动", num: true, fmt: r => signed(r.n, b.cur) }, { t: "净变动（本币）", num: true, fmt: r => signed(r.n, FIRM.lcy) }], rows)}
    <div class="foot"><button class="btn" data-cd="ok">关闭</button></div>`, 560);
}
// 分录 = BC 页面 372 Bank Account Ledger Entries（还没设计成页面，先用弹窗列出）
function bankEntriesDlg(b) {
  return fdlg(`<div><h4 title="Bank Account Ledger Entries（页面 372）">银行账户分类账分录 · ${b.no}</h4><div class="desc">${b.entries.length} 条 · 余额 ${money(b.balance, b.cur)} · 页面 372 还没设计，先用弹窗</div></div>
    ${b.entries.length ? ltab([{ t: "过账日期", en: "Posting Date", k: "date", w: 86 }, { t: "单据编号", en: "Document No.", w: 74, fmt: e => `<a class="lk" href="page-navigate.html?doc=${e.no}">${e.no}</a>` },
      { t: "说明", en: "Description", k: "desc" }, { t: "金额", en: "Amount", num: true, w: 92, fmt: e => signed(e.amt, b.cur) }, { t: "未结", en: "Open", w: 44, fmt: () => "是" }], b.entries, { rn: true }) : '<p class="muted">没有分录</p>'}
    <div class="foot"><button class="btn" data-cd="ok">关闭</button></div>`, 820);
}
// 报表（BC 页面 371 / 370 的 area(reporting)；Obsolete 的不放）：都还没设计
const BANK_REPORTS = [["detTb", "明细试算平衡表", "Bank Acc. - Detail Trial Bal.（报表 1404）"], ["tbPeriod", "按期间试算平衡表", "Trial Balance by Period（报表 38）"],
  ["list", "银行账户 - 列表", "Bank Account - List（报表 1402）"], ["checkDetails", "银行账户 - 支票明细", "Bank Account - Check Details（报表 1406）"],
  ["recPay", "应收应付", "Receivables-Payables（报表 5）"], ["stmts", "银行账户对账单", "Bank Account Statement（报表 1407）"]];
function bankReport(a, b) { const r = BANK_REPORTS.find(x => x[0] === a); toast(`${r[1]}${b ? "（" + b.no + "）" : ""}：报表还没设计 · BC ${r[2]}`); }
// 删除（BC Bank Account 表 OnDelete → MoveEntries.MoveBankAccEntries）：在没关闭的会计年度里有分录、或有未结分录，就不能删；不再用就把“冻结”设为“是”
function bankDelete(b) {
  if (b.entries.length) { toast(`${b.no} 在没有关闭的会计年度里有分录，不能删除；不再用就把“冻结”设为“是”`, true); return; }
  toast(`已删除 ${b.no}（样张不改数据）`);
}
// 导入银行对账单：用卡片上的“银行对账单导入格式”（后端 data_exch_def ABA-CSV），导入后打开银行对账（BC 页面 379 的 Import Bank Statement）
async function bankImportDlg(b) {
  if (!b.importFormat) { toast(`${b.no} 没有填“银行对账单导入格式”`, true); return; }
  const r = await fdlg(`<div><h4 title="Import Bank Statement">导入银行对账单 · ${b.no}</h4><div class="desc">格式 ${b.importFormat}（银行对账单导入格式）· 逗号分隔，1 行表头；列：Date（dd/MM/yyyy）、Transaction Details、Reference No.、Money In、Money Out、Balance</div></div>
    <div class="rqsec"><h6>文件</h6><div class="rqrow"><label>对账单文件</label><button class="field-btn"><span class="v">ABA_${b.no.replace(/\W/g, "")}_2026-11.csv</span>${icon("down")}</button></div>
    <div class="rqrow"><label>生成</label><span>银行对账 · 对账单 ${b.openRec || (+(b.lastStmtNo || 0) + 1)}</span></div></div>
    <div class="foot"><button class="btn outline" data-cd="cancel">取消</button><button class="btn" data-cd="ok">导入</button></div>`, 560);
  if (r !== "ok") return;
  if (b.sample) { toast("样张只有 ABA Bank 的对账单", true); return; }
  location.href = "page-bank-rec.html";
}
// 银行对账：BC 从银行对账清单（页面 388）新建，对账单编号 = 上次对账单编号 + 1；ABA Bank 的对账单 1 还没过账，直接打开它
function bankReconcile(b) { if (b.openRec) location.href = "page-bank-rec.html"; else toast(`新建银行对账：${b.no} · 对账单 ${+(b.lastStmtNo || 0) + 1}（样张只有 ABA Bank 的对账单）`); }
