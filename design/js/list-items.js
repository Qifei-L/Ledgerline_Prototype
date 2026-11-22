// 列表配置：物品（BC 页面 31 Item List）。打开：page-list.html?l=items。共用函数在 js/item.js。
// 加载顺序：core → data/accounts → data/invoices → data/ledger → data/customers → data/items → js/customer.js → js/item.js → 本文件 → filter-pane → list。
// 默认显示的列 = BC 页面 31 默认可见的列（Business Manager 能看到的 ApplicationArea）；BC 里 Visible = false 的放在列设置（hide: true）。
// BC 只有生产（Manufacturing，Premium）才有的列（制造策略、倒冲方法）和 Dataverse 的“已耦合到 Dataverse”不放。
const LIST = {
  key: "物品", unit: "个", selSum: "inventory", keepActs: true,
  chips: [["type", "类型"], ["category", "物品类别代码"], ["invPg", "库存过账组"]],
  searchKeys: ["no", "desc", "searchDesc", "vendor", "vendorItemNo", "gtin"],
  open: no => { location.href = "page-item-card.html?no=" + encodeURIComponent(no); },
  emptyFb: "选中一个物品，看开票明细和计划明细",
  pages: { all: { label: "全部", rows: ITEMS,
    // BC 视图（views）：有负库存的物品（Inventory < 0）
    st: { neg: ["danger", "负库存"] }, stFilter: { neg: ["有负库存的物品", i => i.inventory < 0] },
    cols: [{ k: "no", title: "编号", width: 72, lock: true }, { k: "desc", title: "描述", width: 150, lock: true }, { k: "type", title: "类型", width: 56 },
      { k: "inventory", title: "库存", width: 72, num: true, qty: true }, { k: "substExist", title: "存在替代项", width: 72 }, { k: "asmBom", title: "装配 BOM", width: 64 },
      { k: "baseUom", title: "基本计量单位", width: 84 }, { k: "costAdj", title: "成本已调整", width: 72 },
      { k: "unitCost", title: "单位成本", width: 84, num: true, cur: "USD" }, { k: "unitPrice", title: "单价", width: 84, num: true, cur: "USD" },
      { k: "vendor", title: "供应商编号", width: 80 }, { k: "deferral", title: "默认递延模板", width: 92 },
      // BC 里默认不显示（Visible = false）的列
      { k: "desc2", title: "描述 2", width: 100, hide: true }, { k: "createdFromNonstock", title: "由非库存物品创建", width: 104, hide: true }, { k: "skuExist", title: "存在库存单位", width: 84, hide: true },
      { k: "shelf", title: "货架号", width: 64, hide: true }, { k: "costing", title: "成本计算方法", width: 84, hide: true }, { k: "stdCost", title: "标准成本", width: 84, num: true, cur: "USD", hide: true },
      { k: "lastDirect", title: "最近直接成本", width: 92, num: true, cur: "USD", hide: true }, { k: "priceProfit", title: "价格/利润计算", width: 104, hide: true }, { k: "profitPct", title: "利润 %", width: 60, num: true, hide: true },
      { k: "invPg", title: "库存过账组", width: 80, hide: true }, { k: "genProd", title: "一般产品过账组", width: 96, hide: true }, { k: "vatProd", title: "增值税产品过账组", width: 104, hide: true },
      { k: "discGroup", title: "物品折扣组", width: 80, hide: true }, { k: "vendorItemNo", title: "供应商物品编号", width: 96, hide: true }, { k: "no2", title: "编号 2", width: 64, hide: true },
      { k: "commonNo", title: "通用物品编号", width: 88, hide: true }, { k: "altNo", title: "替代物品编号", width: 88, hide: true }, { k: "tariff", title: "税则号", width: 72, hide: true },
      { k: "searchDesc", title: "搜索描述", width: 120, hide: true }, { k: "overhead", title: "间接费用率", width: 80, num: true, hide: true }, { k: "indirectPct", title: "间接成本 %", width: 76, num: true, hide: true },
      { k: "category", title: "物品类别代码", width: 88, hide: true }, { k: "blocked", title: "冻结", width: 52, hide: true }, { k: "modified", title: "上次修改日期", width: 88, hide: true },
      { k: "salesUom", title: "销售计量单位", width: 84, hide: true }, { k: "replen", title: "补货系统", width: 64, hide: true }, { k: "purchUom", title: "采购计量单位", width: 84, hide: true },
      { k: "leadTime", title: "提前期计算", width: 76, hide: true }, { k: "asmPolicy", title: "装配策略", width: 76, hide: true }, { k: "tracking", title: "物品追踪代码", width: 88, hide: true },
      { k: "gtin", title: "GTIN", width: 100, hide: true }],
    // 动作栏：新建 / 修改 / 删除，分录（物品分类账分录，Ctrl+F7）、统计（BC 页面 31 Promoted 的“高级统计”，F7），
    // BC Promoted 的 处理：调整库存、复制物品；价格和折扣 ▾；报表 ▾。BC 物品没有“新建单据”组（客户有）。
    acts: `<button class="btn outline" data-ls="new"><i data-i="plus"></i>新建</button><button class="btn outline" data-ls="edit">修改</button><button class="btn outline" data-ls="delete">删除</button>`
      + `<button class="btn outline" data-ls="entries">分录</button><button class="btn outline" data-ls="stats">统计</button>`
      + `<button class="btn outline" data-ls="adjInv">调整库存</button><button class="btn outline" data-ls="copyItem">复制物品</button>`
      + ilDd("价格和折扣", ilMenu(IL_PRICES)) + ilDd("报表", ilMenu(IL_REPORTS)),
    // ⋯：BC 页面 31 的“物品”类（Promoted）+ 导航里常用的，名称照 BC
    more: [["uom", "计量单位"], ["variants", "变体"], ["itemRefs", "物品参考"], ["dims", "维度"], ["attributes", "属性"], ["byLoc", "按地点的物品"], ["availPeriod", "物品可用性（按期间）"],
      ["structure", "结构"], ["costShares", "成本份额"], ["substitutions", "替代"], ["extTexts", "扩展文本"], ["translations", "翻译"], ["comments", "备注"], ["approvals", "审批"],
      ["valueEntries", "价值分录"], ["itemStats", "物品统计"], ["purchPrices", "采购价格"], ["purchDiscs", "采购折扣"], ["itemJnl", "物品日记账"], ["template", "应用模板"]],
    bulk: [], sums: ["inventory"] } },
  actText: { adjInv: "调整库存", copyItem: "复制物品", uom: "计量单位", variants: "变体", itemRefs: "物品参考", dims: "维度", attributes: "属性", byLoc: "按地点的物品",
    availPeriod: "物品可用性（按期间）", structure: "结构", costShares: "成本份额", substitutions: "替代", extTexts: "扩展文本", translations: "翻译", comments: "备注", approvals: "审批",
    valueEntries: "价值分录", itemStats: "物品统计", purchPrices: "采购价格", purchDiscs: "采购折扣", itemJnl: "物品日记账", template: "应用模板",
    salesPrices: "销售价格", salesDiscs: "销售折扣", pricesOverview: "销售价格和折扣概览" },
  // 筛选总计依据（BC Item 表的 FlowFilter）：日期筛选、地点筛选、部门 / 项目（全局维度 1 / 2）改库存和信息栏里的数；不减少行
  flow: { fields: [["dateFilter", "日期筛选", "date"], ["loc", "地点筛选", "text"], ["dept", "部门筛选（全局维度 1）", "text"], ["project", "项目筛选（全局维度 2）", "text"]],
    apply(p) {
      ITEMS.forEach(it => {
        if (it.type !== "库存") return;
        const ents = ILE.filter(e => e.item === it.no && (!p.dateFilter || p.dateFilter(e.date)) && (!p.loc || p.loc(e.loc)));
        it.inventory = r2(ents.reduce((s, e) => s + e.qty, 0));
      });
    } },
  cell(i, td) { if (td("inventory")) td("inventory").style.color = i.inventory < 0 ? "var(--danger)" : ""; },
  factbox: i => ({ title: `${i.no} · ${i.desc}`, html: itemInvoicingFb(i) + itemPlanningFb(i) + itemAttrFb(i) }),
  onAct(act, picked) {
    const i = picked[0], need = () => { if (!i) toast("先选一个物品", true); return !i; };
    if (act === "new") { location.href = "page-item-card.html?new=1"; return true; }
    if (act === "edit") { if (!need()) location.href = "page-item-card.html?edit=1&no=" + i.no; return true; }
    if (act === "delete") { if (!need()) itemDelete(i); return true; }
    if (act === "entries") { location.href = navTodo("库存", "物品分类账"); return true; }   // 物品分类账（BC 页面 38）还没设计
    if (act === "stats") { if (!need()) itemStatsDlg(i); return true; }
    if (act.startsWith("rep:")) { itemReport(act.slice(4), i); return true; }
  },
};
