// 样张数据（草稿，给集成用）：物品（BC 表 27 Item）+ 物品分类账分录（BC 表 32 Item Ledger Entry）。放到 data/items.js，在 data/ledger.js 之后加载（用 RATE、lcyOf、r2）。
// 字段名照 BC（中文是 BC 名称的翻译）。库存（Inventory）、销售额、成本这些 FlowField 从下面的物品分类账算出来，和已过账发票（data/invoices.js 的 POSTED）的金额一致。
// 集成时：删掉 data/documents.js 里旧的 ITEMS（这里的 ITEMS 仍有 no、name、unit、price、stock，单据页的选择器照常能用）。
// 金额都是本币 USD（BC：物品的单价、单位成本是本币）。
const ITEM_OPT = {
  type: ["库存", "服务", "非库存"],                               // BC Item.Type: Inventory, Service, Non-Inventory
  costing: ["FIFO", "LIFO", "特定", "平均", "标准"],              // BC Costing Method: FIFO, LIFO, Specific, Average, Standard
  priceProfit: ["利润=价格-成本", "价格=成本+利润", "无关系"],      // BC Price/Profit Calculation
  replen: ["采购", "装配"],                                      // BC Replenishment System（Business Manager 里只有这两个；生产订单 = Premium）
  invPg: ["", "转售", "原材料"],                                  // 库存过账组（BC 演示：RESALE、RAW MAT）
  genProd: ["零售", "服务", "杂项"],                              // 一般产品过账组（BC 演示：RETAIL、SERVICES、MISC）
  vatProd: ["标准", "零税率"],                                    // 增值税产品过账组；出口的零税率由增值税业务过账组决定
  category: ["", "建材", "办公设备", "办公家具", "制冷设备", "酒店用品"],
  uom: ["套", "米", "吨", "台", "把", "张", "件", "条", "次", "小时"],
  location: ["金边仓", "金边二仓", "暹粒门店"],
  reorder: ["", "固定再订购数量", "最大数量", "订单", "批对批"],   // BC Reordering Policy
  reserve: ["从不", "可选", "总是"],
  orderTracking: ["无", "仅跟踪", "跟踪和操作消息"],
};
// 主数据：编号, 描述, 类型, 基本计量单位, 单价, 单位成本, 物品类别代码, 库存过账组, 一般产品过账组, 供应商编号, 货架号
const ITEM_MASTER = [
  ["IT-1001", "门窗（铝合金）", "库存", "套", 450, 310, "建材", "转售", "零售", "", "A-01"],
  ["IT-1002", "铝型材", "库存", "米", 53, 36, "建材", "转售", "零售", "", "A-02"],
  ["IT-1003", "水泥", "库存", "吨", 50, 38, "建材", "转售", "零售", "V20010", "C-01"],
  ["IT-1004", "钢筋", "库存", "吨", 500, 410, "建材", "转售", "零售", "", "C-02"],
  ["IT-2001", "激光打印机", "库存", "台", 121.8, 88, "办公设备", "转售", "零售", "", "B-01"],
  ["IT-2002", "办公椅", "库存", "把", 20.1, 13.5, "办公家具", "转售", "零售", "", "B-03"],
  ["IT-2003", "办公桌", "库存", "张", 66.6, 45, "办公家具", "转售", "零售", "", "B-04"],
  ["IT-2004", "文具套装", "库存", "套", 5.7, 3.4, "办公设备", "转售", "零售", "", "B-02"],
  ["IT-3001", "冷柜配件", "库存", "件", 120, 80, "制冷设备", "转售", "零售", "", "D-02"],
  ["IT-3002", "冷柜（双门）", "库存", "台", 1850, 1320, "制冷设备", "转售", "零售", "", "D-01"],
  ["IT-4001", "毛巾", "库存", "条", 2, 1.2, "酒店用品", "转售", "零售", "", "E-01"],
  ["IT-4002", "布草套件", "库存", "套", 30, 19.5, "酒店用品", "转售", "零售", "", "E-02"],
  ["IT-4003", "客房用品套装", "库存", "套", 1.5, 0.9, "酒店用品", "转售", "零售", "", "E-03"],
  ["SV-0001", "安装服务", "服务", "次", 200, 0, "", "", "服务", "", ""],
  ["SV-0002", "冷库维修工时", "服务", "小时", 45, 0, "", "", "服务", "", ""],
  ["NI-0001", "包装材料", "非库存", "件", 0, 0.8, "", "", "杂项", "", ""],
];
// 物品分类账分录（BC Item Ledger Entry）：过账日期, 分录类型, 单据类型, 单据编号, 物品编号, 地点代码, 数量, 行金额（单据币种，不含税）, 单据币种, 来源（客户 / 供应商）
// 销售 = 负数量；贷项通知单（取消 / 更正）= 正数量退回。期初 = 正调整（初始设置时的期初库存）。
const ILE_SRC = [
  ["2026-09-01", "正调整", "", "OPEN-2026", "IT-1001", "金边仓", 70, 0, "USD", ""],
  ["2026-09-01", "正调整", "", "OPEN-2026", "IT-1002", "金边仓", 990, 0, "USD", ""],
  ["2026-09-01", "正调整", "", "OPEN-2026", "IT-1003", "金边仓", 95, 0, "USD", ""],
  ["2026-09-01", "正调整", "", "OPEN-2026", "IT-1004", "金边仓", 13, 0, "USD", ""],
  ["2026-09-01", "正调整", "", "OPEN-2026", "IT-2001", "金边二仓", 6, 0, "USD", ""],
  ["2026-09-01", "正调整", "", "OPEN-2026", "IT-2002", "金边二仓", 45, 0, "USD", ""],
  ["2026-09-01", "正调整", "", "OPEN-2026", "IT-2003", "金边二仓", 20, 0, "USD", ""],
  ["2026-09-01", "正调整", "", "OPEN-2026", "IT-2004", "金边二仓", 200, 0, "USD", ""],
  ["2026-09-01", "正调整", "", "OPEN-2026", "IT-3001", "金边仓", 110, 0, "USD", ""],
  ["2026-09-01", "正调整", "", "OPEN-2026", "IT-3002", "金边仓", 6, 0, "USD", ""],
  ["2026-09-01", "正调整", "", "OPEN-2026", "IT-4001", "暹粒门店", 1000, 0, "USD", ""],
  ["2026-09-01", "正调整", "", "OPEN-2026", "IT-4002", "暹粒门店", 300, 0, "USD", ""],
  ["2026-09-01", "正调整", "", "OPEN-2026", "IT-4003", "暹粒门店", 1500, 0, "USD", ""],
  // 销售（金额 = 已过账发票的行，合计等于 POSTED 的“金额”）
  ["2026-09-25", "销售", "销售发票", "PSI-0098", "IT-1001", "金边仓", -2, 900, "USD", "Mekong Trading"],
  ["2026-10-02", "销售", "销售贷项通知单", "SCM-001", "IT-1001", "金边仓", 2, -900, "USD", "Mekong Trading"],
  ["2026-10-03", "销售", "销售发票", "PSI-0101", "IT-1001", "金边仓", -4, 1800, "USD", "Angkor Build Co., Ltd."],
  ["2026-10-03", "销售", "销售发票", "PSI-0101", "SV-0001", "", -1, 1400, "USD", "Angkor Build Co., Ltd."],   // 行单价 1,400（工程安装包干，改了物品单价）
  ["2026-10-08", "销售", "销售发票", "PSI-0102", "IT-3002", "金边仓", -1, 1850, "USD", "Phnom Penh Fresh Mart"],
  ["2026-10-08", "销售", "销售发票", "PSI-0102", "IT-3001", "金边仓", -5, 600, "USD", "Phnom Penh Fresh Mart"],
  ["2026-10-12", "销售", "销售发票", "PSI-0103", "IT-1003", "金边仓", -20, 4100000, "KHR", "金边建材贸易"],
  ["2026-10-15", "销售", "销售发票", "PSI-0104", "IT-4003", "暹粒门店", -1000, 1500, "USD", "Siem Reap Hotel Supply"],
  ["2026-10-20", "采购", "采购发票", "PPI-0031", "IT-1001", "金边仓", 23, 7130, "USD", "V20010"],
  ["2026-10-20", "采购", "采购发票", "PPI-0031", "IT-1002", "金边仓", 490, 17640, "USD", "V20010"],
  ["2026-10-20", "销售", "销售发票", "PSI-0105", "IT-2003", "金边二仓", -15, 35250, "THB", "Bangkok Office Mart"],
  ["2026-10-24", "销售", "销售发票", "PSI-0106", "IT-4002", "暹粒门店", -214, 6420, "USD", "暹粒五星酒店"],
  ["2026-10-28", "销售", "销售发票", "PSI-0107", "IT-3002", "金边仓", -2, 3700, "USD", "Mekong Trading"],
  ["2026-10-28", "销售", "销售发票", "PSI-0107", "IT-1001", "金边仓", -1, 450, "USD", "Mekong Trading"],
  ["2026-11-02", "销售", "销售发票", "PSI-0108", "IT-1001", "金边仓", -10, 4500, "USD", "Angkor Build Co., Ltd."],
  ["2026-11-02", "销售", "销售发票", "PSI-0108", "IT-1002", "金边仓", -50, 2650, "USD", "Angkor Build Co., Ltd."],
  ["2026-11-04", "销售", "销售发票", "PSI-0109", "IT-2004", "金边二仓", -64, 12800, "THB", "Bangkok Office Mart"],
  ["2026-11-06", "销售", "销售发票", "PSI-0110", "IT-1004", "金边仓", -1, 2050000, "KHR", "金边建材贸易"],
  ["2026-11-10", "销售", "销售发票", "PSI-0111", "SV-0002", "", -72.9, 3280.5, "USD", "Phnom Penh Fresh Mart"],
  ["2026-11-12", "销售", "销售发票", "PSI-0099", "IT-2002", "金边二仓", -20, 15000, "THB", "Bangkok Office Mart"],
  ["2026-11-14", "销售", "销售发票", "PSI-0112", "IT-4001", "暹粒门店", -490, 980, "USD", "Siem Reap Hotel Supply"],
  ["2026-11-16", "销售", "销售贷项通知单", "SCM-002", "IT-2002", "金边二仓", 20, -15000, "THB", "Bangkok Office Mart"],
  ["2026-11-16", "销售", "销售发票", "PSI-0120", "IT-2002", "金边二仓", -20, 14200, "THB", "Bangkok Office Mart"],
  // 销售订单的发货（data/documents-A.js）、退货收货（data/documents-B.js）：发货单的物品分录开票后才有销售额（BC：先“预计”，开票后“实际”）
  ["2026-11-06", "销售", "销售发货单", "PSS-0031", "IT-1001", "金边仓", -40, 17200, "USD", "Angkor Build Co., Ltd."],   // 已开票 PSI-0113
  ["2026-11-08", "销售", "退货收货单", "PRR-0001", "IT-3002", "金边仓", 1, -1850, "USD", "Phnom Penh Fresh Mart"],   // 已开票 SCM-003
  ["2026-11-12", "销售", "销售发货单", "PSS-0032", "IT-3001", "暹粒门店", -25, 0, "USD", "Siem Reap Hotel Supply"],
  ["2026-11-12", "销售", "销售发货单", "PSS-0032", "IT-3001", "暹粒门店", 25, 0, "USD", "Siem Reap Hotel Supply"],   // 撤销发货的更正分录
  ["2026-11-18", "销售", "销售发货单", "PSS-0033", "IT-1002", "金边仓", -200, 0, "USD", "Angkor Build Co., Ltd."],
  ["2026-11-19", "销售", "销售发货单", "PSS-0034", "IT-3001", "暹粒门店", -20, 0, "USD", "Siem Reap Hotel Supply"],
  ["2026-11-20", "销售", "退货收货单", "PRR-0002", "IT-1002", "金边仓", 10, 0, "USD", "Angkor Build Co., Ltd."],
  ["2026-11-21", "销售", "销售发货单", "PSS-0035", "IT-1003", "金边仓", -15, 0, "USD", "金边建材贸易"],
];
const ITEM_MASTER_BY = Object.fromEntries(ITEM_MASTER.map(m => [m[0], m]));
// 分录：数量、已开票数量、剩余数量（FIFO：出库先冲最早的入库）、销售额（实际，本币）、成本额（实际，本币）、未结
const ILE = ILE_SRC.map(([date, type, docType, docNo, item, loc, qty, amt, cur, src], i) => {
  const m = ITEM_MASTER_BY[item], lcy = lcyOf(amt, cur);
  return { entryNo: i + 1, date, type, docType, docNo, item, desc: m[1], loc, qty, invQty: qty, remQty: qty > 0 ? qty : 0,
    salesAmt: type === "销售" ? lcy : 0, costAmt: type === "采购" ? lcy : r2(qty * m[5]), src, open: qty > 0 };
}).sort((a, b) => a.date < b.date ? -1 : a.date > b.date ? 1 : a.entryNo - b.entryNo);
ILE.forEach((e, i) => e.entryNo = i + 1);
(() => {   // FIFO 核销：负数量的分录从最早还有剩余的正分录里扣（BC 的物品核销分录）；服务 / 非库存物品不核销
  const byItem = {};
  ILE.forEach(e => {
    if (ITEM_MASTER_BY[e.item][2] !== "库存") { e.remQty = 0; e.open = false; return; }
    const ins = byItem[e.item] ||= [];
    if (e.qty > 0) { ins.push(e); return; }
    let need = -e.qty; for (const p of ins) { if (!need) break; const t = Math.min(p.remQty, need); p.remQty -= t; need -= t; }
    e.remQty = 0; e.open = false;
  });
  ILE.forEach(e => { if (e.qty > 0 && ITEM_MASTER_BY[e.item][2] === "库存") e.open = e.remQty !== 0; });
})();
const iSum = (a, f) => r2(a.reduce((s, x) => s + f(x), 0));
const ITEMS = ITEM_MASTER.map(([no, desc, type, uom, price, cost, category, invPg, genProd, vendor, shelf]) => {
  const ents = ILE.filter(e => e.item === no), sales = ents.filter(e => e.type === "销售"), inv = type === "库存";
  const it = {
    no, desc, type, baseUom: uom, unitPrice: price, unitCost: cost, category, invPg, genProd, vendor, shelf,
    // 常规
    desc2: "", blocked: "否", modified: "2026-11-16", gtin: "", autoExtText: "否", commonNo: "", purchasingCode: "", variantMandatory: "默认（否）",
    // 库存（FlowField：从物品分类账算）
    inventory: inv ? iSum(ents, e => e.qty) : 0, qtyPO: 0, qtySO: 0, qtyJob: 0, stockoutWarning: "默认（是）", preventNeg: "默认（否）",
    netWeight: 0, grossWeight: 0, unitVolume: 0, searchDesc: desc.toUpperCase(), createdFromNonstock: "否",
    // 成本和过账
    costing: "FIFO", stdCost: 0, indirectPct: 0, overhead: 0, lastDirect: cost, netInvQty: inv ? iSum(ents, e => e.invQty) : 0,
    costAdj: "是", costPostedGl: "是", vatProd: "标准", deferral: "", tariff: "", countryOrigin: "",
    // 价格和销售
    unitPriceExclVat: price, priceInclVat: "否", priceProfit: "利润=价格-成本", profitPct: price ? Math.round((price - cost) / price * 1000) / 10 : 0,
    allowInvDisc: "是", discGroup: "", salesUom: uom, salesBlocked: "否",
    // 补货
    replen: "采购", leadTime: "", vendorItemNo: "", purchUom: uom, purchBlocked: "否", asmPolicy: "库存装配", asmBom: "否",
    // 计划
    reorder: "", reserve: "可选", orderTracking: "无", skuExist: "否", dampPeriod: "", dampQty: 0, critical: "否", safetyLead: "", safetyStock: 0,
    includeInv: "否", lotAccum: "", resched: "", reorderPoint: 0, reorderQty: 0, maxInv: 0, overflow: 0, timeBucket: "", minOrder: 0, maxOrder: 0, orderMultiple: 0,
    // 物品追踪、仓库
    tracking: "", serialNos: "", lotNos: "", expCalc: "", whseClass: "", specialEquip: "", putAwayTpl: "", putAwayUom: "", physCount: "", lastPhys: "", lastCountUpd: "",
    nextCountStart: "", nextCountEnd: "", crossDock: "是",
    // 清单的其它列
    substExist: "否", no2: "", altNo: "",
    // 统计（本币，从物品分类账算；BC Item Statistics）
    salesLcy: iSum(sales, e => e.salesAmt), cogsLcy: -iSum(sales, e => e.costAmt) || 0, invValue: inv ? iSum(ents, e => e.costAmt) : 0,
    lastSale: sales.reduce((x, e) => e.date > x ? e.date : x, ""),
    // 单据页用（旧的 ITEMS 字段）
    name: desc, unit: uom, price, stock: inv ? iSum(ents, e => e.qty) : 0,
  };
  it.profitLcy = r2(it.salesLcy - it.cogsLcy); it.grossMarginPct = it.salesLcy ? Math.round(it.profitLcy / it.salesLcy * 1000) / 10 : 0;
  it.byLoc = ITEM_OPT.location.map(l => [l, iSum(ents.filter(e => e.loc === l), e => e.qty)]).filter(x => x[1]);
  if (no === "IT-1001") Object.assign(it, { reorder: "固定再订购数量", reorderPoint: 10, reorderQty: 20, safetyStock: 5, netWeight: 18, grossWeight: 21, vendor: "", leadTime: "14D" });
  if (no === "IT-1003") Object.assign(it, { reorder: "最大数量", reorderPoint: 20, maxInv: 120, vendorItemNo: "GC-PC425", leadTime: "3D" });
  if (no === "IT-3002") Object.assign(it, { reorder: "订单", tracking: "序列号", serialNos: "SN-FRZ", leadTime: "21D" });
  if (no === "IT-2001") Object.assign(it, { tracking: "序列号", serialNos: "SN-PRN" });
  if (no === "NI-0001") Object.assign(it, { lastDirect: 0.8, costAdj: "否" });
  if (!inv) Object.assign(it, { costing: "FIFO", costAdj: "是", reserve: "从不" });
  return it;
});
const itemByNo = no => ITEMS.find(i => i.no === no);
// 物品单位（BC Item Unit of Measure）：基本单位 = 1；IT-1002 另有“根”（6 米一根），IT-4001 另有“打”
const ITEM_UOM = [["IT-1002", "米", 1], ["IT-1002", "根", 6], ["IT-4001", "条", 1], ["IT-4001", "打", 12]];
