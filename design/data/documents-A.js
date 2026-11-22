// 样张数据：销售报价（SQ-…）、销售订单（SO-…）、框架销售订单（BSO-…）、已过账销售发货单（PSS-…）。
// 照 BC 表 36 Sales Header / 37 Sales Line（Document Type = Quote / Order / Blanket Order）和表 110 / 111 Sales Shipment Header / Line。
// 客户、物品和 data/accounts.js、js/list-invoices.js 的 ITEMS 一致；今天 = 2026-11-22（同 data/invoices.js）。
// 金额 = 不含税（BC Amount）；含税金额 = BC Amount Including VAT。本币 USD；样张汇率 1 USD = 4,100 KHR / 35.30 THB。
// 加载顺序：data/accounts.js → data/invoices.js（TODAY、withVat）→ 本文件。没有 invoices.js 也能单独用（下面有后备）。
const A_TODAY = typeof TODAY !== "undefined" ? TODAY : "2026-11-22";
const aVat = (amt, rate, cur) => { const p = cur === "KHR" ? 1 : 100; return Math.round(amt * (1 + rate) * p) / p; };
const A_RATE = { USD: 1, KHR: 4100, THB: 35.3 };
const aLcy = (n, cur) => Math.round(n / A_RATE[cur] * 100) / 100;   // 换成本币（USD）

// 状态（BC Sales Document Status）：四种未过账单据共用（清单、单据页都用）
const A_ST = { open: ["draft", "未发布"], released: ["posted", "已发布"], pending: ["warning", "待审批"], prepay: ["warning", "待预付款"] };
const A_ST_FILTER = { open: ["未发布", i => i.st === "open"], released: ["已发布", i => i.st === "released"], pending: ["待审批", i => i.st === "pending"] };

// ---- 销售报价（BC 页面 9300 Sales Quotes）----
// 状态 = BC Status：open 未发布 · released 已发布 · pending 待审批。“已过期”不是状态，是 报价有效期至 < 今天（BC“删除过期报价”用同一条件）。
// 生成订单 / 生成发票之后，BC 会删除报价（按“销售与应收设置 · 归档报价”归档），所以清单里没有“已转订单”的报价。
const QUOTES = [
  //  编号, 过账日期, 单据日期, 到期日, 报价有效期至, 要求交货日期, 客户编号, 币种, 金额, 税率, 状态, 报价已接受, 报价接受日期, 联系人, 外部单据编号, 地点代码, 指派用户, 销售员, 描述
  ["SQ-0041", "2026-11-05", "2026-11-05", "2026-12-05", "2026-12-05", "2026-12-15", "C10010", "USD", 19600, 0.1, "open", false, "", "Sok Dara", "RFQ-B2-07", "金边仓", "Sokha Chan", "Sokha Chan", "B 工地二期门窗和型材"],
  ["SQ-0042", "2026-11-12", "2026-11-12", "2026-12-12", "2026-11-26", "2026-11-28", "C10110", "USD", 3700, 0.1, "released", true, "2026-11-20", "", "", "暹粒门店", "Lina Sok", "Lina Sok", "厨房冷柜 2 台"],
  ["SQ-0043", "2026-11-01", "2026-11-01", "2026-12-01", "2026-11-15", "", "C10200", "THB", 12900, 0, "open", false, "", "Somchai P.", "BOM-RFQ-31", "金边二仓", "Dara Kim", "Dara Kim", "激光打印机 3 台（出口零税率）"],
  ["SQ-0044", "2026-11-19", "2026-11-19", "2026-12-19", "2026-12-03", "2026-12-10", "C10100", "KHR", 4100000, 0.1, "pending", false, "", "王建华", "JB-Q-88", "金边仓", "Dara Kim", "Dara Kim", "钢筋 5 吨"],
  ["SQ-0045", "2026-11-21", "2026-11-21", "2026-12-21", "2026-12-21", "", "C10020", "USD", 1400, 0.1, "open", false, "", "Chan Vanna", "", "金边仓", "Dara Kim", "Dara Kim", "冷柜配件和安装"],
  ["SQ-0046", "2026-11-03", "2026-11-03", "2026-12-03", "2026-11-20", "", "C10030", "USD", 1850, 0.1, "released", false, "", "Lim Srey", "SR-Q-12", "暹粒门店", "Lina Sok", "Lina Sok", "双门冷柜"],
].map(([no, date, docDate, due, validTo, reqDel, custNo, cur, amt, rate, st, accepted, acceptedDate, contact, ref, location, assignee, salesperson, memo]) => ({
  no, date, docDate, due, validTo, reqDel, custNo, cust: aCustName(custNo), cur, amt, rate, gross: aVat(amt, rate, cur), st, accepted, acceptedDate, contact, ref, location, assignee, salesperson, memo,
  expired: validTo !== "" && validTo < A_TODAY }));

