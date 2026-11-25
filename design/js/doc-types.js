// 单据页配置：销售报价（BC 页面 41）、销售订单（42）、框架销售订单（507）、已过账销售发货单（130）。
// 给整合的人：js/page-document.js 现在把销售发票（BC 43 / 132）写死在代码里（D_GROUPS、D_COLS、renderTop 的按钮）。
// 这里用同样的形状把四种单据写成数据，整合时让 page-document.js 按编号前缀（SQ- / SO- / BSO- / PSS-）挑一份用。
//
// 字段：[键, 标签, 类型, 必填, 选项, 只在已过账显示, 在“显示更多”里, BC 重要性]
//   类型同 page-document.js 的 dControl：cust、select、date、text、rate、switch、money、num、billto；另加 ro（只读文本，BC Editable = false）、check（是 / 否）
//   BC 重要性：P = Promoted（组收起时进摘要行）· S = Standard（组展开时显示）· A = Additional（在“显示更多”里，第 7 位 = true）
// 行列：{ k, title, type, width, hide（默认隐藏，列设置能开）, lock（不能隐藏）, ro（只读）, calc（页面算）}
// 动作：[动作, 文字, 样式]，样式 "primary" = 实心按钮，"outline" = 描边按钮；more 里第 3 位 true = 红字
const A_OPT = {
  salesperson: ["", "Sokha Chan", "Dara Kim", "Lina Sok"], dept: ["", "销售部", "工程部", "门店"], project: ["", "P-2026-018 金边 B 工地", "P-2026-021 暹粒酒店"],
  terms: ["立即付款", "15 天", "30 天", "60 天"], method: ["银行转账", "现金", "支票"], cur: ["USD", "KHR", "THB"], bank: ["ABA 美元户", "ACLEDA 瑞尔户", "Kasikorn 泰铢户"],
  vatBus: ["国内", "出口（零税率）"], location: ["金边仓", "金边二仓", "暹粒门店"], agent: ["", "自提", "DHL", "Kerry"], shipMethod: ["", "送货上门", "自提", "快递"],
  // BC Ship-to / Bill-to 选项（页面 42 的 ShipToOptions / BillToOptions）
  shipToOpt: ["默认（销售客户地址）", "备用收货地址", "自定义地址"], billToOpt: ["默认（客户）", "其他客户", "自定义地址"],
  shipAdvice: ["部分", "完整"],
};
const aDm = (h, n) => (typeof fmt === "function" ? fmt(n, h.cur === "KHR" ? 0 : 2) : n);

// ---- 三种未过账单据共用的组：发票详细信息、发货与开票 ----
const A_INV_DETAILS = (extra = []) => ({ id: "inv", title: "发票详细信息", fields: [
  ["cur", "币种", "select", false, A_OPT.cur, false, false, "P"], ["rate", "汇率", "rate", false, null, false, false, "S"],
  ["bank", "公司银行账户", "select", false, A_OPT.bank, false, false, "P"], ["inclVat", "价格含增值税", "switch", false, null, false, false, "S"],
  ["vatBusGroup", "增值税业务过账组", "select", false, A_OPT.vatBus, false, false, "S"], ["terms", "付款条件", "select", false, A_OPT.terms, false, false, "P"],
  ["dept", "部门", "select", false, A_OPT.dept, false, false, "S"], ["project", "项目", "select", false, A_OPT.project, false, false, "S"],
  ["pmtDiscPct", "付款折扣 %", "num", false, null, false, false, "S"],
  ...extra,
  ["method", "付款方式", "select", false, A_OPT.method, false, true, "A"], ["pmtDiscDate", "付款折扣日期", "date", false, null, false, true, "A"]],
  sum: h => `${h.terms} · ${h.cur}${h.cur !== "USD" && h.rate ? ` · 1 USD = ${h.rate} ${h.cur}` : ""} · ${h.bank}${h.inclVat ? " · 价格含增值税" : ""}` });
const A_SHIP_BILL = (extra = [], more = []) => ({ id: "ship", title: "发货与开票", fields: [
  ["shipToOpt", "收货", "select", false, A_OPT.shipToOpt, false, false, "S"], ["shipTo", "收货地址", "text", false, null, false, false, "S"],
  ["billToOpt", "开票", "select", false, A_OPT.billToOpt, false, false, "S"], ["billTo", "开票名称", "billto", false, null, false, false, "P"],
  ...extra,
  ["shipMethod", "发货方式代码", "select", false, A_OPT.shipMethod, false, true, "A"], ["agent", "承运商", "select", false, A_OPT.agent, false, true, "A"],
  ["service", "承运商服务", "text", false, null, false, true, "A"], ["tracking", "包裹追踪号", "text", false, null, false, true, "A"], ...more],
  sum: h => `送到 ${h.shipTo || "客户地址"}${h.location ? " · " + h.location : ""}${h.shipDate ? " · " + h.shipDate.slice(5) + " 发货" : ""}${h.agent ? " · " + h.agent : ""}` });
// 合计块（BC 行子页面下方的 Totals：Subtotal Excl. VAT、Invoice Discount Amount / %、Total Excl. VAT、Total VAT、Total Incl. VAT）—— 同发票
const A_TOTALS = ["小计（不含税）", "折扣", "整单折扣", "增值税", "含税合计"];
// 行的共同列（同发票的行；“税”、“含税金额”是我们发票已有的列，BC 默认不显示）
const A_LINE_BASE = [{ k: "type", title: "类型", type: "dropdown", width: 56, lock: true }, { k: "no", title: "编号 *", type: "item", width: 84, lock: true },
  { k: "desc", title: "描述", type: "text", width: 150 }, { k: "loc", title: "地点代码", type: "dropdown", width: 72 },
  { k: "qty", title: "数量 *", type: "numeric", width: 60, lock: true }, { k: "unit", title: "单位", type: "text", width: 44 },
  { k: "price", title: "单价（不含税） *", type: "numeric", width: 96, lock: true }, { k: "disc", title: "行折扣 %", type: "numeric", width: 60 },
  { k: "vat", title: "税", type: "dropdown", width: 52 }, { k: "amt", title: "行金额（不含税）", ro: true, calc: true, width: 104, lock: true },
  { k: "gross", title: "含税金额", ro: true, calc: true, width: 92 }];
const A_LINE_HIDDEN = [{ k: "dept", title: "部门", type: "dropdown", width: 64, hide: true }, { k: "proj", title: "项目", type: "dropdown", width: 120, hide: true },
  { k: "itemRef", title: "物品参考号", type: "text", width: 84, hide: true }];

