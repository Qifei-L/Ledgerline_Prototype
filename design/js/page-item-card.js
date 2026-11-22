// 物品卡片的快速选项卡和字段：照 BC 页面 30 Item Card。形状同 js/page-customer-card.js 的 TABS：
// 字段 [键, 标签, 重要性 P/S/A, 类型（空 = 文本；ro = 只读金额；rot = 只读文本；link = 只读数字，点开物品分类账；qty = 只读数量；money = 金额输入；plink = 文字链接）]；["—", 小标题] = BC 的子分组。
// BC 没写 Importance 的 = Standard（S）。只放 Business Manager 能看到的（ApplicationArea Basic / Suite / Assembly / Planning / ItemTracking / Warehouse / Intercompany / Jobs / Reservation / OrderPromising / VAT）；
// 不放：Visible = false 的（描述 2、制造商代码、统计组、编号 2、替代物品编号、框架订单数量、调拨数量、在途数量、不计入成本调整、库存价值为零、应用工作表用户 ID）、
// 美国销售税的税组代码（SalesTax）、服务冻结（Service，Premium）、增值税业务过账组（价格）和标识符代码（Advanced）、超量收货代码（只在启用超量收货时）。
// inv: true = BC Visible = IsInventoriable（类型 = 库存时才显示的选项卡 / 子分组）。
const ITEM_BOOL = new Set(["blocked", "autoExtText", "costAdj", "costPostedGl", "priceInclVat", "allowInvDisc", "salesBlocked", "purchBlocked", "asmBom", "skuExist", "critical", "includeInv", "crossDock", "createdFromNonstock"]);
const ITEM_TABS = [
  { id: "item", title: "物品", open: true, fields: [["no", "编号", "S", "rot"], ["desc", "描述", "S"], ["blocked", "冻结", "S"], ["type", "类型", "S"], ["baseUom", "基本计量单位", "P"],
    ["modified", "上次修改日期", "A", "rot"], ["gtin", "GTIN", "A"], ["category", "物品类别代码", "S"], ["autoExtText", "自动扩展文本", "A"], ["commonNo", "通用物品编号", "A"],
    ["purchasingCode", "采购代码", "A"], ["variantMandatory", "如存在则变体必填", "S"]] },
  { id: "inv", title: "库存", inv: true, fields: [["shelf", "货架号", "S"], ["createdFromNonstock", "由非库存物品创建", "A"], ["searchDesc", "搜索描述", "A"], ["inventory", "库存", "P", "link"],
    ["qtyPO", "采购订单数量", "S", "qty"], ["qtySO", "销售订单数量", "S", "qty"], ["qtyJob", "项目订单数量", "A", "qty"], ["stockoutWarning", "缺货警告", "S"], ["preventNeg", "防止负库存", "A"],
    ["netWeight", "净重", "A"], ["grossWeight", "毛重", "A"], ["unitVolume", "单位体积", "S"]] },
  { id: "cost", title: "成本和过账", fields: [["—", "成本明细"], ["costing", "成本计算方法", "S"], ["stdCost", "标准成本", "S", "money"], ["unitCost", "单位成本", "P", "money"],
    ["indirectPct", "间接成本 %", "A"], ["overhead", "间接费用率", "A", "money"], ["lastDirect", "最近直接成本", "A", "money"], ["netInvQty", "净开票数量", "S", "qty"],
    ["costAdj", "成本已调整", "S", "rot"], ["costPostedGl", "成本已过账到总账", "A", "rot"], ["purchPriceLink", "采购价格和折扣", "S", "plink"],
    ["—", "过账明细"], ["genProd", "一般产品过账组", "P"], ["vatProd", "增值税产品过账组", "A"], ["invPg", "库存过账组", "P"], ["deferral", "默认递延模板", "S"],
    ["—", "对外贸易"], ["tariff", "税则号", "S"], ["countryOrigin", "原产国/地区代码", "A"]] },
  { id: "price", title: "价格和销售", fields: [["unitPrice", "单价", "P", "money"], ["unitPriceExclVat", "单价（不含增值税）", "A", "ro"], ["priceInclVat", "价格含增值税", "A"],
    ["priceProfit", "价格/利润计算", "A"], ["profitPct", "利润 %", "S"], ["salesPriceLink", "销售价格和折扣", "S", "plink"], ["allowInvDisc", "允许发票折扣", "A"],
    ["discGroup", "物品折扣组", "A"], ["salesUom", "销售计量单位", "S"], ["salesBlocked", "销售冻结", "S"]] },
  { id: "replen", title: "补货", fields: [["replen", "补货系统", "P"], ["leadTime", "提前期计算", "S"], ["—", "采购"], ["vendor", "供应商编号", "S"], ["vendorItemNo", "供应商物品编号", "S"],
    ["purchUom", "采购计量单位", "S"], ["purchBlocked", "采购冻结", "S"], ["—", "装配", true], ["asmPolicy", "装配策略", "S"], ["asmBom", "装配 BOM", "S", "rot"]] },
  { id: "plan", title: "计划", inv: true, fields: [["reorder", "再订购策略", "P"], ["reserve", "保留", "A"], ["orderTracking", "订单跟踪策略", "P"], ["skuExist", "存在库存单位", "S", "rot"],
    ["dampPeriod", "抑制期间", "A"], ["dampQty", "抑制数量", "A"], ["critical", "关键", "S"], ["safetyLead", "安全提前期", "S"], ["safetyStock", "安全库存数量", "S"],
    ["—", "批对批参数"], ["includeInv", "包括库存", "S"], ["lotAccum", "批量累计期间", "S"], ["resched", "重新计划期间", "S"],
    ["—", "再订购点参数"], ["reorderPoint", "再订购点", "S"], ["reorderQty", "再订购数量", "S"], ["maxInv", "最大库存", "S"], ["overflow", "溢出水平", "A"], ["timeBucket", "时段", "A"],
    ["—", "订单修正"], ["minOrder", "最小订购数量", "S"], ["maxOrder", "最大订购数量", "S"], ["orderMultiple", "订购倍数", "S"]] },
  { id: "track", title: "物品追踪", inv: true, fields: [["tracking", "物品追踪代码", "P"], ["serialNos", "序列号编号规则", "S"], ["lotNos", "批号编号规则", "S"], ["expCalc", "到期计算", "S"]] },
  { id: "whse", title: "仓库", inv: true, fields: [["whseClass", "仓库类别代码", "S"], ["specialEquip", "特殊设备代码", "A"], ["putAwayTpl", "上架模板代码", "S"], ["putAwayUom", "上架计量单位代码", "P"],
    ["physCount", "实物盘点周期代码", "P"], ["lastPhys", "上次实物盘点日期", "S", "rot"], ["lastCountUpd", "上次盘点周期更新", "S", "rot"], ["nextCountStart", "下次盘点开始日期", "S", "rot"],
    ["nextCountEnd", "下次盘点结束日期", "S", "rot"], ["crossDock", "使用越库", "A"]] },
];
// 卡片动作栏（BC 页面 30 Promoted）：分录（物品分类账分录，Ctrl+F7）· 统计（高级统计，F7）· 调整库存 · 复制物品 · 应用模板 · 价格和折扣 ▾ · 报表 ▾（BC 卡片的报表只有“打印标签”）· ⋯
const ITEM_CARD_PRICES = [["salesPrices", "销售价格"], ["salesDiscs", "销售折扣"], ["pricesOverview", "销售价格和折扣概览"], ["purchPrices", "采购价格"], ["purchDiscs", "采购折扣"], ["purchOverview", "采购价格和折扣概览"]];
const ITEM_CARD_REPORTS = [["printLabel", "打印标签", "Print Label"]];
const ITEM_CARD_MORE = [["uom", "计量单位"], ["variants", "变体"], ["itemRefs", "物品参考"], ["dims", "维度"], ["attachments", "附件"], ["attributes", "属性"], ["comments", "备注"], ["approvals", "审批"],
  ["byLoc", "按地点的物品"], ["availPeriod", "物品可用性（按期间）"], ["structure", "结构"], ["costShares", "成本份额"], ["valueEntries", "价值分录"], ["itemStats", "物品统计"],
  ["createSku", "创建库存单位"], ["saveTemplate", "另存为模板"], ["extTexts", "扩展文本"], ["translations", "翻译"], ["substitutions", "替代"], ["delete", "删除", true]];
