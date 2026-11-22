// 样张数据：客户（BC 表 18 Customer）。主数据在这里；余额、到期余额、销售额、付款等 FlowField 从 data/ledger.js 的客户分类账算出来，和分类账一致。
// 字段名照 BC（中文是 BC 名称的翻译）。币种代码空 = 本币 USD（BC 的写法）。
const CUST_MASTER = {
  C10010: { phone: "+855 23 880 110", mobile: "+855 12 880 110", email: "ap@angkorbuild.com.kh", contact: "Sok Dara", contactNo: "CT000101", address: "No. 45, Street 271", city: "Phnom Penh", postCode: "120101", country: "KH",
    vatRegNo: "K001-901234567", regNo: "00012345", genBus: "国内", vatBus: "国内", priceGroup: "工程", discGroup: "大客户", terms: "30 天", method: "银行转账", reminder: "标准", finCharge: "1.5%", creditLimit: 20000, salesperson: "Sokha Chan", location: "金边仓", shipMethod: "送货上门", items: 14, modified: "2026-10-30" },
  C10020: { phone: "+855 23 990 220", mobile: "", email: "office@ppfreshmart.com", contact: "Chan Vanna", contactNo: "CT000102", address: "No. 12, Monivong Blvd", city: "Phnom Penh", postCode: "120202", country: "KH",
    vatRegNo: "K001-902345678", regNo: "", genBus: "国内", vatBus: "国内", priceGroup: "零售", discGroup: "", terms: "30 天", method: "银行转账", reminder: "标准", creditLimit: 10000, salesperson: "Dara Kim", location: "金边仓", shipMethod: "送货上门", items: 6, modified: "2026-09-12" },
  C10030: { phone: "+855 63 760 330", mobile: "+855 92 760 330", email: "purchasing@srhotelsupply.com", contact: "Lim Srey", contactNo: "CT000103", address: "Sivatha Road", city: "Siem Reap", postCode: "170201", country: "KH",
    vatRegNo: "K003-903456789", regNo: "", genBus: "国内", vatBus: "国内", priceGroup: "酒店", discGroup: "", terms: "30 天", method: "银行转账", reminder: "标准", creditLimit: 5000, salesperson: "Lina Sok", location: "暹粒门店", shipMethod: "快递", items: 9, modified: "2026-11-01" },
  C10050: { phone: "+855 23 211 550", mobile: "", email: "finance@mekongtrading.com", contact: "Heng Bora", contactNo: "CT000105", address: "No. 8, Street 51", city: "Phnom Penh", postCode: "120203", country: "KH",
    vatRegNo: "K001-905678901", regNo: "00056789", genBus: "国内", vatBus: "国内", priceGroup: "", discGroup: "大客户", terms: "30 天", method: "银行转账", reminder: "标准", creditLimit: 15000, salesperson: "Sokha Chan", location: "金边仓", shipMethod: "自提", items: 11, modified: "2026-08-20" },
  C10100: { phone: "+855 23 666 100", mobile: "+855 11 666 100", email: "jcjc@pp-building.com.kh", contact: "王建华", contactNo: "CT000110", address: "Russian Blvd 2010", city: "Phnom Penh", postCode: "120801", country: "KH",
    vatRegNo: "K001-910111213", regNo: "", genBus: "国内", vatBus: "国内", priceGroup: "工程", discGroup: "", terms: "30 天", method: "银行转账", reminder: "标准", finCharge: "1.5%", creditLimit: 0, salesperson: "Dara Kim", location: "金边仓", shipMethod: "送货上门", items: 4, modified: "2026-10-12" },
  C10110: { phone: "+855 63 963 110", mobile: "", email: "ap@sr5starhotel.com", contact: "李娜", contactNo: "CT000111", address: "Charles de Gaulle Rd", city: "Siem Reap", postCode: "170202", country: "KH",
    vatRegNo: "K003-911121314", regNo: "", genBus: "国内", vatBus: "国内", priceGroup: "酒店", discGroup: "", terms: "30 天", method: "支票", reminder: "标准", creditLimit: 8000, salesperson: "Lina Sok", location: "暹粒门店", shipMethod: "送货上门", items: 7, modified: "2026-10-24" },
  C10200: { phone: "+66 2 254 2000", mobile: "", email: "ap@bkkofficemart.co.th", contact: "Somchai P.", contactNo: "CT000120", address: "88 Sukhumvit Rd", city: "Bangkok", postCode: "10110", country: "TH",
    vatRegNo: "TH-0105551234567", regNo: "0105551234567", genBus: "出口", vatBus: "出口", priceGroup: "", discGroup: "", terms: "30 天", method: "银行转账", reminder: "", creditLimit: 3000, salesperson: "Sokha Chan", location: "金边仓", shipMethod: "快递", items: 5, modified: "2026-11-16" },
};
const daysBetween = (a, b) => Math.round((new Date(b + "T00:00:00") - new Date(a + "T00:00:00")) / 86400000);
// 一张发票的“销售额（本币）”= 不含税金额（BC Cust. Ledger Entry 的 Sales (LCY)）；贷项通知单是冲掉的那张发票的负数
const NET = Object.fromEntries(POSTED.map(i => [i.no, i.amt]));
const MEMO_TO = Object.fromEntries(MEMOS_CLE.map(m => [m[0], m[5]]));
const MEMO_NET = { "SCM-003": 1850 };   // 退货开的贷项通知单（不含税）
const salesLcyOf = e => e.type === "发票" ? lcyOf(NET[e.no] ?? e.orig, e.cur, e.rate) : e.type === "贷项通知单" ? -lcyOf(MEMO_NET[e.no] ?? NET[MEMO_TO[e.no]] ?? -e.orig, e.cur, e.rate) : 0;
const CUSTOMERS = OPTIONS["客户"].map(([no, name, cur]) => {
  const m = CUST_MASTER[no], ents = CLE.filter(e => e.cust === name), inv = ents.filter(e => e.type === "发票"), pays = ents.filter(e => e.type === "收付款");
  const drafts = DRAFTS.filter(d => d.cust === name), sum = (a, f) => r2(a.reduce((s, x) => s + f(x), 0));
  const paidInv = inv.filter(e => e.rem === 0 && e.applied.length).map(e => { const d = e.applied.reduce((x, a) => a.date > x ? a.date : x, ""); return { days: daysBetween(e.date, d), late: d > e.due, over: daysBetween(e.due, d) }; });
  const lastPay = pays.reduce((x, e) => !x || e.date > x.date ? e : x, null);
  const lastInv = inv.reduce((x, e) => e.date > x ? e.date : x, "");
  const c = {
    no, name, cur: cur === "USD" ? "" : cur, custPg: custPg(name), finCharge: "", ...m,
    respCenter: "", name2: "", searchName: name.toUpperCase(), icPartner: "", blocked: "", privacyBlocked: "否", docSending: "", disableSearch: "否",
    address2: "", homePage: "", language: name.match(/[一-龥]/) ? "简体中文" : "英语", formatRegion: "", eori: "", gln: "", useGln: "否", copyAddr: "公司", billTo: "",
    priceCalc: "最低价格", allowLineDisc: "是", invDiscCode: no, pricesInclVat: "否", prepayPct: 0, applMethod: "手动", partnerType: "公司", intrastatPartner: "",
    cfTerms: "", printStatements: "是", lastStatementNo: 0, blockPmtTol: "否", prefBank: "", exclPmtPractices: "否",
    shipTo: "", combineShip: "否", reserve: "可选", shipAdvice: "部分", agent: "", agentService: "", shipTime: "", baseCal: "", customCal: "否",
    // 统计（BC FlowField / 计算值，本币）
    bal: sum(ents, e => e.remLcy), balDue: sum(ents.filter(e => e.due <= TODAY), e => e.remLcy), balAsVendor: 0,
    sales: sum(ents, salesLcyOf), pay: sum(pays, e => -e.lcy), refunds: 0,
    outOrders: 0, shippedNotInv: 0, outInv: sum(drafts, d => lcyOf(d.gross, d.cur)), invPrepmt: 0,
    lastPayDate: lastPay ? lastPay.date : "", lastPayAmt: lastPay ? -lastPay.lcy : 0, lastPayOnTime: "",
    first: ents.reduce((x, e) => !x || e.date < x ? e.date : x, ""), daysSinceSale: lastInv ? daysBetween(lastInv, TODAY) : "",
    avgDays: paidInv.length ? Math.round(paidInv.reduce((s, p) => s + p.days, 0) / paidInv.length) : 0,
    avgLate: paidInv.filter(p => p.late).length ? Math.round(paidInv.filter(p => p.late).reduce((s, p) => s + p.over, 0) / paidInv.filter(p => p.late).length) : 0,
    paidLate: paidInv.filter(p => p.late).length, paidOnTime: paidInv.filter(p => !p.late).length,
    overdueCount: ents.filter(e => e.st === "overdue").length,
    postedInvAmt: sum(inv.filter(e => e.date >= "2026-01-01"), salesLcyOf), crMemoAmt: sum(ents.filter(e => e.type === "贷项通知单" && e.date >= "2026-01-01"), salesLcyOf),   // BC：Sales (LCY)，不含税
    outInvAmt: sum(drafts, d => lcyOf(d.amt, d.cur)), outCrAmt: 0, invDisc: 0,
    // 销售历史（BC Sales Hist. Sell-to FactBox）：单据张数
    hist: { quotes: 0, blanket: 0, orders: 0, invoices: drafts.length, returns: 0, credits: 0, pShip: 0, pInv: inv.length, pRet: 0, pCred: ents.filter(e => e.type === "贷项通知单").length },
  };
  c.percentLate = c.paidLate + c.paidOnTime ? Math.round(c.paidLate / (c.paidLate + c.paidOnTime) * 100) : 0;
  c.lastPayOnTime = paidInv.length ? (paidInv[paidInv.length - 1].late ? "否" : "是") : "";
  c.total = r2(c.bal + c.outOrders + c.shippedNotInv + c.outInv - c.invPrepmt);
  c.owedExpected = c.outInv; c.owedTotal = r2(c.bal + c.outInv);
  c.creditUse = c.creditLimit ? Math.round(c.bal / c.creditLimit * 100) : 0;
  c.costs = r2(c.sales * 0.72); c.profit = r2(c.sales - c.costs); c.profitPct = c.sales ? Math.round(c.profit / c.sales * 1000) / 10 : 0;
  c.totalSales = r2(c.postedInvAmt + c.crMemoAmt + c.outInvAmt + c.outCrAmt);   // BC Totals：已过账发票 + 贷项通知单 + 未过账的
  // 账龄（BC Aged Acc. Receivable Chart，按到期日）
  const open = ents.filter(e => e.remLcy !== 0), age = e => daysBetween(e.due, TODAY);
  c.aging = [["未到期", sum(open.filter(e => age(e) <= 0), e => e.remLcy)], ["1–30 天", sum(open.filter(e => age(e) > 0 && age(e) <= 30), e => e.remLcy)],
    ["31–60 天", sum(open.filter(e => age(e) > 30 && age(e) <= 60), e => e.remLcy)], ["60 天以上", sum(open.filter(e => age(e) > 60), e => e.remLcy)]];
  return c;
});
const custByNo = no => CUSTOMERS.find(c => c.no === no);
