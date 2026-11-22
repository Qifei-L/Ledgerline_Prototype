// 样张数据：销售发票（未过账 SI-…、已过账 PSI-…）和客户最近的收款
// 金额 = 不含税；含税金额 = 金额 ×（1 + 税率）；未收 = 含税金额 − 已收。USD / KHR 10% 增值税，THB 出口零税率，另有一张 USD 零税率。
const TODAY = "2026-11-22";
const withVat = (amt, rate, cur) => { const p = cur === "KHR" ? 1 : 100; return Math.round(amt * (1 + rate) * p) / p; };
const POSTED = [
  //  编号, 原单号, 过账日期, 到期日, 客户, 币种, 金额, 税率, 已收, 描述, 固定状态, 贷项通知单, 新发票
  ["PSI-0098", "SI-0085", "2026-09-25", "2026-10-25", "Mekong Trading", "USD", 900, 0.1, 0, "样品（开错了）", "cancelled", "SCM-001"],
  ["PSI-0099", "SI-0086", "2026-11-12", "2026-12-12", "Bangkok Office Mart", "THB", 15000, 0, 0, "办公椅（单价错了）", "corrected", "SCM-002", "PSI-0120"],
  ["PSI-0120", "SI-0086", "2026-11-16", "2026-12-16", "Bangkok Office Mart", "THB", 14200, 0, 0, "办公椅（更正后）"],
  ["PSI-0101", "SI-0090", "2026-10-03", "2026-11-02", "Angkor Build Co., Ltd.", "USD", 3200, 0.1, 0, "10 月工程材料"],
  ["PSI-0102", "SI-0091", "2026-10-08", "2026-11-07", "Phnom Penh Fresh Mart", "USD", 2450, 0.1, 2695, "冷柜"],
  ["PSI-0103", "SI-0093", "2026-10-12", "2026-11-11", "金边建材贸易", "KHR", 4100000, 0.1, 2500000, "水泥 20 吨"],
  ["PSI-0104", "SI-0094", "2026-10-15", "2026-11-14", "Siem Reap Hotel Supply", "USD", 1500, 0.1, 1650, "客房用品"],
  ["PSI-0105", "SI-0096", "2026-10-20", "2026-11-29", "Bangkok Office Mart", "THB", 35250, 0, 0, "办公家具"],
  ["PSI-0106", "SI-0097", "2026-10-24", "2026-11-23", "暹粒五星酒店", "USD", 6420, 0.1, 4000, "布草"],
  ["PSI-0107", "SI-0099", "2026-10-28", "2026-11-27", "Mekong Trading", "USD", 4150, 0.1, 0, "10 月货款"],
  ["PSI-0108", "SI-0101", "2026-11-02", "2026-12-02", "Angkor Build Co., Ltd.", "USD", 7150, 0.1, 6150, "11 月工程材料"],
  ["PSI-0109", "SI-0103", "2026-11-04", "2026-12-04", "Bangkok Office Mart", "THB", 12800, 0, 12800, "文具"],
  ["PSI-0110", "SI-0104", "2026-11-06", "2026-12-06", "金边建材贸易", "KHR", 2050000, 0.1, 0, "钢筋"],
  ["PSI-0111", "SI-0107", "2026-11-10", "2026-12-10", "Phnom Penh Fresh Mart", "USD", 3280.5, 0.1, 0, "冷库维修"],
  ["PSI-0112", "SI-0109", "2026-11-14", "2026-12-14", "Siem Reap Hotel Supply", "USD", 980, 0.1, 0, "毛巾"],
  ["PSI-0113", "SO-0047", "2026-11-06", "2026-12-06", "Angkor Build Co., Ltd.", "USD", 17200, 0.1, 0, "门窗 40 套（订单 SO-0047，发货单 PSS-0031）"],
].map(([no, src, date, due, cust, cur, amt, rate, got, memo, fixed, memoNo, newNo]) => {
  const gross = withVat(amt, rate, cur), open = fixed ? 0 : Math.max(0, gross - got);
  return { no, src, date, due, cust, cur, amt, rate, gross, open, memo, memoNo, newNo,
    st: fixed || (open === 0 ? "paid" : due < TODAY ? "overdue" : open < gross ? "partial" : "unpaid") };
});
POSTED.sort((a, b) => a.no < b.no ? -1 : 1);
const DRAFTS = [
  ["SI-0113", "2026-11-18", "2026-12-18", "Angkor Build Co., Ltd.", "USD", 5400, 0.1, "open", "PO-7802", "门窗"],
  ["SI-0114", "2026-11-20", "2026-12-20", "Bangkok Office Mart", "THB", 8600, 0, "released", "BOM-95", "打印机"],
  ["SI-0115", "2026-11-21", "2026-12-21", "Mekong Trading", "USD", 1260, 0.1, "open", "MT-560", "样品"],
  ["SI-0116", "2026-11-21", "2026-12-21", "金边建材贸易", "KHR", 980000, 0.1, "pending", "JB-1061", "砂石"],
  ["SI-0117", "2026-11-22", "2026-12-22", "Phnom Penh Fresh Mart", "USD", 2150, 0.1, "released", "", "冷柜配件"],
  ["SI-0118", "2026-11-22", "2026-12-22", "暹粒五星酒店", "USD", 3300, 0.1, "open", "", "餐具"],
  ["SI-0119", "2026-11-22", "2026-12-22", "Siem Reap Hotel Supply", "USD", 760, 0, "pending", "SR-330", "拖鞋（零税率）"],
].map(([no, date, due, cust, cur, amt, rate, st, ref, memo]) => ({ no, date, due, cust, cur, amt, rate, gross: withVat(amt, rate, cur), st, ref, memo }));
const PAYS = { "Angkor Build Co., Ltd.": [["2026-11-12", "RC-1010", 6150, "USD"], ["2026-10-08", "RC-0981", 2800, "USD"]], "Phnom Penh Fresh Mart": [["2026-11-05", "RC-1006", 2695, "USD"]],
  "金边建材贸易": [["2026-11-15", "RC-1012", 2500000, "KHR"]], "Siem Reap Hotel Supply": [["2026-11-13", "RC-1011", 1650, "USD"]], "Bangkok Office Mart": [["2026-11-16", "RC-1013", 12800, "THB"]],
  "暹粒五星酒店": [["2026-11-17", "RC-1014", 4000, "USD"]], "Mekong Trading": [["2026-09-30", "RC-0950", 3900, "USD"]] };