// ---- 销售订单（BC 页面 9305 Sales Order List）----
// 状态 = BC Status：open 未发布 · released 已发布 · pending 待审批 · prepay 待预付款（样张没有）。
// 已发货未开票金额（本币）= BC Amt. Ship. Not Inv. (LCY) Base（不含税）；…（含税）= Amt. Ship. Not Inv. (LCY)。完全发货 = BC Completely Shipped。
// 全部发货并全部开票的订单 BC 过账时自动删除（例：SO-0047，只剩 PSS-0031 和 PSI-0113）。
const ORDERS = [
  //  编号, 单据日期, 过账日期, 到期日, 发货日期, 客户编号, 币种, 金额, 税率, 状态, 外部单据编号, 地点代码, 指派用户, 报价编号, 框架订单编号, 已发货未开票（原币，不含税）, 完全发货, 已有发货, 描述
  ["SO-0051", "2026-11-16", "2026-11-16", "2026-12-16", "2026-11-18", "C10010", "USD", 15000, 0.1, "released", "PO-7810", "金边仓", "Sokha Chan", "", "BSO-0003", 10000, false, true, "铝型材 300 米（框架订单）"],
  ["SO-0052", "2026-11-17", "2026-11-17", "2026-12-17", "2026-11-21", "C10110", "USD", 6150, 0.1, "released", "", "暹粒门店", "Lina Sok", "SQ-0039", "", 0, false, false, "双门冷柜 3 台和安装"],
  ["SO-0053", "2026-11-20", "2026-11-20", "2026-12-20", "2026-11-26", "C10200", "THB", 8600, 0, "open", "BOM-97", "金边二仓", "Dara Kim", "", "", 0, false, false, "激光打印机 2 台"],
  ["SO-0054", "2026-11-20", "2026-11-20", "2026-12-20", "2026-11-28", "C10050", "USD", 13500, 0.1, "pending", "MT-571", "金边仓", "Sokha Chan", "", "", 0, false, false, "门窗 30 套"],
  ["SO-0055", "2026-11-10", "2026-11-10", "2026-12-10", "2026-11-19", "C10030", "USD", 2400, 0.1, "released", "SR-PO-88", "暹粒门店", "Lina Sok", "", "", 2400, true, true, "冷柜配件 20 件"],
  ["SO-0056", "2026-11-19", "2026-11-19", "2026-12-19", "2026-11-21", "C10100", "KHR", 8200000, 0.1, "released", "JB-1070", "金边仓", "Dara Kim", "", "BSO-0005", 3075000, false, true, "水泥 40 吨（框架订单）"],
  ["SO-0057", "2026-11-22", "2026-11-22", "2026-12-22", "2026-11-30", "C10020", "USD", 3700, 0.1, "open", "", "金边仓", "Dara Kim", "", "", 0, false, false, "双门冷柜 2 台"],
].map(([no, docDate, date, due, shipDate, custNo, cur, amt, rate, st, ref, location, assignee, quoteNo, blanketNo, sni, complete, shipped, memo]) => ({
  no, docDate, date: docDate, postDate: date, due, shipDate, custNo, cust: aCustName(custNo), cur, amt, rate, gross: aVat(amt, rate, cur), st, ref, location, assignee, quoteNo, blanketNo, memo,
  sniBase: aLcy(sni, cur), sni: aLcy(aVat(sni, rate, cur), cur), complete, shipped,
  // BC 视图：可以发货 = 已发布、没发完、发货日期 ≤ 今天；已延迟 = 同上且发货日期 < 今天（BC Late Order Shipping）
  ready: st === "released" && !complete && shipDate <= A_TODAY, late: st === "released" && !complete && shipDate < A_TODAY }));

