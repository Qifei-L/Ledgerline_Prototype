// 列表配置：客户（BC 页面 22 Customer List）。默认显示的列 = BC 默认可见的列；BC 里 Visible = false 的放在列设置。引擎在 js/list.js
const clDd = (label, items) => `<span class="dd"><button class="btn outline" data-more-acts>${label}<i data-i="down"></i></button><div class="menu" hidden>${items}</div></span>`;
const clReportsMenu = () => CL_REPORTS.map(([g, items]) => `<div class="mh">${g}</div>` + items.map(([a, t]) => `<button data-ls="rep:${a}">${t}</button>`).join("")).join("");
const LIST = {
  key: "客户", unit: "个", selSum: "bal", keepActs: true,
  chips: [["salesperson", "销售员代码"], ["custPg", "客户过账组"], ["country", "国家/地区代码"]],
  searchKeys: ["no", "name", "phone", "contact", "searchName"],
  open: no => { location.href = "page-customer-card.html?no=" + encodeURIComponent(no); },
  emptyFb: "选中一个客户，看客户统计和销售历史",
  pages: { all: { label: "全部", rows: CUSTOMERS, st: {}, stFilter: {},
    cols: [{ k: "no", title: "编号", width: 64, lock: true }, { k: "name", title: "名称", width: 140, lock: true }, { k: "respCenter", title: "责任中心", width: 56 }, { k: "location", title: "地点代码", width: 56 },
      { k: "phone", title: "电话号码", width: 100 }, { k: "contact", title: "联系人", width: 76 },
      { k: "bal", title: "余额（本币）", width: 92, num: true, cur: "USD" }, { k: "balDue", title: "到期余额（本币）", width: 100, num: true, cur: "USD" },
      { k: "sales", title: "销售额（本币）", width: 96, num: true, cur: "USD" }, { k: "pay", title: "付款（本币）", width: 92, num: true, cur: "USD" },
      // BC 里默认不显示（Visible = false）的列
      { k: "name2", title: "名称 2", width: 100, hide: true }, { k: "postCode", title: "邮政编码", width: 72, hide: true }, { k: "country", title: "国家/地区代码", width: 84, hide: true },
      { k: "salesperson", title: "销售员代码", width: 88, hide: true }, { k: "custPg", title: "客户过账组", width: 80, hide: true }, { k: "genBus", title: "一般业务过账组", width: 96, hide: true },
      { k: "vatBus", title: "增值税业务过账组", width: 104, hide: true }, { k: "priceGroup", title: "客户价格组", width: 80, hide: true }, { k: "discGroup", title: "客户折扣组", width: 80, hide: true },
      { k: "terms", title: "付款条件代码", width: 88, hide: true }, { k: "reminder", title: "催款条件代码", width: 88, hide: true }, { k: "finCharge", title: "财务费用条件代码", width: 104, hide: true },
      { k: "cur", title: "币种代码", width: 64, hide: true }, { k: "language", title: "语言代码", width: 64, hide: true }, { k: "searchName", title: "搜索名称", width: 140, hide: true },
      { k: "creditLimit", title: "信用额度（本币）", width: 104, num: true, cur: "USD", hide: true }, { k: "blocked", title: "冻结", width: 52, hide: true }, { k: "privacyBlocked", title: "隐私冻结", width: 64, hide: true },
      { k: "modified", title: "上次修改日期", width: 88, hide: true }, { k: "applMethod", title: "核销方法", width: 64, hide: true }, { k: "combineShip", title: "合并发货", width: 64, hide: true },
      { k: "reserve", title: "保留", width: 52, hide: true }, { k: "shipTo", title: "收货地址代码", width: 88, hide: true }, { k: "shipAdvice", title: "发货通知", width: 64, hide: true },
      { k: "agent", title: "承运人代码", width: 80, hide: true }, { k: "baseCal", title: "基础日历代码", width: 88, hide: true }],
    acts: `<button class="btn outline" data-ls="new"><i data-i="plus"></i>新建</button><button class="btn outline" data-ls="edit">修改</button><button class="btn outline" data-ls="delete">删除</button>`
      + `<button class="btn outline" data-ls="entries">分录</button><button class="btn outline" data-ls="stats">统计</button>`
      + clDd("新建单据", CL_NEWDOC.map(([a, t]) => `<button data-ls="${a}">${t}</button>`).join("")) + clDd("报表", clReportsMenu()),
    more: [["cashJnl", "收款日记账"], ["payReg", "登记客户付款"], ["salesJnl", "销售日记账"], ["shipTo", "收货地址"], ["contactCard", "联系人"], ["dims", "维度"], ["prices", "价格和折扣"], ["email", "发送电子邮件"], ["template", "应用模板"]],
    bulk: [], sums: ["bal", "balDue", "sales", "pay"] } },
  actText: { cashJnl: "收款日记账", payReg: "登记客户付款", salesJnl: "销售日记账", shipTo: "收货地址", contactCard: "联系人", dims: "维度", prices: "价格和折扣", template: "应用模板" },
  // 筛选总计依据（BC Customer 表的 FlowFilter）：日期筛选改销售额、付款（按过账日期）和到期余额（到期日不晚于筛选上限）；余额不按日期；部门 / 项目 = 全局维度 1 / 2
  flow: { fields: [["dateFilter", "日期筛选", "date"], ["dept", "部门筛选（全局维度 1）", "text"], ["project", "项目筛选（全局维度 2）", "text"]],
    apply(p) {
      CUSTOMERS.forEach(c => {
        const ents = CLE.filter(e => e.cust === c.name && (!p.dept || p.dept(e.dept)) && (!p.project || p.project(e.project))), inD = e => !p.dateFilter || p.dateFilter(e.date);
        const sum = (a, f) => r2(a.reduce((s, x) => s + f(x), 0)), hi = p.dateFilter?.hi || TODAY;
        c.bal = sum(ents, e => e.remLcy); c.balDue = sum(ents.filter(e => e.due <= hi), e => e.remLcy);
        c.sales = sum(ents.filter(inD), salesLcyOf); c.pay = sum(ents.filter(e => e.type === "收付款" && inD(e)), e => -e.lcy);
      });
    } },
  cell(c, td) { if (td("balDue")) td("balDue").style.color = c.balDue > 0 ? "var(--danger)" : ""; },
  factbox: c => ({ title: `${c.no} · ${c.name}`, html: custStatsFb(c) + custHistFb(c) }),
  onAct(act, picked) {
    const c = picked[0], need = () => { if (!c) toast("先选一个客户", true); return !c; };
    if (act === "new") { location.href = "page-customer-card.html?new=1"; return true; }
    if (act === "edit") { if (!need()) location.href = "page-customer-card.html?edit=1&no=" + c.no; return true; }
    if (act === "delete") { if (!need()) custDelete(c); return true; }
    if (act === "entries") { location.href = "page-cust-ledger.html" + (c ? "?cust=" + encodeURIComponent(c.name) : ""); return true; }
    if (act === "stats") { if (!need()) custStatsDlg(c); return true; }
    if (act.startsWith("new")) { custNewDoc(act, c); return true; }
    if (act.startsWith("rep:")) { custReport(act.slice(4), c); return true; }
    if (act === "cashJnl") { location.href = "page-journal.html"; return true; }
  },
};