// 卡片信息栏（BC 页面 30 的 FactBox）：图片、文档（附件）、物品属性。（营销文本 = Copilot，工作流状态 = 有审批工作流时才有，不放）

// ================= 卡片（渲染同 js/page-customer-card.js；多一条：inv 的选项卡 / 子分组只在类型 = 库存时显示）=================
const q = new URLSearchParams(location.search), isNew = q.get("new") === "1";
const item = isNew ? { ...ITEMS[0], no: "IT-5001", desc: "", name: "", type: "库存", inventory: 0, stock: 0, unitPrice: 0, unitCost: 0, salesLcy: 0, cogsLcy: 0, profitLcy: 0, invValue: 0, lastSale: "", category: "", vendor: "", shelf: "",
    reorder: "", reorderPoint: 0, reorderQty: 0, safetyStock: 0, tracking: "", serialNos: "" } : (itemByNo(q.get("no")) || ITEMS[0]);
const IOPT = { type: ITEM_OPT.type, costing: ITEM_OPT.costing, priceProfit: ITEM_OPT.priceProfit, replen: ITEM_OPT.replen, invPg: ITEM_OPT.invPg, genProd: ITEM_OPT.genProd, vatProd: ITEM_OPT.vatProd,
  category: ITEM_OPT.category, baseUom: ITEM_OPT.uom, salesUom: ITEM_OPT.uom, purchUom: ITEM_OPT.uom, reorder: ITEM_OPT.reorder, reserve: ITEM_OPT.reserve, orderTracking: ITEM_OPT.orderTracking,
  stockoutWarning: ["默认（是）", "是", "否"], preventNeg: ["默认（否）", "是", "否"], variantMandatory: ["默认（否）", "是", "否"], asmPolicy: ["库存装配", "订单装配"], tracking: ["", "序列号", "批号"] };
