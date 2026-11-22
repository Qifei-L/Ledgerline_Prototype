// 物品清单和物品卡片共用：报表菜单、信息栏（BC 9089 / 9091）、统计、删除。清单配置在 js/list-items.js，卡片在 js/page-item-card.js
const ilDd = (label, items) => `<span class="dd"><button class="btn outline" data-more-acts>${label}<i data-i="down"></i></button><div class="menu" hidden>${items}</div></span>`;
const ilMenu = groups => groups.map(([g, items]) => (g ? `<div class="mh">${g}</div>` : "") + items.map(([a, t]) => `<button data-ls="${a}">${t}</button>`).join("")).join("");
// BC 页面 31 的 报表（area(reporting)）：分组和名称照 BC；BC 标了 Obsolete 的不放。都还没设计。
const IL_REPORTS = [
  ["", [["rep:printLabel", "打印标签", "Print Label"]]],
  ["库存", [["rep:invByLoc", "按地点分析库存", "Inventory by Location（查询）"], ["rep:invList", "库存 - 清单", "Inventory - List"], ["rep:availPlan", "库存 - 可用性计划（Excel）", "Inv. Availability Plan"],
    ["rep:itemVendCat", "物品/供应商目录", "Item/Vendor Catalog"], ["rep:physList", "实物盘点清单", "Phys. Inventory List"], ["rep:catSales", "目录物品销售", "Catalog Item Sales"],
    ["rep:subst", "物品替代", "Item Substitutions"], ["rep:priceList", "价目表", "Price List"], ["rep:costPrice", "库存成本和价格清单", "Inventory Cost and Price List"], ["rep:avail", "库存可用性", "Inventory Availability"]]],
  ["物品登记簿", [["rep:regQty", "物品登记簿 - 数量", "Item Register - Quantity"], ["rep:regVal", "物品登记簿 - 价值", "Item Register - Value"]]],
  ["成本计算", [["rep:costVar", "库存 - 成本差异", "Inventory - Cost Variance"], ["rep:valCostSpec", "库存估值 - 成本明细", "Invt. Valuation - Cost Spec."]]],
  ["库存明细", [["rep:transDetail", "库存 - 交易明细", "Inventory - Transaction Detail"], ["rep:chargeSpec", "物品费用 - 明细", "Item Charges - Specification"], ["rep:expiry", "物品到期 - 数量", "Item Expiration - Quantity"]]],
  ["库存统计", [["rep:salesStats", "库存 - 销售统计", "Inventory - Sales Statistics"], ["rep:custSales", "库存 - 客户销售", "Inventory - Customer Sales"], ["rep:top10", "库存 - 前 10 名清单", "Inventory - Top 10 List"]]],
  ["财务报表", [["rep:valuation", "库存估值", "Inventory Valuation（报表 1001）"], ["rep:status", "状态", "Status"], ["rep:ageValue", "物品账龄构成 - 价值", "Item Age Composition - Value"]]],
  ["订单", [["rep:orderDetails", "库存订单明细", "Inventory Order Details"], ["rep:purchOrders", "库存采购订单", "Inventory Purchase Orders"], ["rep:vendPurch", "库存 - 供应商采购", "Inventory - Vendor Purchases"],
    ["rep:reorders", "库存 - 再订购", "Inventory - Reorders"], ["rep:backOrders", "库存 - 销售延期交货", "Inventory - Sales Back Orders"]]],
];
// BC“销售价格和折扣”组（新价格体验：价目表）；采购价格和折扣在 ⋯ 里
const IL_PRICES = [["", [["salesPrices", "销售价格"], ["salesDiscs", "销售折扣"], ["pricesOverview", "销售价格和折扣概览"]]]];
// ---- 物品清单和物品卡片共用（集成时放到 js/item.js，同 js/customer.js）----
const ikv = (k, v) => `<div class="kv"><span class="muted">${k}</span><span class="num">${v}</span></div>`;
const iusd = n => fmt(+n || 0);
// BC 页面 9089 Item Invoicing FactBox（标题“物品明细 - 开票”）：字段和顺序照 BC
function itemInvoicingFb(i) {
  return `<div class="fs"><h5>物品明细 - 开票</h5>${ikv("物品编号", `<a class="lk" href="page-item-card.html?no=${i.no}">${i.no}</a>`)}${ikv("成本计算方法", i.costing)}${ikv("成本已调整", i.costAdj)}
    ${ikv("成本已过账到总账", i.costPostedGl)}${ikv("标准成本", iusd(i.stdCost))}${ikv("单位成本", iusd(i.unitCost))}${ikv("间接费用率", iusd(i.overhead))}
    ${ikv("间接成本 %", i.indirectPct)}${ikv("最近直接成本", iusd(i.lastDirect))}${ikv("利润 %", i.profitPct)}${ikv("单价", iusd(i.unitPrice))}</div>`;
}
// BC 页面 9091 Item Planning FactBox（标题“物品明细 - 计划”）：只有库存物品有意义
function itemPlanningFb(i) {
  if (i.type !== "库存") return "";
  return `<div class="fs"><h5>物品明细 - 计划</h5>${ikv("物品编号", i.no)}${ikv("再订购策略", i.reorder || "—")}${ikv("再订购点", i.reorderPoint)}${ikv("再订购数量", i.reorderQty)}
    ${ikv("最大库存", i.maxInv)}${ikv("溢出水平", i.overflow)}${ikv("时段", i.timeBucket || "—")}${ikv("批量累计期间", i.lotAccum || "—")}${ikv("重新计划期间", i.resched || "—")}
    ${ikv("安全提前期", i.safetyLead || "—")}${ikv("安全库存数量", i.safetyStock)}${ikv("最小订购数量", i.minOrder)}${ikv("最大订购数量", i.maxOrder)}${ikv("订购倍数", i.orderMultiple)}
    ${ikv("抑制期间", i.dampPeriod || "—")}${ikv("抑制数量", i.dampQty)}</div>`;
}
// BC Item Attributes Factbox + Doc. Attachment List Factbox（标题“文档”）
function itemAttrFb(i) {
  return `<div class="fs"><h5>物品属性</h5><div class="muted">${i.category ? "类别：" + i.category : "没有属性"}</div></div><div class="fs"><h5>文档</h5><div class="muted">0 个附件</div></div>`;
}
// 统计：BC 页面 31 / 30 Promoted 的“高级统计”（F7，页面 5827 Item Statistics）。样张只放本币的主要数字（销售额、销售成本、利润、库存价值）
function itemStatsDlg(i) {
  const d = custDlg;   // 共用的对话框（js/customer.js）
  const html = `<div><h4>物品统计 · ${i.no} ${i.desc}</h4><div class="desc">本币 USD；BC 页面 5827 Item Statistics</div></div>
    <div class="stat2"><div class="fs">${ikv("销售额（本币）", iusd(i.salesLcy))}${ikv("销售成本（本币）", iusd(i.cogsLcy))}${ikv("利润（本币）", iusd(i.profitLcy))}${ikv("毛利率 (%)", i.grossMarginPct + " %")}</div>
    <div class="fs">${ikv("库存", fmt(i.inventory, 0) + " " + i.baseUom)}${ikv("当前库存价值（本币）", iusd(i.invValue))}${ikv("最近销售日期", i.lastSale || "—")}</div></div>
    <div class="foot"><button class="btn" data-cd="ok">关闭</button></div>`;
  if (d) d(html, 640); else toast(`统计：${i.no}（对话框见 js/customer.js 的 custDlg）`);
}
function itemReport(a, i) {
  const r = IL_REPORTS.flatMap(g => g[1]).find(x => x[0] === "rep:" + a);
  toast(`${r[1]}${i ? "（" + i.no + "）" : ""}：报表还没设计 · BC ${r[2]}`);
}
// 删除（BC Item 表 OnDelete）：有单据行（未过账的报价、订单、发票……）用到这个物品就不能删（BC：“…因为至少有一张 %3 包含这个物品”）；
// 不再卖就把“冻结”或“销售冻结”设为“是”。已有物品分类账分录时 BC 不让改“类型”（卡片上做）。
function itemDelete(i) {
  const docs = [typeof DOC_SAMPLES !== "undefined" ? DOC_SAMPLES : {}, typeof DOC_SAMPLES_A !== "undefined" ? DOC_SAMPLES_A : {}].flatMap(o => Object.values(o)).filter(d => !d.posted);
  const used = docs.some(d => (d.lines || []).some(l => (Array.isArray(l) ? l[1] : l.no) === i.no));
  if (used) { toast(`${i.no} 用在未过账的单据里，不能删除；不再卖就把“冻结”或“销售冻结”设为“是”`, true); return; }
  toast(`已删除 ${i.no}（样张不改数据）`);
}
