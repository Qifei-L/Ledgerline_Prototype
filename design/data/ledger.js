// 样张数据：客户分类账（BC Cust. Ledger Entry）和明细分录（Detailed Cust. Ledg. Entry），由 data/invoices.js 的发票、收款拼出来，
// 另加两张更早的发票、两张贷项通知单。本币 USD；汇率：KHR 4,100，THB 35.30（RC-1013 收款那天 35.00 → PSI-0109 有一笔汇兑收益）。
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
  ["RC-1012", "2026-11-15", "金边建材贸易", "KHR", 2500000, 4100, "PSI-0103"],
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
CLE.forEach(e => {
  e.remLcy = lcyOf(e.rem, e.cur, e.rate);
  e.st = e.rem === 0 ? "closed" : e.due < TODAY ? "overdue" : "open";
  if (e.no === "PSI-0108") Object.assign(e, { dept: "工程部", project: "P-2026-018 金边 B 工地" });
});
CLE.sort((a, b) => a.date < b.date ? -1 : a.date > b.date ? 1 : a.entryNo - b.entryNo);