const DOC_TYPES_A = {
  // ================= 销售报价（BC 41 Sales Quote + 95 Sales Quote Subform）=================
  quote: { bc: "Sales Quote（页面 41）", title: "销售报价", list: "销售报价", prefix: "SQ-", st: A_ST,
    groups: [
      { id: "gen", title: "常规", fixed: true, fields: [
        ["cust", "客户", "cust", true, null, false, false, "P"], ["contact", "联系人", "text", false, null, false, false, "S"], ["ext", "外部单据编号", "text", false, null, false, false, "S"],
        ["docDate", "单据日期", "date", true, null, false, false, "P"], ["validTo", "报价有效期至", "date", false, null, false, false, "S"],
        ["accepted", "报价已接受", "check", false, null, false, false, "S"], ["acceptedDate", "报价接受日期", "date", false, null, false, false, "S"],
        ["due", "到期日", "date", false, null, false, false, "P"], ["reqDel", "要求交货日期", "date", false, null, false, false, "S"],
        // Additional
        ["yourRef", "您的参考号", "text", false, null, false, true, "A"], ["salesperson", "销售员代码", "select", false, A_OPT.salesperson, false, true, "A"],
        ["orderDate", "订单日期", "date", false, null, false, true, "A"], ["assignee", "指派用户", "select", false, A_OPT.salesperson, false, true, "A"],
        ["workDesc", "工作描述", "text", false, null, false, true, "A"]] },
      A_INV_DETAILS([["location", "地点代码", "select", false, A_OPT.location, false, true, "A"]]),   // BC 41 地点代码在发票详细信息组（Additional）
      A_SHIP_BILL([["shipDate", "发货日期", "date", false, null, false, false, "P"]]),
    ],
    lines: { cols: [...A_LINE_BASE, ...A_LINE_HIDDEN] },   // BC 95：类型、编号、描述、地点代码、数量、单位、单价、行折扣 %、行金额
    totals: A_TOTALS,
    acts: {
      open: { btn: [["makeorder", "生成订单", "outline"], ["makeinvoice", "生成发票", "outline"], ["release", "发布", "outline"], ["print", "打印", "outline"]],
        more: [["email", "发邮件"], ["stats", "统计"], ["copy", "复制单据"], ["archive", "归档单据"], ["approve", "发送审批"], ["delete", "删除", true]] },
      released: { btn: [["makeorder", "生成订单", "outline"], ["makeinvoice", "生成发票", "outline"], ["reopen", "取消发布", "outline"], ["print", "打印", "outline"]],
        more: [["email", "发邮件"], ["stats", "统计"], ["copy", "复制单据"], ["archive", "归档单据"], ["delete", "删除", true]] },
      pending: { btn: [["print", "打印", "outline"]], more: [["cancelapprove", "取消审批请求"], ["stats", "统计"]] },
    },
    note: { released: "已发布，要改先取消发布", pending: "等审批，审批完才能改或生成订单", expired: "已过有效期" },
    factbox: ["salesHist", "lineItem"],   // BC 41 默认显示：Sales Hist. Sell-to FactBox、Sales Line FactBox
  },

  // ================= 销售订单（BC 42 Sales Order + 46 Sales Order Subform）=================
  order: { bc: "Sales Order（页面 42）", title: "销售订单", list: "销售订单", prefix: "SO-", st: A_ST,
    groups: [
      { id: "gen", title: "常规", fixed: true, fields: [
        ["cust", "客户", "cust", true, null, false, false, "P"], ["contact", "联系人", "text", false, null, false, false, "S"], ["quoteNo", "报价编号", "ro", false, null, false, false, "S"],
        ["docDate", "单据日期", "date", true, null, false, false, "P"], ["postDate", "过账日期", "date", true, null, false, false, "P"], ["orderDate", "订单日期", "date", false, null, false, false, "P"],
        ["due", "到期日", "date", false, null, false, false, "P"], ["reqDel", "要求交货日期", "date", false, null, false, false, "S"], ["ext", "外部单据编号", "text", false, null, false, false, "P"],
        // Additional
        ["promDel", "承诺交货日期", "date", false, null, false, true, "A"], ["yourRef", "您的参考号", "text", false, null, false, true, "A"],
        ["salesperson", "销售员代码", "select", false, A_OPT.salesperson, false, true, "A"], ["assignee", "指派用户", "select", false, A_OPT.salesperson, false, true, "A"],
        ["vatDate", "增值税日期", "date", false, null, false, true, "P"], ["workDesc", "工作描述", "text", false, null, false, true, "A"]] },
      A_INV_DETAILS([["vatRegNo", "增值税登记号", "text", false, null, false, true, "A"]]),
      A_SHIP_BILL([["location", "地点代码", "select", false, A_OPT.location, false, false, "S"], ["shipDate", "发货日期", "date", false, null, false, false, "P"]],
        [["shipAdvice", "发货通知", "select", false, A_OPT.shipAdvice, false, true, "A"], ["complete", "完全发货", "ro", false, null, false, true, "A"]]),
      // 预付款（BC Prepayment）：组和字段照 BC 放上；要不要现在就做预付款发票，见 spec.md 待定 1
      { id: "prep", title: "预付款", fields: [["prepPct", "预付款 %", "num", false, null, false, false, "P"], ["prepTerms", "预付款付款条件", "select", false, ["", ...A_OPT.terms], false, false, "S"],
        ["prepDue", "预付款到期日", "date", false, null, false, false, "P"]],
        sum: h => h.prepPct ? `预付 ${h.prepPct}%${h.prepDue ? " · " + h.prepDue.slice(5) + " 到期" : ""}` : "不预付" },
    ],
    lines: { cols: [...A_LINE_BASE,
      // BC 46 默认显示的发货 / 开票数量列
      { k: "toShip", title: "本次发货数量", type: "numeric", width: 84 }, { k: "shipped", title: "已发货数量", ro: true, width: 76 },
      { k: "toInv", title: "本次开票数量", type: "numeric", width: 84 }, { k: "invoiced", title: "已开票数量", ro: true, width: 76 },
      { k: "shipDate", title: "发货日期", type: "calendar", width: 82 },
      ...A_LINE_HIDDEN, { k: "blanketNo", title: "框架订单编号", ro: true, width: 84, hide: true },
      { k: "planShip", title: "计划发货日期", type: "calendar", width: 82, hide: true }, { k: "planDel", title: "计划交货日期", type: "calendar", width: 82, hide: true }] },
    totals: A_TOTALS,
    acts: {
      open: { btn: [["preview", "预览过账", "outline"], ["release", "发布", "outline"], ["print", "打印", "outline"], ["post", "过账", "primary"]],
        more: [["email", "发邮件确认"], ["pick", "打印拣货单"], ["proforma", "形式发票"], ["stats", "统计"], ["shipments", "发货单"], ["invoices", "发票"],
          ["copy", "复制单据"], ["archive", "归档单据"], ["approve", "发送审批"], ["delete", "删除", true]] },
      released: { btn: [["preview", "预览过账", "outline"], ["reopen", "取消发布", "outline"], ["print", "打印", "outline"], ["post", "过账", "primary"]],
        more: [["email", "发邮件确认"], ["pick", "打印拣货单"], ["proforma", "形式发票"], ["stats", "统计"], ["shipments", "发货单"], ["invoices", "发票"],
          ["copy", "复制单据"], ["archive", "归档单据"], ["delete", "删除", true]] },
      pending: { btn: [["print", "打印", "outline"]], more: [["cancelapprove", "取消审批请求"], ["stats", "统计"]] },
    },
    // 过账：三个按钮（BC Posting Selection Management：&Ship,&Invoice,Ship &and Invoice，默认第 3 个）
    post: { ask: no => `过账 ${no}`, options: [["ship", "发货"], ["invoice", "开票"], ["both", "发货并开票", "primary"]] },
    note: { released: "已发布：只能改本次发货 / 开票数量，别的要先取消发布", pending: "等审批，审批完才能改或过账" },
    editableWhenReleased: ["toShip", "toInv"],
    factbox: ["custDetails", "salesHist", "lineItem"],   // BC 42 默认显示：Sales Hist. Sell-to、Customer Details、Sales Line、Item Invoicing（这里并成三块）
  },

  // ================= 框架销售订单（BC 507 Blanket Sales Order + 508 Blanket Sales Order Subform）=================
  blanket: { bc: "Blanket Sales Order（页面 507）", title: "框架销售订单", list: "框架销售订单", prefix: "BSO-", st: A_ST,
    groups: [
      { id: "gen", title: "常规", fixed: true, fields: [   // BC 507 常规组的字段大多没写重要性 = Standard
        ["cust", "客户", "cust", true, null, false, false, "P"], ["contact", "联系人", "text", false, null, false, false, "S"],
        ["docDate", "单据日期", "date", true, null, false, false, "S"], ["due", "到期日", "date", false, null, false, false, "S"], ["orderDate", "订单日期", "date", false, null, false, false, "S"],
        ["ext", "外部单据编号", "text", false, null, false, false, "S"], ["salesperson", "销售员代码", "select", false, A_OPT.salesperson, false, false, "S"],
        ["assignee", "指派用户", "select", false, A_OPT.salesperson, false, false, "S"], ["archived", "归档版本数", "ro", false, null, false, false, "S"],
        ["yourRef", "您的参考号", "text", false, null, false, true, "A"]] },
      A_INV_DETAILS([["shipDate", "发货日期", "date", false, null, false, false, "S"], ["location", "地点代码", "select", false, A_OPT.location, false, false, "S"]]),
      A_SHIP_BILL([]),
    ],
    lines: { cols: [...A_LINE_BASE,
      // BC 508：本次发货数量 = 这次“生成订单”要带到订单上的数量；已发货 / 已开票 = 从它生成的订单过账后回写
      { k: "toShip", title: "本次发货数量", type: "numeric", width: 84 }, { k: "shipped", title: "已发货数量", ro: true, width: 76 },
      { k: "invoiced", title: "已开票数量", ro: true, width: 76 }, { k: "shipDate", title: "发货日期", type: "calendar", width: 82 }, ...A_LINE_HIDDEN] },
    totals: A_TOTALS,
    acts: {
      open: { btn: [["makeorder", "生成订单", "outline"], ["release", "发布", "outline"], ["print", "打印", "outline"]],
        more: [["stats", "统计"], ["copy", "复制单据"], ["archive", "归档单据"], ["approve", "发送审批"], ["delete", "删除", true]] },
      released: { btn: [["makeorder", "生成订单", "outline"], ["reopen", "取消发布", "outline"], ["print", "打印", "outline"]],
        more: [["stats", "统计"], ["copy", "复制单据"], ["archive", "归档单据"], ["delete", "删除", true]] },
      pending: { btn: [["print", "打印", "outline"]], more: [["cancelapprove", "取消审批请求"], ["stats", "统计"]] },
    },
    // 已发布：表头和行锁住，只有“本次发货数量”能填（BC：Qty. to Ship 的验证不检查 Status = Open；订单的本次发货 / 开票数量同理）
    note: { released: "已发布：只能填本次发货数量，再点生成订单", pending: "等审批，审批完才能改" },
    editableWhenReleased: ["toShip"],
    factbox: ["custStats", "custDetails"],   // BC 507 默认显示：Customer Statistics、Customer Details
  },

  // ================= 已过账销售发货单（BC 130 Posted Sales Shipment + 131 Posted Sales Shpt. Subform）=================
  shipment: { bc: "Posted Sales Shipment（页面 130）", title: "已过账销售发货单", list: "销售订单", listSide: "posted", prefix: "PSS-", posted: true,
    st: { notinv: ["posted", "未开票"], partinv: ["warning", "部分开票"], invoiced: ["success", "已开票"], undone: ["posted", "已撤销"] },
    // 全部只读；“修改”时只能改 BC 1350 Posted Sales Shipment - Update 的三个字段
    direct: ["agent", "service", "tracking"],
    groups: [
      { id: "gen", title: "常规", fixed: true, fields: [
        ["cust", "客户", "cust", false, null, false, false, "S"], ["contact", "联系人", "ro", false, null, false, false, "S"], ["postDate", "过账日期", "ro", false, null, false, false, "P"],
        ["reqDel", "要求交货日期", "ro", false, null, false, false, "S"], ["promDel", "承诺交货日期", "ro", false, null, false, false, "S"], ["quoteNo", "报价编号", "ro", false, null, false, false, "S"],
        ["orderNo", "订单编号", "ro", false, null, false, false, "P"],
        ["printed", "打印次数", "ro", false, null, false, true, "A"], ["docDate", "单据日期", "ro", false, null, false, true, "A"], ["ext", "外部单据编号", "ro", false, null, false, true, "A"],
        ["salesperson", "销售员代码", "ro", false, null, false, true, "A"], ["workDesc", "工作描述", "ro", false, null, false, true, "A"]] },
      { id: "ship", title: "发货", fields: [
        ["shipToCode", "地址代码", "ro", false, null, false, false, "P"], ["shipTo", "收货地址", "ro", false, null, false, false, "S"], ["shipContact", "联系人", "ro", false, null, false, false, "S"],
        ["location", "地点代码", "ro", false, null, false, false, "P"], ["shipMethod", "发货方式代码", "ro", false, null, false, false, "S"], ["shipDate", "发货日期", "ro", false, null, false, false, "P"],
        ["agent", "承运商", "select", false, A_OPT.agent, false, true, "A"], ["service", "承运商服务", "text", false, null, false, true, "A"], ["tracking", "包裹追踪号", "text", false, null, false, true, "A"]],
        sum: h => `送到 ${h.shipTo || "—"} · ${h.location} · ${h.shipDate.slice(5)} 发货${h.agent ? " · " + h.agent : ""}${h.tracking ? " · " + h.tracking : ""}` },
      { id: "bill", title: "开票", fields: [["billTo", "名称", "ro", false, null, false, false, "S"], ["billContact", "联系人", "ro", false, null, false, false, "S"],
        ["dept", "部门", "ro", false, null, false, false, "S"], ["project", "项目", "ro", false, null, false, false, "S"]],
        sum: h => `${h.billTo}${h.dept ? " · " + h.dept : ""}` },
    ],
    lines: { readOnly: true, cols: [{ k: "type", title: "类型", width: 56, lock: true }, { k: "no", title: "编号", width: 84, lock: true }, { k: "desc", title: "描述", width: 150 },
      { k: "loc", title: "地点代码", width: 72 }, { k: "qty", title: "数量", width: 60, lock: true }, { k: "unit", title: "单位", width: 44 },
      { k: "invoiced", title: "已开票数量", width: 76 }, { k: "shipDate", title: "发货日期", width: 82 },
      { k: "itemRef", title: "物品参考号", width: 84, hide: true }, { k: "correction", title: "更正", width: 48, hide: true }, { k: "dept", title: "部门", width: 64, hide: true }] },
    totals: null,   // BC 发货单没有金额；底栏只写行数和数量合计
    acts: {
      notinv: { btn: [["edit", "修改", "outline"], ["print", "打印", "outline"]], more: [["delete", "删除", true], ["entries", "查找分录"], ["stats", "统计"], ["track", "追踪包裹"], ["email", "发邮件"]] },
      invoiced: { btn: [["edit", "修改", "outline"], ["print", "打印", "outline"]], more: [["delete", "删除", true], ["entries", "查找分录"], ["stats", "统计"], ["track", "追踪包裹"], ["email", "发邮件"]] },
      undone: { btn: [["print", "打印", "outline"]], more: [["entries", "查找分录"]] },
      edit: { btn: [["cancel", "取消", "outline"], ["save", "保存", "primary"]], more: [] },
    },
    note: { edit: "修改中：只能改承运商、承运商服务、包裹追踪号", undone: "已撤销（每行有一条负数更正行）" },
    // 删除 = 撤销发货（BC codeunit 5815）；BC 拒绝时一句话 + 一个按钮
    block: { invoiced: ["这张发货单已开票，请开销售退货单", "return", "开销售退货单"], locked: ["这个月已结账，请开销售退货单", "return", "开销售退货单"] },
    factbox: ["shipLinks", "custDetails"],   // BC 130 只有附件、备注；这里加 来源和去向 + 客户（spec.md 偏离 4）
  },
};

