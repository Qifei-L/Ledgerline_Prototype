// 样张数据：销售发票（未过账 SDI-…、已过账 SI-…）和客户最近的收款
// 金额 = 不含税；含税金额 = 金额 ×（1 + 税率）；未收 = 含税金额 − 已收。USD / KHR 10% 增值税，THB 出口零税率，另有一张 USD 零税率。
const TODAY = "2026-11-22";
const withVat = (amt, rate, cur) => { const p = cur === "KHR" ? 1 : 100; return Math.round(amt * (1 + rate) * p) / p; };
const POSTED = [
  //  编号, 原单号, 过账日期, 到期日, 客户, 币种, 金额, 税率, 已收, 描述, 固定状态, 贷项通知单, 新发票
  ["SI-098", "SDI-085", "2026-09-25", "2026-10-25", "Mekong Trading", "USD", 900, 0.1, 0, "样品（开错了）", "cancelled", "SCM-001"],
  ["SI-099", "SDI-086", "2026-11-12", "2026-12-12", "Bangkok Office Mart", "THB", 15000, 0, 0, "办公椅（单价错了）", "corrected", "SCM-002", "SI-120"],
  ["SI-120", "SDI-086", "2026-11-16", "2026-12-16", "Bangkok Office Mart", "THB", 14200, 0, 0, "办公椅（更正后）"],
  ["SI-101", "SDI-090", "2026-10-03", "2026-11-02", "Angkor Build Co., Ltd.", "USD", 3200, 0.1, 0, "10 月工程材料"],
  ["SI-102", "SDI-091", "2026-10-08", "2026-11-07", "Phnom Penh Fresh Mart", "USD", 2450, 0.1, 2695, "冷柜"],
  ["SI-103", "SDI-093", "2026-10-12", "2026-11-11", "金边建材贸易", "KHR", 4100000, 0.1, 2500000, "水泥 20 吨"],
  ["SI-104", "SDI-094", "2026-10-15", "2026-11-14", "Siem Reap Hotel Supply", "USD", 1500, 0.1, 1650, "客房用品"],
  ["SI-105", "SDI-096", "2026-10-20", "2026-11-29", "Bangkok Office Mart", "THB", 35250, 0, 0, "办公家具"],
  ["SI-106", "SDI-097", "2026-10-24", "2026-11-23", "暹粒五星酒店", "USD", 6420, 0.1, 4000, "布草"],
  ["SI-107", "SDI-099", "2026-10-28", "2026-11-27", "Mekong Trading", "USD", 4150, 0.1, 0, "10 月货款"],
  ["SI-108", "SDI-101", "2026-11-02", "2026-12-02", "Angkor Build Co., Ltd.", "USD", 7150, 0.1, 6150, "11 月工程材料"],
  ["SI-109", "SDI-103", "2026-11-04", "2026-12-04", "Bangkok Office Mart", "THB", 12800, 0, 12800, "文具"],
  ["SI-110", "SDI-104", "2026-11-06", "2026-12-06", "金边建材贸易", "KHR", 2050000, 0.1, 0, "钢筋"],
  ["SI-111", "SDI-107", "2026-11-10", "2026-12-10", "Phnom Penh Fresh Mart", "USD", 3280.5, 0.1, 0, "冷库维修"],
  ["SI-112", "SDI-109", "2026-11-14", "2026-12-14", "Siem Reap Hotel Supply", "USD", 980, 0.1, 0, "毛巾"],
  ["SI-113", "SO-0047", "2026-11-06", "2026-12-06", "Angkor Build Co., Ltd.", "USD", 17200, 0.1, 0, "门窗 40 套（订单 SO-0047，发货单 PSS-0031）"],
].map(([no, src, date, due, cust, cur, amt, rate, got, memo, fixed, memoNo, newNo]) => {
  const gross = withVat(amt, rate, cur), open = fixed ? 0 : Math.max(0, gross - got);
  return { no, src, date, due, cust, cur, amt, rate, gross, open, memo, memoNo, newNo,
    st: fixed || (open === 0 ? "paid" : due < TODAY ? "overdue" : open < gross ? "partial" : "unpaid") };
});
POSTED.sort((a, b) => a.no < b.no ? -1 : 1);
const DRAFTS = [
  ["SDI-113", "2026-11-18", "2026-12-18", "Angkor Build Co., Ltd.", "USD", 5400, 0.1, "open", "PO-7802", "门窗"],
  ["SDI-114", "2026-11-20", "2026-12-20", "Bangkok Office Mart", "THB", 8600, 0, "released", "BOM-95", "打印机"],
  ["SDI-115", "2026-11-21", "2026-12-21", "Mekong Trading", "USD", 1260, 0.1, "open", "MT-560", "样品"],
  ["SDI-116", "2026-11-21", "2026-12-21", "金边建材贸易", "KHR", 980000, 0.1, "pending", "JB-1061", "砂石"],
  ["SDI-117", "2026-11-22", "2026-12-22", "Phnom Penh Fresh Mart", "USD", 2150, 0.1, "released", "", "冷柜配件"],
  ["SDI-118", "2026-11-22", "2026-12-22", "暹粒五星酒店", "USD", 3300, 0.1, "open", "", "餐具"],
  ["SDI-119", "2026-11-22", "2026-12-22", "Siem Reap Hotel Supply", "USD", 760, 0, "pending", "SR-330", "拖鞋（零税率）"],
].map(([no, date, due, cust, cur, amt, rate, st, ref, memo]) => ({ no, date, due, cust, cur, amt, rate, gross: withVat(amt, rate, cur), st, ref, memo }));
const PAYS = { "Angkor Build Co., Ltd.": [["2026-11-12", "RC-1010", 6150, "USD"], ["2026-10-08", "RC-0981", 2800, "USD"]], "Phnom Penh Fresh Mart": [["2026-11-05", "RC-1006", 2695, "USD"]],
  "金边建材贸易": [["2026-11-15", "RC-1012", 2500000, "KHR"]], "Siem Reap Hotel Supply": [["2026-11-13", "RC-1011", 1650, "USD"]], "Bangkok Office Mart": [["2026-11-16", "RC-1013", 12800, "THB"]],
  "暹粒五星酒店": [["2026-11-17", "RC-1014", 4000, "USD"]], "Mekong Trading": [["2026-09-30", "RC-0950", 3900, "USD"]] };