const ledgerHref = navTodo("库存", "物品分类账");   // 物品分类账（BC 页面 38）还没设计
const tOpen = Object.fromEntries(ITEM_TABS.map(t => [t.id, t.id === "item"])), tMore = {};
const show = v => v === undefined || v === null || v === "" ? "" : v;
const isInv = () => item.type === "库存";
function ctl([k, label, imp, type]) {
  const v = item[k];
  if (type === "ro") return `<div class="ro num">${fmt(+v || 0)}</div>`;
  if (type === "qty") return `<div class="ro num">${fmt(+v || 0, 0)}</div>`;
  if (type === "link") return `<div class="ro num"><a class="lk" href="${ledgerHref}">${fmt(+v || 0, 0)} ${item.baseUom}</a></div>`;
  if (type === "rot") return `<div class="ro">${show(v) === "" ? '<span class="muted">—</span>' : v}</div>`;
  if (type === "plink") return `<div class="ro"><a class="lk" href="#" data-plink="${label}">${label}</a></div>`;
  if (type === "money") return `<div class="affix"><input class="input num" data-k="${k}" value="${fmt(+v || 0)}"><span class="sfx">USD</span></div>`;
  if (ITEM_BOOL.has(k)) return `<label class="tgl"><input type="checkbox" data-k="${k}" ${v === "是" ? "checked" : ""}><span></span><em>${v === "是" ? "是" : "否"}</em></label>`;
  if (IOPT[k]) return `<select class="input" data-k="${k}">${[...new Set([...IOPT[k], show(v)])].map(o => `<option value="${o}" ${o === show(v) ? "selected" : ""}>${o || "—"}</option>`).join("")}</select>`;
  return `<input class="input ${k === "desc" && !v ? "missing" : ""}" data-k="${k}" value="${show(v)}" autocomplete="off">`;
}
// inv 子分组（["—", 标题, true]）：类型不是库存时，小标题和它下面的字段都不显示
const visFields = t => { let hide = false; return t.fields.filter(f => { if (f[0] === "—") { hide = !!f[2] && !isInv(); return !hide; } return !hide; }); };
const summary = t => visFields(t).filter(f => f[2] === "P" && f[0] !== "—").map(f => { const v = item[f[0]]; return f[3] === "money" || f[3] === "ro" ? fmt(+v || 0) : show(v) === "" ? "—" : v; }).join(" · ");
function renderTabs() {
  $("ccTabs").innerHTML = ITEM_TABS.filter(t => !t.inv || isInv()).map(t => {
    const open = tOpen[t.id], all = visFields(t), more = all.filter(f => f[0] !== "—" && f[2] === "A");
    const body = all.filter(f => f[0] === "—" || f[2] !== "A" || tMore[t.id]).map(f => f[0] === "—" ? `<div class="dsub">${f[1]}</div>` : `<div class="dfield"><label>${f[1]}</label>${ctl(f)}</div>`).join("")
      .replace(/<div class="dsub[^"]*">[^<]*<\/div>(?=(<div class="dsub|$))/g, "");   // 子分组里没有显示的字段就不要标题
    return `<section class="ftab ${open ? "" : "closed"}" data-t="${t.id}"><div class="fh2" data-tt="${t.id}" role="button" tabindex="0" aria-expanded="${open}">${icon("down")}<span>${t.title}</span>${open ? "" : `<span class="fsum">${summary(t)}</span>`}</div>
      <div class="dform">${body}</div>
      ${more.length ? `<div class="dmore"><button class="btn more-t ${tMore[t.id] ? "open" : ""}" data-tm="${t.id}">${tMore[t.id] ? "显示更少" : "显示更多"}</button></div>` : ""}</section>`;
  }).join("");
}
// 信息栏（BC 页面 30）：图片、文档（附件）、物品属性；另放开票明细（同清单）
function renderFb() {
  $("fbCcBody").innerHTML = `<div class="fs"><h5>物品图片</h5><div class="cpic">${(item.desc || "?").slice(0, 2)}</div></div>` + itemAttrFb(item) + itemInvoicingFb(item) + itemPlanningFb(item);
}
function render() {
  $("ccTitle").textContent = isNew ? "新建物品" : `${item.no} · ${item.desc}`; document.title = (isNew ? "新建物品" : item.no + " · " + item.desc) + " · Ledgerline";
  $("ccCrumbs").innerHTML = `<a class="lk" href="page-list.html?l=items">物品</a><span class="sep">›</span><span>${item.no}</span>`;
  $("ccBadge").hidden = item.blocked !== "是"; $("ccBadge").textContent = "已冻结";
  renderTabs(); renderFb(); paintIcons();
}
// 动作栏（BC 页面 30 Promoted）：分录 · 统计 · 调整库存 · 复制物品 · 应用模板 · 价格和折扣 ▾ · 报表 ▾ · ⋯
const ccDd = (label, items) => `<span class="dd"><button class="btn outline" data-ccdd>${label}<i data-i="down"></i></button><div class="menu" hidden>${items}</div></span>`;
$("ccActs").innerHTML = `<button class="btn outline" data-cc="entries">分录</button><button class="btn outline" data-cc="stats">统计</button>`
  + `<button class="btn outline" data-cc="adjInv">调整库存</button><button class="btn outline" data-cc="copyItem">复制物品</button><button class="btn outline" data-cc="template">应用模板</button>`
  + ccDd("价格和折扣", ITEM_CARD_PRICES.map(([a, t]) => `<button data-cc="${a}">${t}</button>`).join("")) + ccDd("报表", ITEM_CARD_REPORTS.map(([a, t]) => `<button data-cc="rep:${a}">${t}</button>`).join(""))
  + `<span class="dd"><button class="btn outline icon" data-ccdd aria-label="更多"><i data-i="more"></i></button><div class="menu" hidden>${ITEM_CARD_MORE.map(([a, t, red]) => `<button data-cc="${a}" class="${red ? "dangerous" : ""}">${t}</button>`).join("")}</div></span>`;