// 订单、框架订单的行列多（发货 / 开票数量），“税”“含税金额”（我们加的，BC 默认不显示）默认放进列设置
["order", "blanket"].forEach(k => DOC_TYPES_A[k].lines.cols = DOC_TYPES_A[k].lines.cols.map(c => c.k === "vat" || c.k === "gross" ? { ...c, hide: true } : c.k === "desc" ? { ...c, width: 120 } : c.k === "price" ? { ...c, width: 84 } : c));
// 预付款：组和字段照 BC 放上；预付款发票以后做（点了只说“以后做”）
["open", "released"].forEach(s => DOC_TYPES_A.order.acts[s].more.splice(3, 0, ["prepinv", "预付款发票"]));

// ================= 销售发票（BC 43 Sales Invoice / 132 Posted Sales Invoice）=================
// 按钮按状态写在 js/page-document.js 的 invoiceActs（已过账发票的“修改”是方案 B：改了别的生成新发票）
const DOC_TYPE_INVOICE = { bc: "Sales Invoice（页面 43）/ Posted Sales Invoice（页面 132）", title: "销售发票", postedTitle: "已过账销售发票", list: "销售发票", prefix: "SDI-", postedPrefix: "SI-",
  st: { open: ["draft", "未发布"], released: ["posted", "已发布"], pending: ["warning", "待审批"], unpaid: ["posted", "未收"], partial: ["warning", "部分收款"],
    paid: ["success", "已收清"], overdue: ["danger", "逾期"], cancelled: ["posted", "已取消"], corrected: ["posted", "已更正"] },
  groups: [
    { id: "gen", title: "常规", fixed: true, fields: [["cust", "客户", "cust", true], ["docDate", "单据日期", "date", true], ["postDate", "过账日期", "date", true], ["due", "到期日", "date"],
      ["ext", "外部单据编号", "text"], ["yourRef", "您的参考号", "text"], ["salesperson", "销售员", "select", false, A_OPT.salesperson], ["memo", "备注（过账说明）", "text"],
      ["dept", "部门", "select", false, A_OPT.dept], ["project", "项目", "select", false, A_OPT.project],
      ["contact", "联系人", "text", false, null, false, true], ["vatDate", "增值税日期", "date", false, null, false, true],
      ["assignee", "指派给", "select", false, ["", "Sokha Chan", "Dara Kim"], false, true], ["workDesc", "工作描述", "text", false, null, false, true]] },
    { id: "pay", title: "付款", fields: [["terms", "付款条件", "select", false, A_OPT.terms], ["method", "付款方式", "select", false, A_OPT.method],
      ["cur", "币种", "select", false, A_OPT.cur], ["rate", "汇率", "rate"], ["inclVat", "价格含税", "switch"], ["invDisc", "整单折扣", "money"],
      ["vatRegNo", "客户税号", "text"], ["bank", "公司银行账户", "select", false, A_OPT.bank], ["payRef", "付款参考号", "text"],
      ["promised", "承诺付款日", "date", false, null, true], ["dispute", "争议状态", "select", false, ["", "有争议", "已解决"], true],
      ["pmtDiscPct", "付款折扣%", "num", false, null, false, true], ["pmtDiscDate", "付款折扣日期", "date", false, null, false, true],
      ["vatBusGroup", "增值税业务组", "select", false, A_OPT.vatBus, false, true]],
      sum: h => `${h.terms} · ${h.method} · ${h.cur}${h.cur !== "USD" && h.rate ? ` · 1 USD = ${h.rate} ${h.cur}` : ""}${h.inclVat ? " · 价格含税" : ""}${parseNum(h.invDisc) ? ` · 整单折扣 ${aDm(h, parseNum(h.invDisc))}` : ""}${h.promised ? ` · 承诺 ${h.promised.slice(5)} 付` : ""}` },
    { id: "ship", title: "发货与开票", fields: [["shipTo", "收货地址", "text"], ["location", "仓库 / 地点", "select", false, A_OPT.location], ["billTo", "开票地址", "text"],
      ["agent", "承运商", "select", false, A_OPT.agent], ["service", "承运服务", "text"], ["tracking", "包裹追踪号", "text"],
      ["billToCust", "开票客户", "billto", false, null, false, true], ["shipMethod", "发货方式", "select", false, A_OPT.shipMethod, false, true],
      ["shipDate", "发货日期", "date", false, null, false, true]],
      sum: h => `送到 ${h.shipTo || "—"} · ${h.location}${h.agent ? " · " + h.agent : " · 没有承运商"}${h.tracking ? " · " + h.tracking : ""}` },
  ],
  // 样张的行是数组（data/documents.js）：类型, 编号, 描述, 数量, 单位, 单价, 折扣%, 税, 仓库, 部门, 项目, 物品参考号, 递延代码, 本次开票数量
  lines: { arrayKeys: ["type", "no", "desc", "qty", "unit", "price", "disc", "vat", "loc", "dept", "proj", "itemRef", "deferral", "toInv"],
    cols: [{ k: "type", title: "类型", type: "dropdown", width: 56, lock: true }, { k: "no", title: "编号 *", type: "item", width: 84, lock: true }, { k: "desc", title: "描述", type: "text", width: 150 },
      { k: "qty", title: "数量 *", type: "numeric", width: 56, lock: true }, { k: "unit", title: "单位", type: "text", width: 44 }, { k: "price", title: "单价 *", type: "numeric", width: 84, lock: true },
      { k: "disc", title: "折扣%", type: "numeric", width: 52 }, { k: "vat", title: "税", type: "dropdown", width: 52 }, { k: "amt", title: "金额", ro: true, calc: true, width: 92, lock: true },
      { k: "gross", title: "含税金额", ro: true, calc: true, width: 92, lock: true }, { k: "loc", title: "仓库 / 地点", type: "dropdown", width: 84, hide: true },
      { k: "dept", title: "部门", type: "dropdown", width: 64, hide: true }, { k: "proj", title: "项目", type: "dropdown", width: 120, hide: true },
      { k: "itemRef", title: "物品参考号", type: "text", width: 84, hide: true }, { k: "deferral", title: "递延代码", type: "text", width: 64, hide: true },
      { k: "toInv", title: "本次开票数量", type: "numeric", width: 84, hide: true }] },
  totals: "amount", invoice: true,
  direct: ["due", "promised", "dispute", "memo", "yourRef", "method", "payRef", "bank", "agent", "service", "tracking"],   // BC 1355 / 1409：已过账也能就地改
  factbox: ["custOpen", "lineItem"],
};

