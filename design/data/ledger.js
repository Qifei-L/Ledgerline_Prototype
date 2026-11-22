// 样张数据：客户分类账（BC Cust. Ledger Entry）和明细分录（Detailed Cust. Ledg. Entry），由 data/invoices.js 的发票、收款拼出来，
// 另加两张更早的发票、两张贷项通知单。本币 USD；汇率：KHR 4,100，THB 35.30（收款那天汇率不同就有汇兑收益：RC-1013 按 35.00 → PSI-0109；RC-1012 按 4,000 → 10 月的 PSI-0103，记在 11 月）。
const RATE = { USD: 1, KHR: 4100, THB: 35.30 };
const lcyOf = (amt, cur, rate) => Math.round(amt / (rate || RATE[cur]) * 100) / 100;
const OLD_INVOICES = [   // 编号, 过账日期, 到期日, 客户, 币种, 含税金额, 说明（都已收清）
  ["PSI-0081", "2026-08-30", "2026-09-29", "Mekong Trading", "USD", 3900, "8 月货款"],
  ["PSI-0084", "2026-09-05", "2026-10-05", "Angkor Build Co., Ltd.", "USD", 2800, "9 月工程材料"],
];
const RECEIPTS_CLE = [   // 收款单, 日期, 客户, 币种, 金额, 当天汇率, 核销到
  ["RC-0950", "2026-09-30", "Mekong Trading", "USD", 3900, 1, "PSI-0081"],
  ["RC-0981", "2026-10-08", "Angkor Build Co., Ltd.", "USD", 2800, 1, "PSI-0084"],
  ["RC-1006", "2026-11-05", "Phnom Penh Fresh Mart", "USD", 2695, 1, "PSI-0102"],
  ["RC-1010", "2026-11-12", "Angkor Build Co., Ltd.", "USD", 6150, 1, "PSI-0108"],
  ["RC-1011", "2026-11-13", "Siem Reap Hotel Supply", "USD", 1650, 1, "PSI-0104"],
  ["RC-1012", "2026-11-15", "金边建材贸易", "KHR", 2500000, 4000, "PSI-0103"],
  ["RC-1013", "2026-11-16", "Bangkok Office Mart", "THB", 12800, 35.00, "PSI-0109"],
  ["RC-1014", "2026-11-17", "暹粒五星酒店", "USD", 4000, 1, "PSI-0106"],
];
const MEMOS_CLE = [   // 贷项通知单, 日期, 客户, 币种, 金额, 冲的发票, 说明
  ["SCM-001", "2026-10-02", "Mekong Trading", "USD", 990, "PSI-0098", "取消 PSI-0098"],
  ["SCM-002", "2026-11-16", "Bangkok Office Mart", "THB", 15000, "PSI-0099", "更正 PSI-0099（改为 PSI-0120）"],
];
const CLE = [];
let ENO = 1000;
function addCle(e) {
  e.entryNo = ++ENO; e.rate = e.rate || RATE[e.cur]; e.amt = e.orig; e.lcy = lcyOf(e.orig, e.cur, e.rate);
  e.details = [{ t: "初始", date: e.date, no: e.no, amt: e.orig, lcy: e.lcy }]; e.applied = [];
  Object.assign(e, { ext: e.ext || "", pdDate: "", onHold: "", dept: e.dept || "", project: e.project || "", method: e.method || "银行转账", payRef: "" });
  CLE.push(e); return e;
}
OLD_INVOICES.forEach(([no, date, due, cust, cur, gross, memo]) => addCle({ type: "发票", no, date, due, cust, cur, orig: gross, rem: 0, memo }));
POSTED.forEach(i => addCle({ type: "发票", no: i.no, date: i.date, due: i.due, cust: i.cust, cur: i.cur, orig: i.gross, rem: i.open, memo: i.memo, ext: i.src }));
const byNo = no => CLE.find(e => e.no === no);
function applyCle(a, b, amt, date) {   // a = 收款 / 贷项通知单，b = 发票
  const lA = lcyOf(amt, a.cur, a.rate), lB = lcyOf(amt, b.cur, b.rate);
  a.applied.push({ date, no: b.no, amt }); b.applied.push({ date, no: a.no, amt: -amt });
  a.details.push({ t: "核销", date, no: b.no, amt, lcy: lA }); b.details.push({ t: "核销", date, no: a.no, amt: -amt, lcy: -lA });
  if (lA !== lB) b.details.push({ t: "汇兑损益", date, no: a.no, amt: 0, lcy: Math.round((lA - lB) * 100) / 100 });   // 收款按当天汇率，差额记汇兑损益
}
RECEIPTS_CLE.forEach(([no, date, cust, cur, amt, rate, to]) => { const p = addCle({ type: "收付款", no, date, due: date, cust, cur, orig: -amt, rem: 0, rate, memo: "收款" }); applyCle(p, byNo(to), amt, date); });
MEMOS_CLE.forEach(([no, date, cust, cur, amt, to, memo]) => { const m = addCle({ type: "贷项通知单", no, date, due: date, cust, cur, orig: -amt, rem: 0, memo }); applyCle(m, byNo(to), amt, date); });
// 退货贷项通知单、催款单附加费、财务费用（data/documents-B.js 的单据）：类型, 编号, 过账日期, 到期日, 客户, 币种, 金额（正 = 客户欠我们）, 剩余, 说明
const CLE_B = [
  ["贷项通知单", "SCM-003", "2026-11-08", "2026-11-08", "Phnom Penh Fresh Mart", "USD", -2035, -2035, "退货：冷柜（双门）"],
  ["催款单", "IRM-0001", "2026-11-10", "2026-11-17", "Angkor Build Co., Ltd.", "USD", 5, 5, "催款附加费"],
  ["催款单", "IRM-0002", "2026-11-17", "2026-11-24", "金边建材贸易", "KHR", 20500, 0, "催款附加费（11-18 已取消）"],
  ["催款单", "IRM-0002", "2026-11-18", "2026-11-18", "金边建材贸易", "KHR", -20500, 0, "取消 IRM-0002"],   // BC 1393 取消：反向分录，和原分录核销
  ["财务费用通知单", "IFCM-0001", "2026-11-20", "2026-12-04", "金边建材贸易", "KHR", 14045, 14045, "财务费用"],
];
const cleB = CLE_B.map(([type, no, date, due, cust, cur, orig, rem, memo]) => addCle({ type, no, date, due, cust, cur, orig, rem, memo }));
applyCle(cleB[3], cleB[2], 20500, "2026-11-18");
// 本币金额 = 明细分录里“算金额”的那几类（初始、汇兑损益；核销不算），同 BC 的 Amount (LCY)；本币剩余 = 全部明细分录合计
const LEDGER_AMT = new Set(["初始", "汇兑损益", "付款折扣"]);
const r2 = n => Math.round(n * 100) / 100;
CLE.forEach(e => {
  e.lcy = r2(e.details.filter(d => LEDGER_AMT.has(d.t)).reduce((s, d) => s + d.lcy, 0));
  e.remLcy = r2(e.details.reduce((s, d) => s + d.lcy, 0));
  e.st = e.rem === 0 ? "closed" : e.due < TODAY ? "overdue" : "open";
  if (e.no === "PSI-0108") Object.assign(e, { dept: "工程部", project: "P-2026-018 金边 B 工地" });
});
CLE.sort((a, b) => a.date < b.date ? -1 : a.date > b.date ? 1 : a.entryNo - b.entryNo);
// 按期间算（同 BC 带日期筛选的 FlowField）：期间里的本币金额、期末那天的剩余金额
const cleLcyIn = (e, from, to) => r2(e.details.filter(d => LEDGER_AMT.has(d.t) && d.date >= from && d.date <= to).reduce((s, d) => s + d.lcy, 0));
const cleNetIn = (e, from, to) => r2(e.details.filter(d => d.date >= from && d.date <= to).reduce((s, d) => s + d.lcy, 0));   // 全部明细（含核销）= 客户余额的变动
const cleRemAt = (e, to, lcy) => { const v = e.details.filter(d => d.date <= to).reduce((s, d) => s + (lcy ? d.lcy : d.amt), 0); return lcy ? r2(v) : v; };
// 客户编号、客户过账组（样张：泰国客户是“国外”，其余“国内”）
const CUST_PG = { "Bangkok Office Mart": "国外" };
const custNo = name => OPTIONS["客户"].find(o => o[1] === name)?.[0] || "";
const custPg = name => CUST_PG[name] || "国内";