document.addEventListener("click", () => $("ccActs").querySelectorAll(".menu").forEach(x => x.hidden = true));
$("ccActs").addEventListener("click", e => {
  const d = e.target.closest("[data-ccdd]"); if (d) { e.stopPropagation(); const m = d.nextElementSibling, was = m.hidden; $("ccActs").querySelectorAll(".menu").forEach(x => x.hidden = true); m.hidden = !was; return; }
  const b = e.target.closest("[data-cc]"); if (!b) return; const a = b.dataset.cc;
  if (a === "entries") location.href = ledgerHref;
  else if (a === "stats") itemStatsDlg(item);
  else if (a.startsWith("rep:")) { const r = ITEM_CARD_REPORTS.find(x => x[0] === a.slice(4)); toast(`${r[1]}（${item.no}）：报表还没设计 · BC ${r[2]}`); }
  else if (a === "delete") itemDelete(item);
  else toast(`${b.textContent}（样张不做事）`);
});
$("ccTabs").addEventListener("click", e => {
  const t = e.target.closest("[data-tt]"); if (t) { tOpen[t.dataset.tt] = !tOpen[t.dataset.tt]; renderTabs(); paintIcons($("ccTabs")); return; }
  const m = e.target.closest("[data-tm]"); if (m) { tMore[m.dataset.tm] = !tMore[m.dataset.tm]; renderTabs(); paintIcons($("ccTabs")); return; }
  const p = e.target.closest("[data-plink]"); if (p) { e.preventDefault(); toast(`${p.dataset.plink}（价目表还没设计）`); }
});
$("ccTabs").addEventListener("change", e => {
  const el = e.target.closest("[data-k]"); if (!el) return; const k = el.dataset.k;
  // BC：已有物品分类账分录时不能改类型
  if (k === "type" && !isNew && ILE.some(x => x.item === item.no)) { el.value = item.type; toast(`${item.no} 已有物品分类账分录，不能改类型`, true); return; }
  item[k] = el.type === "checkbox" ? (el.checked ? "是" : "否") : el.closest(".affix") ? parseNum(el.value) || 0 : el.value.trim();
  if (k === "desc") item.name = item[k];
  if (k === "desc" && isNew && item[k]) toast(`已建立物品 ${item.no}`); else toast("已保存");
  render();
});
document.querySelectorAll("[data-subtoggle]").forEach(b => b.onclick = () => b.closest(".subnav").classList.toggle("closed"));
render();
if (isNew) toast("新物品：先填描述，其它可以以后再填");