// ================= B 部分：销售贷项通知单、销售退货单 / 已过账退货收货单、催款单、财务费用通知单（照 sales-B 规格）=================
const B_OPT = { appliesType: ["", "发票"], reason: ["", "损坏", "错发", "质量"], rmTerms: ["标准"], finTerms: ["", "1.5%"] };
const B_ST_DRAFT = { open: ["draft", "未发布"], released: ["posted", "已发布"], pending: ["warning", "待审批"] };
const B_CUR_GROUP = (id, title, extra = [], more = []) => ({ id, title, fields: [
  ["cur", "币种", "select", false, A_OPT.cur, false, false, "P"], ["rate", "汇率", "rate", false, null, false, false, "S"], ["bank", "公司银行账户", "select", false, A_OPT.bank, false, false, "P"], ...extra,
  ["inclVat", "价格含税", "switch", false, null, false, false, "S"], ["vatBusGroup", "增值税业务组", "select", false, A_OPT.vatBus, false, false, "S"],
  ["dept", "部门", "select", false, A_OPT.dept, false, false, "S"], ["project", "项目", "select", false, A_OPT.project, false, false, "S"], ...more],
  sum: h => `${h.cur} · ${h.terms || "—"}${h.inclVat ? " · 价格含税" : ""}${h.appliesNo ? " · 核销 " + h.appliesNo : ""}` });