// ---- 已过账销售发货单（BC 页面 142 Posted Sales Shipments）----
// BC 发货单没有状态字段，也没有金额。这里的“开票情况”是从行的 已开票数量 / 更正（撤销发货）推出来的（偏离 BC，见 spec.md）：
// notinv 未开票 · partinv 部分开票 · invoiced 已开票 · undone 已撤销（BC Undo Shipment：每行加一条负数的更正行）。
const SHIPMENTS = [
  //  编号, 过账日期, 客户编号, 币种, 地点代码, 打印次数, 订单编号, 外部单据编号, 发货日期, 承运商, 包裹追踪号, 开票情况, 发票编号, 描述
  ["PSS-0031", "2026-11-06", "C10010", "USD", "金边仓", 1, "SO-0047", "PO-7795", "2026-11-06", "自提", "", "invoiced", "PSI-0113", "门窗 40 套（框架订单 BSO-0003）"],
  ["PSS-0032", "2026-11-12", "C10030", "USD", "暹粒门店", 1, "SO-0055", "SR-PO-88", "2026-11-12", "DHL", "DHL-7780991", "undone", "", "冷柜配件 25 件（数量错了，已撤销）"],
  ["PSS-0033", "2026-11-18", "C10010", "USD", "金边仓", 0, "SO-0051", "PO-7810", "2026-11-18", "Kerry", "KRY-55102", "notinv", "", "铝型材 200 米"],
  ["PSS-0034", "2026-11-19", "C10030", "USD", "暹粒门店", 1, "SO-0055", "SR-PO-88", "2026-11-19", "DHL", "DHL-7781203", "notinv", "", "冷柜配件 20 件"],
  ["PSS-0035", "2026-11-21", "C10100", "KHR", "金边仓", 0, "SO-0056", "JB-1070", "2026-11-21", "自提", "", "notinv", "", "水泥 15 吨"],
].map(([no, date, custNo, cur, location, printed, orderNo, ref, shipDate, agent, tracking, st, invNo, memo]) => ({
  no, date, custNo, cust: aCustName(custNo), cur, location, printed, orderNo, src: orderNo, ref, shipDate, agent, tracking, st, invNo, memo }));

// ---- 框架销售订单（BC 页面 9303 Blanket Sales Orders）----
// 状态 = BC Status：open 未发布 · released 已发布 · pending 待审批。BC 清单没有金额列；金额放在列设置里（偏离，见 spec.md）。
const BLANKETS = [
  //  编号, 单据日期, 客户编号, 币种, 金额, 税率, 状态, 外部单据编号, 联系人, 地点代码, 指派用户, 销售员, 描述
  ["BSO-0003", "2026-09-01", "C10010", "USD", 151600, 0.1, "released", "FA-2026-01", "Sok Dara", "金边仓", "Sokha Chan", "Sokha Chan", "2026 年度铝型材和门窗"],
  ["BSO-0004", "2026-11-15", "C10020", "USD", 57500, 0.1, "open", "", "Chan Vanna", "金边仓", "Dara Kim", "Dara Kim", "冷柜配件年度供货"],
  ["BSO-0005", "2026-10-20", "C10100", "KHR", 49200000, 0.1, "released", "JB-FA-12", "王建华", "金边仓", "Dara Kim", "Dara Kim", "水泥 240 吨（2026 Q4–2027 Q1）"],
].map(([no, docDate, custNo, cur, amt, rate, st, ref, contact, location, assignee, salesperson, memo]) => ({
  no, docDate, date: docDate, custNo, cust: aCustName(custNo), cur, amt, rate, gross: aVat(amt, rate, cur), st, ref, contact, location, assignee, salesperson, memo }));

// 订单过账开票时生成的已过账销售发票：要加进 data/invoices.js 的 POSTED（同一格式），客户分类账 data/ledger.js 也要加一条。整合时决定。
const POSTED_FROM_ORDERS = [
  //  编号, 原单号（订单）, 过账日期, 到期日, 客户, 币种, 金额, 税率, 已收, 描述
  ["PSI-0113", "SO-0047", "2026-11-06", "2026-12-06", "Angkor Build Co., Ltd.", "USD", 17200, 0.1, 0, "门窗 40 套（订单 SO-0047）"],
];

function aCustName(no) {   // 客户编号 → 名称（data/accounts.js 的 OPTIONS["客户"]）
  const o = typeof OPTIONS !== "undefined" && OPTIONS["客户"].find(c => c[0] === no);
  return o ? o[1] : ({ C10010: "Angkor Build Co., Ltd.", C10020: "Phnom Penh Fresh Mart", C10030: "Siem Reap Hotel Supply", C10050: "Mekong Trading", C10100: "金边建材贸易", C10110: "暹粒五星酒店", C10200: "Bangkok Office Mart" }[no] || no);
}