const B_AMOUNT_LINES = [{ k: "type", title: "类型", type: "dropdown", width: 56, lock: true }, { k: "no", title: "编号 *", type: "item", width: 84, lock: true },
  { k: "desc", title: "描述", type: "text", width: 150 }, { k: "loc", title: "仓库 / 地点", type: "dropdown", width: 72 }, { k: "qty", title: "数量 *", type: "numeric", width: 56, lock: true },
  { k: "unit", title: "单位", type: "text", width: 44 }, { k: "price", title: "单价 *", type: "numeric", width: 84, lock: true }, { k: "disc", title: "折扣%", type: "numeric", width: 52 },
  { k: "vat", title: "税", type: "dropdown", width: 52 }, { k: "amt", title: "金额", ro: true, calc: true, width: 92, lock: true }, { k: "gross", title: "含税金额", ro: true, calc: true, width: 92 },
  { k: "reason", title: "退货原因代码", type: "dropdown", width: 84, hide: true }, { k: "dept", title: "部门", type: "dropdown", width: 64, hide: true },
  { k: "proj", title: "项目", type: "dropdown", width: 120, hide: true }, { k: "applFrom", title: "原物品分类账分录", ro: true, width: 120, hide: true },
  { k: "itemRef", title: "物品参考号", type: "text", width: 84, hide: true }];
const B_MEMO_LINES = [{ k: "type", title: "类型", type: "dropdown", width: 110 }, { k: "no", title: "编号", type: "text", width: 56 }, { k: "docType", title: "单据类型", type: "text", width: 64 },
  { k: "docNo", title: "单据编号", type: "text", width: 80 }, { k: "due", title: "到期日", type: "text", width: 82 }, { k: "desc", title: "描述", type: "text", width: 260 },
  { k: "remAmt", title: "剩余金额", type: "numeric", width: 92 }, { k: "amt", title: "金额", type: "numeric", width: 84 },
  { k: "origAmt", title: "原始金额", type: "numeric", width: 92, hide: true }, { k: "level", title: "催款级别", type: "text", width: 64, hide: true }, { k: "lineType", title: "行类型", ro: true, width: 80, hide: true }];
const B_PARTY = [["cust", "客户", "cust", true, null, false, false, "P"], ["address", "地址", "text", false, null, false, false, "S"], ["address2", "地址 2", "text", false, null, false, false, "S"],
  ["postCode", "邮政编码", "text", false, null, false, false, "S"], ["city", "城市", "text", false, null, false, false, "S"], ["contact", "联系人", "text", false, null, false, false, "S"]];
const B_CONTACT_MORE = [["phone", "电话", "text", false, null, false, true, "A"], ["mobile", "手机", "text", false, null, false, true, "A"], ["email", "电子邮件", "text", false, null, false, true, "A"],
  ["yourRef", "您的参考号", "text", false, null, false, true, "A"], ["preAssigned", "预分配编号", "ro", false, null, true, true, "A"], ["printed", "已打印次数", "ro", false, null, true, true, "A"],
  ["canceledTxt", "已取消", "ro", false, null, true, true, "A"]];