// ---- 单据页的完整样张（表头 + 行）----
// 行是对象，键和 js/doc-types-A.js 里每种单据的 lines.cols 的 k 一致；金额、含税金额、行金额由页面算。
// 类型：物品 / 科目（同发票）。税：10% / 0%。
const DOC_SAMPLES_A = {
  // 未发布的报价：能改；有 生成订单 / 生成发票
  "SQ-0041": { kind: "quote", status: "open", head: { cust: "Angkor Build Co., Ltd.", contact: "Sok Dara", ext: "RFQ-B2-07", docDate: "2026-11-05", validTo: "2026-12-05", accepted: "", acceptedDate: "",
      due: "2026-12-05", reqDel: "2026-12-15", yourRef: "李经理", salesperson: "Sokha Chan", assignee: "Sokha Chan", orderDate: "2026-11-05", workDesc: "B 工地二期：门窗 20 套、铝型材 200 米",
      cur: "USD", rate: "", bank: "ABA 美元户", inclVat: "", vatBusGroup: "国内", terms: "30 天", method: "银行转账", dept: "工程部", project: "P-2026-018 金边 B 工地", pmtDiscPct: "", pmtDiscDate: "", location: "金边仓",
      shipToOpt: "默认（销售客户地址）", shipTo: "", shipDate: "2026-12-15", shipMethod: "送货上门", agent: "", service: "", tracking: "", billToOpt: "默认（客户）", billTo: "" },
    lines: [{ type: "物品", no: "IT-1001", desc: "门窗（铝合金）", loc: "金边仓", qty: 20, unit: "套", price: 450, disc: 0, vat: "10%" },
      { type: "物品", no: "IT-1002", desc: "铝型材", loc: "金边仓", qty: 200, unit: "米", price: 53, disc: 0, vat: "10%" }] },

  // 已发布、部分发货的订单（来自框架订单 BSO-0003）：铝型材 300 米，已发 200（PSS-0033），没开票
  "SO-0051": { kind: "order", status: "released", head: { cust: "Angkor Build Co., Ltd.", contact: "Sok Dara", quoteNo: "", docDate: "2026-11-16", postDate: "2026-11-16", orderDate: "2026-11-16", due: "2026-12-16",
      reqDel: "2026-11-18", promDel: "", ext: "PO-7810", yourRef: "李经理", salesperson: "Sokha Chan", assignee: "Sokha Chan", workDesc: "",
      cur: "USD", rate: "", bank: "ABA 美元户", inclVat: "", vatBusGroup: "国内", terms: "30 天", method: "银行转账", dept: "工程部", project: "P-2026-018 金边 B 工地", pmtDiscPct: "", pmtDiscDate: "",
      shipToOpt: "自定义地址", shipTo: "金边 · 7 月堡区 B 工地", shipMethod: "送货上门", agent: "Kerry", service: "城内当天", tracking: "KRY-55102", billToOpt: "默认（客户）", billTo: "",
      location: "金边仓", shipDate: "2026-11-18", shipAdvice: "部分", prepPct: "", prepTerms: "", prepDue: "" },
    lines: [{ type: "物品", no: "IT-1002", desc: "铝型材", loc: "金边仓", qty: 300, unit: "米", price: 50, disc: 0, vat: "10%", toShip: 100, shipped: 200, toInv: 300, invoiced: 0, shipDate: "2026-11-18", blanketNo: "BSO-0003" }] },

  // 未发布的订单（THB，出口零税率）：能改；过账时选 发货 / 开票 / 发货并开票
  "SO-0053": { kind: "order", status: "open", head: { cust: "Bangkok Office Mart", contact: "Somchai P.", quoteNo: "", docDate: "2026-11-20", postDate: "2026-11-20", orderDate: "2026-11-20", due: "2026-12-20",
      reqDel: "2026-11-26", promDel: "", ext: "BOM-97", yourRef: "Somchai", salesperson: "Dara Kim", assignee: "Dara Kim", workDesc: "",
      cur: "THB", rate: "35.30", bank: "Kasikorn 泰铢户", inclVat: "", vatBusGroup: "出口（零税率）", terms: "30 天", method: "银行转账", dept: "销售部", project: "", pmtDiscPct: "2", pmtDiscDate: "2026-11-30",
      shipToOpt: "自定义地址", shipTo: "Bangkok · Sukhumvit Rd. 120", shipMethod: "快递", agent: "DHL", service: "陆运", tracking: "", billToOpt: "默认（客户）", billTo: "",
      location: "金边二仓", shipDate: "2026-11-26", shipAdvice: "部分", prepPct: "", prepTerms: "", prepDue: "" },
    lines: [{ type: "物品", no: "IT-2001", desc: "激光打印机", loc: "金边二仓", qty: 2, unit: "台", price: 4300, disc: 0, vat: "0%", toShip: 2, shipped: 0, toInv: 2, invoiced: 0, shipDate: "2026-11-26" }] },

  // 已发布的框架订单：门窗已发已开 40 套（SO-0047），铝型材已发 200 米（SO-0051）；“本次发货数量”填了才能 生成订单
  "BSO-0003": { kind: "blanket", status: "released", head: { cust: "Angkor Build Co., Ltd.", contact: "Sok Dara", docDate: "2026-09-01", due: "2026-10-01", orderDate: "2026-09-01", ext: "FA-2026-01",
      yourRef: "李经理", salesperson: "Sokha Chan", campaign: "", respCenter: "", assignee: "Sokha Chan", archived: 1,
      cur: "USD", rate: "", bank: "ABA 美元户", shipDate: "2026-09-01", inclVat: "", vatBusGroup: "国内", terms: "30 天", method: "银行转账", dept: "工程部", project: "P-2026-018 金边 B 工地",
      pmtDiscDate: "", pmtDiscPct: "", location: "金边仓",
      shipToOpt: "自定义地址", shipTo: "金边 · 7 月堡区 B 工地", shipMethod: "送货上门", agent: "", service: "", tracking: "", billToOpt: "默认（客户）", billTo: "" },
    lines: [{ type: "物品", no: "IT-1002", desc: "铝型材", loc: "金边仓", qty: 2000, unit: "米", price: 50, disc: 0, vat: "10%", toShip: 0, shipped: 200, invoiced: 0, shipDate: "2026-12-31" },
      { type: "物品", no: "IT-1001", desc: "门窗（铝合金）", loc: "金边仓", qty: 120, unit: "套", price: 430, disc: 0, vat: "10%", toShip: 0, shipped: 40, invoiced: 40, shipDate: "2026-12-31" }] },

  // 已过账发货单（未开票）：只能改承运商、承运商服务、包裹追踪号（BC 更新单据）；删除 = 撤销发货
  "PSS-0033": { kind: "shipment", status: "notinv", posted: true, head: { cust: "Angkor Build Co., Ltd.", contact: "Sok Dara", postDate: "2026-11-18", docDate: "2026-11-18", reqDel: "2026-11-18", promDel: "",
      quoteNo: "", orderNo: "SO-0051", ext: "PO-7810", salesperson: "Sokha Chan", respCenter: "", printed: 0, workDesc: "",
      shipToCode: "", shipTo: "金边 · 7 月堡区 B 工地", shipContact: "李经理", location: "金边仓", shipMethod: "送货上门", agent: "Kerry", service: "城内当天", tracking: "KRY-55102", shipDate: "2026-11-18",
      billTo: "Angkor Build Co., Ltd.", billContact: "Sok Dara", dept: "工程部", project: "P-2026-018 金边 B 工地" },
    lines: [{ type: "物品", no: "IT-1002", desc: "铝型材", loc: "金边仓", qty: 200, unit: "米", invoiced: 0, shipDate: "2026-11-18", correction: false }] },

  // 已撤销的发货单：原行 25 件 + 更正行 −25 件（BC Undo Shipment）
  "PSS-0032": { kind: "shipment", status: "undone", posted: true, head: { cust: "Siem Reap Hotel Supply", contact: "Lim Srey", postDate: "2026-11-12", docDate: "2026-11-12", reqDel: "", promDel: "",
      quoteNo: "", orderNo: "SO-0055", ext: "SR-PO-88", salesperson: "Lina Sok", respCenter: "", printed: 1, workDesc: "",
      shipToCode: "", shipTo: "暹粒 · Sivatha Road", shipContact: "Lim Srey", location: "暹粒门店", shipMethod: "快递", agent: "DHL", service: "陆运", tracking: "DHL-7780991", shipDate: "2026-11-12",
      billTo: "Siem Reap Hotel Supply", billContact: "Lim Srey", dept: "门店", project: "" },
    lines: [{ type: "物品", no: "IT-3001", desc: "冷柜配件", loc: "暹粒门店", qty: 25, unit: "件", invoiced: 0, shipDate: "2026-11-12", correction: false },
      { type: "物品", no: "IT-3001", desc: "冷柜配件", loc: "暹粒门店", qty: -25, unit: "件", invoiced: 0, shipDate: "2026-11-12", correction: true }] },
};