const DOC_TYPES_B = {
  // ---- 销售贷项通知单（BC 44 Sales Credit Memo / 134 Posted Sales Credit Memo）----
  cm: { bc: "Sales Credit Memo（页面 44）/ Posted Sales Credit Memo（页面 134）", title: "销售贷项通知单", postedTitle: "已过账销售贷项通知单", list: "销售贷项通知单", prefix: "SDI-", postedPrefix: "SCM-",
    st: { ...B_ST_DRAFT, unpaid: ["posted", "未付"], partial: ["warning", "部分"], paid: ["success", "已付"], cancelled: ["posted", "已取消"] },
    groups: [
      { id: "gen", title: "常规", fixed: true, fields: [["cust", "客户", "cust", true, null, false, false, "P"], ["contact", "联系人", "text", false, null, false, false, "S"],
        ["postDate", "过账日期", "date", true, null, false, false, "P"], ["due", "到期日", "date", false, null, false, false, "P"],
        ["appliesType", "核销单据类型", "select", false, B_OPT.appliesType, false, false, "S"], ["appliesNo", "核销单据编号", "text", false, null, false, false, "S"],
        ["yourRef", "您的参考号", "text", false, null, false, true, "A"], ["docDate", "单据日期", "date", false, null, false, true, "A"], ["ext", "外部单据编号", "text", false, null, false, true, "A"],
        ["salesperson", "销售员", "select", false, A_OPT.salesperson, false, true, "A"], ["assignee", "指派的用户 ID", "select", false, A_OPT.salesperson, false, true, "A"],
        ["memo", "过账说明", "text", false, null, false, true, "A"], ["workDesc", "工作描述", "text", false, null, false, true, "A"],
        ["preAssigned", "预分配编号", "ro", false, null, true, true, "A"], ["cancelledTxt", "已取消", "ro", false, null, true, true, "A"], ["correctiveTxt", "更正", "ro", false, null, true, true, "A"],
        ["printed", "已打印次数", "ro", false, null, true, true, "A"]] },
      B_CUR_GROUP("det", "贷项通知单详细信息", [["shipDate", "发货日期", "date", false, null, false, false, "P"], ["terms", "付款条件", "select", false, A_OPT.terms, false, false, "P"]],
        [["pmtDiscPct", "付款折扣%", "num", false, null, false, false, "S"], ["vatRegNo", "客户税号", "text", false, null, false, true, "A"], ["method", "付款方式", "select", false, A_OPT.method, false, true, "A"],
         ["pmtDiscDate", "付款折扣日期", "date", false, null, false, true, "A"], ["location", "仓库 / 地点", "select", false, A_OPT.location, false, true, "A"], ["reason", "原因代码", "select", false, B_OPT.reason, false, true, "A"]]),
      { id: "bill", title: "开票", fields: [["billTo", "开票客户名称", "billto", false, null, false, false, "P"], ["billContact", "联系人", "text", false, null, false, false, "S"],
        ["agent", "承运商", "select", false, A_OPT.agent, true, false, "S"], ["service", "承运服务", "text", false, null, true, false, "S"], ["tracking", "包裹追踪号", "text", false, null, true, false, "S"]],
        sum: h => `${h.billTo || h.cust || "—"}${h.agent ? " · " + h.agent : ""}${h.tracking ? " · " + h.tracking : ""}` },
    ],
    lines: { arrayKeys: ["type", "no", "desc", "loc", "qty", "unit", "price", "disc", "vat", "reason", "dept", "proj", "applFrom"], cols: B_AMOUNT_LINES },
    totals: "amount", credit: true,
    direct: ["agent", "service", "tracking", "memo", "bank"],   // BC 1354 Posted Sales Credit Memo - Update：只有这 5 个
    acts: {
      open: { btn: [["release", "发布", "outline"], ["post", "过账", "primary"]], more: [["preview", "预览过账"], ["postsend", "过账并发送"], ["getlines", "获取要冲销的已过账单据行"], ["applyentries", "核销分录"],
        ["copy", "复制单据"], ["invdisc", "计算整单折扣"], ["approve", "发送审批"], ["customer", "客户"], ["stats", "统计"], ["delete", "删除", true]] },
      released: { btn: [["reopen", "取消发布", "outline"], ["post", "过账", "primary"]], more: [["preview", "预览过账"], ["postsend", "过账并发送"], ["applyentries", "核销分录"], ["customer", "客户"], ["stats", "统计"], ["delete", "删除", true]] },
      pending: { btn: [["print", "打印", "outline"]], more: [["cancelapprove", "取消审批请求"], ["stats", "统计"]] },
      posted: { btn: [["edit", "修改", "outline"], ["print", "打印", "outline"], ["send", "发送", "outline"]], more: [["delete", "删除", true], ["showinv", "显示已取消 / 更正的发票"], ["entries", "查找分录"], ["email", "发邮件"], ["customer", "客户"], ["stats", "统计"]] },
      cancelled: { btn: [["print", "打印", "outline"]], more: [["showinv", "显示已取消 / 更正的发票"], ["entries", "查找分录"]] },
      edit: { btn: [["cancel", "取消", "outline"], ["save", "保存", "primary"]], more: [] },
    },
    note: { released: "已发布，要改先取消发布", pending: "等审批，审批完才能改", edit: "修改中：只能改承运商、承运服务、包裹追踪号、过账说明、公司银行账户" },
    factbox: ["applies", "custOpen", "credits"],
  },
  // ---- 销售退货单（BC 6630 Sales Return Order）----
  ro: { bc: "Sales Return Order（页面 6630）", title: "销售退货单", list: "销售退货单", prefix: "SRO-", st: B_ST_DRAFT,
    groups: [
      { id: "gen", title: "常规", fixed: true, fields: [["cust", "客户", "cust", true, null, false, false, "P"], ["contact", "联系人", "text", false, null, false, false, "S"],
        ["postDate", "过账日期", "date", true, null, false, false, "P"], ["orderDate", "订单日期", "date", false, null, false, false, "P"], ["ext", "外部单据编号", "text", false, null, false, false, "P"],
        ["docDate", "单据日期", "date", false, null, false, true, "A"], ["yourRef", "您的参考号", "text", false, null, false, true, "A"], ["salesperson", "销售员", "select", false, A_OPT.salesperson, false, true, "A"],
        ["assignee", "指派的用户 ID", "select", false, A_OPT.salesperson, false, true, "A"], ["memo", "过账说明", "text", false, null, false, true, "A"]] },
      B_CUR_GROUP("inv", "发票详细信息", [["terms", "付款条件", "select", false, A_OPT.terms, false, false, "P"], ["shipDate", "发货日期", "date", false, null, false, false, "P"],
        ["appliesType", "核销单据类型", "select", false, B_OPT.appliesType, false, false, "P"], ["appliesNo", "核销单据编号", "text", false, null, false, false, "P"]],
        [["vatRegNo", "客户税号", "text", false, null, false, true, "A"], ["method", "付款方式", "select", false, A_OPT.method, false, true, "A"]]),
      { id: "ship", title: "发货与开票", fields: [["location", "仓库 / 地点", "select", false, A_OPT.location, false, false, "P"], ["shipTo", "收货地址", "text", false, null, false, false, "S"],
        ["billTo", "开票名称", "billto", false, null, false, false, "P"], ["agent", "承运商", "select", false, A_OPT.agent, false, true, "A"], ["service", "承运服务", "text", false, null, false, true, "A"],
        ["tracking", "包裹追踪号", "text", false, null, false, true, "A"]], sum: h => `${h.location || "—"} · ${h.billTo || h.cust || "—"}` },
    ],
    lines: { arrayKeys: ["type", "no", "desc", "reason", "loc", "qty", "unit", "price", "disc", "vat", "toRcv", "received", "toInv", "invoiced"],
      cols: [{ k: "type", title: "类型", type: "dropdown", width: 56, lock: true }, { k: "no", title: "编号 *", type: "item", width: 84, lock: true }, { k: "desc", title: "描述", type: "text", width: 120 },
        { k: "reason", title: "退货原因代码", type: "dropdown", width: 84 }, { k: "loc", title: "仓库 / 地点", type: "dropdown", width: 72 }, { k: "qty", title: "数量 *", type: "numeric", width: 56, lock: true },
        { k: "unit", title: "单位", type: "text", width: 44 }, { k: "price", title: "单价 *", type: "numeric", width: 80, lock: true }, { k: "disc", title: "折扣%", type: "numeric", width: 52, hide: true },
        { k: "vat", title: "税", type: "dropdown", width: 52, hide: true }, { k: "amt", title: "金额", ro: true, calc: true, width: 88, lock: true }, { k: "gross", title: "含税金额", ro: true, calc: true, width: 88, hide: true },
        { k: "toRcv", title: "本次退货收货数量", type: "numeric", width: 104 }, { k: "received", title: "已退货收货数量", ro: true, width: 96 },
        { k: "toInv", title: "本次开票数量", type: "numeric", width: 84 }, { k: "invoiced", title: "已开票数量", ro: true, width: 76 },
        { k: "dept", title: "部门", type: "dropdown", width: 64, hide: true }, { k: "proj", title: "项目", type: "dropdown", width: 120, hide: true },
        { k: "applFrom", title: "原物品分类账分录", ro: true, width: 120, hide: true }, { k: "itemRef", title: "物品参考号", type: "text", width: 84, hide: true }] },
    totals: "amount", editableWhenReleased: ["toRcv", "toInv"],
    post: { ask: no => `过账 ${no}`, options: [["receive", "收货"], ["invoice", "开票"], ["both", "收货并开票", "primary"]] },
    acts: {
      open: { btn: [["release", "发布", "outline"], ["post", "过账", "primary"]], more: [["getlines", "获取要冲销的已过账单据行"], ["applyentries", "核销分录"], ["createret", "创建退货相关单据"],
        ["copy", "复制单据"], ["invdisc", "计算整单折扣"], ["postprint", "过账并打印"], ["preview", "预览过账"], ["archive", "归档单据"], ["print", "打印"], ["approve", "发送审批"], ["stats", "统计"], ["delete", "删除", true]] },
      released: { btn: [["reopen", "取消发布", "outline"], ["post", "过账", "primary"]], more: [["getlines", "获取要冲销的已过账单据行"], ["applyentries", "核销分录"], ["postprint", "过账并打印"], ["preview", "预览过账"], ["print", "打印"], ["stats", "统计"], ["delete", "删除", true]] },
      pending: { btn: [["print", "打印", "outline"]], more: [["cancelapprove", "取消审批请求"], ["stats", "统计"]] },
    },
    note: { released: "已发布：只能改本次退货收货 / 开票数量，别的要先取消发布", pending: "等审批，审批完才能改或过账" },
    factbox: ["custOpen", "returns"],
  },
  // ---- 已过账退货收货单（BC 6660 Posted Return Receipt）----
  rr: { bc: "Posted Return Receipt（页面 6660）", title: "已过账退货收货单", postedTitle: "已过账退货收货单", list: "销售退货单", prefix: "PRR-", postedPrefix: "PRR-", posted: true,
    st: { received: ["warning", "未开票"], invoiced: ["success", "已开票"] },
    groups: [
      { id: "gen", title: "常规", fixed: true, fields: [["cust", "客户", "cust", false, null, false, false, "P"], ["contact", "联系人", "ro", false, null, false, false, "S"], ["postDate", "过账日期", "ro", false, null, false, false, "P"],
        ["returnOrder", "退货单号", "ro", false, null, false, false, "P"], ["ext", "外部单据编号", "ro", false, null, false, false, "P"], ["docDate", "单据日期", "ro", false, null, false, true, "A"],
        ["salesperson", "销售员", "ro", false, null, false, true, "A"], ["printed", "已打印次数", "ro", false, null, false, true, "A"]] },
      { id: "bill", title: "开票", fields: [["billToCust", "开票客户编号", "ro", false, null, false, false, "P"], ["billTo", "名称", "ro", false, null, false, false, "S"],
        ["dept", "部门", "ro", false, null, false, false, "S"], ["project", "项目", "ro", false, null, false, false, "S"]], sum: h => `${h.billToCust || ""} ${h.billTo || ""}` },
      { id: "ship", title: "发货", fields: [["shipTo", "收货地址", "ro", false, null, false, false, "S"], ["location", "仓库 / 地点", "ro", false, null, false, false, "P"], ["shipMethod", "发货方式", "ro", false, null, false, false, "S"],
        ["agent", "承运商", "select", false, A_OPT.agent, false, false, "S"], ["tracking", "包裹追踪号", "text", false, null, false, false, "S"], ["shipDate", "发货日期", "ro", false, null, false, false, "P"]],
        sum: h => `${h.location || "—"} · ${h.shipDate ? h.shipDate.slice(5) : ""}${h.agent ? " · " + h.agent : ""}` },
    ],
    lines: { readOnly: true, arrayKeys: ["type", "no", "desc", "reason", "loc", "qty", "unit", "invoiced", "rcvNotInv", "shipDate"],
      cols: [{ k: "type", title: "类型", width: 56, lock: true }, { k: "no", title: "编号", width: 84, lock: true }, { k: "desc", title: "描述", width: 150 }, { k: "reason", title: "退货原因代码", width: 84 },
        { k: "loc", title: "仓库 / 地点", width: 72 }, { k: "qty", title: "数量", width: 56, lock: true }, { k: "unit", title: "单位", width: 44 }, { k: "invoiced", title: "已开票数量", width: 76 },
        { k: "rcvNotInv", title: "已收货未开票数量", width: 104 }, { k: "shipDate", title: "发货日期", width: 82 }] },
    totals: null, direct: ["agent", "tracking"],   // BC 1353：国家 / 地区、省 / 州、承运商、包裹追踪号（前两个我们不做）
    acts: {
      received: { btn: [["edit", "修改", "outline"], ["print", "打印", "outline"], ["send", "发送", "outline"]], more: [["delete", "删除", true], ["entries", "查找分录"], ["email", "发邮件"], ["stats", "统计"]] },
      invoiced: { btn: [["edit", "修改", "outline"], ["print", "打印", "outline"], ["send", "发送", "outline"]], more: [["delete", "删除", true], ["entries", "查找分录"], ["email", "发邮件"], ["stats", "统计"]] },
      edit: { btn: [["cancel", "取消", "outline"], ["save", "保存", "primary"]], more: [] },
    },
    note: { edit: "修改中：只能改承运商、包裹追踪号" },
    factbox: ["rrLinks", "custDetails"],
  },
  // ---- 催款单（BC 434 Reminder / 438 Issued Reminder）----
  rm: { bc: "Reminder（页面 434）/ Issued Reminder（页面 438）", title: "催款单", postedTitle: "已发出的催款单", list: "催款单", prefix: "RM-", postedPrefix: "IRM-",
    st: { open: ["draft", "未发出"], issued: ["posted", "已发出"], canceled: ["posted", "已取消"] },
    groups: [
      { id: "gen", title: "常规", fixed: true, fields: [...B_PARTY, ["postDate", "过账日期", "date", false, null, false, false, "S"], ["docDate", "单据日期", "date", false, null, false, false, "S"],
        ["level", "催款级别", "num", false, null, false, false, "P"], ["useHeaderLevel", "使用表头级别", "check", false, null, false, false, "S"], ["assignee", "指派的用户 ID", "select", false, A_OPT.salesperson, false, false, "S"],
        ...B_CONTACT_MORE] },
      { id: "posting", title: "过账", fields: [["terms", "催款条件代码", "select", false, B_OPT.rmTerms, false, false, "P"], ["finTerms", "财务费用条件代码", "select", false, B_OPT.finTerms, false, false, "P"],
        ["due", "到期日", "date", false, null, false, false, "P"], ["cur", "币种", "select", false, A_OPT.cur, false, false, "P"], ["bank", "公司银行账户", "select", false, A_OPT.bank, false, false, "P"],
        ["dept", "部门", "select", false, A_OPT.dept, false, false, "S"], ["project", "项目", "select", false, A_OPT.project, false, false, "S"]],
        sum: h => `${h.terms || "—"} · 到期 ${(h.due || "").slice(5)} · ${h.cur}` },
    ],
    lines: { arrayKeys: ["type", "no", "docType", "docNo", "due", "desc", "origAmt", "remAmt", "amt", "lineType", "level"], memo: true, cols: B_MEMO_LINES },
    totals: "memo",
    acts: {
      open: { btn: [["suggest", "建议催款单行", "outline"], ["issue", "发出", "primary"]], more: [["updtext", "更新催款单文本"], ["test", "测试报告"], ["customer", "客户"], ["dims", "维度"], ["stats", "统计"],
        ["repstatement", "对账单"], ["reptrial", "客户试算平衡"], ["delete", "删除", true]] },
      issued: { btn: [["print", "打印", "outline"], ["email", "发邮件", "outline"], ["marksent", "标记为已发送", "outline"]], more: [["delete", "删除", true], ["entries", "查找分录"], ["customer", "客户"], ["stats", "统计"]] },
      canceled: { btn: [["print", "打印", "outline"]], more: [["entries", "查找分录"]] },
    },
    note: { canceled: "已取消：附加费已冲回" },
    factbox: ["cleEntry"],
  },
  // ---- 财务费用通知单（BC 446 Finance Charge Memo / 450 Issued Finance Charge Memo）----
  fc: { bc: "Finance Charge Memo（页面 446）/ Issued Finance Charge Memo（页面 450）", title: "财务费用通知单", postedTitle: "已发出的财务费用通知单", list: "财务费用通知单", prefix: "FCM-", postedPrefix: "IFCM-",
    st: { open: ["draft", "未发出"], issued: ["posted", "已发出"], canceled: ["posted", "已取消"] },
    groups: [
      { id: "gen", title: "常规", fixed: true, fields: [...B_PARTY, ["postDate", "过账日期", "date", false, null, false, false, "P"], ["docDate", "单据日期", "date", false, null, false, false, "S"],
        ["assignee", "指派的用户 ID", "select", false, A_OPT.salesperson, false, false, "S"], ...B_CONTACT_MORE] },
      { id: "posting", title: "过账", fields: [["finTerms", "财务费用条件代码", "select", false, B_OPT.finTerms, false, false, "P"], ["due", "到期日", "date", false, null, false, false, "P"],
        ["cur", "币种", "select", false, A_OPT.cur, false, false, "P"], ["bank", "公司银行账户", "select", false, A_OPT.bank, false, false, "P"], ["dept", "部门", "select", false, A_OPT.dept, false, false, "S"],
        ["project", "项目", "select", false, A_OPT.project, false, false, "S"], ["custPg", "客户过账组", "ro", false, null, false, false, "S"]],
        sum: h => `${h.finTerms || "—"} · 到期 ${(h.due || "").slice(5)} · ${h.cur}` },
    ],
    lines: { arrayKeys: ["type", "no", "docType", "docNo", "due", "desc", "origAmt", "remAmt", "amt", "lineType", "level"], memo: true, cols: B_MEMO_LINES.filter(c => c.k !== "level" && c.k !== "lineType") },
    totals: "memo",
    acts: {
      open: { btn: [["suggest", "建议财务费用通知单行", "outline"], ["issue", "发出", "primary"]], more: [["updtext", "更新财务费用文本"], ["test", "测试报告"], ["customer", "客户"], ["stats", "统计"], ["delete", "删除", true]] },
      issued: { btn: [["print", "打印", "outline"], ["email", "发邮件", "outline"]], more: [["delete", "删除", true], ["entries", "查找分录"], ["customer", "客户"], ["stats", "统计"]] },
      canceled: { btn: [["print", "打印", "outline"]], more: [["entries", "查找分录"]] },
    },
    note: { canceled: "已取消：利息已冲回" },
    factbox: ["custOverdue", "finTerms"],
  },
};

// ---- 全部单据类型；按编号前缀找（长的前缀先比）。listUrl = 面包屑回到的清单 ----
const DOC_TYPES = { invoice: DOC_TYPE_INVOICE, ...DOC_TYPES_A, ...DOC_TYPES_B };
const DOC_LIST_URL = { invoice: "page-list.html?l=invoices", quote: "page-list.html?l=quotes", order: "page-list.html?l=orders", blanket: "page-list.html?l=blanket",
  shipment: "page-list.html?l=orders&side=posted", cm: "page-list.html?l=crmemos", ro: "page-list.html?l=returns", rr: "page-list.html?l=returns&side=posted",
  rm: "page-list.html?l=reminders", fc: "page-list.html?l=finchg" };
const DOC_PREFIX = [["IFCM-", "fc"], ["FCM-", "fc"], ["IRM-", "rm"], ["RM-", "rm"], ["SI-", "invoice"], ["SDI-", "invoice"], ["SQ-", "quote"], ["BSO-", "blanket"], ["SO-", "order"],
  ["PSS-", "shipment"], ["SCM-", "cm"], ["SRO-", "ro"], ["PRR-", "rr"]];
// 草稿发票和草稿贷项通知单同用后台的草稿编号系列 S-DRAFT（SDI-），看编号分不出类型：在贷项通知单草稿里的是 cm
const docKindOf = no => typeof CM_DRAFTS !== "undefined" && CM_DRAFTS.some(c => c.no === no) ? "cm" : (DOC_PREFIX.find(([p]) => String(no || "").startsWith(p)) || [null, null])[1];
const docIsPosted = no => /^(SI|PSS|SCM|PRR|IRM|IFCM)-/.test(no || "");
const docUrl = no => "page-document.html?no=" + encodeURIComponent(no);
// 地址里的单据类型：?no=编号 · ?doc=类型&no=编号 · ?new=1（发票）/ ?new=quote|order|blanket · ?doc=cm&new=1
function docKindFromUrl() {
  const q = new URLSearchParams(location.search), n = q.get("new");
  return q.get("doc") || (n && n !== "1" ? n : null) || docKindOf(q.get("no")) || "invoice";
}
const DOC_NAV = { invoice: "销售发票", quote: "销售报价", order: "销售订单", shipment: "销售订单", blanket: "框架销售订单", cm: "销售贷项通知单", ro: "销售退货单", rr: "销售退货单", rm: "催款单", fc: "财务费用通知单" };
